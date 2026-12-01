using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Hexta.PushCampaigns.Campaigns.Internal;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hexta.PushCampaigns.Campaigns.Tests;

/// <summary>A clock the test moves by hand. Local time is UTC so nothing depends on the machine.</summary>
internal sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;

    public void Advance(TimeSpan by) => Now += by;
}

/// <summary>Records every notification; every token succeeds unless <see cref="Handler"/> says otherwise.</summary>
internal sealed class FakePushService : IPushNotificationService
{
    public ConcurrentQueue<PushNotification> Sent { get; } = new();

    /// <summary>token → delivery; null result means success.</summary>
    public Func<string, PushDelivery?>? Handler { get; set; }

    public PushError? RejectAll { get; set; }

    public IEnumerable<string> Tokens => Sent.SelectMany(Tokens0);

    public static IReadOnlyList<string> Tokens0(PushNotification notification) =>
        notification.Target is DeviceListTarget list ? list.Tokens : throw new InvalidOperationException("Expected a device list.");

    public Task<PushSendResult> SendAsync(PushNotification notification, CancellationToken cancellationToken = default)
    {
        Sent.Enqueue(notification);
        if (RejectAll is not null)
        {
            return Task.FromResult(PushSendResult.Rejected("Fake", RejectAll));
        }

        var deliveries = Tokens0(notification)
            .Select(token => Handler?.Invoke(token) ?? PushDelivery.Success(token, "m-" + token))
            .ToList();
        return Task.FromResult(PushSendResult.Create("Fake", deliveries));
    }

    public List<int> BatchSizes { get; } = [];

    public async Task<PushBatchResult> SendBatchAsync(IReadOnlyList<PushNotification> notifications, CancellationToken cancellationToken = default)
    {
        BatchSizes.Add(notifications.Count);
        var results = new List<PushSendResult>();
        foreach (var notification in notifications)
        {
            results.Add(await SendAsync(notification, cancellationToken));
        }

        return PushBatchResult.Create(results);
    }

    /// <summary>The notification sent to one token.</summary>
    public PushNotification To(string token) => Sent.Single(x => Tokens0(x).Contains(token));
}

/// <summary>The application's adapter over a list, returning everyone regardless of sender (the engine must filter).</summary>
internal sealed class ListAudienceSource : IPushAudienceSource
{
    public List<PushRecipient> Recipients { get; } = [];

    public Dictionary<string, IReadOnlyList<PushOption>> Options { get; } = [];

    public PushAudienceHint? LastHint { get; private set; }

    public IAsyncEnumerable<PushRecipient> GetRecipientsAsync(PushSender sender, PushAudienceHint hint, CancellationToken cancellationToken)
    {
        LastHint = hint;
        return GetRecipientsAsync(sender, cancellationToken);
    }

    public async IAsyncEnumerable<PushRecipient> GetRecipientsAsync(PushSender sender, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var recipient in Recipients.ToList())
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return recipient;
        }
    }

    public Task<IReadOnlyList<PushOption>> GetOptionsAsync(string dimensionKey, PushSender sender, CancellationToken cancellationToken) =>
        Task.FromResult(Options.GetValueOrDefault(dimensionKey) ?? []);
}

/// <summary>Everything wired by hand over the in-memory store, with a test configuration.</summary>
internal sealed class Harness
{
    /// <summary>2 Dec 2026, 12:00 in India: outside the default quiet hours.</summary>
    public static readonly DateTimeOffset Noon = new(2026, 12, 2, 12, 0, 0, TimeSpan.FromHours(5.5));

    public const string ShopA = "shop-a";
    public const string ShopB = "shop-b";

    public const string TestKey = "test-open-token-key-0123456789-abcdef";

    public Harness(Action<CampaignOptions>? configure = null, int maxNotificationsPerBatch = 1000, IPushImageStore? images = null)
    {
        Options = TestOptions();
        configure?.Invoke(Options);
        var validation = new CampaignOptionsValidator().Validate(null, Options);
        if (validation.Failed)
        {
            throw new InvalidOperationException(validation.FailureMessage);
        }

        Engine = new CampaignEngine(
            Microsoft.Extensions.Options.Options.Create(Options),
            Microsoft.Extensions.Options.Options.Create(new PushCampaignsOptions { MaxNotificationsPerBatch = maxNotificationsPerBatch }));
        Service = new PushCampaignService(Engine, Store, Source, Push, Time, images);
        Dispatcher = new PushCampaignDispatcher(Engine, Store, Source, Push, Time, NullLogger<PushCampaignDispatcher>.Instance, images);
        Registry = new PushAudienceRegistry(Engine, Store, Time);
        Events = new PushCampaignEvents(Engine, Store, Time);
    }

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public CampaignOptions Options { get; }

    public CampaignEngine Engine { get; }

    public ManualTime Time { get; } = new(Noon);

    public InMemoryPushCampaignStore Store { get; } = new();

    public ListAudienceSource Source { get; } = new();

    public FakePushService Push { get; } = new();

    public PushCampaignService Service { get; }

    public PushCampaignDispatcher Dispatcher { get; }

    public PushAudienceRegistry Registry { get; }

    public PushCampaignEvents Events { get; }

    public static PushSender Platform { get; } = PushSender.Platform("admin-1");

    public static PushSender TenantA { get; } = PushSender.Tenant(ShopA, "owner-a");

    public static CampaignOptions TestOptions()
    {
        var options = new CampaignOptions();
        options.Endpoints.OpenTokenKey = TestKey;
        options.Links.Add(new LinkOptions { Key = "plan", Label = "Plan & billing", Path = "/business/plan" });
        options.Languages.Add(new LanguageOptions { Code = "en", Name = "English" });
        options.Languages.Add(new LanguageOptions { Code = "hi", Name = "Hindi" });
        options.Languages.Add(new LanguageOptions { Code = "ta", Name = "Tamil" });
        options.Dimensions.Add(new DimensionOptions { Key = "state", Label = "States", OptionsSource = DimensionOptions.Sources.IndianStates });
        options.Dimensions.Add(new DimensionOptions { Key = "plan", Label = "Plan", Type = DimensionType.Choice, Options = ["free", "gold"], Senders = [PushSenderKind.Platform] });
        options.Dimensions.Add(new DimensionOptions { Key = "lastSale", Label = "Last sale", Type = DimensionType.DaysAgo });
        options.Dimensions.Add(new DimensionOptions { Key = "language", Label = "Language", Type = DimensionType.Language });
        options.Dimensions.Add(new DimensionOptions { Key = "device", Label = "Device", Type = DimensionType.Device });
        return options;
    }

    public static IReadOnlyList<CampaignContent> Text(params string[] languages) =>
        languages.Length == 0
            ? [new CampaignContent("en", "Diwali offer", "20% off all plans this week")]
            : [.. languages.Select(x => new CampaignContent(x, $"Title {x}", $"Body {x}"))];

    /// <summary>Adds a person to the source, with devices and (optionally) a preference.</summary>
    public async Task<PushRecipient> AddAsync(
        string id,
        string? tenantId = null,
        IReadOnlyDictionary<string, string?>? facts = null,
        string? language = null,
        PushDeviceKind[]? devices = null,
        bool? offers = null,
        string? preferredLanguage = null,
        string? deviceLanguage = null,
        string? timeZone = null)
    {
        var recipient = new PushRecipient(id, tenantId, language, facts ?? new Dictionary<string, string?>(), timeZone);
        Source.Recipients.Add(recipient);
        var scope = tenantId is null ? AudienceScope.Users : AudienceScope.CustomersOf(tenantId);
        var index = 0;
        foreach (var kind in devices ?? (tenantId is null ? [PushDeviceKind.Android] : [PushDeviceKind.Browser]))
        {
            await Registry.RegisterDeviceAsync(scope, id, $"{id}-{kind}-{index++}", kind, deviceLanguage, Ct);
        }

        if (offers is not null || preferredLanguage is not null)
        {
            await Registry.SetPreferenceAsync(new PushPreference(scope, id, offers, preferredLanguage), Ct);
        }

        return recipient;
    }

    public async Task<PushCampaign> ScheduleNowAsync(PushSender sender, IReadOnlyList<AudienceCondition>? audience = null, IReadOnlyList<CampaignContent>? contents = null)
    {
        var draft = await Service.CreateDraftAsync(sender, "Test", contents ?? Text(), audience ?? [], Ct);
        return await Service.ScheduleAsync(sender, draft.Id, null, Ct);
    }

    /// <summary>Records that people were sent campaigns of a sender at a time (one campaign per id given), for cap tests.</summary>
    public async Task SeedSentAsync(PushSender sender, DateTimeOffset at, params string[] recipientIds)
    {
        foreach (var recipientId in recipientIds)
        {
            var campaign = new PushCampaign
            {
                Id = Guid.NewGuid(),
                Sender = sender,
                Name = "Earlier",
                Contents = Text(),
                Status = CampaignStatus.Sent,
                CreatedAt = at,
                SentAt = at,
            };
            await Store.SaveCampaignAsync(campaign, Ct);
            await Store.AddResultsAsync([new CampaignRecipientResult(campaign.Id, recipientId, RecipientOutcome.Sent, null, null, at)], Ct);
        }
    }

    public static Dictionary<string, string?> Facts(params (string Key, string? Value)[] facts) =>
        facts.ToDictionary(x => x.Key, x => x.Value);
}

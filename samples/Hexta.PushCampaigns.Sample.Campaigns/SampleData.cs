using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Hexta.PushCampaigns.AspNetCore;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.EntityFrameworkCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Sample.Campaigns;

/// <summary>The application's database: here only the campaign tables. A real application adds them to its own context.</summary>
public sealed class SampleDb(DbContextOptions<SampleDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyPushCampaigns();
}

/// <summary>One seeded person.</summary>
internal sealed record Person(string Id, string Name, string? Tenant, string Language, string TimeZone, string State, string Plan, int DaysSinceActive, PushDeviceKind[] Devices, bool? Offers);

/// <summary>The seeded people: the platform's users (p01–p14 and "admin") and shop-1's customers (c01–c06).</summary>
internal static class SampleData
{
    public const string Shop = "shop-1";

    public static IReadOnlyList<Person> People { get; } =
    [
        new("admin", "Sample Admin", null, "en", "Asia/Kolkata", "33", "gold", 0, [], true),
        new("p01", "Meena Stores", null, "ta", "Asia/Kolkata", "33", "gold", 1, [PushDeviceKind.Android], null),
        new("p02", "Ravi Traders", null, "ta", "Asia/Kolkata", "33", "free", 3, [PushDeviceKind.Android, PushDeviceKind.Browser], null),
        new("p03", "Anjali Textiles", null, "hi", "Asia/Kolkata", "07", "silver", 10, [PushDeviceKind.Ios], null),
        new("p04", "Sharma General Store", null, "hi", "Asia/Kolkata", "09", "free", 45, [PushDeviceKind.Android], null),
        new("p05", "Al Noor Electronics", null, "ar", "Asia/Dubai", "33", "gold", 2, [PushDeviceKind.Ios, PushDeviceKind.Android], null),
        new("p06", "Fatima Fashions", null, "ar", "Asia/Dubai", "32", "silver", 5, [PushDeviceKind.Browser], null),
        new("p07", "Kumar Hardware", null, "ta", "Asia/Singapore", "33", "free", 70, [PushDeviceKind.Android], false),
        new("p08", "Lakshmi Jewellers", null, "ta", "Asia/Kolkata", "33", "gold", 0, [PushDeviceKind.Android, PushDeviceKind.Ios], null),
        new("p09", "Patel Pharmacy", null, "en", "Europe/London", "24", "silver", 12, [PushDeviceKind.Ios], null),
        new("p10", "Singh Motors", null, "hi", "Asia/Kolkata", "03", "free", 200, [PushDeviceKind.Android], null),
        new("p11", "Green Grocers", null, "en", "America/New_York", "27", "free", 8, [PushDeviceKind.Browser], null),
        new("p12", "Hassan Spices", null, "ar", "Asia/Riyadh", "32", "free", 30, [PushDeviceKind.Android], null),
        new("p13", "Devi Sweets", null, "ta", "Asia/Kolkata", "33", "silver", 1, [], null),
        new("p14", "Gone Phone Mobiles", null, "en", "Asia/Kolkata", "29", "free", 4, [PushDeviceKind.Android], null),
        new("c01", "Priya", Shop, "ta", "Asia/Kolkata", "33", "-", 2, [PushDeviceKind.Browser], true),
        new("c02", "Arun", Shop, "en", "Asia/Kolkata", "33", "-", 9, [PushDeviceKind.Browser], true),
        new("c03", "Sana", Shop, "ar", "Asia/Dubai", "33", "-", 1, [PushDeviceKind.Browser], true),
        new("c04", "Vikram", Shop, "hi", "Asia/Kolkata", "07", "-", 20, [PushDeviceKind.Browser], true),
        new("c05", "Deepa", Shop, "ta", "Asia/Kolkata", "33", "-", 3, [PushDeviceKind.Browser], false),
        new("c06", "Karthik", Shop, "en", "Asia/Kolkata", "33", "-", 60, [PushDeviceKind.Browser], null),
    ];

    public static Person? Find(string? id) => People.FirstOrDefault(x => x.Id == id);

    public static AudienceScope ScopeOf(Person person) => person.Tenant is null ? AudienceScope.Users : AudienceScope.CustomersOf(person.Tenant);

    /// <summary>Creates the database (a real application uses migrations) and registers the seeded fake devices once.</summary>
    public static async Task SeedAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<SampleDb>().Database.EnsureCreatedAsync(cancellationToken);
        var store = services.GetRequiredService<IPushCampaignStore>();
        if ((await store.GetDevicesAsync(AudienceScope.Users, ["p01"], cancellationToken)).Count > 0)
        {
            return;
        }

        var registry = services.GetRequiredService<IPushAudienceRegistry>();
        foreach (var person in People)
        {
            var scope = ScopeOf(person);
            foreach (var kind in person.Devices)
            {
                // Fake tokens: the logging provider accepts them; "fake-gone-…" acts like an uninstalled app.
                var token = kind == PushDeviceKind.Browser
                    ? "{\"endpoint\":\"https://push.example.com/fake-" + person.Id + "\",\"keys\":{\"p256dh\":\"fake\",\"auth\":\"fake\"}}"
                    : $"fake-{(person.Id == "p14" ? "gone-" : string.Empty)}{person.Id}-{kind.ToString().ToLowerInvariant()}";
                await registry.RegisterDeviceAsync(scope, person.Id, token, kind, person.Language, person.TimeZone, cancellationToken);
            }

            if (person.Offers is not null)
            {
                await registry.SetPreferenceAsync(new PushPreference(scope, person.Id, person.Offers, null), cancellationToken);
            }
        }
    }
}

/// <summary>The application's adapter over the seeded people.</summary>
internal sealed class SampleAudience(TimeProvider time) : IPushAudienceSource
{
    public async IAsyncEnumerable<PushRecipient> GetRecipientsAsync(PushSender sender, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var today = time.GetUtcNow();
        foreach (var person in SampleData.People.Where(x => sender.Kind == PushSenderKind.Tenant ? x.Tenant == sender.TenantId : x.Tenant is null))
        {
            cancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            yield return new PushRecipient(
                person.Id,
                person.Tenant,
                person.Language,
                new Dictionary<string, string?>
                {
                    ["firstName"] = person.Name.Split(' ')[0],
                    ["state"] = person.State,
                    ["plan"] = person.Plan,
                    ["lastActive"] = today.AddDays(-person.DaysSinceActive).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                },
                person.TimeZone);
        }
    }

    public Task<IReadOnlyList<PushOption>> GetOptionsAsync(string dimensionKey, PushSender sender, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PushOption>>(dimensionKey == "plan"
            ? [new("free", "Free"), new("silver", "Silver"), new("gold", "Gold")]
            : []);

    public Task<IReadOnlyDictionary<string, string>> GetDisplayNamesAsync(PushSender sender, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(
            SampleData.People.Where(x => recipientIds.Contains(x.Id)).ToDictionary(x => x.Id, x => x.Name));
}

/// <summary>The caller as a sender (the admin is the platform admin and the owner of shop-1) and as a recipient.</summary>
internal sealed class SampleCallers : IPushCallerResolver
{
    public ValueTask<PushSender?> GetSenderAsync(HttpContext context, PushSenderKind? requested, CancellationToken cancellationToken)
    {
        var user = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        PushSender? sender = user != "admin"
            ? null
            : requested == PushSenderKind.Tenant ? PushSender.Tenant(SampleData.Shop, user) : PushSender.Platform(user);
        return ValueTask.FromResult(sender);
    }

    public ValueTask<PushAudienceMember?> GetAudienceMemberAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var person = SampleData.Find(context.User.FindFirstValue(ClaimTypes.NameIdentifier));
        return ValueTask.FromResult(person is null ? null : new PushAudienceMember(SampleData.ScopeOf(person), person.Id));
    }
}

/// <summary>
/// DEVELOPMENT ONLY. Signs every request in as "admin" (platform admin and owner of shop-1), or as the seeded person
/// named by the X-Dev-User header or the devUser query value (for example to register a real phone as p01).
/// </summary>
internal sealed class DevSignIn(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevOnly";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var asked = Request.Headers["X-Dev-User"].ToString();
        if (string.IsNullOrEmpty(asked))
        {
            asked = Request.Query["devUser"].ToString();
        }

        var person = SampleData.Find(string.IsNullOrEmpty(asked) ? "admin" : asked);
        if (person is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("Unknown sample person."));
        }

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, person.Id), new(ClaimTypes.Name, person.Name) };
        if (person.Id == "admin")
        {
            claims.Add(new Claim(ClaimTypes.Role, "admin"));
            claims.Add(new Claim(ClaimTypes.Role, "owner"));
        }

        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName)), SchemeName)));
    }
}

/// <summary>
/// A push provider that delivers nothing and logs what it would send (kinds and counts only, never tokens or text).
/// Tokens starting "fake-gone-" come back as no longer registered, so reports show a failure.
/// </summary>
internal sealed partial class LoggingPushProvider(ILogger<LoggingPushProvider> logger) : IPushNotificationProvider
{
    public string Name => "Logging";

    public PushProviderCapabilities Capabilities => PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists;

    public int MaxDevicesPerRequest => 500;

    public Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> tokens = notification.Target switch
        {
            DeviceListTarget list => list.Tokens,
            DeviceTarget device => [device.Token],
            _ => [],
        };
        Sent(logger, tokens.Count, notification.Title is null ? "data-only" : "alert", notification.ImageUrl is not null);
        IReadOnlyList<PushDelivery> deliveries =
        [
            .. tokens.Select(token => token.StartsWith("fake-gone-", StringComparison.Ordinal)
                ? PushDelivery.Failure(token, new PushError(PushErrorCategory.TokenNotRegistered, "The device token is no longer registered."))
                : PushDelivery.Success(token, "logged-" + Guid.NewGuid().ToString("N")[..8])),
        ];
        return Task.FromResult(deliveries);
    }

    [LoggerMessage(LogLevel.Information, "Logging provider: would send to {Count} device(s), {Kind}, picture: {HasPicture}")]
    private static partial void Sent(ILogger logger, int count, string kind, bool hasPicture);
}

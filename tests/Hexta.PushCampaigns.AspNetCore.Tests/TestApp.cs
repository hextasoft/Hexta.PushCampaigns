using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hexta.PushCampaigns.AspNetCore;
using Hexta.PushCampaigns.Campaigns;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkiaSharp;

namespace Hexta.PushCampaigns.AspNetCore.Tests;

/// <summary>
/// A test application: header-based sign-in ("X-User", "X-Role"), the sender from "X-Sender" ("platform" or a tenant
/// id), the recipient from "X-Member" ("user" or a tenant id), an in-memory store and a recording delivery service.
/// </summary>
internal sealed class TestApp : IAsyncDisposable
{
    public const string Key = "an-open-token-key-for-the-endpoint-tests";

    private readonly WebApplication _app;

    private TestApp(WebApplication app, RecordingPush push, StaticAudience audience)
    {
        _app = app;
        Push = push;
        Audience = audience;
        Client = app.GetTestClient();
    }

    public HttpClient Client { get; }

    public RecordingPush Push { get; }

    public StaticAudience Audience { get; }

    public IServiceProvider Services => _app.Services;

    public InMemoryPushCampaignStore Store => Services.GetRequiredService<InMemoryPushCampaignStore>();

    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<TestApp> StartAsync(Action<CampaignOptions>? configure = null, Action<PushCampaignsBuilder>? more = null, bool images = true)
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(HeaderAuthentication.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>(HeaderAuthentication.SchemeName, null);
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("PlatformAdmin", x => x.RequireRole("admin"));
            options.AddPolicy("TenantAdmin", x => x.RequireRole("owner"));
        });

        var push = new RecordingPush();
        var audience = new StaticAudience();
        builder.Services.AddSingleton<IPushNotificationService>(push);
        builder.Services.AddSingleton(audience);
        var campaigns = builder.Services.AddPushCampaigns()
            .AddProvider<NoProvider>()
            .AddCampaigns(x =>
            {
                x.Endpoints.OpenTokenKey = Key;
                x.Languages.Add(new LanguageOptions { Code = "en", Name = "English" });
                x.Languages.Add(new LanguageOptions { Code = "ta", Name = "தமிழ்" });
                x.Languages.Add(new LanguageOptions { Code = "ar", Name = "العربية" });
                x.Dimensions.Add(new DimensionOptions { Key = "state", Label = "States", OptionsSource = DimensionOptions.Sources.IndianStates });
                x.Dimensions.Add(new DimensionOptions { Key = "plan", Label = "Plan", OptionsSource = DimensionOptions.Sources.FromProduct, Senders = [PushSenderKind.Platform] });
                x.Dimensions.Add(new DimensionOptions { Key = "lastActive", Label = "Last active", Type = DimensionType.DaysAgo });
                x.Links.Add(new LinkOptions { Key = "plan", Label = "Plan & billing", Path = "/business/plan" });
                x.QuietHours.From = null;
                x.QuietHours.To = null;
                configure?.Invoke(x);
            })
            .AddAudienceSource<StaticAudienceAdapter>()
            .AddInMemoryCampaignStore()
            .AddCampaignEndpoints<HeaderCallerResolver>();
        if (images)
        {
            campaigns.AddInMemoryImageStore(new Uri("https://cdn.example.com/push/"));
        }

        more?.Invoke(campaigns);

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapPushCampaigns("/api/push");
        await app.StartAsync(Ct);
        return new TestApp(app, push, audience);
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await _app.DisposeAsync();
    }

    public static HttpRequestMessage Request(HttpMethod method, string path, string? user = null, string? role = null, string? sender = null, string? member = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, "/api/push" + path);
        if (user is not null)
        {
            request.Headers.Add("X-User", user);
        }

        if (role is not null)
        {
            request.Headers.Add("X-Role", role);
        }

        if (sender is not null)
        {
            request.Headers.Add("X-Sender", sender);
        }

        if (member is not null)
        {
            request.Headers.Add("X-Member", member);
        }

        if (body is not null)
        {
            request.Content = body is string text
                ? new StringContent(text, System.Text.Encoding.UTF8, "application/json")
                : JsonContent.Create(body);
        }

        return request;
    }

    /// <summary>As the platform admin.</summary>
    public Task<HttpResponseMessage> AdminAsync(HttpMethod method, string path, object? body = null) =>
        Client.SendAsync(Request(method, path, "admin-1", "admin", "platform", "user", body), Ct);

    /// <summary>As a shop owner sending to the shop's customers.</summary>
    public Task<HttpResponseMessage> OwnerAsync(string shop, HttpMethod method, string path, object? body = null) =>
        Client.SendAsync(Request(method, path, "owner-" + shop, "owner", shop, "user", body), Ct);

    /// <summary>As a signed-in user (for devices and preferences), as one of the application's users or a shop's customer.</summary>
    public Task<HttpResponseMessage> MemberAsync(string user, HttpMethod method, string path, object? body = null, string member = "user") =>
        Client.SendAsync(Request(method, path, user, null, null, member, body), Ct);

    public static async Task<JsonNode> JsonAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        return JsonNode.Parse(text) ?? throw new InvalidOperationException("Empty body.");
    }

    public static object Campaign(string name = "Pongal", string? link = "plan", object? audience = null, string? imageKey = null) => new
    {
        name,
        content = new object[]
        {
            new { language = "en", title = "Happy Pongal {FirstName}", body = "Gold 30% off till 20 Jan", link, imageKey },
            new { language = "ta", title = "பொங்கல் நல்வாழ்த்துகள்!", body = "தங்கம் 30% தள்ளுபடி" },
        },
        audience = audience ?? new { devices = Array.Empty<string>(), conditions = Array.Empty<object>() },
        festival = "pongal",
    };

    /// <summary>A PNG of a size, made with SkiaSharp.</summary>
    public static byte[] Png(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.Orange);
        }

        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    public static MultipartFormDataContent Upload(byte[] bytes, string fileName = "picture.png", string? theme = null)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(file, "file", fileName);
        if (theme is not null)
        {
            form.Add(new StringContent(theme), "theme");
        }

        return form;
    }
}

internal sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Header";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var user = Request.Headers["X-User"].ToString();
        if (string.IsNullOrEmpty(user))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user) };
        foreach (var role in Request.Headers["X-Role"].SelectMany(x => (x ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
        {
            claims.Add(new Claim(ClaimTypes.Role, role));
        }

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, SchemeName));
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, SchemeName)));
    }
}

/// <summary>The application's resolver: sender and recipient from headers.</summary>
internal sealed class HeaderCallerResolver : IPushCallerResolver
{
    public ValueTask<PushSender?> GetSenderAsync(HttpContext context, PushSenderKind? requested, CancellationToken cancellationToken)
    {
        var user = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        // "X-Sender" lists what the person may send as, for example "platform,shop-a" for someone who is both.
        var senders = context.Request.Headers["X-Sender"].ToString()
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => x == "platform" ? PushSender.Platform(user) : PushSender.Tenant(x, user))
            .ToList();
        var result = requested is { } kind ? senders.FirstOrDefault(x => x.Kind == kind) : senders.FirstOrDefault();
        return ValueTask.FromResult(result);
    }

    public ValueTask<PushAudienceMember?> GetAudienceMemberAsync(HttpContext context, CancellationToken cancellationToken)
    {
        var user = context.User.FindFirstValue(ClaimTypes.NameIdentifier);
        var member = context.Request.Headers["X-Member"].ToString();
        PushAudienceMember? result = string.IsNullOrEmpty(user) || member == "none"
            ? null
            : new PushAudienceMember(member is "" or "user" ? AudienceScope.Users : AudienceScope.CustomersOf(member), user);
        return ValueTask.FromResult(result);
    }
}

internal sealed class StaticAudience
{
    public List<PushRecipient> Recipients { get; } = [];

    public Dictionary<string, string> Names { get; } = [];
}

internal sealed class StaticAudienceAdapter(StaticAudience audience) : IPushAudienceSource
{
    public async IAsyncEnumerable<PushRecipient> GetRecipientsAsync(PushSender sender, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var recipient in audience.Recipients.ToList())
        {
            await Task.Yield();
            yield return recipient;
        }
    }

    public Task<IReadOnlyList<PushOption>> GetOptionsAsync(string dimensionKey, PushSender sender, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PushOption>>(dimensionKey == "plan" ? [new("free", "Free"), new("gold", "Gold")] : []);

    public Task<IReadOnlyDictionary<string, string>> GetDisplayNamesAsync(PushSender sender, IReadOnlyCollection<string> recipientIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(audience.Names.Where(x => recipientIds.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value));
}

internal sealed class RecordingPush : IPushNotificationService
{
    public List<PushNotification> Sent { get; } = [];

    /// <summary>When set, every device fails with it.</summary>
    public PushError? FailWith { get; set; }

    public Task<PushSendResult> SendAsync(PushNotification notification, CancellationToken cancellationToken = default)
    {
        lock (Sent)
        {
            Sent.Add(notification);
        }

        var tokens = ((DeviceListTarget)notification.Target).Tokens;
        return Task.FromResult(PushSendResult.Create("Fake", [.. tokens.Select(x => FailWith is null ? PushDelivery.Success(x, "m") : PushDelivery.Failure(x, FailWith))]));
    }

    public async Task<PushBatchResult> SendBatchAsync(IReadOnlyList<PushNotification> notifications, CancellationToken cancellationToken = default)
    {
        var results = new List<PushSendResult>();
        foreach (var notification in notifications)
        {
            results.Add(await SendAsync(notification, cancellationToken));
        }

        return PushBatchResult.Create(results);
    }
}

internal sealed class NoProvider : IPushNotificationProvider
{
    public string Name => "None";

    public PushProviderCapabilities Capabilities => PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists;

    public int MaxDevicesPerRequest => 500;

    public Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

internal static class JsonNodeExtensions
{
    public static string Text(this JsonNode? node) => node?.GetValue<string>() ?? throw new InvalidOperationException("Missing.");

    public static int Number(this JsonNode? node) => node?.GetValue<int>() ?? throw new InvalidOperationException("Missing.");

    public static JsonElement Element(this JsonNode node) => JsonSerializer.SerializeToElement(node);
}

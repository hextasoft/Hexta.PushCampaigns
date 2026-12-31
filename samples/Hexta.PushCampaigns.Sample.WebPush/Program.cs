using System.Collections.Concurrent;
using Hexta.PushCampaigns;
using Hexta.PushCampaigns.WebPush;

// A minimal API that sends browser notifications with Web Push (VAPID), no Firebase needed.
//
// 1. Make a VAPID key pair once:   dotnet run -- generate-keys
// 2. Give the keys through user secrets or environment variables (never commit the private key):
//      dotnet user-secrets set PushCampaigns:WebPush:PublicKey <public key>
//      dotnet user-secrets set PushCampaigns:WebPush:PrivateKey <private key>
//    or PushCampaigns__WebPush__PublicKey=... and PushCampaigns__WebPush__PrivateKey=...
//    Also set PushCampaigns:WebPush:Subject to your own mailto: address or https: contact page.
// 3. dotnet run (Properties/launchSettings.json: http://localhost:5090, Development, so user secrets are read),
//    open http://localhost:5090/, press "Turn on notifications",
//    then send with requests.http. Subscriptions are kept in memory only, so a restart means subscribing again.

if (args is ["generate-keys"])
{
    var keys = VapidKeyPair.Generate();
    Console.WriteLine($"PublicKey:  {keys.PublicKey}");
    Console.WriteLine($"PrivateKey: {keys.PrivateKey}");
    return;
}

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPushCampaigns(builder.Configuration.GetSection(PushCampaignsOptions.SectionName))
    .AddWebPush(builder.Configuration.GetSection(WebPushProviderOptions.SectionName));

// Stands in for the application's own table of subscriptions.
builder.Services.AddSingleton<SubscriptionStore>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();

// The page needs the public key to subscribe (applicationServerKey).
app.MapGet("/vapid-public-key", (IConfiguration configuration) =>
    Results.Ok(new { publicKey = configuration[$"{WebPushProviderOptions.SectionName}:PublicKey"] }));

// The page posts the browser's subscription JSON (PushSubscription.toJSON()).
app.MapPost("/subscriptions", (SubscriptionRequest request, SubscriptionStore store) =>
{
    if (!WebPushSubscription.TryParse(request.ToToken(), out var subscription))
    {
        return Results.BadRequest(new { message = "Not a valid push subscription." });
    }

    store.Add(subscription.ToToken());
    return Results.NoContent();
});

// Every stored browser: one request each, at most MaxConcurrentRequests at a time.
app.MapPost("/notify", async (NotifyRequest request, SubscriptionStore store, IPushNotificationService push, CancellationToken cancellationToken) =>
{
    if (store.Count == 0)
    {
        return Results.BadRequest(new { message = "No browser has subscribed yet." });
    }

    var result = await push.SendAsync(
        PushNotification.ToDevices(store.All(), request.Title, request.Body) with
        {
            Link = request.Link,
            ImageUrl = request.ImageUrl,
            CollapseKey = request.Tag,
        },
        cancellationToken);
    return ToResponse(result, store);
});

// Data only: the service worker gets the data and shows nothing.
app.MapPost("/notify/data", async (DataRequest request, SubscriptionStore store, IPushNotificationService push, CancellationToken cancellationToken) =>
{
    if (store.Count == 0)
    {
        return Results.BadRequest(new { message = "No browser has subscribed yet." });
    }

    var result = await push.SendAsync(PushNotification.ToDevices(store.All()) with { Data = request.Data }, cancellationToken);
    return ToResponse(result, store);
});

app.Run();

// Expired subscriptions (404/410 from the push service) are deleted; other failures are reported.
static IResult ToResponse(PushSendResult result, SubscriptionStore store)
{
    if (result.Deliveries.Count == 0)
    {
        return Results.BadRequest(new { error = result.Error!.Category.ToString(), message = result.Error.Message });
    }

    var removed = result.Deliveries.Where(x => x.ShouldRemoveToken).Select(x => x.Recipient).ToList();
    removed.ForEach(store.Remove);

    return Results.Ok(new
    {
        provider = result.Provider,
        succeeded = result.SucceededCount,
        failed = result.FailedCount,
        subscriptionsRemoved = removed.Count,
        errors = result.Deliveries
            .Where(x => x.Error is not null)
            .GroupBy(x => x.Error!.Category)
            .Select(x => new { category = x.Key.ToString(), count = x.Count() }),
    });
}

internal sealed class SubscriptionStore
{
    private readonly ConcurrentDictionary<string, bool> _tokens = new(StringComparer.Ordinal);

    public int Count => _tokens.Count;

    public void Add(string token) => _tokens[token] = true;

    public void Remove(string token) => _tokens.TryRemove(token, out _);

    public IReadOnlyList<string> All() => [.. _tokens.Keys];
}

internal sealed record SubscriptionKeys(string P256dh, string Auth);

internal sealed record SubscriptionRequest(Uri Endpoint, SubscriptionKeys Keys)
{
    public string ToToken() => new WebPushSubscription(Endpoint, Keys.P256dh, Keys.Auth).ToToken();
}

internal sealed record NotifyRequest(string? Title, string? Body, Uri? Link, Uri? ImageUrl, string? Tag);

internal sealed record DataRequest(Dictionary<string, string> Data);

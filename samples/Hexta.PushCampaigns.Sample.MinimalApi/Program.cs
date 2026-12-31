using Hexta.PushCampaigns;
using Hexta.PushCampaigns.Firebase;

// A minimal API that sends push notifications through Firebase Cloud Messaging.
//
// Configuration (no secrets in this repository):
//   appsettings.json holds placeholders only. Give the real values through environment variables or user secrets:
//     PushCampaigns__Firebase__ProjectId=<your Firebase project id>
//     PushCampaigns__Firebase__UseApplicationDefaultCredentials=true   (GOOGLE_APPLICATION_CREDENTIALS or gcloud login)
//   or, instead of Application Default Credentials, exactly one of (and set UseApplicationDefaultCredentials=false):
//     PushCampaigns__Firebase__CredentialFile=<path to a service-account key file kept outside the repository>
//     PushCampaigns__Firebase__CredentialJson=<the key's JSON, or base64 of it, from a secret store>
//   DryRun is on in appsettings.Development.json: Firebase validates the messages but delivers nothing.
//   dotnet run uses Properties/launchSettings.json (http://localhost:5080, Development), so user secrets
//   (dotnet user-secrets set PushCampaigns:Firebase:ProjectId <id>) are read.

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddPushCampaigns(builder.Configuration.GetSection(PushCampaignsOptions.SectionName))
    .AddFirebase(builder.Configuration.GetSection(FirebasePushOptions.SectionName));

var app = builder.Build();

// One device.
app.MapPost("/notify/device", async (DeviceRequest request, IPushNotificationService push, CancellationToken cancellationToken) =>
{
    var result = await push.SendAsync(
        PushNotification.ToDevice(request.Token, request.Title, request.Body) with
        {
            Link = request.Link,
            Android = new AndroidPushOptions { ChannelId = "orders" },
        },
        cancellationToken);
    return ToResponse(result);
});

// Many devices: split into chunks of 250, sent two at a time, one outcome per token.
app.MapPost("/notify/devices", async (DevicesRequest request, IPushNotificationService push, CancellationToken cancellationToken) =>
{
    var result = await push.SendAsync(PushNotification.ToDevices(request.Tokens, request.Title, request.Body), cancellationToken);
    return ToResponse(result);
});

// Every device subscribed to a topic.
app.MapPost("/notify/topic", async (TopicRequest request, IPushNotificationService push, CancellationToken cancellationToken) =>
{
    var result = await push.SendAsync(
        PushNotification.ToTopic(request.Topic, request.Title, request.Body) with { ImageUrl = request.ImageUrl },
        cancellationToken);
    return ToResponse(result);
});

// Data only (silent): the app receives the data without showing a notification.
app.MapPost("/notify/data", async (DataRequest request, IPushNotificationService push, CancellationToken cancellationToken) =>
{
    var result = await push.SendAsync(
        PushNotification.ToDevice(request.Token) with
        {
            Data = request.Data,
            Apple = new ApplePushOptions { ContentAvailable = true },
        },
        cancellationToken);
    return ToResponse(result);
});

app.Run();

// Error handling: an invalid notification is a 400; otherwise report what happened to each recipient, including which
// stored tokens the caller should delete and which failures are worth retrying later.
static IResult ToResponse(PushSendResult result)
{
    if (result.Deliveries.Count == 0)
    {
        return Results.BadRequest(new { error = result.Error!.Category.ToString(), message = result.Error.Message });
    }

    return Results.Ok(new
    {
        provider = result.Provider,
        succeeded = result.SucceededCount,
        failed = result.FailedCount,
        tokensToRemove = result.Deliveries.Where(x => x.ShouldRemoveToken).Select(x => x.Recipient),
        retryLater = result.Deliveries
            .Where(x => x.Error is { IsRetryable: true })
            .Select(x => new { recipient = x.Recipient, retryAfterSeconds = x.Error!.RetryAfter?.TotalSeconds }),
        errors = result.Deliveries
            .Where(x => x.Error is not null)
            .GroupBy(x => x.Error!.Category)
            .Select(x => new { category = x.Key.ToString(), count = x.Count() }),
    });
}

internal sealed record DeviceRequest(string Token, string? Title, string? Body, Uri? Link);

internal sealed record DevicesRequest(IReadOnlyList<string> Tokens, string? Title, string? Body);

internal sealed record TopicRequest(string Topic, string? Title, string? Body, Uri? ImageUrl);

internal sealed record DataRequest(string Token, Dictionary<string, string> Data);

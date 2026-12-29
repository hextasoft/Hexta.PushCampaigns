using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>Firebase provider log messages. Never credentials, tokens or message content.</summary>
internal static partial class FirebaseLog
{
    [LoggerMessage(101, LogLevel.Information, "Firebase app {AppName} created for project {ProjectId}")]
    public static partial void AppCreated(ILogger logger, string appName, string projectId);

    [LoggerMessage(102, LogLevel.Information, "Using the application's Firebase app {AppName}")]
    public static partial void UsingExternalApp(ILogger logger, string appName);

    [LoggerMessage(103, LogLevel.Error, "Firebase app could not be created ({ExceptionType}). Check the PushCampaigns:Firebase credential settings")]
    public static partial void AppCreationFailed(ILogger logger, string exceptionType);

    [LoggerMessage(104, LogLevel.Debug, "Firebase app {AppName} deleted")]
    public static partial void AppDeleted(ILogger logger, string appName);

    [LoggerMessage(105, LogLevel.Error, "Google refused the Firebase key ({ErrorCode}). It may be deleted or disabled, or this server's clock may be wrong. Check the PushCampaigns:Firebase credential settings")]
    public static partial void KeyRefused(ILogger logger, string errorCode);

    [LoggerMessage(106, LogLevel.Warning, "Firebase says devices belong to another Firebase project, and no device has got a push with this key since start-up. The devices are kept. Check that PushCampaigns:Firebase uses the key of the project in the app's google-services.json. Logged once")]
    public static partial void DevicesOfAnotherProjectKept(ILogger logger);
}

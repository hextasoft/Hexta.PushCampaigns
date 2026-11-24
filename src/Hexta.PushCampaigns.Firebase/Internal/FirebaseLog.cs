using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>Firebase provider log messages. Never credentials, tokens or message content.</summary>
internal static partial class FirebaseLog
{
    [LoggerMessage(101, LogLevel.Information, "Firebase app {AppName} created for project {ProjectId}")]
    public static partial void AppCreated(ILogger logger, string appName, string projectId);

    [LoggerMessage(102, LogLevel.Information, "Using the application's Firebase app {AppName}")]
    public static partial void UsingExternalApp(ILogger logger, string appName);

    [LoggerMessage(103, LogLevel.Error, "Firebase app could not be created ({ExceptionType}). Check the credential settings")]
    public static partial void AppCreationFailed(ILogger logger, string exceptionType);

    [LoggerMessage(104, LogLevel.Debug, "Firebase app {AppName} deleted")]
    public static partial void AppDeleted(ILogger logger, string appName);
}

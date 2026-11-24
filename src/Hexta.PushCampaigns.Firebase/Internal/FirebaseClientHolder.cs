using System.Text;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Google.Apis.Auth.OAuth2;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Firebase.Internal;

/// <summary>
/// Owns the Firebase messaging client for one container (ADR 0006). The app is created on first use, once, even when
/// many sends start together. A failed creation is not cached, so a later send tries again. An app this class created
/// is deleted when the container is disposed; an app the application passed in is never deleted.
/// </summary>
internal sealed class FirebaseClientHolder : IDisposable
{
    private readonly FirebasePushOptions _options;
    private readonly FirebaseApp? _externalApp;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile FirebaseMessaging? _messaging;
    private FirebaseApp? _ownedApp;
    private bool _disposed;

    public FirebaseClientHolder(
        IOptions<FirebasePushOptions> options,
        IEnumerable<ExternalFirebaseApp> externalApps,
        ILoggerFactory loggerFactory)
    {
        _options = options.Value;
        _externalApp = externalApps.FirstOrDefault()?.App;
        _logger = loggerFactory.CreateLogger("Hexta.PushCampaigns.Firebase");
    }

    /// <summary>The name of the app this holder created, or null. For tests and diagnostics.</summary>
    internal string? OwnedAppName => _ownedApp?.Name;

    public async Task<FirebaseMessaging> GetMessagingAsync(CancellationToken cancellationToken)
    {
        if (_messaging is { } ready)
        {
            return ready;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_messaging is { } created)
            {
                return created;
            }

            if (_externalApp is not null)
            {
                _messaging = FirebaseMessaging.GetMessaging(_externalApp);
                FirebaseLog.UsingExternalApp(_logger, _externalApp.Name);
                return _messaging;
            }

            _messaging = await CreateOwnedAppAsync(cancellationToken).ConfigureAwait(false);
            return _messaging;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<FirebaseMessaging> CreateOwnedAppAsync(CancellationToken cancellationToken)
    {
        FirebaseApp? app = null;
        try
        {
            var (credential, projectIdFromKey) = await FirebaseCredentials.ResolveAsync(_options, cancellationToken).ConfigureAwait(false);

            // A name unique to this container: never the default app, never another container's app (ADR 0006).
            var name = "Hexta.PushCampaigns-" + Guid.NewGuid().ToString("N");
            app = FirebaseApp.Create(
                new AppOptions { Credential = credential, ProjectId = _options.ProjectId ?? projectIdFromKey },
                name);
            var messaging = FirebaseMessaging.GetMessaging(app);
            _ownedApp = app;
            FirebaseLog.AppCreated(_logger, name, app.Options.ProjectId ?? "(from environment)");
            return messaging;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            app?.Delete();
            FirebaseLog.AppCreationFailed(_logger, exception.GetType().Name);
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownedApp is { } app)
        {
            app.Delete();
            FirebaseLog.AppDeleted(_logger, app.Name);
        }

        _ownedApp = null;
        _messaging = null;
        _gate.Dispose();
    }
}

/// <summary>A FirebaseApp the application created and passed to <c>AddFirebase(app)</c>. Never deleted by the library.</summary>
internal sealed record ExternalFirebaseApp(FirebaseApp App);

/// <summary>Turns the configured credential source into a Google credential. Nothing here is ever logged.</summary>
internal static class FirebaseCredentials
{
    public static async Task<(GoogleCredential Credential, string? ProjectId)> ResolveAsync(
        FirebasePushOptions options, CancellationToken cancellationToken)
    {
        if (options.Credential is { } credential)
        {
            return (credential, null);
        }

        if (!string.IsNullOrWhiteSpace(options.CredentialJson))
        {
            var serviceAccount = CredentialFactory.FromJson<ServiceAccountCredential>(DecodeJson(options.CredentialJson));
            return (serviceAccount.ToGoogleCredential(), serviceAccount.ProjectId);
        }

        if (!string.IsNullOrWhiteSpace(options.CredentialFile))
        {
            var serviceAccount = await CredentialFactory
                .FromFileAsync<ServiceAccountCredential>(options.CredentialFile, cancellationToken)
                .ConfigureAwait(false);
            return (serviceAccount.ToGoogleCredential(), serviceAccount.ProjectId);
        }

        if (options.UseApplicationDefaultCredentials)
        {
            return (await GoogleCredential.GetApplicationDefaultAsync(cancellationToken).ConfigureAwait(false), null);
        }

        throw new InvalidOperationException("No Firebase credential source is configured.");
    }

    /// <summary>Accepts the key as JSON, or as base64 of the JSON (easier to put in an environment variable).</summary>
    public static string DecodeJson(string value)
    {
        var trimmed = value.Trim();
        return trimmed.StartsWith('{')
            ? trimmed
            : Encoding.UTF8.GetString(Convert.FromBase64String(trimmed));
    }
}

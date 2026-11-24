using System.Collections.Concurrent;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Hexta.PushCampaigns.Firebase.Internal;
using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Firebase.Tests;

/// <summary>A scripted <see cref="IFirebaseMessagingClient"/> that records what the provider sent.</summary>
internal sealed class FakeFirebaseClient : IFirebaseMessagingClient
{
    public ConcurrentQueue<(Message Message, bool DryRun)> Singles { get; } = new();

    public ConcurrentQueue<(MulticastMessage Message, bool DryRun)> Multicasts { get; } = new();

    /// <summary>(token or topic, call number) → outcome. Default: success.</summary>
    public Func<string, int, FirebaseSendOutcome>? Outcome { get; set; }

    public Action<CancellationToken>? DuringMulticast { get; set; }

    public int CallCount => Singles.Count + Multicasts.Count;

    public Task<FirebaseSendOutcome> SendAsync(Message message, bool dryRun, CancellationToken cancellationToken)
    {
        Singles.Enqueue((message, dryRun));
        var recipient = TokenOf(message) ?? message.Topic ?? message.Condition!;
        return Task.FromResult(Outcome?.Invoke(recipient, CallCount) ?? FirebaseSendOutcome.Success("projects/demo/messages/" + recipient));
    }

    public Task<IReadOnlyList<FirebaseSendOutcome>> SendMulticastAsync(
        MulticastMessage message, bool dryRun, CancellationToken cancellationToken)
    {
        Multicasts.Enqueue((message, dryRun));
        DuringMulticast?.Invoke(cancellationToken);
        var call = CallCount;
        IReadOnlyList<FirebaseSendOutcome> outcomes = TokensOf(message)
            .Select(token => Outcome?.Invoke(token, call) ?? FirebaseSendOutcome.Success("projects/demo/messages/" + token))
            .ToList();
        return Task.FromResult(outcomes);
    }

#pragma warning disable CS0618 // Reading the deprecated registration-token fields the provider sets (ADR 0008).
    public static string? TokenOf(Message message) => message.Token;

    public static IReadOnlyList<string> TokensOf(MulticastMessage message) => message.Tokens;
#pragma warning restore CS0618
}

internal static class Failures
{
    public static FirebaseSendOutcome Messaging(MessagingErrorCode code, ErrorCode platform = ErrorCode.Unknown, TimeSpan? retryAfter = null) =>
        FirebaseSendOutcome.Failed(new FirebaseFailure(code, platform, 400, retryAfter, IsTransportFailure: false));

    public static FirebaseFailure Platform(ErrorCode code, int? status = null, TimeSpan? retryAfter = null) =>
        new(null, code, status, retryAfter, IsTransportFailure: false);

    /// <summary>
    /// Builds a real FirebaseMessagingException through its internal constructor (tests only), to check the one place
    /// the provider reads the SDK's exception.
    /// </summary>
    public static FirebaseMessagingException Exception(
        ErrorCode code, MessagingErrorCode? messagingCode = null, Exception? inner = null, HttpResponseMessage? response = null)
    {
        var constructor = typeof(FirebaseMessagingException).GetConstructor(
            BindingFlags.Instance | BindingFlags.NonPublic,
            [typeof(ErrorCode), typeof(string), typeof(MessagingErrorCode?), typeof(Exception), typeof(HttpResponseMessage)])
            ?? throw new InvalidOperationException("FirebaseMessagingException constructor not found.");
        return (FirebaseMessagingException)constructor.Invoke([code, "Message that may contain a token.", messagingCode, inner, response]);
    }

    public static HttpResponseMessage Response(HttpStatusCode status) => new(status);
}

internal static class TestKeys
{
    /// <summary>
    /// A service-account key JSON made up at test time with a fresh RSA key. It is not a real Google key and can't
    /// authenticate; it only lets the credential parser and Firebase app creation run offline.
    /// </summary>
    public static string ServiceAccountJson(string projectId = "demo-project")
    {
        using var rsa = RSA.Create(2048);
        return JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["type"] = "service_account",
            ["project_id"] = projectId,
            ["private_key_id"] = "test-key-id",
            ["private_key"] = rsa.ExportPkcs8PrivateKeyPem(),
            ["client_email"] = $"push-sender@{projectId}.iam.gserviceaccount.com",
            ["client_id"] = "1234567890",
            ["token_uri"] = "https://oauth2.googleapis.com/token",
        });
    }
}

internal sealed class ListLoggerFactory : ILoggerFactory, ILogger
{
    public ConcurrentQueue<string> Messages { get; } = new();

    public ILogger CreateLogger(string categoryName) => this;

    public void AddProvider(ILoggerProvider provider)
    {
    }

    public void Dispose()
    {
    }

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Messages.Enqueue(formatter(state, exception));
}

using System.Net;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.Logging;

namespace Hexta.PushCampaigns.Images.Tests;

/// <summary>What the picture stores' tests share.</summary>
internal static class TestPictures
{
    public static readonly byte[] Bytes = [0xFF, 0xD8, 0xFF, 0xE0, .. Enumerable.Range(0, 5000).Select(x => (byte)x)];

    public static PushImageUpload Upload(string extension = ".jpg") =>
        new(new MemoryStream(Bytes, writable: false), "image/jpeg", extension, Bytes.Length, 1024, 512, PushSender.Platform());
}

/// <summary>Starts a container; without Docker the test is skipped on a developer's computer and fails in CI.</summary>
internal static class TestContainers
{
    public static async Task<IContainer> StartAsync(ContainerBuilder builder)
    {
        try
        {
            var container = builder.Build();
            await container.StartAsync(TestContext.Current.CancellationToken);
            return container;
        }
        catch (DockerUnavailableException) when (Environment.GetEnvironmentVariable("CI") != "true")
        {
            Assert.Skip("Docker is not running.");
            throw;
        }
    }
}

/// <summary>Records requests and answers them, instead of the network.</summary>
internal sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage>? answer = null) : HttpMessageHandler
{
    public List<(HttpMethod Method, Uri Uri, Dictionary<string, string> Headers, byte[] Body)> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var headers = request.Headers.Concat(request.Content?.Headers ?? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>())
            .ToDictionary(x => x.Key, x => string.Join(",", x.Value), StringComparer.OrdinalIgnoreCase);
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        lock (Requests)
        {
            Requests.Add((request.Method, request.RequestUri!, headers, body));
        }

        return answer?.Invoke(request) ?? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([]) };
    }
}

internal sealed class RecordingLogger<T> : ILogger<T>
{
    public List<(int Id, string Text)> Entries { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Entries.Add((eventId.Id, formatter(state, exception)));
}

internal sealed class TestClock(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now;
}

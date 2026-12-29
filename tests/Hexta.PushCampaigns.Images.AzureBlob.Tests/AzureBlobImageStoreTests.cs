using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage.Blobs;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.AzureBlob.Internal;
using Hexta.PushCampaigns.Images.Tests;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.AzureBlob.Tests;

public sealed class AzureBlobImageStoreTests
{
    private const string AccountKey = "dGhlLWFjY291bnQta2V5"; // "the-account-key"
    private const string Connection = "DefaultEndpointsProtocol=https;AccountName=example;AccountKey=" + AccountKey + ";EndpointSuffix=core.windows.net";
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Settings_come_from_configuration_and_the_address_is_signed_read_only()
    {
        await using var services = Services(new() { ["ConnectionString"] = Connection, ["Container"] = "pictures", ["SignedUrlDays"] = "3" });

        var store = Assert.IsType<AzureBlobImageStore>(services.GetRequiredService<IPushImageStore>());
        var url = await store.GetUrlAsync("push-campaigns/2026/12/a.jpg", Ct);

        Assert.StartsWith("https://example.blob.core.windows.net/pictures/push-campaigns/2026/12/a.jpg?", url.AbsoluteUri, StringComparison.Ordinal);
        Assert.Contains("sp=r&", url.Query, StringComparison.Ordinal);
        Assert.Contains("sr=b&", url.Query, StringComparison.Ordinal);
        Assert.Contains("spr=https", url.Query, StringComparison.Ordinal);
        Assert.Contains("sig=", url.Query, StringComparison.Ordinal);
        Assert.True(url.AbsoluteUri.Length < 1000);
    }

    [Fact]
    public async Task A_signed_address_ends_after_the_days_asked_for()
    {
        var url = await Store(x => x.SignedUrlDays = 3).GetUrlAsync("push-campaigns/a.jpg", Ct);
        Assert.Contains("se=2026-01-04T00", Uri.UnescapeDataString(url.Query), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_public_address_is_used_as_it_is()
    {
        var store = Store(x => x.PublicBaseUrl = new Uri("https://cdn.example.com/pictures"));
        Assert.Equal("https://cdn.example.com/pictures/push-campaigns/a.jpg", (await store.GetUrlAsync("push-campaigns/a.jpg", Ct)).AbsoluteUri);
    }

    [Theory]
    [InlineData("invoices/2026/secret.jpg")]
    [InlineData("push-campaigns-private/secret.jpg")]
    public async Task A_key_outside_the_stores_folder_is_never_signed(string key)
    {
        var logger = new RecordingLogger<AzureBlobImageStore>();
        var url = await Store(logger: logger).GetUrlAsync(key, Ct);

        Assert.Equal("https://example.blob.core.windows.net/pictures/" + key, url.AbsoluteUri);
        var entry = Assert.Single(logger.Entries);
        Assert.Equal(401, entry.Id);
        Assert.DoesNotContain("secret", entry.Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("push-campaigns/../a.jpg")]
    public async Task A_text_that_is_not_a_key_is_refused(string key) =>
        await Assert.ThrowsAsync<ArgumentException>(() => Store().GetUrlAsync(key, Ct));

    [Fact]
    public async Task A_managed_identity_signs_with_a_key_from_Azure_that_is_reused_for_an_hour()
    {
        var clock = new TestClock(Now);
        var handler = new RecordingHandler(_ => new HttpResponseMessage(System.Net.HttpStatusCode.OK)
        {
            Content = new StringContent(
                "<?xml version=\"1.0\" encoding=\"utf-8\"?><UserDelegationKey><SignedOid>11111111-1111-1111-1111-111111111111</SignedOid><SignedTid>22222222-2222-2222-2222-222222222222</SignedTid><SignedStart>2026-01-01T00:00:00Z</SignedStart><SignedExpiry>2026-01-07T23:55:00Z</SignedExpiry><SignedService>b</SignedService><SignedVersion>2024-11-04</SignedVersion><Value>" + AccountKey + "</Value></UserDelegationKey>",
                System.Text.Encoding.UTF8, "application/xml"),
        });
        var container = new BlobContainerClient(new Uri("https://example.blob.core.windows.net/pictures"), new FakeCredential(), new BlobClientOptions { Transport = new HttpClientTransport(handler) });
        var store = Store(x => x.ContainerClient = container, time: clock);

        var urls = await Task.WhenAll(Enumerable.Range(0, 5).Select(x => store.GetUrlAsync($"push-campaigns/{x}.jpg", Ct)));

        Assert.Single(handler.Requests);
        Assert.Contains("comp=userdelegationkey", handler.Requests[0].Uri.Query, StringComparison.Ordinal);
        Assert.Contains("2026-01-07T23:55:00Z", System.Text.Encoding.UTF8.GetString(handler.Requests[0].Body), StringComparison.Ordinal);
        Assert.All(urls, x => Assert.Contains("skoid=11111111", x.Query, StringComparison.Ordinal));
        Assert.All(urls, x => Assert.Contains("se=2026-01-07T23:55:00Z", Uri.UnescapeDataString(x.Query), StringComparison.Ordinal));
        Assert.StartsWith("https://example.blob.core.windows.net/pictures/push-campaigns/0.jpg?", urls[0].AbsoluteUri, StringComparison.Ordinal);

        clock.Now = Now.AddMinutes(61);
        await store.GetUrlAsync("push-campaigns/a.jpg", Ct);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData("ConnectionString", null, "ConnectionString is required")]
    [InlineData("ConnectionString", "the-broken-text", "not a valid")]
    [InlineData("ConnectionString", "BlobEndpoint=https://example.blob.core.windows.net;SharedAccessSignature=sv=the-signature", "no account key")]
    [InlineData("ConnectionString", "UseDevelopmentStorage=true", "https only")]
    [InlineData("Container", null, "Container is required")]
    [InlineData("PublicBaseUrl", "http://cdn.example.com", "PublicBaseUrl must be")]
    [InlineData("KeyPrefix", " ", "KeyPrefix must be")]
    [InlineData("SignedUrlDays", "8", "SignedUrlDays must be")]
    public async Task A_wrong_setting_is_named_without_showing_secrets(string setting, string? value, string message)
    {
        var values = new Dictionary<string, string?> { ["ConnectionString"] = Connection, ["Container"] = "pictures" };
        values[setting] = value;
        await using var services = Services(values);

        var error = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IPushImageStore>());
        Assert.Contains(message, Assert.Single(error.Failures), StringComparison.Ordinal);
        Assert.Contains("PushCampaigns:Images:AzureBlob", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("the-", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(AccountKey, error.Message, StringComparison.Ordinal);
    }

    private static AzureBlobImageStore Store(Action<AzureBlobImageStoreOptions>? configure = null, RecordingLogger<AzureBlobImageStore>? logger = null, TimeProvider? time = null)
    {
        var options = new AzureBlobImageStoreOptions { ConnectionString = Connection, Container = "pictures" };
        configure?.Invoke(options);
        return new AzureBlobImageStore(Options.Create(options), logger ?? new RecordingLogger<AzureBlobImageStore>(), time ?? new TestClock(Now));
    }

    private static ServiceProvider Services(Dictionary<string, string?> values)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(x => AzureBlobImageStoreOptions.SectionName + ":" + x.Key, x => x.Value)).Build();
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddPushCampaigns().AddAzureBlobImageStore(configuration.GetSection(AzureBlobImageStoreOptions.SectionName));
        return services.BuildServiceProvider();
    }
}

/// <summary>A managed identity's token, made up. Azurite reads its claims but does not check the signature.</summary>
internal sealed class FakeCredential : TokenCredential
{
    public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var claims = $$"""{"aud":"https://storage.azure.com","iss":"https://sts.windows.net/22222222-2222-2222-2222-222222222222/","iat":{{now.AddMinutes(-5).ToUnixTimeSeconds()}},"nbf":{{now.AddMinutes(-5).ToUnixTimeSeconds()}},"exp":{{now.AddHours(1).ToUnixTimeSeconds()}},"oid":"11111111-1111-1111-1111-111111111111","tid":"22222222-2222-2222-2222-222222222222"}""";
        return new AccessToken($"{Encode("""{"alg":"RS256","typ":"JWT"}""")}.{Encode(claims)}.{Encode("signature")}", now.AddHours(1));
    }

    public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
        ValueTask.FromResult(GetToken(requestContext, cancellationToken));

    private static string Encode(string text) =>
        Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(text)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

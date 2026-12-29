using System.Net;
using System.Net.Sockets;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Storage;
using Azure.Storage.Blobs;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.AzureBlob.Internal;
using Hexta.PushCampaigns.Images.Tests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.AzureBlob.Tests;

public sealed class AzureBlobErrorTests
{
    private static readonly Uri Address = new("https://account.blob.core.windows.net/pictures");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(404, "ContainerNotFound", PushImageStoreErrorReason.StorageNotFound, "PushCampaigns:Images:AzureBlob:Container")]
    [InlineData(400, "InvalidResourceName", PushImageStoreErrorReason.StorageNotFound, "PushCampaigns:Images:AzureBlob:Container")]
    [InlineData(403, "AuthenticationFailed", PushImageStoreErrorReason.AccessDenied, "PushCampaigns:Images:AzureBlob:ConnectionString")]
    [InlineData(403, "AuthorizationPermissionMismatch", PushImageStoreErrorReason.AccessDenied, "Storage Blob Data Contributor")]
    [InlineData(403, "AuthorizationFailure", PushImageStoreErrorReason.AccessDenied, "firewall")]
    [InlineData(503, "ServerBusy", PushImageStoreErrorReason.Unavailable, "Try again later")]
    [InlineData(409, "ContainerBeingDeleted", PushImageStoreErrorReason.Unknown, "ContainerBeingDeleted, HTTP 409")]
    public async Task An_answer_from_the_storage_becomes_one_exception_that_says_what_to_correct(int status, string code, PushImageStoreErrorReason reason, string says)
    {
        var error = await Assert.ThrowsAsync<PushImageStoreException>(() => Store(Client(_ => Refused(status, code))).SaveAsync(TestPictures.Upload(), Ct));

        Assert.Equal((reason, "AzureBlob", code), (error.Reason, error.Store, error.ErrorCode));
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
        Assert.NotNull(error.InnerException);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task No_connection_is_unavailable_also_after_several_tries(int retries)
    {
        var client = Client(_ => throw new HttpRequestException("refused", new SocketException()), retries: retries);
        var error = await Assert.ThrowsAsync<PushImageStoreException>(() => Store(client).SaveAsync(TestPictures.Upload(), Ct));

        Assert.Equal(PushImageStoreErrorReason.Unavailable, error.Reason);
        Assert.Contains("could not be reached", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_identity_that_may_not_sign_addresses_is_told_which_role_it_needs()
    {
        var client = Client(_ => Refused(403, "AuthorizationPermissionMismatch"), new WorkingIdentity());
        var error = await Assert.ThrowsAsync<PushImageStoreException>(() => Store(client).GetUrlAsync("push-campaigns/a.jpg", Ct));

        Assert.Equal(PushImageStoreErrorReason.AccessDenied, error.Reason);
        Assert.Contains("Storage Blob Delegator", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_identity_without_a_token_is_access_denied()
    {
        var client = Client(_ => new HttpResponseMessage(HttpStatusCode.Created), new BrokenIdentity());
        foreach (var act in new Func<AzureBlobImageStore, Task>[] { x => x.SaveAsync(TestPictures.Upload(), Ct), x => x.GetUrlAsync("push-campaigns/a.jpg", Ct) })
        {
            var error = await Assert.ThrowsAsync<PushImageStoreException>(() => act(Store(client)));
            Assert.Equal(PushImageStoreErrorReason.AccessDenied, error.Reason);
            Assert.Contains("ContainerClient", error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_cancelled_upload_stays_a_cancellation()
    {
        using var stop = new CancellationTokenSource();
        var client = Client(_ =>
        {
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store(client).SaveAsync(TestPictures.Upload(), stop.Token));
    }

    [Fact]
    public async Task The_start_up_check_runs_only_when_it_is_asked_for()
    {
        var requests = 0;
        var client = Client(_ =>
        {
            requests++;
            return Refused(404, "ContainerNotFound");
        });
        await StartAsync(client, checkOnStart: false);
        Assert.Equal(0, requests);

        var error = await Assert.ThrowsAsync<PushImageStoreException>(() => StartAsync(client, checkOnStart: true));
        Assert.Equal(PushImageStoreErrorReason.StorageNotFound, error.Reason);
    }

    [Fact]
    public async Task The_start_up_check_passes_for_credentials_that_may_only_upload()
    {
        var logger = new RecordingLogger<AzureBlobImageStore>();
        await Store(Client(_ => Refused(403, "AuthorizationPermissionMismatch")), logger).CheckAsync(Ct);
        Assert.Equal(402, Assert.Single(logger.Entries).Id);
    }

    private static async Task StartAsync(BlobContainerClient client, bool checkOnStart)
    {
        var services = new ServiceCollection();
        services.AddSingleton(typeof(ILogger<>), typeof(NullLogger<>));
        services.AddPushCampaigns().AddAzureBlobImageStore(x =>
        {
            x.ContainerClient = client;
            x.CheckOnStart = checkOnStart;
        });
        await using var provider = services.BuildServiceProvider();
        foreach (var service in provider.GetServices<IHostedService>().OfType<IHostedLifecycleService>())
        {
            await service.StartingAsync(Ct);
        }
    }

    private static AzureBlobImageStore Store(BlobContainerClient client, RecordingLogger<AzureBlobImageStore>? logger = null) =>
        new(Options.Create(new AzureBlobImageStoreOptions { ContainerClient = client }), logger ?? new RecordingLogger<AzureBlobImageStore>(), TimeProvider.System);

    private static BlobContainerClient Client(Func<HttpRequestMessage, HttpResponseMessage> answer, TokenCredential? identity = null, int retries = 0)
    {
        var options = new BlobClientOptions { Transport = new HttpClientTransport(new RecordingHandler(answer)) };
        options.Retry.MaxRetries = retries;
        options.Retry.Delay = options.Retry.MaxDelay = TimeSpan.FromMilliseconds(1);
        return identity is null
            ? new BlobContainerClient(Address, new StorageSharedKeyCredential("account", Convert.ToBase64String(new byte[64])), options)
            : new BlobContainerClient(Address, identity, options);
    }

    private static HttpResponseMessage Refused(int status, string code)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent([]) };
        response.Headers.Add("x-ms-error-code", code);
        return response;
    }

    private sealed class WorkingIdentity : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => new("token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) => new(GetToken(requestContext, cancellationToken));
    }

    private sealed class BrokenIdentity : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) => throw new global::Azure.Identity.CredentialUnavailableException("no identity");

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) => throw new global::Azure.Identity.CredentialUnavailableException("no identity");
    }
}

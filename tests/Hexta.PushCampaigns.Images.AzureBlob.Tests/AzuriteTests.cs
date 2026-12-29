#if NET10_0 // one framework is enough: the storage is what is being checked
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Azure.Core.Pipeline;
using Azure.Storage;
using Azure.Storage.Blobs;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.AzureBlob.Internal;
using Hexta.PushCampaigns.Images.Tests;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.AzureBlob.Tests;

/// <summary>Real uploads and signed downloads against Azurite (Microsoft's local Azure storage) in Docker, over https.</summary>
public sealed class AzuriteTests
{
    // Azurite's published development account, the same for everyone.
    private const string Account = "devstoreaccount1";
    private const string Key = "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";

    [Fact]
    public async Task Pictures_are_uploaded_and_downloaded_with_an_account_key_and_with_an_identity()
    {
        var ct = TestContext.Current.CancellationToken;
        var (certificate, privateKey) = Certificate();
        await using var azurite = await TestContainers.StartAsync(new ContainerBuilder("mcr.microsoft.com/azure-storage/azurite:3.38.0")
            .WithResourceMapping(Encoding.ASCII.GetBytes(certificate), FilePath.Of("/certs/cert.pem"))
            .WithResourceMapping(Encoding.ASCII.GetBytes(privateKey), FilePath.Of("/certs/key.pem"))
            .WithCommand("azurite-blob", "--blobHost", "0.0.0.0", "--cert", "/certs/cert.pem", "--key", "/certs/key.pem", "--oauth", "basic", "--skipApiVersionCheck", "--inMemoryPersistence")
            .WithPortBinding(10000, assignRandomHostPort: true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("successfully listen")));

        using var handler = new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true }; // the test's own certificate
        using var http = new HttpClient(handler);
        var address = new Uri($"https://127.0.0.1:{azurite.GetMappedPublicPort(10000)}/{Account}/pictures");
        BlobClientOptions Client() => new() { Transport = new HttpClientTransport(http) };
        var withKey = new BlobContainerClient(address, new StorageSharedKeyCredential(Account, Key), Client());
        var withIdentity = new BlobContainerClient(address, new FakeCredential(), Client());
        await withKey.CreateAsync(cancellationToken: ct);

        foreach (var container in new[] { withKey, withIdentity })
        {
            using var store = new AzureBlobImageStore(
                Options.Create(new AzureBlobImageStoreOptions { ContainerClient = container }), new RecordingLogger<AzureBlobImageStore>(), TimeProvider.System);
            var key = await store.SaveAsync(TestPictures.Upload(), ct);
            var url = await store.GetUrlAsync(key, ct);
            Assert.Equal(container == withIdentity, url.Query.Contains("skoid=", StringComparison.Ordinal));

            using var response = await http.GetAsync(url, ct);
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(ct));
            Assert.Equal("image/jpeg", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(TestPictures.Bytes, await response.Content.ReadAsByteArrayAsync(ct));

            using var unsigned = await http.GetAsync(new Uri(url.GetLeftPart(UriPartial.Path)), ct);
            Assert.False(unsigned.IsSuccessStatusCode);
            await store.CheckAsync(ct);
        }

        // What goes wrong in practice, with the storage's own answers.
        var missing = new Uri(address.AbsoluteUri.Replace("/pictures", "/no-such-container", StringComparison.Ordinal));
        await FailsAsync(new BlobContainerClient(missing, new StorageSharedKeyCredential(Account, Key), Client()), PushImageStoreErrorReason.StorageNotFound, "ContainerNotFound");
        await FailsAsync(new BlobContainerClient(address, new StorageSharedKeyCredential(Account, Convert.ToBase64String(new byte[64])), Client()), PushImageStoreErrorReason.AccessDenied, null);
        var quick = Client();
        quick.Retry.MaxRetries = 1;
        await FailsAsync(new BlobContainerClient(new Uri($"https://127.0.0.1:1/{Account}/pictures"), new StorageSharedKeyCredential(Account, Key), quick), PushImageStoreErrorReason.Unavailable, null);

        async Task FailsAsync(BlobContainerClient container, PushImageStoreErrorReason reason, string? code)
        {
            using var failing = new AzureBlobImageStore(
                Options.Create(new AzureBlobImageStoreOptions { ContainerClient = container }), new RecordingLogger<AzureBlobImageStore>(), TimeProvider.System);
            foreach (var act in new Func<Task>[] { () => failing.SaveAsync(TestPictures.Upload(), ct), () => failing.CheckAsync(ct) })
            {
                var error = await Assert.ThrowsAsync<PushImageStoreException>(act);
                Assert.Equal(reason, error.Reason);
                Assert.True(code is null || code == error.ErrorCode, error.ToString());
            }
        }
    }

    private static (string Certificate, string Key) Certificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return (certificate.ExportCertificatePem(), rsa.ExportPkcs8PrivateKeyPem());
    }
}
#endif

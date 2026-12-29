using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.AzureBlob.Internal;

/// <summary>Checks the container before the application starts, when <see cref="AzureBlobImageStoreOptions.CheckOnStart"/> is on.</summary>
internal sealed class AzureBlobStartCheck(IServiceProvider services, IOptions<AzureBlobImageStoreOptions> options) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        // Not checked when a store added later replaced this one.
        if (options.Value.CheckOnStart && services.GetService<IPushImageStore>() is AzureBlobImageStore store)
        {
            await store.CheckAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}

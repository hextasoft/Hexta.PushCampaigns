using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Images.S3.Internal;

/// <summary>
/// Checks the bucket before the application starts, when <see cref="S3ImageStoreOptions.CheckOnStart"/> is on, and always
/// that there is a region, which only the AWS SDK can tell when the settings don't name one.
/// </summary>
internal sealed class S3StartCheck(IServiceProvider services, IOptions<S3ImageStoreOptions> options) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var noRegion = settings.Client is null && settings.ServiceUrl is null && string.IsNullOrWhiteSpace(settings.Region);
        if (!settings.CheckOnStart && !noRegion)
        {
            return;
        }

        // Making the store makes its client, which needs a region. Not checked when a store added later replaced this one.
        if (services.GetService<IPushImageStore>() is S3ImageStore store && settings.CheckOnStart)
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

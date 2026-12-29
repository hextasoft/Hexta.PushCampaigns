using Hexta.PushCampaigns;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.S3;
using Hexta.PushCampaigns.Images.S3.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Keeps uploaded campaign pictures in S3-compatible storage.</summary>
public static class S3CampaignsBuilderExtensions
{
    /// <summary>
    /// Keeps uploaded pictures in Amazon S3, MinIO, Cloudflare R2 or other S3-compatible storage, with options bound from a
    /// configuration section, usually <c>configuration.GetSection(S3ImageStoreOptions.SectionName)</c>. Replaces a
    /// picture store added earlier.
    /// </summary>
    /// <param name="builder">The builder from <c>AddPushCampaigns()</c>.</param>
    /// <param name="configuration">The configuration section holding <see cref="S3ImageStoreOptions"/>.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddS3ImageStore(this PushCampaignsBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);
        builder.Services.Configure<S3ImageStoreOptions>(configuration);
        return AddStore(builder);
    }

    /// <summary>
    /// Keeps uploaded pictures in Amazon S3, MinIO, Cloudflare R2 or other S3-compatible storage, with options set in code.
    /// Replaces a picture store added earlier.
    /// </summary>
    /// <param name="builder">The builder from <c>AddPushCampaigns()</c>.</param>
    /// <param name="configure">Sets the options.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddS3ImageStore(this PushCampaignsBuilder builder, Action<S3ImageStoreOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        builder.Services.Configure(configure);
        return AddStore(builder);
    }

    private static PushCampaignsBuilder AddStore(PushCampaignsBuilder builder)
    {
        var services = builder.Services;
        services.AddOptions<S3ImageStoreOptions>().ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<S3ImageStoreOptions>, S3ImageStoreOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.Replace(ServiceDescriptor.Singleton<IPushImageStore, S3ImageStore>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, S3StartCheck>());
        return builder;
    }
}

using Hexta.PushCampaigns;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Images.AzureBlob;
using Hexta.PushCampaigns.Images.AzureBlob.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Keeps uploaded campaign pictures in Azure Blob Storage.</summary>
public static class AzureBlobCampaignsBuilderExtensions
{
    /// <summary>
    /// Keeps uploaded pictures in Azure Blob Storage, with options bound from a configuration section, usually
    /// <c>configuration.GetSection(AzureBlobImageStoreOptions.SectionName)</c>. Replaces a picture store added earlier.
    /// </summary>
    /// <param name="builder">The builder from <c>AddPushCampaigns()</c>.</param>
    /// <param name="configuration">The configuration section holding <see cref="AzureBlobImageStoreOptions"/>.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddAzureBlobImageStore(this PushCampaignsBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);
        builder.Services.Configure<AzureBlobImageStoreOptions>(configuration);
        return AddStore(builder);
    }

    /// <summary>
    /// Keeps uploaded pictures in Azure Blob Storage, with options set in code. Replaces a picture store added earlier.
    /// </summary>
    /// <param name="builder">The builder from <c>AddPushCampaigns()</c>.</param>
    /// <param name="configure">Sets the options.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddAzureBlobImageStore(this PushCampaignsBuilder builder, Action<AzureBlobImageStoreOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        builder.Services.Configure(configure);
        return AddStore(builder);
    }

    private static PushCampaignsBuilder AddStore(PushCampaignsBuilder builder)
    {
        var services = builder.Services;
        services.AddOptions<AzureBlobImageStoreOptions>().ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<AzureBlobImageStoreOptions>, AzureBlobImageStoreOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.Replace(ServiceDescriptor.Singleton<IPushImageStore, AzureBlobImageStore>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, AzureBlobStartCheck>());
        return builder;
    }
}

using Hexta.PushCampaigns.AspNetCore;
using Hexta.PushCampaigns.AspNetCore.Internal;
using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hexta.PushCampaigns;

/// <summary>Adds the endpoints package's services to <c>services.AddPushCampaigns()</c>.</summary>
public static class AspNetCoreCampaignsBuilderExtensions
{
    /// <summary>
    /// Registers what <c>app.MapPushCampaigns(...)</c> needs, with the application's caller resolver (scoped).
    /// </summary>
    /// <typeparam name="TResolver">The application's <see cref="IPushCallerResolver"/>.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    public static PushCampaignsBuilder AddCampaignEndpoints<TResolver>(this PushCampaignsBuilder builder)
        where TResolver : class, IPushCallerResolver
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Scoped<IPushCallerResolver, TResolver>());
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton<ReceiptLimiter>();
        AddDevelopmentOpenTokenKey(builder.Services);
        return builder;
    }

    /// <summary>
    /// Sends due campaigns in the background every <see cref="DispatcherOptions.IntervalSeconds"/> and archives old
    /// results once a day. Optional: an application may call <see cref="IPushCampaignDispatcher"/> from its own job
    /// runner instead. Safe on several servers at once.
    /// </summary>
    /// <param name="builder">The builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    public static PushCampaignsBuilder AddCampaignDispatcherService(this PushCampaignsBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddHostedService<CampaignDispatcherService>();
        AddDevelopmentOpenTokenKey(builder.Services);
        return builder;
    }

    /// <summary>Registers the application's picture store (singleton), for example over Cloudflare R2 or Amazon S3.</summary>
    /// <typeparam name="TStore">The store.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    public static PushCampaignsBuilder AddImageStore<TStore>(this PushCampaignsBuilder builder)
        where TStore : class, IPushImageStore
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Singleton<IPushImageStore, TStore>());
        return builder;
    }

    /// <summary>Keeps pictures in a folder the application serves at an https address (one server or a shared disk).</summary>
    /// <param name="builder">The builder.</param>
    /// <param name="folder">The folder.</param>
    /// <param name="publicBaseUrl">The https address the folder is served at.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentException">The folder is empty or the address is not https.</exception>
    public static PushCampaignsBuilder AddLocalFolderImageStore(this PushCampaignsBuilder builder, string folder, Uri publicBaseUrl)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var store = new LocalFolderPushImageStore(folder, publicBaseUrl);
        builder.Services.Replace(ServiceDescriptor.Singleton<IPushImageStore>(store));
        return builder;
    }

    /// <summary>Keeps pictures in memory: tests and samples only (nothing serves them).</summary>
    /// <param name="builder">The builder.</param>
    /// <param name="baseUrl">The https address keys are added to.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentException">The address is not https.</exception>
    public static PushCampaignsBuilder AddInMemoryImageStore(this PushCampaignsBuilder builder, Uri baseUrl)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var store = new InMemoryPushImageStore(baseUrl);
        builder.Services.TryAddSingleton(store);
        builder.Services.Replace(ServiceDescriptor.Singleton<IPushImageStore>(x => x.GetRequiredService<InMemoryPushImageStore>()));
        return builder;
    }

    /// <summary>
    /// In Development only, a missing <see cref="EndpointOptions.OpenTokenKey"/> becomes a temporary key for the process
    /// (with a warning) instead of stopping start-up. Other environments must set it.
    /// </summary>
    private static void AddDevelopmentOpenTokenKey(IServiceCollection services) =>
        services.TryAddEnumerable(ServiceDescriptor.Singleton<Microsoft.Extensions.Options.IPostConfigureOptions<CampaignOptions>, DevelopmentOpenTokenKey>());
}

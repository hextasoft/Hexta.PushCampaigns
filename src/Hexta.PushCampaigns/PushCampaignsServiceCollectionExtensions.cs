using Hexta.PushCampaigns;
using Hexta.PushCampaigns.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers Hexta.PushCampaigns in a service collection.</summary>
public static class PushCampaignsServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="IPushNotificationService"/> with default options. Safe to call more than once.
    /// Add a provider next, for example <c>.AddFirebase(...)</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>A builder for adding a provider and validators.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    public static PushCampaignsBuilder AddPushCampaigns(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<PushCampaignsOptions>().ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<PushCampaignsOptions>, PushCampaignsOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<PushDiagnostics>();
        services.TryAddSingleton<IPushNotificationService, PushNotificationService>();
        return new PushCampaignsBuilder(services);
    }

    /// <summary>Registers <see cref="IPushNotificationService"/> and sets options in code.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Changes the options.</param>
    /// <returns>A builder for adding a provider and validators.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddPushCampaigns(
        this IServiceCollection services, Action<PushCampaignsOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(configure);
        var builder = services.AddPushCampaigns();
        services.Configure(configure);
        return builder;
    }

    /// <summary>
    /// Registers <see cref="IPushNotificationService"/> and binds options from a configuration section, usually
    /// <c>configuration.GetSection(PushCampaignsOptions.SectionName)</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration section holding the options.</param>
    /// <returns>A builder for adding a provider and validators.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddPushCampaigns(
        this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var builder = services.AddPushCampaigns();
        services.Configure<PushCampaignsOptions>(configuration);
        return builder;
    }
}

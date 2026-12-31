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
    /// Registers <see cref="IPushNotificationService"/>. Options come from the "PushCampaigns" section of the
    /// application's configuration (<see cref="PushCampaignsOptions.SectionName"/>) when it has one, for example
    /// PushCampaigns:DefaultProvider in appsettings.json, and keep their defaults otherwise. Safe to call more than
    /// once. Add a provider next, for example <c>.AddFirebase(...)</c>.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>A builder for adding a provider and validators.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services"/> is null.</exception>
    public static PushCampaignsBuilder AddPushCampaigns(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddOptions<PushCampaignsOptions>().ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IConfigureOptions<PushCampaignsOptions>, DefaultSectionBinding>());
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<PushCampaignsOptions>, PushCampaignsOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<PushDiagnostics>();
        services.TryAddSingleton<IPushNotificationService, PushNotificationService>();
        return new PushCampaignsBuilder(services);
    }

    /// <summary>
    /// Registers <see cref="IPushNotificationService"/> and sets options in code. The "PushCampaigns" configuration
    /// section is read first, when there is one, and the code runs after it.
    /// </summary>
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
    /// <c>configuration.GetSection(PushCampaignsOptions.SectionName)</c>. Only this section is read.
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
        services.TryAddSingleton<ExplicitPushCampaignsSection>();
        services.Configure<PushCampaignsOptions>(configuration);
        return builder;
    }
}

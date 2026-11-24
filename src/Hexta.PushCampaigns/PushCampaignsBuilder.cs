using Hexta.PushCampaigns.Internal;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hexta.PushCampaigns;

/// <summary>
/// Configures push sending after <c>services.AddPushCampaigns()</c>. Provider packages add extension methods to it,
/// such as <c>AddFirebase(...)</c>.
/// </summary>
public sealed class PushCampaignsBuilder
{
    internal PushCampaignsBuilder(IServiceCollection services) => Services = services;

    /// <summary>The service collection being configured.</summary>
    public IServiceCollection Services { get; }

    /// <summary>
    /// Registers the provider as a singleton. For provider packages. Registering the same provider again does nothing;
    /// registering a second, different provider makes the application fail at start-up with a clear message.
    /// </summary>
    /// <typeparam name="TProvider">The provider implementation.</typeparam>
    /// <returns>This builder.</returns>
    public PushCampaignsBuilder AddProvider<TProvider>()
        where TProvider : class, IPushNotificationProvider
    {
        if (Services.Any(x => x.ServiceType == typeof(ProviderRegistration) &&
                              x.ImplementationInstance is ProviderRegistration { ProviderType: var type } &&
                              type == typeof(TProvider)))
        {
            return this;
        }

        Services.AddSingleton(new ProviderRegistration(typeof(TProvider)));
        Services.TryAddSingleton<TProvider>();
        Services.AddSingleton<IPushNotificationProvider>(serviceProvider => serviceProvider.GetRequiredService<TProvider>());
        return this;
    }

    /// <summary>Adds a validation rule as a singleton. Adding the same type twice registers it once.</summary>
    /// <typeparam name="TValidator">The validator implementation.</typeparam>
    /// <returns>This builder.</returns>
    public PushCampaignsBuilder AddValidator<TValidator>()
        where TValidator : class, IPushNotificationValidator
    {
        Services.TryAddEnumerable(ServiceDescriptor.Singleton<IPushNotificationValidator, TValidator>());
        return this;
    }
}

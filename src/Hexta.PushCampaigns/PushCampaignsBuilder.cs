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
    /// Registers the provider as a singleton. For provider packages. Registering the same provider again does nothing.
    /// Several different providers (for example Firebase for phones and Web Push for browsers) need
    /// <see cref="PushCampaignsOptions.DefaultProvider"/>; without it the application fails at start-up with a clear
    /// message (ADR 0015).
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

    /// <summary>
    /// Adds a validation rule as a singleton, run before every send whichever provider sends it. Adding the same type
    /// twice registers it once. For one provider's own limits use <see cref="AddProviderValidator{TProvider, TValidator}"/>.
    /// </summary>
    /// <typeparam name="TValidator">The validator implementation.</typeparam>
    /// <returns>This builder.</returns>
    public PushCampaignsBuilder AddValidator<TValidator>()
        where TValidator : class, IPushNotificationValidator
    {
        Services.TryAddEnumerable(ServiceDescriptor.Singleton<IPushNotificationValidator, TValidator>());
        return this;
    }

    /// <summary>
    /// Adds a validation rule as a singleton, run only for recipients sent through <typeparamref name="TProvider"/>.
    /// For provider packages, so one provider's limits don't reject what another provider would send (ADR 0015). With a
    /// single provider it behaves like <see cref="AddValidator{TValidator}"/>. Adding the same pair twice registers it once.
    /// </summary>
    /// <typeparam name="TProvider">The provider the rule belongs to.</typeparam>
    /// <typeparam name="TValidator">The validator implementation.</typeparam>
    /// <returns>This builder.</returns>
    public PushCampaignsBuilder AddProviderValidator<TProvider, TValidator>()
        where TProvider : class, IPushNotificationProvider
        where TValidator : class, IPushNotificationValidator
    {
        if (Services.Any(x => x.ServiceType == typeof(ProviderValidatorRegistration) &&
                              x.ImplementationInstance is ProviderValidatorRegistration registration &&
                              registration.ProviderType == typeof(TProvider) &&
                              registration.ValidatorType == typeof(TValidator)))
        {
            return this;
        }

        Services.AddSingleton(new ProviderValidatorRegistration(typeof(TProvider), typeof(TValidator)));
        Services.TryAddSingleton<TValidator>();
        Services.AddSingleton(serviceProvider =>
            new ProviderValidator(typeof(TProvider), serviceProvider.GetRequiredService<TValidator>()));
        return this;
    }
}

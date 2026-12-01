using Hexta.PushCampaigns;
using Hexta.PushCampaigns.WebPush;
using Hexta.PushCampaigns.WebPush.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Adds Web Push (browser push with VAPID) as the push provider.</summary>
public static class WebPushCampaignsBuilderExtensions
{
    /// <summary>
    /// Sends through the Web Push protocol, with options bound from a configuration section, usually
    /// <c>configuration.GetSection(WebPushProviderOptions.SectionName)</c>. Device tokens are browser subscriptions
    /// (see <see cref="WebPushSubscription"/>).
    /// </summary>
    /// <param name="builder">The builder from <c>AddPushCampaigns()</c>.</param>
    /// <param name="configuration">The configuration section holding <see cref="WebPushProviderOptions"/>.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddWebPush(this PushCampaignsBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);
        builder.Services.Configure<WebPushProviderOptions>(configuration);
        return AddWebPushServices(builder);
    }

    /// <summary>Sends through the Web Push protocol, with options set in code.</summary>
    /// <param name="builder">The builder from <c>AddPushCampaigns()</c>.</param>
    /// <param name="configure">Sets the options.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddWebPush(this PushCampaignsBuilder builder, Action<WebPushProviderOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        builder.Services.Configure(configure);
        return AddWebPushServices(builder);
    }

    private static PushCampaignsBuilder AddWebPushServices(PushCampaignsBuilder builder)
    {
        var services = builder.Services;
        services.AddOptions<WebPushProviderOptions>().ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<WebPushProviderOptions>, WebPushOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<VapidSigner>();
        // The factory's default request logging writes the full URL, and a subscription endpoint identifies a browser
        // (architecture.md section 10: no tokens in logs). Applications can add it back with AddDefaultLogger().
        services.AddHttpClient(WebPushProviderOptions.HttpClientName).RemoveAllLoggers();
        return builder
            .AddProvider<WebPushProvider>()
            .AddProviderValidator<WebPushProvider, WebPushLimitsValidator>();
    }
}

using FirebaseAdmin;
using Hexta.PushCampaigns;
using Hexta.PushCampaigns.Firebase;
using Hexta.PushCampaigns.Firebase.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Adds Firebase Cloud Messaging as the push provider.</summary>
public static class FirebasePushCampaignsBuilderExtensions
{
    /// <summary>
    /// Sends through Firebase Cloud Messaging, with options bound from a configuration section, usually
    /// <c>configuration.GetSection(FirebasePushOptions.SectionName)</c>.
    /// </summary>
    /// <param name="builder">The builder from <c>AddPushCampaigns()</c>.</param>
    /// <param name="configuration">The configuration section holding <see cref="FirebasePushOptions"/>.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddFirebase(this PushCampaignsBuilder builder, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configuration);
        builder.Services.Configure<FirebasePushOptions>(configuration);
        return AddFirebaseServices(builder);
    }

    /// <summary>Sends through Firebase Cloud Messaging, with options set in code.</summary>
    /// <param name="builder">The builder from <c>AddPushCampaigns()</c>.</param>
    /// <param name="configure">Sets the options.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddFirebase(this PushCampaignsBuilder builder, Action<FirebasePushOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        builder.Services.Configure(configure);
        return AddFirebaseServices(builder);
    }

    /// <summary>
    /// Sends through a FirebaseApp the application already created (for example one it also uses for Firebase
    /// Authentication). The library never deletes this app. Do not set other credentials as well.
    /// </summary>
    /// <param name="builder">The builder from <c>AddPushCampaigns()</c>.</param>
    /// <param name="app">The application's Firebase app.</param>
    /// <param name="configure">Optionally sets other options, such as <see cref="FirebasePushOptions.DryRun"/>.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="app"/> is null.</exception>
    public static PushCampaignsBuilder AddFirebase(
        this PushCampaignsBuilder builder, FirebaseApp app, Action<FirebasePushOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(app);
        builder.Services.AddSingleton(new ExternalFirebaseApp(app));
        if (configure is not null)
        {
            builder.Services.Configure(configure);
        }

        return AddFirebaseServices(builder);
    }

    private static PushCampaignsBuilder AddFirebaseServices(PushCampaignsBuilder builder)
    {
        var services = builder.Services;
        services.AddOptions<FirebasePushOptions>().ValidateOnStart();
        services.TryAddEnumerable(
            ServiceDescriptor.Singleton<IValidateOptions<FirebasePushOptions>, FirebaseOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<FirebaseClientHolder>();
        services.TryAddSingleton<IFirebaseMessagingClient, FirebaseMessagingClient>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHostedService, FirebaseStartCheck>());
        return builder
            .AddProvider<FirebasePushProvider>()
            .AddProviderValidator<FirebasePushProvider, FirebaseLimitsValidator>();
    }
}

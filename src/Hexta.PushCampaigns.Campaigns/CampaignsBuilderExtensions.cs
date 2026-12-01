using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.Campaigns.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns;

/// <summary>Adds campaigns to <c>services.AddPushCampaigns()</c>.</summary>
public static class CampaignsBuilderExtensions
{
    /// <summary>
    /// Adds campaigns with options bound from a configuration section, usually
    /// <c>configuration.GetSection("PushCampaigns:Campaigns")</c>. Invalid values stop the application at start-up.
    /// Then register the application's <see cref="IPushAudienceSource"/> with <see cref="AddAudienceSource{TSource}"/>
    /// and a store.
    /// </summary>
    /// <param name="builder">The builder.</param>
    /// <param name="section">The configuration section.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddCampaigns(this PushCampaignsBuilder builder, IConfiguration section)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(section);
        AddCore(builder.Services);
        builder.Services.Configure<CampaignOptions>(section);
        builder.Services.PostConfigure<CampaignOptions>(options => ReadOptionSources(options, section));
        return builder;
    }

    /// <summary>Adds campaigns with options set in code. Invalid values stop the application at start-up.</summary>
    /// <param name="builder">The builder.</param>
    /// <param name="configure">Sets the options.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static PushCampaignsBuilder AddCampaigns(this PushCampaignsBuilder builder, Action<CampaignOptions> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        AddCore(builder.Services);
        builder.Services.Configure(configure);
        return builder;
    }

    /// <summary>Registers the application's audience adapter, scoped (it may use the application's database).</summary>
    /// <typeparam name="TSource">The adapter.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    public static PushCampaignsBuilder AddAudienceSource<TSource>(this PushCampaignsBuilder builder)
        where TSource : class, IPushAudienceSource
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Scoped<IPushAudienceSource, TSource>());
        return builder;
    }

    /// <summary>Keeps campaigns, devices and results in memory: for tests and samples only.</summary>
    /// <param name="builder">The builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    public static PushCampaignsBuilder AddInMemoryCampaignStore(this PushCampaignsBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.TryAddSingleton<InMemoryPushCampaignStore>();
        builder.Services.Replace(ServiceDescriptor.Singleton<IPushCampaignStore>(x => x.GetRequiredService<InMemoryPushCampaignStore>()));
        return builder;
    }

    /// <summary>Registers a store, scoped (it may use the application's database).</summary>
    /// <typeparam name="TStore">The store.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    public static PushCampaignsBuilder AddCampaignStore<TStore>(this PushCampaignsBuilder builder)
        where TStore : class, IPushCampaignStore
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Scoped<IPushCampaignStore, TStore>());
        return builder;
    }

    private static void AddCore(IServiceCollection services)
    {
        services.AddOptions<CampaignOptions>().ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<CampaignOptions>, CampaignOptionsValidator>());
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<CampaignEngine>();
        services.TryAddSingleton<IFestivalCalendar>(IndiaFestivals.Calendar);
        services.TryAddScoped<IPushCampaignService, PushCampaignService>();
        services.TryAddScoped<IPushCampaignDispatcher, PushCampaignDispatcher>();
        services.TryAddScoped<IPushAudienceRegistry, PushAudienceRegistry>();
        services.TryAddScoped<IPushCampaignEvents, PushCampaignEvents>();
    }

    /// <summary>
    /// <c>"Options": "IndianStates"</c> is a named source, <c>"Options": ["a", "b"]</c> a list. The binder only fills
    /// the list, so a plain string is read here.
    /// </summary>
    private static void ReadOptionSources(CampaignOptions options, IConfiguration section)
    {
        var dimensions = section.GetSection(nameof(CampaignOptions.Dimensions)).GetChildren().ToList();
        for (var index = 0; index < dimensions.Count && index < options.Dimensions.Count; index++)
        {
            var value = dimensions[index].GetSection(nameof(DimensionOptions.Options)).Value;
            if (!string.IsNullOrWhiteSpace(value))
            {
                options.Dimensions[index].OptionsSource = value.Trim();
            }
        }
    }
}

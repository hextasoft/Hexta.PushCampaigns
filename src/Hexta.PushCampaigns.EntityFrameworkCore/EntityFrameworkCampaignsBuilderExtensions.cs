using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Hexta.PushCampaigns;

/// <summary>Keeps campaigns in the application's database through its own DbContext.</summary>
public static class EntityFrameworkCampaignsBuilderExtensions
{
    /// <summary>
    /// Registers the Entity Framework Core store over the application's <typeparamref name="TContext"/> (scoped, so it
    /// shares the request's context). The context's model must include the campaign tables: call
    /// <see cref="EntityFrameworkCore.PushCampaignsModelBuilderExtensions.ApplyPushCampaigns(ModelBuilder, StorageOptions)"/>
    /// in its <c>OnModelCreating</c> and add a migration in the application's project.
    /// </summary>
    /// <remarks>
    /// The store saves through the shared context, so a save it makes also saves changes the application left
    /// pending in the same context. The engine's own work (endpoint requests, the dispatcher's scope) never leaves
    /// application changes pending; application code calling the engine directly should save its own changes first.
    /// </remarks>
    /// <typeparam name="TContext">The application's DbContext.</typeparam>
    /// <param name="builder">The builder.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> is null.</exception>
    public static PushCampaignsBuilder AddEntityFrameworkStore<TContext>(this PushCampaignsBuilder builder)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.Replace(ServiceDescriptor.Scoped<IPushCampaignStore, EntityFrameworkPushCampaignStore<TContext>>());
        return builder;
    }
}

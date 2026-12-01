using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.EntityFrameworkCore.Storage;
using Microsoft.EntityFrameworkCore;

namespace Hexta.PushCampaigns.EntityFrameworkCore;

/// <summary>
/// Adds the campaign tables to the application's own model. Call it from the application's
/// <c>DbContext.OnModelCreating</c>, then add a migration in the application's project as for any other change:
/// <code>
/// protected override void OnModelCreating(ModelBuilder modelBuilder)
/// {
///     base.OnModelCreating(modelBuilder);
///     modelBuilder.ApplyPushCampaigns(new StorageOptions { Schema = "push", TablePrefix = "Push" });
/// }
/// </code>
/// </summary>
public static class PushCampaignsModelBuilderExtensions
{
    /// <summary>Longest recipient id stored (the application's user or customer id).</summary>
    public const int RecipientIdMaxLength = 200;

    /// <summary>Longest tenant id stored.</summary>
    public const int TenantIdMaxLength = 100;

    /// <summary>Longest device token or browser subscription (as JSON) stored.</summary>
    public const int TokenMaxLength = 4000;

    /// <summary>Adds the tables with the default names: schema "push", tables "PushCampaigns", "PushResults"…</summary>
    /// <param name="modelBuilder">The application's model builder.</param>
    /// <returns>The model builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="modelBuilder"/> is null.</exception>
    public static ModelBuilder ApplyPushCampaigns(this ModelBuilder modelBuilder) =>
        ApplyPushCampaigns(modelBuilder, new StorageOptions());

    /// <summary>Adds the tables with the names in the campaign options (<see cref="CampaignOptions.Storage"/>).</summary>
    /// <param name="modelBuilder">The application's model builder.</param>
    /// <param name="options">The campaign options.</param>
    /// <returns>The model builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ModelBuilder ApplyPushCampaigns(this ModelBuilder modelBuilder, CampaignOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return ApplyPushCampaigns(modelBuilder, options.Storage);
    }

    /// <summary>
    /// Adds the tables: <c>{prefix}Campaigns</c>, <c>{prefix}Results</c>, <c>{prefix}Events</c>,
    /// <c>{prefix}Devices</c> and <c>{prefix}Preferences</c> in the schema (SQLite has no schemas and ignores it).
    /// </summary>
    /// <param name="modelBuilder">The application's model builder.</param>
    /// <param name="storage">The schema and table prefix.</param>
    /// <returns>The model builder.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">The schema or prefix is not a plain identifier.</exception>
    public static ModelBuilder ApplyPushCampaigns(this ModelBuilder modelBuilder, StorageOptions storage)
    {
        ArgumentNullException.ThrowIfNull(modelBuilder);
        ArgumentNullException.ThrowIfNull(storage);
        var schema = string.IsNullOrWhiteSpace(storage.Schema) ? null : storage.Schema.Trim();
        var prefix = storage.TablePrefix?.Trim() ?? string.Empty;
        if ((schema is not null && !IsIdentifier(schema)) || (prefix.Length > 0 && !IsIdentifier(prefix)))
        {
            throw new ArgumentException("Storage.Schema and Storage.TablePrefix must be plain identifiers (letters, digits and _).", nameof(storage));
        }

        modelBuilder.Entity<CampaignRow>(entity =>
        {
            entity.ToTable(prefix + "Campaigns", schema);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedNever();
            entity.Property(x => x.TenantId).HasMaxLength(TenantIdMaxLength);
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.ContentsJson).IsRequired();
            entity.Property(x => x.AudienceJson).IsRequired();
            entity.Property(x => x.Devices).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Festival).HasMaxLength(64);
            entity.Property(x => x.CreatedBy).HasMaxLength(RecipientIdMaxLength);
            entity.Property(x => x.ScheduledBy).HasMaxLength(RecipientIdMaxLength);
            entity.Property(x => x.ArchivedTotalsJson).HasMaxLength(200);
            entity.HasIndex(x => x.SentAt);
            entity.HasIndex(x => new { x.SenderKind, x.TenantId, x.CreatedAt });
            entity.HasIndex(x => new { x.Status, x.ScheduledFor });
        });

        modelBuilder.Entity<ResultRow>(entity =>
        {
            entity.ToTable(prefix + "Results", schema);
            entity.HasKey(x => new { x.CampaignId, x.RecipientId });
            entity.Property(x => x.RecipientId).HasMaxLength(RecipientIdMaxLength);
            entity.Property(x => x.TenantId).HasMaxLength(TenantIdMaxLength);
            entity.Property(x => x.Error).HasMaxLength(500);
            entity.Property(x => x.Language).HasMaxLength(35);
            entity.Property(x => x.DeviceKinds).HasMaxLength(32);

            // The weekly cap: sent results of one audience kind for some recipients since a time.
            entity.HasIndex(x => new { x.SenderKind, x.RecipientId, x.At });
            entity.HasOne<CampaignRow>().WithMany().HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EventRow>(entity =>
        {
            entity.ToTable(prefix + "Events", schema);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedOnAdd();
            entity.Property(x => x.RecipientId).HasMaxLength(RecipientIdMaxLength).IsRequired();
            entity.Property(x => x.Action).HasMaxLength(100);
            entity.HasIndex(x => new { x.CampaignId, x.Kind });
            entity.HasOne<CampaignRow>().WithMany().HasForeignKey(x => x.CampaignId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<DeviceRow>(entity =>
        {
            entity.ToTable(prefix + "Devices", schema);
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).ValueGeneratedOnAdd();
            entity.Property(x => x.TenantKey).HasMaxLength(TenantIdMaxLength).IsRequired();
            entity.Property(x => x.RecipientId).HasMaxLength(RecipientIdMaxLength).IsRequired();
            entity.Property(x => x.Token).HasMaxLength(TokenMaxLength).IsRequired();
            entity.Property(x => x.TokenHash).HasMaxLength(64).IsFixedLength().IsRequired();
            entity.Property(x => x.TimeZone).HasMaxLength(64);
            entity.Property(x => x.Language).HasMaxLength(35);
            entity.HasIndex(x => new { x.ScopeKind, x.TenantKey, x.TokenHash }).IsUnique();
            entity.HasIndex(x => new { x.ScopeKind, x.TenantKey, x.RecipientId });
        });

        modelBuilder.Entity<PreferenceRow>(entity =>
        {
            entity.ToTable(prefix + "Preferences", schema);
            entity.HasKey(x => new { x.ScopeKind, x.TenantKey, x.RecipientId });
            entity.Property(x => x.TimeZone).HasMaxLength(64);
            entity.Property(x => x.TenantKey).HasMaxLength(TenantIdMaxLength);
            entity.Property(x => x.RecipientId).HasMaxLength(RecipientIdMaxLength);
            entity.Property(x => x.Language).HasMaxLength(35);
        });

        return modelBuilder;
    }

    private static bool IsIdentifier(string text) =>
        text.Length <= 63 && (char.IsAsciiLetter(text[0]) || text[0] == '_') && text.All(x => char.IsAsciiLetterOrDigit(x) || x == '_');
}

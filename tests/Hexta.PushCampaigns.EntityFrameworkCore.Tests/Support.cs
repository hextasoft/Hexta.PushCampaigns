using System.Runtime.CompilerServices;
using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.EntityFrameworkCore.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Hexta.PushCampaigns.EntityFrameworkCore.Tests;

/// <summary>An application's DbContext with its own table and the campaign tables (default names).</summary>
public sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyPushCampaigns();
    }
}

/// <summary>The same with a configured schema and prefix.</summary>
public sealed class PrefixedDb(DbContextOptions<PrefixedDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyPushCampaigns(new CampaignOptions { Storage = { Schema = "campaigns", TablePrefix = "Hx" } });
}

/// <summary>Names from the application's campaign options (PushCampaigns:Campaigns:Storage).</summary>
public sealed class ConfiguredDb(DbContextOptions<ConfiguredDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyPushCampaigns(this);
}

/// <summary>The same, made without the application's services (EF models are cached per context type).</summary>
public sealed class ConfiguredWithoutServicesDb(DbContextOptions<ConfiguredWithoutServicesDb> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.ApplyPushCampaigns(this);
}

/// <summary>A context that forgot ApplyPushCampaigns.</summary>
public sealed class ForgetfulDb(DbContextOptions<ForgetfulDb> options) : DbContext(options)
{
    public DbSet<Customer> Customers => Set<Customer>();
}

public sealed class Customer
{
    public int Id { get; set; }

    public string Name { get; set; } = string.Empty;
}

/// <summary>A SQLite database in memory that lives as long as the object (the connection stays open).</summary>
internal sealed class SqliteDatabase : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");

    public SqliteDatabase()
    {
        _connection.Open();
        using var db = NewContext();
        db.Database.EnsureCreated();
    }

    public DbContextOptions<ShopDb> Options => new DbContextOptionsBuilder<ShopDb>().UseSqlite(_connection).Options;

    public SqliteConnection Connection => _connection;

    public ShopDb NewContext() => new(Options);

    public static IPushCampaignStore NewStore(ShopDb db) => new EntityFrameworkPushCampaignStore<ShopDb>(db);

    public void Dispose() => _connection.Dispose();
}

internal sealed class ManualTime(DateTimeOffset now) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = now;

    public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

internal sealed class RecordingPushService : IPushNotificationService
{
    public List<PushNotification> Sent { get; } = [];

    public Func<string, PushDelivery?>? Handler { get; set; }

    public IEnumerable<string> Tokens => Sent.SelectMany(x => ((DeviceListTarget)x.Target).Tokens);

    public Task<PushSendResult> SendAsync(PushNotification notification, CancellationToken cancellationToken = default)
    {
        lock (Sent)
        {
            Sent.Add(notification);
        }

        var deliveries = ((DeviceListTarget)notification.Target).Tokens
            .Select(token => Handler?.Invoke(token) ?? PushDelivery.Success(token, "m-" + token))
            .ToList();
        return Task.FromResult(PushSendResult.Create("Fake", deliveries));
    }

    public async Task<PushBatchResult> SendBatchAsync(IReadOnlyList<PushNotification> notifications, CancellationToken cancellationToken = default)
    {
        var results = new List<PushSendResult>();
        foreach (var notification in notifications)
        {
            results.Add(await SendAsync(notification, cancellationToken));
        }

        return PushBatchResult.Create(results);
    }
}

/// <summary>The application's adapter over a static list.</summary>
internal sealed class StaticAudience : IPushAudienceSource
{
    public static List<PushRecipient> Recipients { get; } = [];

    public async IAsyncEnumerable<PushRecipient> GetRecipientsAsync(PushSender sender, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        List<PushRecipient> copy;
        lock (Recipients)
        {
            copy = [.. Recipients];
        }

        foreach (var recipient in copy)
        {
            await Task.Yield();
            yield return recipient;
        }
    }

    public Task<IReadOnlyList<PushOption>> GetOptionsAsync(string dimensionKey, PushSender sender, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PushOption>>([]);
}

/// <summary>A provider that is never called (the tests replace the delivery service); it satisfies start-up checks.</summary>
internal sealed class NoProvider : IPushNotificationProvider
{
    public string Name => "None";

    public PushProviderCapabilities Capabilities => PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists;

    public int MaxDevicesPerRequest => 500;

    public Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}

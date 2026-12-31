using Hexta.PushCampaigns.Campaigns;
using Hexta.PushCampaigns.EntityFrameworkCore.Storage;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hexta.PushCampaigns.EntityFrameworkCore.Tests;

public sealed class ModelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Default_names_are_push_schema_and_push_prefix()
    {
        using var database = new SqliteDatabase();
        using var db = database.NewContext();
        var tables = db.Model.GetEntityTypes()
            .Where(x => x.ClrType.Namespace == typeof(CampaignRow).Namespace)
            .Select(x => (x.GetSchema(), x.GetTableName()))
            .Order()
            .ToList();

        Assert.Equal(
        [
            ("push", "PushCampaigns"),
            ("push", "PushDevices"),
            ("push", "PushEvents"),
            ("push", "PushPreferences"),
            ("push", "PushResults"),
        ],
        tables);
    }

    [Fact]
    public void Schema_and_prefix_come_from_storage_options()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        using var db = new PrefixedDb(new DbContextOptionsBuilder<PrefixedDb>().UseSqlite(connection).Options);
        var campaigns = db.Model.FindEntityType(typeof(CampaignRow))!;
        Assert.Equal(("campaigns", "HxCampaigns"), (campaigns.GetSchema(), campaigns.GetTableName()));
    }

    [Fact]
    public void Names_come_from_the_applications_campaign_options_when_the_context_is_given()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ConfiguredDb>(x => x.UseSqlite(connection));
        services.AddPushCampaigns()
            .AddCampaigns(x =>
            {
                x.Storage.Schema = "shop";
                x.Storage.TablePrefix = "Offers";
            });
        services.PostConfigure<CampaignOptions>(x => x.Storage.TablePrefix += "Push");
        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        var db = scope.ServiceProvider.GetRequiredService<ConfiguredDb>();
        var campaigns = db.Model.FindEntityType(typeof(CampaignRow))!;

        // Read without validating the other options (no open token key here), as "dotnet ef" does.
        Assert.Equal(("shop", "OffersPushCampaigns"), (campaigns.GetSchema(), campaigns.GetTableName()));
    }

    [Fact]
    public void A_context_made_without_the_applications_services_gets_the_default_names()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        using var db = new ConfiguredWithoutServicesDb(new DbContextOptionsBuilder<ConfiguredWithoutServicesDb>().UseSqlite(connection).Options);
        var campaigns = db.Model.FindEntityType(typeof(CampaignRow))!;
        Assert.Equal(("push", "PushCampaigns"), (campaigns.GetSchema(), campaigns.GetTableName()));
    }

    [Fact]
    public void Indexes_cover_the_weekly_cap_due_campaigns_and_device_tokens()
    {
        using var database = new SqliteDatabase();
        using var db = database.NewContext();
        string[] Index(Type type, bool unique = false) =>
            [.. db.Model.FindEntityType(type)!.GetIndexes().Where(x => !unique || x.IsUnique).Select(x => string.Join(",", x.Properties.Select(p => p.Name)))];

        Assert.Contains("SenderKind,RecipientId,At", Index(typeof(ResultRow)));
        Assert.Contains("Status,ScheduledFor", Index(typeof(CampaignRow)));
        Assert.Equal(["ScopeKind,TenantKey,TokenHash"], Index(typeof(DeviceRow), unique: true));
        Assert.Equal(["CampaignId", "RecipientId"], db.Model.FindEntityType(typeof(ResultRow))!.FindPrimaryKey()!.Properties.Select(x => x.Name));
    }

    [Fact]
    public void The_create_script_has_every_table_beside_the_applications_own()
    {
        using var database = new SqliteDatabase();
        using var db = database.NewContext();
        var script = db.Database.GenerateCreateScript();
        foreach (var table in new[] { "Customers", "PushCampaigns", "PushResults", "PushEvents", "PushDevices", "PushPreferences" })
        {
            Assert.Contains($"\"{table}\"", script, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("bad schema", "Push")]
    [InlineData("push", "Push-")]
    public void Names_must_be_identifiers(string schema, string prefix) =>
        Assert.Throws<ArgumentException>(() => new ModelBuilder().ApplyPushCampaigns(new StorageOptions { Schema = schema, TablePrefix = prefix }));

    [Fact]
    public async Task A_context_without_the_tables_gets_a_clear_message()
    {
        using var connection = new SqliteConnection("DataSource=:memory:");
        await using var db = new ForgetfulDb(new DbContextOptionsBuilder<ForgetfulDb>().UseSqlite(connection).Options);
        var store = new EntityFrameworkPushCampaignStore<ForgetfulDb>(db);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.GetCampaignAsync(Guid.NewGuid(), Ct));
        Assert.Contains("ApplyPushCampaigns", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Store_saves_never_track_its_rows_in_the_shared_context()
    {
        using var database = new SqliteDatabase();
        await using var db = database.NewContext();
        var store = SqliteDatabase.NewStore(db);
        db.Customers.Add(new Customer { Name = "Meena Stores" });

        await store.UpsertDeviceAsync(new PushDevice(AudienceScope.Users, "u1", "t1", PushDeviceKind.Android, null, DateTimeOffset.UtcNow), Ct);

        Assert.DoesNotContain(db.ChangeTracker.Entries(), x => x.Entity is DeviceRow);

        // Documented: a save through the shared context also saves what the application left pending.
        Assert.Equal(EntityState.Unchanged, Assert.Single(db.ChangeTracker.Entries()).State);
        Assert.Equal(1, await db.Customers.CountAsync(Ct));
    }
}

/// <summary>The whole engine over the Entity Framework Core store, wired as an application would.</summary>
public sealed class EngineOnSqliteTests : IDisposable
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 2, 12, 0, 0, TimeSpan.FromHours(5.5));

    private readonly SqliteDatabase _database = new();
    private readonly ServiceProvider _services;
    private readonly ManualTime _time = new(Noon);
    private readonly RecordingPushService _push = new();

    public EngineOnSqliteTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ShopDb>(x => x.UseSqlite(_database.Connection));
        services.AddSingleton<TimeProvider>(_time);
        services.AddPushCampaigns()
            .AddCampaigns(x => x.Endpoints.OpenTokenKey = "an-open-token-key-for-the-sqlite-tests")
            .AddAudienceSource<StaticAudience>()
            .AddEntityFrameworkStore<ShopDb>()
            .AddProvider<NoProvider>();
        services.AddSingleton<IPushNotificationService>(_push);
        _services = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        lock (StaticAudience.Recipients)
        {
            StaticAudience.Recipients.Clear();
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        _services.Dispose();
        _database.Dispose();
    }

    private async Task InScopeAsync(Func<IServiceProvider, Task> work)
    {
        await using var scope = _services.CreateAsyncScope();
        await work(scope.ServiceProvider);
    }

    private async Task AddPersonAsync(string id, string? tenant = null, bool? offers = null)
    {
        lock (StaticAudience.Recipients)
        {
            StaticAudience.Recipients.Add(new PushRecipient(id, tenant, null, new Dictionary<string, string?> { ["firstName"] = id.ToUpperInvariant() }));
        }

        var scope = tenant is null ? AudienceScope.Users : AudienceScope.CustomersOf(tenant);
        await InScopeAsync(async services =>
        {
            var registry = services.GetRequiredService<IPushAudienceRegistry>();
            await registry.RegisterDeviceAsync(scope, id, id + "-token", tenant is null ? PushDeviceKind.Android : PushDeviceKind.Browser, "en", Ct);
            if (offers is not null)
            {
                await registry.SetPreferenceAsync(new PushPreference(scope, id, offers, null), Ct);
            }
        });
    }

    [Fact]
    public async Task Campaign_goes_out_once_with_results_caps_and_opens_in_the_database()
    {
        await AddPersonAsync("u1");
        await AddPersonAsync("u2");
        await AddPersonAsync("u3", offers: false);
        Guid id = default;
        await InScopeAsync(async services =>
        {
            var campaigns = services.GetRequiredService<IPushCampaignService>();
            var draft = await campaigns.CreateDraftAsync(PushSender.Platform("admin"), "Hello", [new CampaignContent("en", "Hi {FirstName}", "Gold 30% off")], [], Ct);
            id = draft.Id;
            Assert.Equal(new AudienceEstimate(2, 2, 1, 0), await campaigns.EstimateAsync(PushSender.Platform(), [], Ct));
            await campaigns.ScheduleAsync(PushSender.Platform("admin"), id, null, Ct);
        });

        await InScopeAsync(services => services.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct));
        await InScopeAsync(services => services.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct));

        Assert.Equal(2, _push.Sent.Count);
        Assert.Contains(_push.Sent, x => x.Data[CampaignDataKeys.Title] == "Hi U1");
        var token = _push.Sent[0].Data[CampaignDataKeys.OpenToken];
        await InScopeAsync(async services =>
        {
            var events = services.GetRequiredService<IPushCampaignEvents>();
            Assert.True(await events.ReportOpenedByTokenAsync(token, id, Ct));
            Assert.True(await events.ReportDeliveredByTokenAsync(token, id, Ct));

            var summary = await services.GetRequiredService<IPushCampaignService>().GetSummaryAsync(PushSender.Platform(), id, Ct);
            Assert.Equal((2, 1, 1, 1, 3), (summary!.Sent, summary.Opened, summary.Delivered, summary.Skipped[SkipReason.OptedOut], summary.Targeted));
        });

        // Weekly cap of 2: a second campaign goes, a third is skipped for everyone.
        for (var round = 0; round < 2; round++)
        {
            await InScopeAsync(async services =>
            {
                var campaigns = services.GetRequiredService<IPushCampaignService>();
                var next = await campaigns.CreateDraftAsync(PushSender.Platform("admin"), "Next", [new CampaignContent("en", "T", "Body text")], [], Ct);
                await campaigns.ScheduleAsync(PushSender.Platform("admin"), next.Id, null, Ct);
                await services.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct);
            });
        }

        Assert.Equal(4, _push.Sent.Count);
    }

    [Fact]
    public async Task Tenant_customers_cap_never_mixes_with_platform_users()
    {
        await AddPersonAsync("same", "shop-a", offers: true);
        await AddPersonAsync("same");
        for (var round = 0; round < 3; round++)
        {
            await InScopeAsync(async services =>
            {
                var campaigns = services.GetRequiredService<IPushCampaignService>();
                var platform = await campaigns.CreateDraftAsync(PushSender.Platform("admin"), "P", [new CampaignContent("en", "T", "Body text")], [], Ct);
                await campaigns.ScheduleAsync(PushSender.Platform("admin"), platform.Id, null, Ct);
                await services.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct);
            });
        }

        await InScopeAsync(async services =>
        {
            var campaigns = services.GetRequiredService<IPushCampaignService>();
            var shop = PushSender.Tenant("shop-a", "owner");
            var tenant = await campaigns.CreateDraftAsync(shop, "T", [new CampaignContent("en", "T", "Body text")], [], Ct);
            await campaigns.ScheduleAsync(shop, tenant.Id, null, Ct);
            await services.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct);
        });

        Assert.Equal(["same-token", "same-token", "same-token"], _push.Tokens);
    }

    [Fact]
    public async Task Passing_failures_are_tried_again_until_the_time_is_over()
    {
        foreach (var id in new[] { "ok", "back", "down" })
        {
            await AddPersonAsync(id);
        }

        var backAt = Noon.AddMinutes(10);
        _push.Handler = token => token == "down-token" || (token == "back-token" && _time.Now < backAt)
            ? PushDelivery.Failure(token, new PushError(PushErrorCategory.ProviderUnavailable, "Down"))
            : null;
        Guid campaignId = default;
        await InScopeAsync(async services =>
        {
            var campaigns = services.GetRequiredService<IPushCampaignService>();
            var draft = await campaigns.CreateDraftAsync(PushSender.Platform("admin"), "x", [new CampaignContent("en", "T", "Body text")], [], Ct);
            campaignId = draft.Id;
            await campaigns.ScheduleAsync(PushSender.Platform("admin"), draft.Id, null, Ct);
        });

        for (; _time.Now < Noon.AddMinutes(70); _time.Now = _time.Now.AddMinutes(1))
        {
            await InScopeAsync(services => services.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct));
        }

        Assert.Equal((1, 3, 13), (_push.Tokens.Count(x => x == "ok-token"), _push.Tokens.Count(x => x == "back-token"), _push.Tokens.Count(x => x == "down-token")));
        await InScopeAsync(async services =>
        {
            var store = services.GetRequiredService<IPushCampaignStore>();
            Assert.Equal(CampaignStatus.Sent, (await store.GetCampaignAsync(campaignId, Ct))!.Status);
            var results = (await store.GetResultsAsync(campaignId, Ct)).ToDictionary(x => x.RecipientId);
            Assert.Equal((RecipientOutcome.Sent, backAt), (results["back"].Outcome, results["back"].At));
            Assert.Equal((RecipientOutcome.Failed, Noon.AddMinutes(60)), (results["down"].Outcome, results["down"].At));
        });
    }

    [Fact]
    public async Task Abandoned_send_resumes_after_the_lease_without_duplicates()
    {
        foreach (var id in new[] { "a", "b", "c" })
        {
            await AddPersonAsync(id);
        }

        Guid campaignId = default;
        await InScopeAsync(async services =>
        {
            var campaigns = services.GetRequiredService<IPushCampaignService>();
            var draft = await campaigns.CreateDraftAsync(PushSender.Platform("admin"), "x", [new CampaignContent("en", "T", "Body text")], [], Ct);
            campaignId = draft.Id;
            await campaigns.ScheduleAsync(PushSender.Platform("admin"), draft.Id, null, Ct);

            // A dispatcher took it and recorded "a" before it stopped.
            var store = services.GetRequiredService<IPushCampaignStore>();
            Assert.True(await store.TryLeaseAsync(draft.Id, Guid.NewGuid(), Noon, Noon.AddMinutes(10), Ct));
            await store.AddResultsAsync([new(draft.Id, "a", RecipientOutcome.Sent, null, null, Noon)], Ct);
        });

        _time.Now = Noon.AddMinutes(11);
        await InScopeAsync(services => services.GetRequiredService<IPushCampaignDispatcher>().DispatchDueAsync(Ct));

        Assert.Equal(["b-token", "c-token"], _push.Tokens.Order());
        await InScopeAsync(async services =>
            Assert.Equal(CampaignStatus.Sent, (await services.GetRequiredService<IPushCampaignStore>().GetCampaignAsync(campaignId, Ct))!.Status));
    }
}

using System.Globalization;
using System.Text;
using Hexta.PushCampaigns;
using System.Text.Json;
using Hexta.PushCampaigns.AspNetCore;
using Hexta.PushCampaigns.AspNetCore.Internal;
using Hexta.PushCampaigns.Campaigns;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Builder;

/// <summary>Maps the campaign routes of docs/http-api.md.</summary>
public static class PushCampaignsEndpoints
{
    private const string SenderItem = "Hexta.PushCampaigns.Sender";

    /// <summary>Open tokens are never longer (the campaigns package refuses longer ones unread).</summary>
    private const int MaxOpenTokenLength = 1024;

    private const string WebPType = "image/webp";

    private static readonly string[] ImageTypes = ["image/jpeg", "image/png", WebPType];

    private static readonly string[] ImageTypesForIphones = ["image/jpeg", "image/png"];

    /// <summary>
    /// Maps every route under a prefix, for example <c>app.MapPushCampaigns("/api/push")</c>. The editor's routes need
    /// a signed-in caller that <see cref="IPushCallerResolver.GetSenderAsync"/> names as a sender and who meets that
    /// sender's configured policy; device, preference and action routes need <see cref="EndpointOptions.DevicePolicy"/>
    /// (any signed-in user when empty); open and delivery receipts need only the signed token from the push.
    /// </summary>
    /// <param name="endpoints">The application's routes.</param>
    /// <param name="prefix">The prefix, for example "/api/push".</param>
    /// <param name="sender">
    /// The kind of sender every editor route under this prefix is for (map twice, for example "/api/admin/push" for
    /// the platform and "/api/shop/push" for tenants, when one person can be both). Null: the caller may say which with
    /// the header <c>X-Push-Sender</c> or the query <c>?sender=</c> ("platform" or "tenant"), else the resolver decides.
    /// </param>
    /// <returns>The group, for more conventions (rate limiting, CORS, OpenAPI tags).</returns>
    /// <exception cref="InvalidOperationException">Authorization or the campaign services are not registered.</exception>
    public static RouteGroupBuilder MapPushCampaigns(this IEndpointRouteBuilder endpoints, string prefix = "/api/push", PushSenderKind? sender = null)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        ArgumentException.ThrowIfNullOrWhiteSpace(prefix);
        var services = endpoints.ServiceProvider;
        if (services.GetService<IAuthorizationService>() is null)
        {
            throw new InvalidOperationException("MapPushCampaigns needs authorization: call services.AddAuthorization() (and the application's authentication).");
        }

        if (services.GetService<IOptions<CampaignOptions>>() is null || services.GetService<IServiceProviderIsService>()?.IsService(typeof(IPushCallerResolver)) != true)
        {
            throw new InvalidOperationException("MapPushCampaigns needs .AddCampaigns(...) and .AddCampaignEndpoints<TResolver>() on services.AddPushCampaigns().");
        }

        var options = services.GetRequiredService<IOptions<CampaignOptions>>().Value;
        var group = endpoints.MapGroup(prefix);

        var editor = group.MapGroup(string.Empty).RequireAuthorization().AddEndpointFilter((invocation, next) => SenderFilterAsync(invocation, next, sender));
        editor.MapGet("/config", Handler(GetConfigAsync));
        editor.MapGet("/dimensions/{key}/options", GetOptionsAsync);
        editor.MapGet("/festivals", GetFestivals);
        editor.MapGet("/campaigns", ListAsync);
        editor.MapGet("/campaigns/{id:guid}", GetAsync);
        editor.MapPost("/campaigns", Handler(CreateAsync));
        editor.MapPut("/campaigns/{id:guid}", UpdateAsync);
        editor.MapPost("/campaigns/{id:guid}/schedule", ScheduleAsync);
        editor.MapPost("/campaigns/{id:guid}/cancel", CancelAsync);
        editor.MapPost("/campaigns/{id:guid}/duplicate", DuplicateAsync);
        editor.MapDelete("/campaigns/{id:guid}", DeleteAsync);
        editor.MapPost("/campaigns/{id:guid}/test", TestAsync);
        editor.MapPost("/audience/count", Handler(CountAsync));
        editor.MapGet("/campaigns/{id:guid}/results", ResultsAsync);
        editor.MapGet("/campaigns/{id:guid}/results.csv", ResultsCsvAsync);
        editor.MapPost("/images", Handler(UploadImageAsync)).DisableAntiforgery();

        var member = group.MapGroup(string.Empty).AddEndpointFilter(ProblemFilterAsync);
        if (string.IsNullOrWhiteSpace(options.Endpoints.DevicePolicy))
        {
            member.RequireAuthorization();
        }
        else
        {
            member.RequireAuthorization(options.Endpoints.DevicePolicy);
        }

        member.MapPut("/devices", Handler(PutDeviceAsync));
        member.MapDelete("/devices", Handler(DeleteDeviceAsync));
        member.MapGet("/preferences", Handler(GetPreferencesAsync));
        member.MapPut("/preferences", Handler(PutPreferencesAsync));
        member.MapPost("/actions", Handler(ActionAsync));

        var receipts = group.MapGroup(string.Empty).AllowAnonymous().AddEndpointFilter(ProblemFilterAsync);
        receipts.MapPost("/opened", Handler(context => ReceiptAsync(context, opened: true)));
        receipts.MapPost("/delivered", Handler(context => ReceiptAsync(context, opened: false)));

        return group;
    }

    private static PushSender Sender(HttpContext context) => (PushSender)context.Items[SenderItem]!;

    /// <summary>A route handler (its result is written), not a plain request delegate.</summary>
    private static Delegate Handler(Func<HttpContext, Task<IResult>> handler) => handler;

    private static async ValueTask<object?> ProblemFilterAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        try
        {
            return await next(invocation).ConfigureAwait(false);
        }
        catch (CampaignValidationException error)
        {
            return PushHttp.From(error);
        }
    }

    private static CampaignOptions Options(HttpContext context) =>
        context.RequestServices.GetRequiredService<IOptions<CampaignOptions>>().Value;

    private static T Service<T>(HttpContext context)
        where T : notnull => context.RequestServices.GetRequiredService<T>();

    /// <summary>The caller must be a sender the application names, meeting that sender's policy.</summary>
    private static async ValueTask<object?> SenderFilterAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next, PushSenderKind? fixedKind)
    {
        var context = invocation.HttpContext;
        var requested = fixedKind;
        if (requested is null)
        {
            var asked = context.Request.Headers["X-Push-Sender"].ToString();
            if (string.IsNullOrEmpty(asked))
            {
                asked = context.Request.Query["sender"].ToString();
            }

            if (!string.IsNullOrEmpty(asked))
            {
                if (!Enum.TryParse<PushSenderKind>(asked, ignoreCase: true, out var parsed) || !Enum.IsDefined(parsed) || int.TryParse(asked, out _))
                {
                    return PushHttp.Invalid("X-Push-Sender must be platform or tenant.");
                }

                requested = parsed;
            }
        }

        var sender = await Service<IPushCallerResolver>(context).GetSenderAsync(context, requested, context.RequestAborted).ConfigureAwait(false);
        if (sender is not null && requested is { } kind && sender.Kind != kind)
        {
            return PushHttp.Problem(StatusCodes.Status403Forbidden, $"You can't send {kind.ToString().ToLowerInvariant()} campaigns.");
        }
        if (sender is null || (sender.Kind == PushSenderKind.Tenant && string.IsNullOrEmpty(sender.TenantId)))
        {
            return PushHttp.Problem(StatusCodes.Status403Forbidden, "You can't send campaigns.");
        }

        var settings = Options(context).Senders.For(sender.Kind);
        if (!settings.Enabled)
        {
            return PushHttp.Problem(StatusCodes.Status403Forbidden, $"{sender.Kind} campaigns are turned off.");
        }

        // A policy name the application never added would make AuthorizeAsync throw (a 500 for every editor request).
        var policy = await Service<IAuthorizationPolicyProvider>(context).GetPolicyAsync(settings.Policy).ConfigureAwait(false);
        if (policy is null)
        {
            EndpointLog.PolicyMissing(Service<ILoggerFactory>(context).CreateLogger("Hexta.PushCampaigns.AspNetCore"), sender.Kind, settings.Policy);
            return PushHttp.Problem(StatusCodes.Status403Forbidden, $"Sending {sender.Kind.ToString().ToLowerInvariant()} campaigns is not set up on this server yet. Please contact your administrator.");
        }

        var allowed = await Service<IAuthorizationService>(context).AuthorizeAsync(context.User, policy).ConfigureAwait(false);
        if (!allowed.Succeeded)
        {
            return PushHttp.Problem(StatusCodes.Status403Forbidden, "You can't send campaigns.");
        }

        context.Items[SenderItem] = sender;
        try
        {
            return await next(invocation).ConfigureAwait(false);
        }
        catch (CampaignValidationException error)
        {
            return PushHttp.From(error);
        }
        catch (PushImageStoreException error)
        {
            ImageStoreLog.Failed(ImageLogger(context), error.Reason, error.Message, error);
            return PushHttp.From(error);
        }
    }

    private static ILogger ImageLogger(HttpContext context) =>
        Service<ILoggerFactory>(context).CreateLogger("Hexta.PushCampaigns.AspNetCore.Images");

    private static async Task<IResult> GetConfigAsync(HttpContext context)
    {
        var sender = Sender(context);
        var options = Options(context);
        await Task.CompletedTask.ConfigureAwait(false);
        return PushHttp.Json(new
        {
            sender = sender.Kind.ToString().ToLowerInvariant(),
            timeZone = options.TimeZone,
            quietHours = new { from = options.QuietHours?.From, to = options.QuietHours?.To },
            weeklyCap = options.WeeklyCap,
            weeklyCapPerTenant = sender.Kind == PushSenderKind.Tenant ? options.Senders.Tenant.WeeklyCapPerTenant : null,
            defaultLanguage = options.DefaultLanguage,
            languages = options.EffectiveLanguages.Select(x => new { code = x.Code, name = x.Name, direction = x.GetDirection().ToString().ToLowerInvariant() }),
            text = new { titleMax = options.Text.TitleMax, bodyMax = options.Text.BodyMax },
            image = new
            {
                maxBytes = options.Image.MaxBytes,
                maxUploadBytes = context.RequestServices.GetService<IPushImageProcessor>() is null ? options.Image.MaxBytes : options.Image.MaxUploadBytes,
                aspectRatio = options.Image.AspectRatio,
                recommendedWidth = options.Image.TargetWidth,
                recommendedHeight = options.Image.TargetHeight,
                types = context.RequestServices.GetService<IPushImageProcessor>() is null && ReachesIphones(options, sender.Kind) ? ImageTypesForIphones : ImageTypes,
                upload = context.RequestServices.GetService<IPushImageStore>() is not null,
                processed = context.RequestServices.GetService<IPushImageProcessor>() is not null,
            },
            devices = options.Senders.DevicesFor(sender.Kind).Select(Mapping.Name),
            dimensions = options.Dimensions
                .Where(x => x.Senders.Count == 0 || x.Senders.Contains(sender.Kind))
                .Select(x => new { key = x.Key, label = x.Label, type = Mapping.CamelCase(x.Type.ToString()) }),
            links = options.Links.Select(x => new { key = x.Key, label = x.Label, path = x.Path }),
            personalisation = options.EffectivePersonalisation.Select(x => new { token = x.Token, fallback = x.Fallback, fallbacks = x.Fallbacks }),
            confirmAudienceAbove = options.ConfirmAudienceAbove,
            festivals = options.FestivalCalendar.Enabled,
        });
    }

    private static async Task<IResult> GetOptionsAsync(HttpContext context, string key)
    {
        var found = await Service<IPushCampaignService>(context).GetOptionsAsync(Sender(context), key, context.RequestAborted).ConfigureAwait(false);
        return found is null
            ? PushHttp.Problem(StatusCodes.Status404NotFound, "No such audience choice.")
            : PushHttp.Json(found.Select(x => new { value = x.Value, label = x.Label }));
    }

    private static IResult GetFestivals(HttpContext context, int? year)
    {
        var options = Options(context);
        var wanted = year ?? Service<TimeProvider>(context).GetUtcNow().Year;
        if (wanted is < 2000 or > 2100)
        {
            return PushHttp.Invalid("The year must be between 2000 and 2100.");
        }

        if (!options.FestivalCalendar.Enabled)
        {
            return PushHttp.Json(Array.Empty<FestivalDto>());
        }

        var start = new DateOnly(wanted, 1, 1);
        var festivals = Service<IFestivalCalendar>(context).Upcoming(start, DateTime.IsLeapYear(wanted) ? 366 : 365);
        return PushHttp.Json(festivals.Select(x => new FestivalDto(x.Festival.Key, x.Festival.Name, x.Date, x.Festival.StateCodes, !x.Festival.DatesNeedChecking)));
    }

    private static async Task<IResult> ListAsync(HttpContext context, string? status, int? page, int? pageSize)
    {
        if (!Mapping.TryParseStatus(status, out var wanted))
        {
            return PushHttp.Invalid($"\"{status}\" is not a status (draft, scheduled, sending, sent or cancelled).");
        }

        var number = Math.Max(1, page ?? 1);
        var size = Math.Clamp(pageSize ?? 20, 1, 100);
        var (found, totals) = await Service<IPushCampaignService>(context).ListPageAsync(Sender(context), wanted, number, size, context.RequestAborted).ConfigureAwait(false);
        var items = found.Items.Select(x =>
        {
            var counts = totals.GetValueOrDefault(x.Id);
            return new CampaignListItemDto(
                x.Id,
                x.Name,
                Mapping.Name(x.Status),
                x.ScheduledFor,
                x.SentAt,
                x.Targeted,
                counts?.Sent ?? 0,
                counts?.Delivered ?? 0,
                counts?.Opened ?? 0);
        }).ToList();
        return PushHttp.Json(new PageDto<CampaignListItemDto>(items, number, size, found.Total));
    }

    private static async Task<IResult> GetAsync(HttpContext context, Guid id)
    {
        var campaign = await Service<IPushCampaignService>(context).GetAsync(Sender(context), id, context.RequestAborted).ConfigureAwait(false);
        return campaign is null ? PushHttp.NotFound() : PushHttp.Json(await ToDtoAsync(context, campaign).ConfigureAwait(false));
    }

    private static async Task<IResult> CreateAsync(HttpContext context)
    {
        var (body, problem) = await PushHttp.ReadAsync<CampaignWriteDto>(context).ConfigureAwait(false);
        if (problem is not null)
        {
            return problem;
        }

        var (draft, invalid) = ToDraft(body!, Options(context));
        if (invalid is not null)
        {
            return invalid;
        }

        var campaign = await Service<IPushCampaignService>(context).CreateDraftAsync(Sender(context), draft!, context.RequestAborted).ConfigureAwait(false);
        return PushHttp.Json(await ToDtoAsync(context, campaign).ConfigureAwait(false), StatusCodes.Status201Created);
    }

    private static async Task<IResult> UpdateAsync(HttpContext context, Guid id)
    {
        var (body, problem) = await PushHttp.ReadAsync<CampaignWriteDto>(context).ConfigureAwait(false);
        if (problem is not null)
        {
            return problem;
        }

        var (draft, invalid) = ToDraft(body!, Options(context));
        if (invalid is not null)
        {
            return invalid;
        }

        var campaign = await Service<IPushCampaignService>(context).UpdateAsync(Sender(context), id, draft!, context.RequestAborted).ConfigureAwait(false);
        return PushHttp.Json(await ToDtoAsync(context, campaign).ConfigureAwait(false));
    }

    private static async Task<IResult> ScheduleAsync(HttpContext context, Guid id)
    {
        var (body, problem) = await PushHttp.ReadAsync<ScheduleDto>(context).ConfigureAwait(false);
        if (problem is not null)
        {
            return problem;
        }

        var sender = Sender(context);
        var campaigns = Service<IPushCampaignService>(context);
        var campaign = await campaigns.GetAsync(sender, id, context.RequestAborted).ConfigureAwait(false);
        if (campaign is null)
        {
            return PushHttp.NotFound();
        }

        // A large audience needs the editor to show the count and the person to confirm it.
        if (body!.Confirm != true)
        {
            var estimate = await campaigns.EstimateAsync(sender, campaign.Audience, campaign.Devices, context.RequestAborted).ConfigureAwait(false);
            var threshold = Options(context).ConfirmAudienceAbove;
            if (estimate.People > threshold)
            {
                return PushHttp.Problem(
                    StatusCodes.Status409Conflict,
                    $"This campaign reaches about {estimate.People.ToString("N0", CultureInfo.InvariantCulture)} people. Send again with \"confirm\": true to schedule it.",
                    new Dictionary<string, object?> { ["confirmationNeeded"] = true, ["people"] = estimate.People, ["devices"] = estimate.Devices });
            }
        }

        var scheduled = await campaigns.ScheduleAsync(sender, id, body.SendAtUtc, context.RequestAborted).ConfigureAwait(false);
        return PushHttp.Json(await ToDtoAsync(context, scheduled).ConfigureAwait(false));
    }

    private static async Task<IResult> CancelAsync(HttpContext context, Guid id)
    {
        var campaign = await Service<IPushCampaignService>(context).CancelAsync(Sender(context), id, context.RequestAborted).ConfigureAwait(false);
        return PushHttp.Json(await ToDtoAsync(context, campaign).ConfigureAwait(false));
    }

    private static async Task<IResult> DuplicateAsync(HttpContext context, Guid id)
    {
        var campaign = await Service<IPushCampaignService>(context).DuplicateAsync(Sender(context), id, context.RequestAborted).ConfigureAwait(false);
        return PushHttp.Json(await ToDtoAsync(context, campaign).ConfigureAwait(false), StatusCodes.Status201Created);
    }

    private static async Task<IResult> DeleteAsync(HttpContext context, Guid id)
    {
        await Service<IPushCampaignService>(context).DeleteAsync(Sender(context), id, context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    private static async Task<IResult> TestAsync(HttpContext context, Guid id)
    {
        var people = Array.Empty<string>();
        if (context.Request.ContentLength is > 0 || context.Request.Headers.TransferEncoding.Count > 0)
        {
            var (body, problem) = await PushHttp.ReadAsync<TestDto>(context).ConfigureAwait(false);
            if (problem is not null)
            {
                return problem;
            }

            people = [.. body!.RecipientIds ?? []];
        }

        var sender = Sender(context);
        var campaigns = Service<IPushCampaignService>(context);
        var result = people.Length == 0
            ? await campaigns.TestSendAsync(sender, id, context.RequestAborted).ConfigureAwait(false)
            : await campaigns.TestSendAsync(sender, id, people, context.RequestAborted).ConfigureAwait(false);
        return PushHttp.Json(new TestResultDto(
            result.Deliveries.Count,
            result.SucceededCount,
            result.FailedCount,
            result.Deliveries.Count == 0 ? result.Error?.Message : null));
    }

    private static async Task<IResult> CountAsync(HttpContext context)
    {
        var (body, problem) = await PushHttp.ReadAsync<CountDto>(context).ConfigureAwait(false);
        if (problem is not null)
        {
            return problem;
        }

        var problems = new List<string>();
        var conditions = Mapping.Conditions(body!.Conditions, Options(context), problems);
        var devices = Mapping.Devices(body.Devices, problems);
        if (problems.Count > 0)
        {
            return PushHttp.Invalid([.. problems]);
        }

        var estimate = await Service<IPushCampaignService>(context).EstimateAsync(Sender(context), conditions, devices, context.RequestAborted).ConfigureAwait(false);
        return PushHttp.Json(new CountResultDto(estimate.People, estimate.Devices, estimate.SkippedOptedOut, estimate.SkippedCap));
    }

    private static async Task<IResult> ResultsAsync(HttpContext context, Guid id, bool? details, string? status, int? page, int? pageSize)
    {
        var sender = Sender(context);
        var campaigns = Service<IPushCampaignService>(context);
        if (details == true)
        {
            var number = Math.Max(1, page ?? 1);
            var size = Math.Clamp(pageSize ?? 50, 1, 500);
            var people = await PeopleAsync(context, sender, id, status).ConfigureAwait(false);
            if (people.Problem is not null)
            {
                return people.Problem;
            }

            return PushHttp.Json(new PageDto<PersonRowDto>([.. people.Rows!.Skip((number - 1) * size).Take(size)], number, size, people.Rows!.Count));
        }

        var campaign = await campaigns.GetAsync(sender, id, context.RequestAborted).ConfigureAwait(false);
        var report = campaign is null ? null : await campaigns.GetReportAsync(sender, id, context.RequestAborted).ConfigureAwait(false);
        if (campaign is null || report is null)
        {
            return PushHttp.NotFound();
        }

        var totals = report.Totals;

        // An archived campaign kept only its totals: the skipped count is there, without the reasons.
        var skipped = totals.Skipped.Count == 0 && campaign.ArchivedTotals is { } archived
            ? archived.Skipped
            : totals.Skipped.Values.Sum();
        var done = totals.Sent + totals.Failed + skipped;
        var state = campaign.Status switch
        {
            CampaignStatus.Draft => "draft",
            CampaignStatus.Cancelled => "cancelled",
            CampaignStatus.Sent => "done",
            CampaignStatus.Sending => "sending",
            _ when done > 0 || campaign.NotBefore is not null => "waiting",
            _ => "queued",
        };
        var inProgress = campaign.Status is CampaignStatus.Sending or CampaignStatus.Scheduled && campaign.Targeted is not null;
        return PushHttp.Json(new ReportDto(
            Mapping.Name(campaign.Status),
            inProgress ? new ProgressDto(done, Math.Max(done, campaign.Targeted!.Value)) : null,
            state,
            campaign.Status == CampaignStatus.Scheduled ? campaign.NotBefore ?? campaign.ScheduledFor : null,
            campaign.ArchivedTotals is not null,
            new TotalsDto(
                Math.Max(totals.Targeted, done),
                totals.Sent,
                totals.Delivered,
                totals.Opened,
                totals.Failed,
                skipped,
                totals.Actions.Values.Sum(),
                Mapping.Rate(totals.Delivered, totals.Sent),
                Mapping.Rate(totals.Opened, totals.Sent),
                totals.Actions),
            [.. totals.Skipped.OrderByDescending(x => x.Value).Select(x => new ReasonCountDto(Mapping.CamelCase(x.Key.ToString()), x.Value))],
            [.. (totals.FailedBy ?? (IReadOnlyDictionary<PushErrorCategory, int>)new Dictionary<PushErrorCategory, int>()).OrderByDescending(x => x.Value).Select(x => new ReasonCountDto(Mapping.CamelCase(x.Key.ToString()), x.Value))],
            [.. report.ByLanguage.Select(Mapping.Language)],
            [.. report.ByDevice.Select(Mapping.Device)],
            [.. report.ByDay.Select(Mapping.Day)],
            [.. report.ByHour.Select(Mapping.Hour)]));
    }

    private static async Task ResultsCsvAsync(HttpContext context, Guid id, string? status)
    {
        var people = await PeopleAsync(context, Sender(context), id, status).ConfigureAwait(false);
        if (people.Problem is not null)
        {
            await people.Problem.ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        context.Response.ContentType = "text/csv; charset=utf-8";
        context.Response.Headers.ContentDisposition = FormattableString.Invariant($"attachment; filename=\"campaign-{id:N}-results.csv\"");
        var writer = new StreamWriter(context.Response.Body, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        await using (writer.ConfigureAwait(false))
        {
            await writer.WriteLineAsync("Name,Reference,Status,Reason,Device,Language,At").ConfigureAwait(false);
            foreach (var row in people.Rows!)
            {
                await writer.WriteLineAsync(string.Join(
                    ',',
                    Csv(row.Name),
                    Csv(row.Reference),
                    Csv(row.Status),
                    Csv(row.Reason),
                    Csv(string.Join(' ', row.Devices)),
                    Csv(row.Language),
                    Csv(row.AtUtc is { } at ? Mapping.Iso(at) : null))).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// A campaign's people with the furthest each got, filtered by status (sent, delivered, opened, failed, skipped;
    /// delivered includes opened), with the application's display names. Built in memory from the campaign's rows.
    /// </summary>
    private static async Task<(List<PersonRowDto>? Rows, IResult? Problem)> PeopleAsync(HttpContext context, PushSender sender, Guid id, string? status)
    {
        var wanted = status?.Trim().ToLowerInvariant();
        if (wanted is not (null or "" or "sent" or "delivered" or "opened" or "failed" or "skipped"))
        {
            return (null, PushHttp.Invalid($"\"{status}\" is not a status (sent, delivered, opened, failed or skipped)."));
        }

        var campaigns = Service<IPushCampaignService>(context);
        if (await campaigns.GetAsync(sender, id, context.RequestAborted).ConfigureAwait(false) is null)
        {
            return (null, PushHttp.NotFound());
        }

        var store = Service<IPushCampaignStore>(context);
        var results = await store.GetResultsAsync(id, context.RequestAborted).ConfigureAwait(false);
        var events = await store.GetEventsAsync(id, context.RequestAborted).ConfigureAwait(false);
        var opened = events.Where(x => x.Kind == CampaignEventKind.Opened).Select(x => x.RecipientId).ToHashSet(StringComparer.Ordinal);
        var delivered = events.Where(x => x.Kind == CampaignEventKind.Delivered).Select(x => x.RecipientId).ToHashSet(StringComparer.Ordinal);
        delivered.UnionWith(opened);

        var matching = results
            .OrderBy(x => x.RecipientId, StringComparer.Ordinal)
            .Select(x => (Result: x, Opened: opened.Contains(x.RecipientId), Delivered: delivered.Contains(x.RecipientId)))
            .Where(x => wanted switch
            {
                "sent" => x.Result.Outcome == RecipientOutcome.Sent,
                "delivered" => x.Result.Outcome == RecipientOutcome.Sent && x.Delivered,
                "opened" => x.Result.Outcome == RecipientOutcome.Sent && x.Opened,
                "failed" => x.Result.Outcome == RecipientOutcome.Failed,
                "skipped" => x.Result.Outcome == RecipientOutcome.Skipped,
                _ => true,
            })
            .ToList();

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var source = Service<IPushAudienceSource>(context);
        foreach (var chunk in matching.Select(x => x.Result.RecipientId).Chunk(500))
        {
            foreach (var (key, value) in await source.GetDisplayNamesAsync(sender, chunk, context.RequestAborted).ConfigureAwait(false))
            {
                names[key] = value;
            }
        }

        return ([.. matching.Select(x => Mapping.Person(x.Result, names.GetValueOrDefault(x.Result.RecipientId), x.Opened, x.Delivered))], null);
    }

    private static async Task<IResult> UploadImageAsync(HttpContext context)
    {
        var store = context.RequestServices.GetService<IPushImageStore>();
        if (store is null)
        {
            return PushHttp.Problem(StatusCodes.Status501NotImplemented, "Picture upload is not set up. Use an https address instead.");
        }

        var options = Options(context).Image;
        var processor = context.RequestServices.GetService<IPushImageProcessor>();
        var limit = processor is null ? options.MaxBytes : options.MaxUploadBytes;
        if (!context.Request.HasFormContentType)
        {
            return PushHttp.Invalid("Send the picture as multipart/form-data with one file.");
        }

        if (context.Request.ContentLength > limit + (64 * 1024))
        {
            return PushHttp.Problem(StatusCodes.Status413PayloadTooLarge, $"The picture is larger than {Kilobytes(limit)} KB.");
        }

        var form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
        if (form.Files.Count != 1)
        {
            return PushHttp.Invalid("Send exactly one picture.");
        }

        var theme = form.TryGetValue("theme", out var themeValue) && !string.IsNullOrWhiteSpace(themeValue) ? themeValue.ToString().Trim().ToLowerInvariant() : "light";
        if (theme is not ("light" or "dark"))
        {
            return PushHttp.Invalid("The theme must be light or dark.");
        }

        var file = form.Files[0];
        if (file.Length == 0)
        {
            return PushHttp.Invalid("The picture is empty.");
        }

        if (file.Length > limit)
        {
            return PushHttp.Problem(StatusCodes.Status413PayloadTooLarge, $"The picture is larger than {Kilobytes(limit)} KB.");
        }

        byte[] bytes;
        using (var copy = new MemoryStream())
        {
            await file.CopyToAsync(copy, context.RequestAborted).ConfigureAwait(false);
            bytes = copy.ToArray();
        }

        var info = ImageInspector.Inspect(bytes);
        if (info is null)
        {
            return PushHttp.Invalid("Only JPEG, PNG and WebP pictures can be used (checked from the file itself, not its name).");
        }

        // iPhones show only JPEG, PNG and GIF in a notification. With a processor every picture becomes JPEG.
        if (processor is null && info.ContentType == WebPType && ReachesIphones(Options(context), Sender(context).Kind))
        {
            return PushHttp.Invalid("WebP pictures don't show on iPhones. Use a JPEG or PNG picture.");
        }

        var warnings = new List<string>();
        if (processor is not null)
        {
            var processed = await processor.ProcessAsync(new PushImageFile(bytes, info.ContentType, info.Width, info.Height), options, context.RequestAborted).ConfigureAwait(false);
            bytes = processed.Content;
            info = ImageInspector.Inspect(bytes);
            if (info is null || bytes.Length > options.MaxBytes)
            {
                return PushHttp.Invalid($"The picture could not be made smaller than {Kilobytes(options.MaxBytes)} KB.");
            }
        }
        else
        {
            if (info.Width < options.MinWidth || info.Width > options.MaxWidth || info.Height > options.MaxHeight)
            {
                return PushHttp.Invalid(FormattableString.Invariant(
                    $"The picture is {info.Width} × {info.Height} pixels; use {options.MinWidth} to {options.MaxWidth} pixels wide and at most {options.MaxHeight} high ({options.TargetWidth} × {options.TargetHeight} is best)."));
            }

            if (AspectProblem(info, options) is { } shape)
            {
                if (options.EnforceAspectRatio)
                {
                    return PushHttp.Invalid(shape);
                }

                warnings.Add(shape);
            }
        }

        var key = await store.SaveAsync(
            new PushImageUpload(new MemoryStream(bytes, writable: false), info.ContentType, info.Extension, bytes.Length, info.Width, info.Height, Sender(context)),
            context.RequestAborted).ConfigureAwait(false);
        if (!PushImageKeys.IsValid(key))
        {
            throw new InvalidOperationException("The picture store gave a key campaigns can't use.");
        }

        var url = await store.GetUrlAsync(key, context.RequestAborted).ConfigureAwait(false);
        if (!url.IsAbsoluteUri || url.Scheme != Uri.UriSchemeHttps)
        {
            throw new InvalidOperationException("The picture store must give https addresses.");
        }

        return PushHttp.Json(
            new ImageResultDto(key, url.AbsoluteUri, info.Width, info.Height, bytes.Length, info.ContentType, theme, warnings),
            StatusCodes.Status201Created);
    }

    private static async Task<IResult> PutDeviceAsync(HttpContext context)
    {
        var (member, denied) = await MemberAsync(context).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        var (fields, problem) = await PushHttp.ReadAsync<System.Text.Json.Nodes.JsonObject>(context).ConfigureAwait(false);
        if (problem is not null)
        {
            return problem;
        }

        DeviceDto? body;
        try
        {
            body = fields.Deserialize<DeviceDto>(PushJson.Options);
        }
        catch (JsonException)
        {
            return PushHttp.Invalid("The body is not valid JSON for this route.");
        }

        if (body is null || !Mapping.TryParseDevice(body.Platform, out var kind))
        {
            return PushHttp.Invalid("The platform must be android, ios or browser.");
        }

        var (token, invalid) = Token(body.Token, body.Subscription, kind);
        if (invalid is not null)
        {
            return invalid;
        }

        // A field left out keeps what is stored (an older app, or a registration that doesn't know it); a field sent as
        // null or "" clears it.
        var language = Sent(fields!, "language") ? body.Language ?? string.Empty : null;
        var timeZone = Sent(fields!, "timeZone") ? body.TimeZone ?? string.Empty : null;
        await Service<IPushAudienceRegistry>(context)
            .RegisterDeviceAsync(member!.Scope, member.RecipientId, token!, kind, language, timeZone, context.RequestAborted)
            .ConfigureAwait(false);
        return Results.NoContent();
    }

    private static bool Sent(System.Text.Json.Nodes.JsonObject fields, string name) =>
        fields.Any(x => string.Equals(x.Key, name, StringComparison.OrdinalIgnoreCase));

    private static async Task<IResult> DeleteDeviceAsync(HttpContext context)
    {
        var (member, denied) = await MemberAsync(context).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        var (body, problem) = await PushHttp.ReadAsync<RemoveDeviceDto>(context).ConfigureAwait(false);
        if (problem is not null)
        {
            return problem;
        }

        var (token, invalid) = Token(body!.Token, body.Subscription, body.Subscription is null ? PushDeviceKind.Android : PushDeviceKind.Browser);
        if (invalid is not null)
        {
            return invalid;
        }

        // Only the caller's own device: a token registered to someone else in the scope is left alone.
        var registry = Service<IPushAudienceRegistry>(context);
        var store = Service<IPushCampaignStore>(context);
        // Any spelling of the same browser subscription matches, and so does a device the provider said is gone.
        var canonical = PushDeviceTokens.Normalize(token!);
        var known = await store.FindDevicesAsync(member!.Scope, [canonical], context.RequestAborted).ConfigureAwait(false);
        var active = await store.GetDevicesAsync(member.Scope, [member.RecipientId], context.RequestAborted).ConfigureAwait(false);
        var mine = known.Concat(active)
            .Where(x => string.Equals(x.RecipientId, member.RecipientId, StringComparison.Ordinal)
                && string.Equals(PushDeviceTokens.Normalize(x.Token), canonical, StringComparison.Ordinal))
            .Select(x => x.Token)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        foreach (var stored in mine)
        {
            await registry.RemoveDeviceAsync(member.Scope, stored, context.RequestAborted).ConfigureAwait(false);
        }

        return Results.NoContent();
    }

    private static async Task<IResult> GetPreferencesAsync(HttpContext context)
    {
        var (member, denied) = await MemberAsync(context).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        var preference = await Service<IPushAudienceRegistry>(context).GetPreferenceAsync(member!.Scope, member.RecipientId, context.RequestAborted).ConfigureAwait(false);
        return PushHttp.Json(new PreferencesDto(preference?.OffersEnabled, preference?.Language, preference?.TimeZone));
    }

    private static async Task<IResult> PutPreferencesAsync(HttpContext context)
    {
        var (member, denied) = await MemberAsync(context).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        var (body, problem) = await PushHttp.ReadAsync<System.Text.Json.Nodes.JsonObject>(context).ConfigureAwait(false);
        if (problem is not null)
        {
            return problem;
        }

        // Only the fields sent change: { "offers": false } keeps the language, { "language": null } clears it.
        var registry = Service<IPushAudienceRegistry>(context);
        var current = await registry.GetPreferenceAsync(member!.Scope, member.RecipientId, context.RequestAborted).ConfigureAwait(false)
            ?? new PushPreference(member.Scope, member.RecipientId, null, null);
        try
        {
            var changed = current;
            foreach (var (name, value) in body!)
            {
                switch (name.ToLowerInvariant())
                {
                    case "offers":
                        changed = changed with { OffersEnabled = value?.GetValue<bool>() };
                        break;
                    case "language":
                        changed = changed with { Language = value?.GetValue<string>() };
                        break;
                    case "timezone":
                        changed = changed with { TimeZone = value?.GetValue<string>() };
                        break;
                    default:
                        return PushHttp.Invalid($"\"{name}\" is not a preference (offers, language, timeZone).");
                }
            }

            await registry.SetPreferenceAsync(changed, context.RequestAborted).ConfigureAwait(false);
            var saved = await registry.GetPreferenceAsync(member.Scope, member.RecipientId, context.RequestAborted).ConfigureAwait(false);
            return PushHttp.Json(new PreferencesDto(saved?.OffersEnabled, saved?.Language, saved?.TimeZone));
        }
        catch (Exception error) when (error is InvalidOperationException or FormatException)
        {
            return PushHttp.Invalid("offers must be true, false or null; language and timeZone strings or null.");
        }
        catch (CampaignValidationException error)
        {
            return PushHttp.From(error);
        }
    }

    private static async Task<IResult> ActionAsync(HttpContext context)
    {
        var (member, denied) = await MemberAsync(context).ConfigureAwait(false);
        if (denied is not null)
        {
            return denied;
        }

        var (body, problem) = await PushHttp.ReadAsync<ActionDto>(context).ConfigureAwait(false);
        if (problem is not null)
        {
            return problem;
        }

        if (body!.CampaignId is not { } campaignId || string.IsNullOrWhiteSpace(body.Action) || body.Action.Length > 100)
        {
            return PushHttp.Invalid("Send campaignId and an action name of at most 100 characters.");
        }

        // The campaign must be one that reached the caller's audience scope.
        var campaign = await Service<IPushCampaignStore>(context).GetCampaignAsync(campaignId, context.RequestAborted).ConfigureAwait(false);
        if (campaign is null || AudienceScope.For(campaign.Sender) != member!.Scope)
        {
            return PushHttp.NotFound();
        }

        await Service<IPushCampaignEvents>(context).ReportActionAsync(campaignId, member.RecipientId, body.Action, context.RequestAborted).ConfigureAwait(false);
        return Results.NoContent();
    }

    /// <summary>
    /// An open or delivery report. Limited per open token (each push), and refused reports also per network address, so
    /// phones behind one proxy or carrier address never share one count. Behind a reverse proxy, let the application
    /// use the forwarded address (<c>app.UseForwardedHeaders()</c>), or every refused report counts against the proxy.
    /// </summary>
    private static async Task<IResult> ReceiptAsync(HttpContext context, bool opened)
    {
        var limiter = Service<ReceiptLimiter>(context);
        var perMinute = Options(context).Endpoints.ReceiptsPerMinute;
        var address = "address:" + (context.Connection.RemoteIpAddress?.ToString() ?? "unknown");
        if (limiter.IsSpent(address, perMinute))
        {
            return TooManyReports();
        }

        var (body, problem) = await PushHttp.ReadAsync<ReceiptDto>(context).ConfigureAwait(false);
        if (problem is not null)
        {
            limiter.TryTake(address, perMinute);
            return problem;
        }

        if (string.IsNullOrWhiteSpace(body!.OpenToken) || body.OpenToken.Length > MaxOpenTokenLength)
        {
            limiter.TryTake(address, perMinute);
            return PushHttp.Invalid("Send the openToken from the push.");
        }

        if (!limiter.TryTake("token:" + body.OpenToken, perMinute))
        {
            return TooManyReports();
        }

        var events = Service<IPushCampaignEvents>(context);
        var recorded = opened
            ? await events.ReportOpenedByTokenAsync(body.OpenToken, body.CampaignId, context.RequestAborted).ConfigureAwait(false)
            : await events.ReportDeliveredByTokenAsync(body.OpenToken, body.CampaignId, context.RequestAborted).ConfigureAwait(false);
        if (recorded)
        {
            return Results.NoContent();
        }

        limiter.TryTake(address, perMinute);
        return PushHttp.Invalid("The token is not valid for this campaign, or it has expired.");

        static IResult TooManyReports() => PushHttp.Problem(StatusCodes.Status429TooManyRequests, "Too many reports; try again in a minute.");
    }

    private static async Task<(PushAudienceMember? Member, IResult? Denied)> MemberAsync(HttpContext context)
    {
        var member = await Service<IPushCallerResolver>(context).GetAudienceMemberAsync(context, context.RequestAborted).ConfigureAwait(false);
        return member is null || string.IsNullOrEmpty(member.RecipientId)
            ? (null, PushHttp.Problem(StatusCodes.Status403Forbidden, "You can't receive campaigns."))
            : (member, null);
    }

    /// <summary>A device token, or for a browser its Web Push subscription as the standard PushSubscription JSON.</summary>
    private static (string? Token, IResult? Problem) Token(string? token, SubscriptionDto? subscription, PushDeviceKind kind)
    {
        if (kind == PushDeviceKind.Browser && subscription is not null)
        {
            if (!Uri.TryCreate(subscription.Endpoint, UriKind.Absolute, out var endpoint) || endpoint.Scheme != Uri.UriSchemeHttps
                || string.IsNullOrWhiteSpace(subscription.P256dh) || string.IsNullOrWhiteSpace(subscription.Auth))
            {
                return (null, PushHttp.Invalid("A browser subscription needs an https endpoint, p256dh and auth."));
            }

            // The one canonical form, the same as WebPushSubscription.ToToken() and the registry write.
            return (PushDeviceTokens.Browser(endpoint, subscription.P256dh, subscription.Auth), null);
        }

        if (string.IsNullOrWhiteSpace(token) || token.Length > 4000 || token.Any(char.IsControl))
        {
            return (null, PushHttp.Invalid(kind == PushDeviceKind.Browser ? "Send the browser's subscription (or a token)." : "Send the device token."));
        }

        return (PushDeviceTokens.Normalize(token), null);
    }

    private static async Task<CampaignDto> ToDtoAsync(HttpContext context, PushCampaign campaign)
    {
        var urls = new Dictionary<string, Uri>(StringComparer.Ordinal);
        var store = context.RequestServices.GetService<IPushImageStore>();
        if (store is not null)
        {
            try
            {
                foreach (var key in campaign.Contents.SelectMany(x => new[] { x.ImageKey, x.DarkImageKey }).OfType<string>().Distinct(StringComparer.Ordinal))
                {
                    urls[key] = await store.GetUrlAsync(key, context.RequestAborted).ConfigureAwait(false);
                }
            }
            catch (PushImageStoreException error)
            {
                // The campaign itself is fine, and may just have been saved: show it without the picture's address.
                ImageStoreLog.NoAddress(ImageLogger(context), campaign.Id, error.Reason, error.Message, error);
            }
        }

        return Mapping.ToDto(campaign, Options(context), urls);
    }

    private static (CampaignDraft? Draft, IResult? Problem) ToDraft(CampaignWriteDto body, CampaignOptions options)
    {
        var problems = new List<string>();
        var contents = Mapping.Contents(body.Content, problems);
        var conditions = Mapping.Conditions(body.Audience?.Conditions, options, problems);
        var devices = Mapping.Devices(body.Audience?.Devices, problems);
        if (problems.Count > 0)
        {
            return (null, PushHttp.Invalid([.. problems]));
        }

        return (new CampaignDraft(body.Name ?? string.Empty, contents, conditions, devices, body.Festival), null);
    }

    private static string? AspectProblem(ImageInfo info, ImageOptions options)
    {
        var parts = options.AspectRatio.Split(':');
        var wanted = double.Parse(parts[0], CultureInfo.InvariantCulture) / double.Parse(parts[1], CultureInfo.InvariantCulture);
        var actual = (double)info.Width / info.Height;
        return Math.Abs(actual - wanted) / wanted <= 0.05
            ? null
            : FormattableString.Invariant(
                $"The picture is {info.Width} × {info.Height} pixels; phones show {options.AspectRatio} ({options.TargetWidth} × {options.TargetHeight} is best), so its edges may be cut off.");
    }

    private static long Kilobytes(long bytes) => bytes / 1024;

    private static bool ReachesIphones(CampaignOptions options, PushSenderKind kind) =>
        options.Senders.DevicesFor(kind).Contains(PushDeviceKind.Ios);

    /// <summary>A CSV cell: quoted when needed, and a leading = + - @ made harmless for spreadsheets.</summary>
    private static string Csv(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (value[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
        {
            value = "'" + value;
        }

        return value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}

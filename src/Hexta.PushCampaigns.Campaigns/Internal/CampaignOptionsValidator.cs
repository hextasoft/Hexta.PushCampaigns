using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>Checks <see cref="CampaignOptions"/> at start-up (ValidateOnStart) and on first use.</summary>
internal sealed partial class CampaignOptionsValidator : IValidateOptions<CampaignOptions>
{
    private static readonly string[] KnownSources = [DimensionOptions.Sources.IndianStates, DimensionOptions.Sources.FromProduct];

    public ValidateOptionsResult Validate(string? name, CampaignOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var failures = new List<string>();

        if (string.IsNullOrWhiteSpace(options.TimeZone) || !TimeZones.TryFind(options.TimeZone, out _))
        {
            failures.Add($"TimeZone \"{options.TimeZone}\" is not a time zone this machine knows (use an id such as \"Asia/Kolkata\").");
        }

        CheckQuietHours(failures, options.QuietHours);
        CheckRange(failures, nameof(options.WeeklyCap), options.WeeklyCap, 1, 50);
        CheckLanguages(failures, options);

        if (options.Image is null)
        {
            failures.Add("Image must not be null.");
        }
        else
        {
            CheckRange(failures, "Image.MaxBytes", options.Image.MaxBytes, 1024, 5 * 1024 * 1024);
            if (!AspectRatio().IsMatch(options.Image.AspectRatio ?? string.Empty))
            {
                failures.Add($"Image.AspectRatio \"{options.Image.AspectRatio}\" must look like \"2:1\".");
            }

            CheckRange(failures, "Image.MinWidth", options.Image.MinWidth, 1, 4096);
            CheckRange(failures, "Image.MaxWidth", options.Image.MaxWidth, 100, 8192);
            CheckRange(failures, "Image.MaxHeight", options.Image.MaxHeight, 100, 8192);
            if (options.Image.MinWidth > options.Image.MaxWidth)
            {
                failures.Add("Image.MinWidth must not be more than Image.MaxWidth.");
            }

            CheckRange(failures, "Image.TargetWidth", options.Image.TargetWidth, 100, 4096);
            CheckRange(failures, "Image.TargetHeight", options.Image.TargetHeight, 50, 4096);
            CheckRange(failures, "Image.JpegQuality", options.Image.JpegQuality, 30, 100);
            CheckRange(failures, "Image.MinJpegQuality", options.Image.MinJpegQuality, 10, options.Image.JpegQuality);
            CheckRange(failures, "Image.MaxUploadBytes", options.Image.MaxUploadBytes, 1024, 25 * 1024 * 1024);
        }

        if (options.Text is null)
        {
            failures.Add("Text must not be null.");
        }
        else
        {
            CheckRange(failures, "Text.TitleMax", options.Text.TitleMax, 10, 200);
            CheckRange(failures, "Text.BodyMax", options.Text.BodyMax, 20, 1000);
        }

        if (options.Channel is null || string.IsNullOrWhiteSpace(options.Channel.AndroidChannelId) || string.IsNullOrWhiteSpace(options.Channel.AndroidChannelName))
        {
            failures.Add("Channel.AndroidChannelId and Channel.AndroidChannelName must not be empty.");
        }

        CheckSenders(failures, options.Senders);
        CheckDimensions(failures, options.Dimensions);
        CheckLinks(failures, options.Links);
        if (!string.IsNullOrWhiteSpace(options.LinkBaseUrl)
            && (!Uri.TryCreate(options.LinkBaseUrl.Trim(), UriKind.Absolute, out var linkBase) || linkBase.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(linkBase.Query) || !string.IsNullOrEmpty(linkBase.Fragment)))
        {
            failures.Add($"LinkBaseUrl \"{options.LinkBaseUrl}\" must be an absolute https address without a query, such as \"https://app.example.com\".");
        }

        if (options.FestivalCalendar is { Enabled: true } calendar && calendar.Source != FestivalCalendarOptions.BuiltInIndia)
        {
            failures.Add($"FestivalCalendar.Source \"{calendar.Source}\" is not known (use \"{FestivalCalendarOptions.BuiltInIndia}\").");
        }

        CheckRange(failures, "Retention.ResultsDays", options.Retention?.ResultsDays ?? 0, 7, 3650);

        if (options.Storage is null ||!Identifier().IsMatch(options.Storage.Schema ?? string.Empty) || !Identifier().IsMatch(options.Storage.TablePrefix ?? string.Empty))
        {
            failures.Add("Storage.Schema and Storage.TablePrefix must be plain identifiers (letters, digits and _, not starting with a digit).");
        }

        CheckRange(failures, nameof(options.SendChunkSize), options.SendChunkSize, 1, 10_000);

        if (options.Endpoints is null)
        {
            failures.Add("Endpoints must not be null.");
        }
        else
        {
            // The key itself never goes into a message.
            if (string.IsNullOrWhiteSpace(options.Endpoints.OpenTokenKey) || options.Endpoints.OpenTokenKey.Trim().Length < OpenTokens.MinKeyLength)
            {
                failures.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"Endpoints.OpenTokenKey must be a secret of at least {OpenTokens.MinKeyLength} characters (from a secret store or an environment variable). Only in the Development environment, with the endpoints package, does a missing key become a temporary one."));
            }

            CheckRange(failures, "Endpoints.OpenTokenDays", options.Endpoints.OpenTokenDays, 1, 365);
            CheckRange(failures, "Endpoints.ReceiptsPerMinute", options.Endpoints.ReceiptsPerMinute, 10, 100_000);
        }

        foreach (var word in options.Personalisation ?? [])
        {
            if (word is null || !PersonalisationToken().IsMatch(word.Token ?? string.Empty) || string.IsNullOrWhiteSpace(word.Fact) || word.Fallback is null
                || (word.Fallbacks ?? new Dictionary<string, string>()).Any(x => !LanguageTag().IsMatch(x.Key ?? string.Empty) || x.Value is null))
            {
                failures.Add("Every Personalisation entry needs a Token (letters and digits), a Fact and a Fallback (may be empty); Fallbacks are keyed by language tags.");
            }
        }

        foreach (var duplicate in (options.Personalisation ?? []).Where(x => x?.Token is not null).GroupBy(x => x.Token, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            failures.Add($"Personalisation token \"{duplicate.Key}\" is listed more than once.");
        }

        CheckRange(failures, nameof(options.ConfirmAudienceAbove), options.ConfirmAudienceAbove, 0, 10_000_000);
        foreach (var provider in options.Providers ?? new Dictionary<PushDeviceKind, string>())
        {
            if (string.IsNullOrWhiteSpace(provider.Value))
            {
                failures.Add($"Providers.{provider.Key} must name a push provider, for example \"WebPush\".");
            }
        }

        if (options.Dispatcher is null)
        {
            failures.Add("Dispatcher must not be null.");
        }
        else
        {
            CheckRange(failures, "Dispatcher.IntervalSeconds", options.Dispatcher.IntervalSeconds, 5, 3600);
            CheckRange(failures, "Dispatcher.LeaseSeconds", options.Dispatcher.LeaseSeconds, 60, 7200);
            CheckRange(failures, "Dispatcher.RetryMinutes", options.Dispatcher.RetryMinutes, 0, 1440);
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void CheckQuietHours(List<string> failures, QuietHoursOptions? quiet)
    {
        if (quiet is null)
        {
            return;
        }

        var hasFrom = !string.IsNullOrWhiteSpace(quiet.From);
        var hasTo = !string.IsNullOrWhiteSpace(quiet.To);
        if (!hasFrom && !hasTo)
        {
            return;
        }

        if (hasFrom != hasTo)
        {
            failures.Add("QuietHours needs both From and To, or neither (no quiet hours).");
            return;
        }

        if (!QuietHours.TryParse(quiet.From, out var from) || !QuietHours.TryParse(quiet.To, out var to))
        {
            failures.Add($"QuietHours From \"{quiet.From}\" and To \"{quiet.To}\" must be times as \"HH:mm\", for example \"21:00\".");
        }
        else if (from == to)
        {
            failures.Add("QuietHours From and To are the same time. Leave both empty for no quiet hours.");
        }
    }

    private static void CheckLanguages(List<string> failures, CampaignOptions options)
    {
        var languages = options.Languages ?? [];
        foreach (var language in languages)
        {
            if (string.IsNullOrWhiteSpace(language?.Code) || string.IsNullOrWhiteSpace(language.Name))
            {
                failures.Add("Every language needs a Code and a Name.");
            }
            else if (!LanguageTag().IsMatch(language.Code))
            {
                failures.Add($"Language code \"{language.Code}\" is not a BCP 47 language tag (for example \"en\", \"ta\", \"zh-Hans\", \"pt-BR\", \"es-419\").");
            }
            else if (language.Direction is { } direction && !Enum.IsDefined(direction))
            {
                failures.Add($"Language \"{language.Code}\" has an unknown Direction (use Ltr or Rtl).");
            }
        }

        foreach (var duplicate in languages.Where(x => x?.Code is not null).GroupBy(x => x.Code, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            failures.Add($"Language \"{duplicate.Key}\" is listed more than once.");
        }

        if (string.IsNullOrWhiteSpace(options.DefaultLanguage))
        {
            failures.Add("DefaultLanguage must not be empty.");
        }
        else if (!options.EffectiveLanguages.Any(x => string.Equals(x.Code, options.DefaultLanguage, StringComparison.OrdinalIgnoreCase)))
        {
            failures.Add($"DefaultLanguage \"{options.DefaultLanguage}\" is not one of Languages.");
        }
    }

    private static void CheckSenders(List<string> failures, SendersOptions? senders)
    {
        if (senders?.Platform is null || senders.Tenant is null)
        {
            failures.Add("Senders.Platform and Senders.Tenant must not be null.");
            return;
        }

        if (!senders.Platform.Enabled && !senders.Tenant.Enabled)
        {
            failures.Add("At least one of Senders.Platform and Senders.Tenant must be enabled.");
        }

        foreach (var (label, sender) in new[] { ("Platform", senders.Platform), ("Tenant", senders.Tenant) })
        {
            if (sender.Enabled && string.IsNullOrWhiteSpace(sender.Policy))
            {
                failures.Add($"Senders.{label}.Policy must name an authorization policy.");
            }

            if (sender.WeeklyCapPerTenant is { } cap && (cap < 1 || cap > 50))
            {
                failures.Add($"Senders.{label}.WeeklyCapPerTenant must be between 1 and 50, or left out.");
            }

            if ((sender.Devices ?? []).Any(x => !Enum.IsDefined(x)))
            {
                failures.Add($"Senders.{label}.Devices has an unknown kind (use Android, Ios or Browser).");
            }
        }
    }

    private static void CheckDimensions(List<string> failures, IList<DimensionOptions>? dimensions)
    {
        dimensions ??= [];
        foreach (var dimension in dimensions)
        {
            if (dimension is null || string.IsNullOrWhiteSpace(dimension.Key) || string.IsNullOrWhiteSpace(dimension.Label))
            {
                failures.Add("Every dimension needs a Key and a Label.");
                continue;
            }

            var where = $"Dimension \"{dimension.Key}\"";
            if (!Enum.IsDefined(dimension.Type))
            {
                failures.Add($"{where} has an unknown Type.");
                continue;
            }

            var hasList = dimension.Options?.Count > 0;
            var hasSource = !string.IsNullOrWhiteSpace(dimension.OptionsSource);
            switch (dimension.Type)
            {
                case DimensionType.MultiSelect or DimensionType.Choice:
                    if (hasList && hasSource)
                    {
                        failures.Add($"{where} has both a list of Options and a named source; use one.");
                    }
                    else if (!hasList && !hasSource)
                    {
                        failures.Add($"{where} needs Options: a list of values, \"IndianStates\" or \"FromProduct\".");
                    }
                    else if (hasSource && !KnownSources.Contains(dimension.OptionsSource, StringComparer.Ordinal))
                    {
                        failures.Add($"{where} names an unknown option source \"{dimension.OptionsSource}\" (use \"IndianStates\" or \"FromProduct\").");
                    }

                    break;
                default:
                    if (hasList || hasSource)
                    {
                        failures.Add($"{where} is of type {dimension.Type}, which takes no Options.");
                    }

                    break;
            }

            if ((dimension.Senders ?? []).Any(x => !Enum.IsDefined(x)))
            {
                failures.Add($"{where} has an unknown sender kind (use Platform or Tenant).");
            }
        }

        foreach (var duplicate in dimensions.Where(x => !string.IsNullOrWhiteSpace(x?.Key)).GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            failures.Add($"Dimension key \"{duplicate.Key}\" is used more than once.");
        }

        foreach (var type in new[] { DimensionType.Language, DimensionType.Device })
        {
            if (dimensions.Count(x => x?.Type == type) > 1)
            {
                failures.Add($"Only one dimension of type {type} is allowed.");
            }
        }
    }

    private static void CheckLinks(List<string> failures, IList<LinkOptions>? links)
    {
        links ??= [];
        foreach (var link in links)
        {
            if (link is null || string.IsNullOrWhiteSpace(link.Key) || string.IsNullOrWhiteSpace(link.Label) || link.Path is null || !link.Path.StartsWith('/'))
            {
                failures.Add("Every link needs a Key, a Label and a Path starting with \"/\".");
            }
            else if (!LinkKey().IsMatch(link.Key))
            {
                failures.Add($"Link key \"{link.Key}\" must be letters, digits, '-', '_' or '.' (at most 64), so it can't be mistaken for an address.");
            }
        }

        foreach (var duplicate in links.Where(x => !string.IsNullOrWhiteSpace(x?.Key)).GroupBy(x => x.Key, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            failures.Add($"Link key \"{duplicate.Key}\" is used more than once.");
        }
    }

    private static void CheckRange(List<string> failures, string name, long value, long min, long max)
    {
        if (value < min || value > max)
        {
            failures.Add(string.Create(CultureInfo.InvariantCulture, $"{name} must be between {min} and {max} (was {value})."));
        }
    }

    [GeneratedRegex("^[1-9][0-9]{0,2}:[1-9][0-9]{0,2}$")]
    private static partial Regex AspectRatio();

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]{0,62}$")]
    private static partial Regex Identifier();

    [GeneratedRegex("^[A-Za-z0-9_.-]{1,64}$")]
    private static partial Regex LinkKey();

    [GeneratedRegex("^[A-Za-z][A-Za-z0-9]{0,39}$")]
    private static partial Regex PersonalisationToken();

    /// <summary>
    /// The shape of a BCP 47 tag: language (2–3 letters), optional script (4 letters), optional region (2 letters or
    /// 3 digits), then variants. Checked by form, not against a list, so any language in the world fits.
    /// </summary>
    [GeneratedRegex("^[A-Za-z]{2,3}(-[A-Za-z]{4})?(-([A-Za-z]{2}|[0-9]{3}))?(-([A-Za-z0-9]{5,8}|[0-9][A-Za-z0-9]{3}))*$")]
    internal static partial Regex LanguageTag();
}

/// <summary>Finds time zones by IANA or Windows id.</summary>
internal static class TimeZones
{
    public static bool TryFind(string id, out TimeZoneInfo zone)
    {
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
        }
        catch (InvalidTimeZoneException)
        {
        }

        zone = TimeZoneInfo.Utc;
        return false;
    }
}

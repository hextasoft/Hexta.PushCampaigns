using System.Globalization;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>Checks senders, text and audience conditions against the configuration, and matches facts.</summary>
internal sealed class CampaignRules
{
    private const int NameMax = 200;
    private const int DaysMax = 3650;

    private readonly CampaignOptions _options;
    private readonly LanguageChooser _languages;
    private readonly Personaliser _personaliser;

    public CampaignRules(CampaignOptions options, LanguageChooser languages)
    {
        _options = options;
        _languages = languages;
        _personaliser = new Personaliser(options);
    }

    /// <summary>Throws when this kind of sender is turned off or a tenant sender has no tenant.</summary>
    public void EnsureSenderAllowed(PushSender sender)
    {
        ArgumentNullException.ThrowIfNull(sender);
        if (sender.Kind == PushSenderKind.Tenant && string.IsNullOrEmpty(sender.TenantId))
        {
            throw new CampaignValidationException("A tenant sender needs a tenant id.");
        }

        if (!_options.Senders.For(sender.Kind).Enabled)
        {
            throw new CampaignValidationException(CampaignProblemKind.Forbidden, $"{sender.Kind} campaigns are turned off in the configuration.");
        }
    }

    /// <summary>Problems with a campaign's device kinds and festival key; empty when they fit.</summary>
    public List<string> CheckDevicesAndFestival(PushSender sender, IReadOnlyList<PushDeviceKind>? devices, string? festival)
    {
        var problems = new List<string>();
        var allowed = _options.Senders.DevicesFor(sender.Kind);
        foreach (var kind in devices ?? [])
        {
            if (!Enum.IsDefined(kind))
            {
                problems.Add("A device kind is not known (use Android, Ios or Browser).");
            }
            else if (!allowed.Contains(kind))
            {
                problems.Add($"{sender.Kind} campaigns don't reach {kind} devices.");
            }
        }

        if (festival is not null && (festival.Length is 0 or > 64 || !festival.All(x => char.IsAsciiLetterOrDigit(x) || x == '-')))
        {
            problems.Add("The festival must be a festival key such as \"pongal\".");
        }

        return problems;
    }

    /// <summary>The texts with configured link keys written as configured ("Plan" becomes "plan").</summary>
    public IReadOnlyList<CampaignContent> NormaliseLinks(IReadOnlyList<CampaignContent> contents) =>
        [.. contents.Select(x => x.Link is { } link && FindLink(link) is { } configured ? x with { Link = configured.Key } : x)];

    /// <summary>True when the campaign belongs to the sender (same kind and tenant).</summary>
    public static bool Owns(PushSender sender, PushCampaign campaign) =>
        sender.Kind == campaign.Sender.Kind && string.Equals(sender.TenantId, campaign.Sender.TenantId, StringComparison.Ordinal);

    /// <summary>Problems with a name and texts; empty when they fit.</summary>
    public List<string> CheckContent(string? name, IReadOnlyList<CampaignContent>? contents)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(name))
        {
            problems.Add("The campaign needs a name.");
        }
        else if (name.Length > NameMax)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"The name is longer than {NameMax} characters."));
        }

        if (contents is null || contents.Count == 0)
        {
            problems.Add($"The campaign needs text in the default language \"{_languages.Default}\".");
            return problems;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var content in contents)
        {
            if (content is null)
            {
                problems.Add("A text is missing.");
                continue;
            }

            var language = _languages.Match(content.Language);
            if (language is null || !string.Equals(language, content.Language, StringComparison.OrdinalIgnoreCase))
            {
                problems.Add($"\"{content.Language}\" is not one of the configured languages ({string.Join(", ", _languages.Codes)}).");
                continue;
            }

            if (!seen.Add(language))
            {
                problems.Add($"There is more than one text in \"{language}\".");
            }

            CheckText(problems, language, "title", content.Title, _options.Text.TitleMax, _personaliser);
            CheckText(problems, language, "text", content.Body, _options.Text.BodyMax, _personaliser);

            foreach (var image in new[] { content.ImageUrl, content.DarkImageUrl })
            {
                if (image is not null && !(image.IsAbsoluteUri && image.Scheme == Uri.UriSchemeHttps))
                {
                    problems.Add($"The picture in \"{language}\" must be an https address.");
                }
            }

            foreach (var key in new[] { content.ImageKey, content.DarkImageKey })
            {
                if (key is not null && !IsImageKey(key))
                {
                    problems.Add($"The picture key in \"{language}\" is not one the picture store gave.");
                }
            }

            foreach (var word in UnknownWords(content.Title).Concat(UnknownWords(content.Body)).Distinct(StringComparer.Ordinal))
            {
                problems.Add($"The text in \"{language}\" has \"{{{word}}}\", which is not a personalisation word ({string.Join(", ", _options.EffectivePersonalisation.Select(x => "{" + x.Token + "}"))}).");
            }

            if (content.Link is { } link && LinkProblem(link) is { } problem)
            {
                problems.Add($"The link in \"{language}\" {problem}");
            }
        }

        if (!seen.Contains(_languages.Default))
        {
            problems.Add($"The campaign needs text in the default language \"{_languages.Default}\".");
        }

        return problems;
    }

    /// <summary>Problems with audience conditions for a sender; empty when they fit.</summary>
    public List<string> CheckAudience(PushSender sender, IReadOnlyList<AudienceCondition>? audience)
    {
        var problems = new List<string>();
        if (audience is null)
        {
            return problems;
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var condition in audience)
        {
            if (condition is null || string.IsNullOrWhiteSpace(condition.DimensionKey))
            {
                problems.Add("A condition has no dimension.");
                continue;
            }

            var dimension = FindDimension(condition.DimensionKey);
            if (dimension is null)
            {
                problems.Add($"\"{condition.DimensionKey}\" is not a configured audience choice.");
                continue;
            }

            if (dimension.Senders.Count > 0 && !dimension.Senders.Contains(sender.Kind))
            {
                problems.Add($"\"{dimension.Label}\" is not available to {sender.Kind} campaigns.");
                continue;
            }

            if (!seen.Add(dimension.Key))
            {
                problems.Add($"\"{dimension.Label}\" is used in more than one condition.");
                continue;
            }

            CheckCondition(problems, sender, dimension, condition);
        }

        return problems;
    }

    /// <summary>True when the recipient's facts match every fact condition (MultiSelect, Choice, DaysAgo).</summary>
    public bool MatchesFacts(PushRecipient recipient, IReadOnlyList<AudienceCondition> audience, DateTimeOffset now)
    {
        foreach (var condition in audience)
        {
            var dimension = FindDimension(condition.DimensionKey)!;
            recipient.Facts.TryGetValue(dimension.Key, out var fact);
            var matches = dimension.Type switch
            {
                DimensionType.MultiSelect or DimensionType.Choice =>
                    (fact is not null && condition.Values.Contains(fact.Trim(), StringComparer.OrdinalIgnoreCase)) != condition.Exclude,
                DimensionType.DaysAgo => MatchesDays(fact, condition, now),
                _ => true,
            };

            if (!matches)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The device kinds a campaign reaches: the sender's, narrowed by the campaign's own device list and by a Device
    /// condition.
    /// </summary>
    public HashSet<PushDeviceKind> DeviceKinds(PushSenderKind kind, IReadOnlyList<AudienceCondition> audience, IReadOnlyList<PushDeviceKind>? devices = null)
    {
        var kinds = _options.Senders.DevicesFor(kind).ToHashSet();
        if (devices is { Count: > 0 })
        {
            kinds.IntersectWith(devices);
        }

        foreach (var condition in audience)
        {
            if (FindDimension(condition.DimensionKey)?.Type == DimensionType.Device)
            {
                kinds.IntersectWith(condition.Values.Select(x => Enum.Parse<PushDeviceKind>(x, ignoreCase: true)));
            }
        }

        return kinds;
    }

    /// <summary>The languages a Language condition allows, or null when there is none.</summary>
    public HashSet<string>? AllowedLanguages(IReadOnlyList<AudienceCondition> audience)
    {
        foreach (var condition in audience)
        {
            if (FindDimension(condition.DimensionKey)?.Type == DimensionType.Language)
            {
                return condition.Values.Select(x => _languages.Match(x)!).ToHashSet(StringComparer.OrdinalIgnoreCase);
            }
        }

        return null;
    }

    /// <summary>A configured dimension by key, ignoring case, or null.</summary>
    public DimensionOptions? FindDimension(string key) =>
        _options.Dimensions.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));

    private LinkOptions? FindLink(string key) =>
        _options.Links.FirstOrDefault(x => string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase));

    private void CheckCondition(List<string> problems, PushSender sender, DimensionOptions dimension, AudienceCondition condition)
    {
        var values = condition.Values ?? [];
        var label = dimension.Label;
        if (condition.Exclude && dimension.Type != DimensionType.MultiSelect)
        {
            problems.Add($"\"{label}\" can't be used as \"not in\"; only lists of values can.");
            return;
        }

        if (dimension.Type == DimensionType.DaysAgo)
        {
            if (condition.Comparison is not { } comparison || !Enum.IsDefined(comparison))
            {
                problems.Add($"\"{label}\" needs \"within the last\" or \"not within the last\".");
            }

            if (condition.Days is not { } days || days < 1 || days > DaysMax)
            {
                problems.Add(string.Create(CultureInfo.InvariantCulture, $"\"{label}\" needs a number of days from 1 to {DaysMax}."));
            }

            return;
        }

        if (values.Count == 0 || values.Any(string.IsNullOrWhiteSpace))
        {
            problems.Add($"\"{label}\" needs at least one value.");
            return;
        }

        switch (dimension.Type)
        {
            case DimensionType.Choice when values.Count != 1:
                problems.Add($"\"{label}\" takes exactly one value.");
                return;
            case DimensionType.Language:
                foreach (var value in values.Where(x => _languages.Match(x) is null))
                {
                    problems.Add($"\"{value}\" is not one of the configured languages.");
                }

                return;
            case DimensionType.Device:
                var allowed = _options.Senders.DevicesFor(sender.Kind);
                foreach (var value in values)
                {
                    if (!Enum.TryParse<PushDeviceKind>(value, ignoreCase: true, out var kind) || !Enum.IsDefined(kind) || int.TryParse(value, out _))
                    {
                        problems.Add($"\"{value}\" is not a device kind (use Android, Ios or Browser).");
                    }
                    else if (!allowed.Contains(kind))
                    {
                        problems.Add($"{sender.Kind} campaigns don't reach {kind} devices.");
                    }
                }

                return;
        }

        IEnumerable<string>? known = dimension.Options.Count > 0
            ? dimension.Options
            : dimension.OptionsSource == DimensionOptions.Sources.IndianStates
                ? IndianStates.All.Select(x => x.Code)
                : null;
        if (known is null)
        {
            return;
        }

        var knownSet = known.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var value in values.Where(x => !knownSet.Contains(x.Trim())))
        {
            problems.Add($"\"{value}\" is not one of the values of \"{label}\".");
        }
    }

    private static bool MatchesDays(string? fact, AudienceCondition condition, DateTimeOffset now)
    {
        var cutoff = now.AddDays(-condition.Days!.Value);
        var within = TryParseDate(fact, out var date) && date >= cutoff && date <= now;
        return condition.Comparison == DaysComparison.WithinLast ? within : !within;
    }

    private static bool TryParseDate(string? text, out DateTimeOffset date)
    {
        if (DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out date))
        {
            return true;
        }

        if (DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            date = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);
            return true;
        }

        return false;
    }

    /// <summary>
    /// The text as typed must fit, and so must the text a person without the facts gets (each word replaced with its
    /// fallback for the language). A person's own facts can make it longer: the messages then use the fallbacks, so
    /// what is sent always fits (<see cref="CampaignMessages"/>).
    /// </summary>
    private static void CheckText(List<string> problems, string language, string what, string? text, int max, Personaliser personaliser)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            problems.Add($"The {what} in \"{language}\" is empty.");
        }
        else if (Personaliser.Length(text) > max)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"The {what} in \"{language}\" is longer than {max} characters."));
        }
        else if (personaliser.Render(text, facts: null, language) is var filled && Personaliser.Length(filled) > max)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"The {what} in \"{language}\" is longer than {max} characters once the personalisation words are filled in (\"{filled}\")."));
        }
    }

    /// <summary>True for keys the picture store may give: 1–200 of letters, digits and <c>/ _ - .</c>, no "..".</summary>
    public static bool IsImageKey(string key) =>
        key.Length is > 0 and <= 200
        && !key.Contains("..", StringComparison.Ordinal)
        && !key.StartsWith('/')
        && key.All(x => char.IsAsciiLetterOrDigit(x) || x is '/' or '_' or '-' or '.');

    /// <summary>Words in braces that are not configured personalisation words.</summary>
    private IEnumerable<string> UnknownWords(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            yield break;
        }

        foreach (System.Text.RegularExpressions.Match match in Personaliser.Words().Matches(text))
        {
            var word = match.Groups[1].Value;
            if (!_options.EffectivePersonalisation.Any(x => string.Equals(x.Token, word, StringComparison.OrdinalIgnoreCase)))
            {
                yield return word;
            }
        }
    }

    private string? LinkProblem(string link)
    {
        if (FindLink(link) is not null)
        {
            return null;
        }

        if (Uri.TryCreate(link, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && !link.Any(char.IsWhiteSpace))
        {
            return null;
        }

        var keys = _options.Links.Count == 0 ? "none are configured" : string.Join(", ", _options.Links.Select(x => x.Key));
        return $"must be one of the configured links ({keys}) or an https address.";
    }
}

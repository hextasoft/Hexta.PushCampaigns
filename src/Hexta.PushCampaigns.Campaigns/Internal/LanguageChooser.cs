namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>
/// Picks the language a person gets a campaign in: the first of the candidates (the person's choice, what the
/// application knows, the device's language) that matches a configured language, else the default.
/// </summary>
internal sealed class LanguageChooser
{
    private readonly IReadOnlyList<LanguageOptions> _languages;

    public LanguageChooser(CampaignOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _languages = options.EffectiveLanguages;
        Default = Match(options.DefaultLanguage) ?? options.DefaultLanguage;
    }

    /// <summary>The default language, as configured.</summary>
    public string Default { get; }

    /// <summary>The configured codes.</summary>
    public IEnumerable<string> Codes => _languages.Select(x => x.Code);

    /// <summary>The configured code a language matches ("ta-IN" matches "ta"), or null.</summary>
    public string? Match(string? language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return null;
        }

        // BCP 47 lookup: the exact tag, then shorter forms of it ("zh-Hans-CN" → "zh-Hans" → "zh"), ignoring case.
        // Device languages sometimes come with '_' ("ta_IN").
        var candidate = language.Trim().Replace('_', '-');
        while (candidate.Length > 0)
        {
            foreach (var configured in _languages)
            {
                if (string.Equals(configured.Code, candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return configured.Code;
                }
            }

            var separator = candidate.LastIndexOf('-');
            candidate = separator > 0 ? candidate[..separator] : string.Empty;
        }

        return null;
    }

    /// <summary>The first candidate that matches a configured language, else the default.</summary>
    public string Choose(string? personChoice, string? known, string? device) =>
        Match(personChoice) ?? Match(known) ?? Match(device) ?? Default;

    /// <summary>The campaign's text in a language, falling back to the default language's text.</summary>
    public CampaignContent ContentFor(IReadOnlyList<CampaignContent> contents, string language) =>
        contents.FirstOrDefault(x => string.Equals(x.Language, language, StringComparison.OrdinalIgnoreCase))
        ?? contents.FirstOrDefault(x => string.Equals(x.Language, Default, StringComparison.OrdinalIgnoreCase))
        ?? contents[0];
}

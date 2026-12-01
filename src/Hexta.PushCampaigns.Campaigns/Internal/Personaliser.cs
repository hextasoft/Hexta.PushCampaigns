using System.Text.RegularExpressions;

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>
/// Replaces personalisation words such as <c>{FirstName}</c> with a recipient's facts, after their language is
/// chosen. Ported from ZippDrive's nudge template renderer: a missing fact becomes the fallback word ("there", or the
/// configured word for the language, such as "நண்பரே"), and words that are not configured are left as typed
/// (validation refuses them before a campaign can be scheduled). The rendered text is what goes into the
/// notification, so the provider's payload-size check measures it.
/// </summary>
internal sealed partial class Personaliser
{
    private readonly IReadOnlyList<PersonalisationOptions> _words;

    public Personaliser(CampaignOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _words = options.EffectivePersonalisation;
    }

    /// <summary>A word in braces: a letter, then letters or digits.</summary>
    [GeneratedRegex(@"\{([A-Za-z][A-Za-z0-9]{0,39})\}", RegexOptions.None, 250)]
    public static partial Regex Words();

    /// <summary>The text with every configured word replaced for a recipient.</summary>
    /// <param name="text">The campaign's title or body in the recipient's language.</param>
    /// <param name="facts">The recipient's facts, or null (test sends to the editor).</param>
    /// <param name="language">The language the text is in, for the fallback word.</param>
    public string Render(string text, IReadOnlyDictionary<string, string?>? facts, string? language = null)
    {
        if (string.IsNullOrEmpty(text) || !text.Contains('{', StringComparison.Ordinal))
        {
            return text;
        }

        return Words().Replace(text, match =>
        {
            var word = _words.FirstOrDefault(x => string.Equals(x.Token, match.Groups[1].Value, StringComparison.OrdinalIgnoreCase));
            if (word is null)
            {
                return match.Value;
            }

            return facts is not null && facts.TryGetValue(word.Fact, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value.Trim()
                : FallbackFor(word, language);
        });
    }

    private static string FallbackFor(PersonalisationOptions word, string? language)
    {
        if (language is not null && word.Fallbacks is { Count: > 0 } fallbacks)
        {
            // "ta-IN" → "ta" lookup, as for recipients' languages.
            var candidate = language;
            while (candidate.Length > 0)
            {
                foreach (var (key, value) in fallbacks)
                {
                    if (string.Equals(key, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        return value;
                    }
                }

                var separator = candidate.LastIndexOf('-');
                candidate = separator > 0 ? candidate[..separator] : string.Empty;
            }
        }

        return word.Fallback;
    }
}

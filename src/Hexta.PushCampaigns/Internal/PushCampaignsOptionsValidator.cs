using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Internal;

/// <summary>
/// Checks <see cref="PushCampaignsOptions"/> and that exactly one provider is registered. Runs at start-up
/// (ValidateOnStart) and on first use.
/// </summary>
internal sealed class PushCampaignsOptionsValidator(IEnumerable<ProviderRegistration> providers)
    : IValidateOptions<PushCampaignsOptions>
{
    public ValidateOptionsResult Validate(string? name, PushCampaignsOptions options)
    {
        var failures = new List<string>();

        var providerTypes = providers.Select(x => x.ProviderType).Distinct().ToList();
        if (providerTypes.Count == 0)
        {
            failures.Add("No push provider is registered. Add one after AddPushCampaigns(), for example .AddFirebase(...).");
        }
        else if (providerTypes.Count > 1)
        {
            failures.Add(
                "More than one push provider is registered (" + string.Join(", ", providerTypes.Select(x => x.Name)) +
                "). Only one provider per application is supported.");
        }

        CheckRange(failures, nameof(options.MaxConcurrency), options.MaxConcurrency, 1, 64);
        CheckRange(failures, nameof(options.ChunkSize), options.ChunkSize, 1, 10_000);
        CheckRange(failures, nameof(options.MaxDevicesPerSend), options.MaxDevicesPerSend, 1, 1_000_000);
        CheckRange(failures, nameof(options.MaxNotificationsPerBatch), options.MaxNotificationsPerBatch, 1, 100_000);
        CheckRange(failures, nameof(options.AttemptTimeout), options.AttemptTimeout, TimeSpan.FromMilliseconds(100), TimeSpan.FromMinutes(10));

        if (options.Retry is null)
        {
            failures.Add("Retry must not be null.");
        }
        else
        {
            var retry = options.Retry;
            CheckRange(failures, "Retry.MaxRetries", retry.MaxRetries, 0, 10);
            CheckRange(failures, "Retry.MaxRetryDelay", retry.MaxRetryDelay, TimeSpan.Zero, TimeSpan.FromMinutes(10));
            CheckRange(failures, "Retry.BaseDelay", retry.BaseDelay, TimeSpan.Zero, TimeSpan.FromMinutes(10));
            if (retry.BaseDelay > retry.MaxRetryDelay)
            {
                failures.Add("Retry.BaseDelay must not be longer than Retry.MaxRetryDelay.");
            }
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void CheckRange<T>(List<string> failures, string name, T value, T minimum, T maximum)
        where T : IComparable<T>
    {
        if (value.CompareTo(minimum) < 0 || value.CompareTo(maximum) > 0)
        {
            failures.Add($"PushCampaigns:{name} must be between {minimum} and {maximum} (was {value}).");
        }
    }
}

/// <summary>Records which provider type <see cref="PushCampaignsBuilder.AddProvider{TProvider}"/> registered, so the
/// options validator can count providers without creating them.</summary>
internal sealed record ProviderRegistration(Type ProviderType);

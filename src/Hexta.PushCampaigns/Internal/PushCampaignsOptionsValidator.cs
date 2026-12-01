using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Internal;

/// <summary>
/// Checks <see cref="PushCampaignsOptions"/> and the registered providers: at least one, and with several, a default
/// provider and distinct names (ADR 0015). Runs at start-up (ValidateOnStart) and on first use.
/// </summary>
/// <remarks>
/// Providers are created here only when routing is in use (several providers, or a default provider set), to read
/// their names. A provider must therefore not read <c>IOptions&lt;PushCampaignsOptions&gt;.Value</c> in its constructor.
/// </remarks>
internal sealed class PushCampaignsOptionsValidator(
    IEnumerable<ProviderRegistration> providers,
    IServiceProvider serviceProvider)
    : IValidateOptions<PushCampaignsOptions>
{
    public ValidateOptionsResult Validate(string? name, PushCampaignsOptions options)
    {
        var failures = new List<string>();

        var providerTypes = providers.Select(x => x.ProviderType).Distinct().ToList();
        var hasDefault = !string.IsNullOrWhiteSpace(options.DefaultProvider);
        if (providerTypes.Count == 0)
        {
            failures.Add("No push provider is registered. Add one after AddPushCampaigns(), for example .AddFirebase(...).");
        }
        else if (providerTypes.Count > 1 && !hasDefault)
        {
            failures.Add(
                "More than one push provider is registered (" + string.Join(", ", providerTypes.Select(x => x.Name)) +
                "). Set PushCampaigns:DefaultProvider to the provider that sends to topics, conditions and devices " +
                "that name no provider, for example \"Firebase\".");
        }
        else if (hasDefault)
        {
            CheckProviderNames(failures, options.DefaultProvider!);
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

    /// <summary>Provider names are what recipients route by, so they must be present and distinct, and include the default.</summary>
    private void CheckProviderNames(List<string> failures, string defaultProvider)
    {
        var names = serviceProvider.GetServices<IPushNotificationProvider>().Select(x => x.Name).ToList();
        if (names.Any(string.IsNullOrWhiteSpace))
        {
            failures.Add("A registered push provider has an empty name. Every provider needs a name to route recipients to it.");
            return;
        }

        var duplicates = names
            .GroupBy(x => x, StringComparer.OrdinalIgnoreCase)
            .Where(x => x.Count() > 1)
            .Select(x => x.Key)
            .ToList();
        if (duplicates.Count > 0)
        {
            failures.Add(
                "More than one push provider has the name " + string.Join(", ", duplicates.Select(x => $"\"{x}\"")) +
                ". Provider names must be different, ignoring case.");
        }

        if (!names.Contains(defaultProvider, StringComparer.OrdinalIgnoreCase))
        {
            failures.Add(
                $"PushCampaigns:DefaultProvider is \"{defaultProvider}\", but no registered push provider has that name " +
                $"(registered: {string.Join(", ", names)}).");
        }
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

/// <summary>Records a pair added by <see cref="PushCampaignsBuilder.AddProviderValidator{TProvider, TValidator}"/>, so
/// adding it twice registers it once.</summary>
internal sealed record ProviderValidatorRegistration(Type ProviderType, Type ValidatorType);

/// <summary>A validation rule that applies only to recipients sent through providers of <see cref="ProviderType"/>.</summary>
internal sealed record ProviderValidator(Type ProviderType, IPushNotificationValidator Validator);

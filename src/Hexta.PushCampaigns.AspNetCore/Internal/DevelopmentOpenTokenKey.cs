using System.Security.Cryptography;
using Hexta.PushCampaigns.Campaigns;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.AspNetCore.Internal;

/// <summary>
/// In the Development environment only, fills a missing <see cref="EndpointOptions.OpenTokenKey"/> with a random key
/// for this process and logs a warning, so a developer can run the application without setting the secret. Every other
/// environment (Production, Staging, anything else) still has to set it, and start-up fails without it.
/// </summary>
/// <remarks>
/// With a temporary key, opens and deliveries of pushes sent before a restart, or by another process, can't be reported:
/// their open tokens no longer check. The key is never logged.
/// </remarks>
internal sealed partial class DevelopmentOpenTokenKey : IPostConfigureOptions<CampaignOptions>
{
    /// <summary>One key per process, so every options instance (and every scope) checks the same tokens.</summary>
    private static readonly Lazy<string> TemporaryKey = new(() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));

    private readonly IServiceProvider _services;
    private int _warned;

    public DevelopmentOpenTokenKey(IServiceProvider services) => _services = services;

    public void PostConfigure(string? name, CampaignOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (options.Endpoints is null || !string.IsNullOrWhiteSpace(options.Endpoints.OpenTokenKey))
        {
            return;
        }

        var environment = _services.GetService<IHostEnvironment>();
        if (environment is null || !environment.IsDevelopment())
        {
            return;
        }

        options.Endpoints.OpenTokenKey = TemporaryKey.Value;
        if (Interlocked.Exchange(ref _warned, 1) == 0)
        {
            if (_services.GetService<ILoggerFactory>()?.CreateLogger("Hexta.PushCampaigns.AspNetCore") is { } logger)
            {
                Log.TemporaryKey(logger);
            }
        }
    }

    private static partial class Log
    {
        [LoggerMessage(210, LogLevel.Warning, "Push campaigns: Endpoints:OpenTokenKey is not set, so a temporary key is used for this process (Development only). Opens and deliveries of pushes sent before a restart, or by another server, can't be reported. Set the secret (at least 32 characters) before going live; other environments refuse to start without it.")]
        public static partial void TemporaryKey(ILogger logger);
    }
}

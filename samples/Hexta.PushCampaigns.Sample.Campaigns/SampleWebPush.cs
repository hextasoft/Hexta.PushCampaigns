using System.Text.Json;
using System.Text.Json.Nodes;
using Hexta.PushCampaigns.WebPush;

namespace Hexta.PushCampaigns.Sample.Campaigns;

/// <summary>
/// Browser notifications for the sample: the Web Push provider next to the default provider (logging or Firebase).
/// The VAPID keys come from configuration (user secrets or the environment variables
/// <c>PushCampaigns__WebPush__PublicKey</c> and <c>PushCampaigns__WebPush__PrivateKey</c>); without them a key pair is
/// made on the first run and kept in <see cref="KeyFileName"/> next to the project, which git ignores. Never commit
/// the private key: a browser subscription is tied to the public key, so changing keys means subscribing again.
/// </summary>
internal static class SampleWebPush
{
    /// <summary>The local file that keeps the generated key pair (ignored by git).</summary>
    public const string KeyFileName = "appsettings.WebPush.local.json";

    private const string Section = "PushCampaigns:WebPush";

    public static PushCampaignsBuilder AddSampleWebPush(this PushCampaignsBuilder push, WebApplicationBuilder builder)
    {
        var configuration = builder.Configuration;
        if (string.IsNullOrWhiteSpace(configuration[$"{Section}:PublicKey"]) || string.IsNullOrWhiteSpace(configuration[$"{Section}:PrivateKey"]))
        {
            var keyFile = Path.Combine(builder.Environment.ContentRootPath, KeyFileName);
            if (!File.Exists(keyFile))
            {
                var keys = VapidKeyPair.Generate();
                var json = new JsonObject
                {
                    ["PushCampaigns"] = new JsonObject
                    {
                        ["WebPush"] = new JsonObject { ["PublicKey"] = keys.PublicKey, ["PrivateKey"] = keys.PrivateKey },
                    },
                };
                File.WriteAllText(keyFile, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            }

            configuration.AddJsonFile(keyFile, optional: false, reloadOnChange: false);
        }

        push.AddWebPush(configuration.GetSection(WebPushProviderOptions.SectionName));
        push.AddProvider<SampleBrowserProvider>();
        return push;
    }
}

/// <summary>
/// SAMPLE ONLY. Campaigns send browsers through this provider (<c>Campaigns:Providers:Browser</c> = "SampleBrowsers").
/// Real subscriptions go to the Web Push provider; the seeded people's fake browser subscriptions (push.example.com)
/// are only counted as sent, so the reports stay readable. A real application has no such shim: it maps
/// <c>"Browser": "WebPush"</c> directly.
/// </summary>
internal sealed class SampleBrowserProvider(IServiceProvider services) : IPushNotificationProvider
{
    private const string FakeEndpoint = "https://push.example.com/";

    public string Name => "SampleBrowsers";

    public PushProviderCapabilities Capabilities => PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists;

    public int MaxDevicesPerRequest => 100;

    public async Task<IReadOnlyList<PushDelivery>> SendAsync(PushNotification notification, CancellationToken cancellationToken)
    {
        IReadOnlyList<string> tokens = notification.Target switch
        {
            DeviceListTarget list => list.Tokens,
            DeviceTarget device => [device.Token],
            _ => [],
        };

        var fakeTokens = tokens.Where(IsFake).ToList();
        var realTokens = tokens.Where(token => !IsFake(token)).ToList();
        var deliveries = fakeTokens
            .Select(token => PushDelivery.Success(token, "fake-browser-" + Guid.NewGuid().ToString("N")[..8]))
            .ToList();
        if (realTokens.Count > 0)
        {
            var webPush = services.GetServices<IPushNotificationProvider>().First(x => x.Name == "WebPush");
            deliveries.AddRange(await webPush.SendAsync(
                notification with { Target = PushTarget.Devices(realTokens) },
                cancellationToken).ConfigureAwait(false));
        }

        return deliveries;
    }

    // SampleData writes the fake subscriptions as {"endpoint":"https://push.example.com/fake-…",…}.
    private static bool IsFake(string token) =>
        token.StartsWith("{\"endpoint\":\"" + FakeEndpoint, StringComparison.Ordinal);
}

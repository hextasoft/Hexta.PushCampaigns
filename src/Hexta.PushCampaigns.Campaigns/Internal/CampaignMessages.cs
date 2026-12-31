namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>One notification of a campaign: one recipient's devices of one kind, in one language.</summary>
internal sealed record CampaignMessage(string RecipientId, IReadOnlyList<PlannedDevice> Devices, PushNotification Notification);

/// <summary>
/// Turns a campaign and its recipients into notifications. Each recipient gets their own (the open token names them),
/// and their devices are split by kind, because each kind is sent differently:
/// <list type="bullet">
/// <item>Android: data only (the app builds the notification from the data keys), high priority, collapse key = the
/// campaign id.</item>
/// <item>iPhone: title, body and picture as the alert, the same data keys, and mutable-content on every push
/// (the notification service extension adds the picture and reports delivery).</item>
/// <item>Browser: title, body and picture, and the same data keys for the service worker.</item>
/// </list>
/// Per-recipient notifications cost no extra requests with Firebase, whose multicast is one request per token anyway.
/// </summary>
internal sealed class CampaignMessages
{
    private readonly CampaignOptions _options;
    private readonly LanguageChooser _languages;
    private readonly OpenTokens _tokens;
    private readonly Personaliser _personaliser;

    public CampaignMessages(CampaignOptions options, LanguageChooser languages, OpenTokens tokens)
    {
        _options = options;
        _languages = languages;
        _tokens = tokens;
        _personaliser = new Personaliser(options);
    }

    /// <summary>
    /// The notifications for some recipients. The campaign's picture keys must already be resolved to addresses
    /// (<see cref="PushCampaignDispatcher"/> asks the picture store once per run).
    /// </summary>
    public IEnumerable<CampaignMessage> Build(PushCampaign campaign, IEnumerable<PlannedRecipient> recipients, DateTimeOffset now, bool isTest = false)
    {
        var fallback = _languages.ContentFor(campaign.Contents, _languages.Default);
        foreach (var recipient in recipients)
        {
            var openToken = isTest ? null : _tokens.Create(campaign.Id, recipient.RecipientId, now);
            var groups = recipient.Devices.GroupBy(
                x => (x.Device.Kind, Language: _languages.ContentFor(campaign.Contents, x.Language).Language));
            foreach (var group in groups)
            {
                // Each language may have its own light and dark pictures: dark falls back to light and light to dark,
                // and a language with neither uses the default language's.
                var content = _languages.ContentFor(campaign.Contents, group.Key.Language);
                var light = content.ImageUrl ?? content.DarkImageUrl;
                var dark = content.DarkImageUrl ?? content.ImageUrl;
                if (light is null)
                {
                    light = fallback.ImageUrl ?? fallback.DarkImageUrl;
                    dark = fallback.DarkImageUrl ?? fallback.ImageUrl;
                }

                content = content with
                {
                    // The limits hold for the text people get, so a long name falls back to the fallback word.
                    Title = _personaliser.RenderWithin(content.Title, recipient.Facts, content.Language, _options.Text?.TitleMax ?? 0),
                    Body = _personaliser.RenderWithin(content.Body, recipient.Facts, content.Language, _options.Text?.BodyMax ?? 0),
                    ImageUrl = light,
                    DarkImageUrl = dark,
                };

                var devices = group.ToList();
                yield return new CampaignMessage(
                    recipient.RecipientId,
                    devices,
                    Create(campaign.Id, content, group.Key.Kind, devices.Select(x => x.Device.Token).ToList(), openToken, isTest));
            }
        }
    }

    /// <summary>
    /// Where a browser tap goes: an https address as it is; a link key's path on <see cref="CampaignOptions.LinkBaseUrl"/>,
    /// or the path alone without one; null for a key that is no longer configured.
    /// </summary>
    internal string? BrowserUrl(string link)
    {
        if (link.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return link;
        }

        var path = _options.Links?.FirstOrDefault(x => string.Equals(x?.Key, link, StringComparison.Ordinal))?.Path;
        if (string.IsNullOrWhiteSpace(path))
        {
            // Content may also link to a path directly.
            path = link.StartsWith('/') ? link : null;
        }

        if (path is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(_options.LinkBaseUrl))
        {
            return path;
        }

        return _options.LinkBaseUrl.Trim().TrimEnd('/') + (path.StartsWith('/') ? path : "/" + path);
    }

    private PushNotification Create(Guid campaignId, CampaignContent content, PushDeviceKind kind, IReadOnlyList<string> tokens, string? openToken, bool isTest)
    {
        var id = campaignId.ToString("D");
        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CampaignDataKeys.CampaignId] = id,
            [CampaignDataKeys.Title] = content.Title,
            [CampaignDataKeys.Body] = content.Body,
            [CampaignDataKeys.Channel] = _options.Channel.AndroidChannelId,
        };
        if (content.ImageUrl is { } image)
        {
            data[CampaignDataKeys.Image] = image.AbsoluteUri;

            // Only a dark picture of its own: apps fall back to "image", and signed addresses can be over 1,000 bytes
            // of the 4 KB a push may have.
            if (content.DarkImageUrl is { } dark && dark != image)
            {
                data[CampaignDataKeys.ImageDark] = dark.AbsoluteUri;
            }
        }

        // Phones get the link key or https address in the data. Browsers get the page itself in "url", so the service
        // worker opens it without its own list of keys; when the page is a full https address it is also the
        // notification's Link, which Angular's service worker and Firebase open on a tap (and the providers put it
        // in "link" too).
        Uri? browserLink = null;
        if (!string.IsNullOrEmpty(content.Link))
        {
            if (kind == PushDeviceKind.Browser && BrowserUrl(content.Link) is { } url)
            {
                data[CampaignDataKeys.Url] = url;
                if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(url, UriKind.Absolute, out var page))
                {
                    browserLink = page;
                }
            }

            if (browserLink is null)
            {
                data[CampaignDataKeys.Link] = content.Link;
            }
        }

        if (openToken is not null)
        {
            data[CampaignDataKeys.OpenToken] = openToken;
        }

        if (isTest)
        {
            data[CampaignDataKeys.Test] = "1";
        }

        var notification = kind switch
        {
            PushDeviceKind.Android => PushNotification.ToDevices(tokens) with
            {
                Data = data,
                Priority = PushPriority.High,
                CollapseKey = id,
            },
            PushDeviceKind.Ios => PushNotification.ToDevices(tokens, content.Title, content.Body) with
            {
                ImageUrl = content.ImageUrl,
                Data = data,

                // iOS plays no sound unless the push names one, so campaign pushes use the phone's default sound
                // (Android plays its channel's sound on its own).
                Sound = "default",

                // Every iPhone push lets the app's notification service extension run: it adds the picture and
                // reports delivery. content-available stays off (no silent background wake-up).
                Apple = new ApplePushOptions { MutableContent = true },
            },
            _ => PushNotification.ToDevices(tokens, content.Title, content.Body) with
            {
                ImageUrl = content.ImageUrl,
                Data = data,
                Link = browserLink,
            },
        };

        // Each kind of device can go through its own provider (Firebase for phones, Web Push for browsers; ADR 0015).
        if (_options.Providers?.TryGetValue(kind, out var provider) == true)
        {
            notification = notification with
            {
                Target = PushTarget.RoutedDevices(tokens.Select(token => new DeviceToken(token, provider))),
            };
        }

        return notification;
    }
}

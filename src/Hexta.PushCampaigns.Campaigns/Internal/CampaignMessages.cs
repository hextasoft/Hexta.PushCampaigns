namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>One notification of a campaign: one recipient's devices of one kind, in one language.</summary>
internal sealed record CampaignMessage(string RecipientId, IReadOnlyList<PlannedDevice> Devices, PushNotification Notification);

/// <summary>
/// Turns a campaign and its recipients into notifications. Each recipient gets their own (the open token names them),
/// and their devices are split by kind, because each kind is sent differently:
/// <list type="bullet">
/// <item>Android: data only (the app builds the notification from the data keys), high priority, collapse key = the
/// campaign id.</item>
/// <item>iPhone: title, body and picture as the alert, the same data keys, mutable-content when there is a picture
/// (the notification service extension adds it).</item>
/// <item>Browser: title, body and picture, and the same data keys for the service worker.</item>
/// </list>
/// Per-recipient notifications cost no extra requests with Firebase, whose multicast is one request per token anyway.
/// </summary>
internal sealed class CampaignMessages
{
    private readonly CampaignOptions _options;
    private readonly LanguageChooser _languages;
    private readonly OpenTokens _tokens;

    public CampaignMessages(CampaignOptions options, LanguageChooser languages, OpenTokens tokens)
    {
        _options = options;
        _languages = languages;
        _tokens = tokens;
    }

    public IEnumerable<CampaignMessage> Build(PushCampaign campaign, IEnumerable<PlannedRecipient> recipients, DateTimeOffset now, bool isTest = false)
    {
        foreach (var recipient in recipients)
        {
            var openToken = isTest ? null : _tokens.Create(campaign.Id, recipient.RecipientId, now);
            var groups = recipient.Devices.GroupBy(
                x => (x.Device.Kind, Language: _languages.ContentFor(campaign.Contents, x.Language).Language));
            foreach (var group in groups)
            {
                var content = _languages.ContentFor(campaign.Contents, group.Key.Language);
                var devices = group.ToList();
                yield return new CampaignMessage(
                    recipient.RecipientId,
                    devices,
                    Create(campaign.Id, content, group.Key.Kind, devices.Select(x => x.Device.Token), openToken, isTest));
            }
        }
    }

    private PushNotification Create(Guid campaignId, CampaignContent content, PushDeviceKind kind, IEnumerable<string> tokens, string? openToken, bool isTest)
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
        }

        // A link key or an https address, always in the data: PushNotification.Link is left empty.
        if (!string.IsNullOrEmpty(content.Link))
        {
            data[CampaignDataKeys.Link] = content.Link;
        }

        if (openToken is not null)
        {
            data[CampaignDataKeys.OpenToken] = openToken;
        }

        if (isTest)
        {
            data[CampaignDataKeys.Test] = "1";
        }

        return kind switch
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

                // iPhones show a picture only when a notification service extension may change the message.
                Apple = content.ImageUrl is null ? null : new ApplePushOptions { MutableContent = true },
            },
            _ => PushNotification.ToDevices(tokens, content.Title, content.Body) with
            {
                ImageUrl = content.ImageUrl,
                Data = data,
            },
        };
    }
}

namespace Hexta.PushCampaigns.Campaigns.Internal;

/// <summary>Turns a campaign and its devices into notifications: one per language, in chunks of device tokens.</summary>
internal sealed class CampaignMessages
{
    private readonly CampaignOptions _options;
    private readonly LanguageChooser _languages;

    public CampaignMessages(CampaignOptions options, LanguageChooser languages)
    {
        _options = options;
        _languages = languages;
    }

    public IEnumerable<(IReadOnlyList<PlannedDevice> Devices, PushNotification Notification)> Build(
        PushCampaign campaign,
        IEnumerable<PlannedDevice> devices,
        bool isTest = false)
    {
        var byContent = devices
            .GroupBy(x => _languages.ContentFor(campaign.Contents, x.Language).Language, StringComparer.OrdinalIgnoreCase);
        foreach (var group in byContent)
        {
            var content = _languages.ContentFor(campaign.Contents, group.Key);
            foreach (var chunk in group.Chunk(_options.SendChunkSize))
            {
                yield return (chunk, Create(campaign.Id, content, chunk.Select(x => x.Device.Token), isTest));
            }
        }
    }

    private PushNotification Create(Guid campaignId, CampaignContent content, IEnumerable<string> tokens, bool isTest)
    {
        var data = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [CampaignDataKeys.CampaignId] = campaignId.ToString("D"),
        };
        if (isTest)
        {
            data[CampaignDataKeys.Test] = "1";
        }

        Uri? link = null;
        if (content.Link is { } target)
        {
            if (target.StartsWith('/'))
            {
                data[CampaignDataKeys.Path] = target;
            }
            else
            {
                link = new Uri(target, UriKind.Absolute);
            }
        }

        return PushNotification.ToDevices(tokens, content.Title, content.Body) with
        {
            ImageUrl = content.ImageUrl,
            Link = link,
            Data = data,
            Android = new AndroidPushOptions { ChannelId = _options.Channel.AndroidChannelId },

            // iPhones show a picture only when a notification service extension may change the message.
            Apple = content.ImageUrl is null ? null : new ApplePushOptions { MutableContent = true },
        };
    }
}

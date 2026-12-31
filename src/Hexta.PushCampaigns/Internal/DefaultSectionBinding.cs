using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Internal;

/// <summary>
/// Marks that the application gave the options' configuration section itself
/// (<c>AddPushCampaigns(configuration)</c>), so the default "PushCampaigns" section is not read as well.
/// </summary>
internal sealed class ExplicitPushCampaignsSection;

/// <summary>
/// Reads the "PushCampaigns" section of the application's configuration, when there is one, for
/// <c>AddPushCampaigns()</c> and <c>AddPushCampaigns(configure)</c>. Without this, settings such as
/// PushCampaigns:DefaultProvider in appsettings.json were ignored unless the section was passed in. Code given to
/// <c>AddPushCampaigns(configure)</c> runs after it and wins.
/// </summary>
internal sealed class DefaultSectionBinding : IConfigureOptions<PushCampaignsOptions>
{
    private readonly IConfiguration? _configuration;
    private readonly bool _explicitSection;

    public DefaultSectionBinding(IEnumerable<ExplicitPushCampaignsSection> explicitSections, IConfiguration? configuration = null)
    {
        _configuration = configuration;
        _explicitSection = explicitSections.Any();
    }

    public void Configure(PushCampaignsOptions options)
    {
        if (_explicitSection || _configuration is null)
        {
            return;
        }

        var section = _configuration.GetSection(PushCampaignsOptions.SectionName);
        if (section.Exists())
        {
            section.Bind(options);
        }
    }
}

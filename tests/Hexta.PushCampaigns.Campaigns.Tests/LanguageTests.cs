using Hexta.PushCampaigns.Campaigns.Internal;
using static Hexta.PushCampaigns.Campaigns.Tests.Harness;

namespace Hexta.PushCampaigns.Campaigns.Tests;

public sealed class LanguageTests
{
    private static LanguageChooser Chooser() => new(TestOptions());

    [Theory]
    [InlineData("ta", "hi", "en", "ta")]
    [InlineData(null, "hi", "ta", "hi")]
    [InlineData(null, null, "ta-IN", "ta")]
    [InlineData(null, null, "TA_in", "ta")]
    [InlineData("fr", "de", "ja", "en")]
    [InlineData(null, null, null, "en")]
    [InlineData("mr", null, "hi-IN", "hi")]
    public void Person_then_known_then_device_then_default(string? person, string? known, string? device, string expected) =>
        Assert.Equal(expected, Chooser().Choose(person, known, device));

    [Fact]
    public void Content_falls_back_to_the_default_language()
    {
        var contents = Text("en", "ta");
        Assert.Equal("ta", Chooser().ContentFor(contents, "ta").Language);
        Assert.Equal("en", Chooser().ContentFor(contents, "hi").Language);
    }

    [Fact]
    public async Task Each_person_gets_their_language_and_missing_text_falls_back()
    {
        var harness = new Harness();
        await harness.AddAsync("tamil", preferredLanguage: "ta", deviceLanguage: "en");
        await harness.AddAsync("hindi", language: "hi");
        await harness.AddAsync("english", deviceLanguage: "en-GB");

        await harness.ScheduleNowAsync(Platform, contents: Text("en", "ta"));
        await harness.Dispatcher.DispatchDueAsync(Ct);

        var byTitle = harness.Push.Sent.GroupBy(x => x.Data[CampaignDataKeys.Title]).ToDictionary(x => x.Key, x => x.SelectMany(FakePushService.Tokens0).ToList());
        Assert.Equal(["tamil-Android-0"], byTitle["Title ta"]);
        Assert.Equal(["english-Android-0", "hindi-Android-0"], byTitle["Title en"].Order());
        Assert.Equal(3, harness.Push.Sent.Count);
    }

    [Fact]
    public async Task Each_device_follows_its_own_language_when_the_person_chose_none()
    {
        var harness = new Harness();
        await harness.AddAsync("u1", devices: []);
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u1", "phone", PushDeviceKind.Android, "hi-IN", Ct);
        await harness.Registry.RegisterDeviceAsync(AudienceScope.Users, "u1", "laptop", PushDeviceKind.Browser, "en-US", Ct);

        await harness.ScheduleNowAsync(Platform, contents: Text("en", "hi"));
        await harness.Dispatcher.DispatchDueAsync(Ct);

        Assert.Equal(["phone"], FakePushService.Tokens0(harness.Push.Sent.Single(x => x.Data[CampaignDataKeys.Title] == "Title hi")));
        Assert.Equal(["laptop"], FakePushService.Tokens0(harness.Push.Sent.Single(x => x.Data[CampaignDataKeys.Title] == "Title en")));
    }

    [Fact]
    public async Task Preference_language_is_stored_as_the_configured_code()
    {
        var harness = new Harness();
        await harness.Registry.SetPreferenceAsync(new PushPreference(AudienceScope.Users, "u1", true, "ta-IN"), Ct);
        Assert.Equal("ta", (await harness.Registry.GetPreferenceAsync(AudienceScope.Users, "u1", Ct))!.Language);

        await Assert.ThrowsAsync<CampaignValidationException>(() =>
            harness.Registry.SetPreferenceAsync(new PushPreference(AudienceScope.Users, "u1", true, "fr"), Ct));
    }
}

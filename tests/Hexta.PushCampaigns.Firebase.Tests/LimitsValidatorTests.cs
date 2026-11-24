using Hexta.PushCampaigns.Firebase.Internal;

namespace Hexta.PushCampaigns.Firebase.Tests;

public sealed class LimitsValidatorTests
{
    private static readonly FirebaseLimitsValidator Validator = new();

    [Theory]
    [InlineData("offers")]
    [InlineData("offers-tamil_2026.v1~x%20")]
    [InlineData("/topics/offers")]
    public void Valid_topic_names_pass(string topic)
    {
        Assert.Null(Validator.Validate(PushNotification.ToTopic(topic, "Hi")));
    }

    [Theory]
    [InlineData("offers/tamil")]
    [InlineData("offers#1")]
    [InlineData("/topics/")]
    [InlineData("ofertas-ñ")]
    public void Topic_names_firebase_refuses_are_rejected(string topic)
    {
        var error = Validator.Validate(PushNotification.ToTopic(topic, "Hi"));

        Assert.Equal(PushErrorCategory.InvalidRequest, error!.Category);
        Assert.Contains("topic names", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("from")]
    [InlineData("message_type")]
    [InlineData("google.c.a.e")]
    [InlineData("gcm.notification.title")]
    [InlineData("GCM.x")]
    public void Reserved_data_keys_are_rejected(string key)
    {
        var error = Validator.Validate(PushNotification.ToDevice("token", "Hi") with { Data = new Dictionary<string, string> { [key] = "x" } });

        Assert.Contains("reserves the data keys", error!.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("fromCity")]
    [InlineData("googleId")]
    [InlineData("link")]
    public void Ordinary_keys_that_only_look_similar_pass(string key)
    {
        Assert.Null(Validator.Validate(PushNotification.ToDevice("token", "Hi") with { Data = new Dictionary<string, string> { [key] = "x" } }));
    }

    [Fact]
    public void Time_to_live_over_four_weeks_is_rejected()
    {
        Assert.Null(Validator.Validate(PushNotification.ToDevice("token", "Hi") with { TimeToLive = TimeSpan.FromDays(28) }));
        Assert.Contains("4 weeks", Validator.Validate(PushNotification.ToDevice("token", "Hi") with { TimeToLive = TimeSpan.FromDays(29) })!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Collapse_key_over_64_bytes_is_rejected()
    {
        Assert.Null(Validator.Validate(PushNotification.ToDevice("token", "Hi") with { CollapseKey = new string('k', 64) }));
        Assert.Contains("64 bytes", Validator.Validate(PushNotification.ToDevice("token", "Hi") with { CollapseKey = new string('ப', 22) })!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Payload_limit_is_4096_bytes_for_devices_and_2048_for_topics()
    {
        var body3000 = new string('a', 3000);

        Assert.Null(Validator.Validate(PushNotification.ToDevice("token", "Hi", body3000)));
        Assert.Contains("2048 bytes", Validator.Validate(PushNotification.ToTopic("news", "Hi", body3000))!.Message, StringComparison.Ordinal);
        Assert.Contains("2048 bytes", Validator.Validate(PushNotification.ToCondition("'news' in topics", "Hi", body3000))!.Message, StringComparison.Ordinal);
        Assert.Contains("4096 bytes", Validator.Validate(PushNotification.ToDevice("token", "Hi", new string('a', 4095)))!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Payload_size_counts_utf8_bytes_of_text_data_image_and_link()
    {
        var notification = PushNotification.ToDevice("token", "வணக்கம்", "Hi") with
        {
            ImageUrl = new Uri("https://x.io/a.png"),
            Link = new Uri("myapp://o/1"),
            Data = new Dictionary<string, string> { ["id"] = "42" },
        };

        var expected = System.Text.Encoding.UTF8.GetByteCount("வணக்கம்") + 2 + "https://x.io/a.png".Length + 4 + 4 + "myapp://o/1".Length;

        Assert.Equal(expected, FirebaseLimitsValidator.PayloadBytes(notification));
    }
}

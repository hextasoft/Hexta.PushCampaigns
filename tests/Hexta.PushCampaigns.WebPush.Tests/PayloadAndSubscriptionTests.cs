using System.Text;
using System.Text.Json;
using Hexta.PushCampaigns.WebPush.Internal;

namespace Hexta.PushCampaigns.WebPush.Tests;

public sealed class PayloadAndSubscriptionTests
{
    private const string Token = """{"endpoint":"https://fcm.googleapis.com/fcm/send/abc","keys":{"p256dh":"BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4","auth":"BTBZMqHH6r4Tts7J_aSIgg"}}""";

    private static JsonElement Json(PushNotification notification) =>
        JsonDocument.Parse(WebPushPayload.Build(notification)).RootElement;

    [Fact]
    public void Visible_notification_is_what_angulars_service_worker_shows()
    {
        var notification = PushNotification.ToDevice(Token, "Order ready", "Your order #1042 is packed") with
        {
            ImageUrl = new Uri("https://cdn.example.com/order.jpg"),
            Link = new Uri("https://shop.example.com/orders/1042"),
            CollapseKey = "order-1042",
            Data = new Dictionary<string, string> { ["orderId"] = "1042" },
            Web = new WebPushOptions
            {
                Icon = new Uri("https://cdn.example.com/icon.png"),
                Badge = new Uri("https://cdn.example.com/badge.png"),
                RequireInteraction = true,
            },
        };

        var root = Json(notification);

        var shown = root.GetProperty("notification");
        Assert.Equal("Order ready", shown.GetProperty("title").GetString());
        Assert.Equal("Your order #1042 is packed", shown.GetProperty("body").GetString());
        Assert.Equal("https://cdn.example.com/order.jpg", shown.GetProperty("image").GetString());
        Assert.Equal("https://cdn.example.com/icon.png", shown.GetProperty("icon").GetString());
        Assert.Equal("https://cdn.example.com/badge.png", shown.GetProperty("badge").GetString());
        Assert.Equal("order-1042", shown.GetProperty("tag").GetString());
        Assert.True(shown.GetProperty("requireInteraction").GetBoolean());

        var data = shown.GetProperty("data");
        Assert.Equal("1042", data.GetProperty("orderId").GetString());
        Assert.Equal("https://shop.example.com/orders/1042", data.GetProperty("link").GetString());
        var tap = data.GetProperty("onActionClick").GetProperty("default");
        Assert.Equal("navigateLastFocusedOrOpen", tap.GetProperty("operation").GetString());
        Assert.Equal("https://shop.example.com/orders/1042", tap.GetProperty("url").GetString());
        Assert.False(root.TryGetProperty("data", out _));
    }

    [Fact]
    public void Minimal_notification_has_only_what_was_set()
    {
        var payload = Encoding.UTF8.GetString(WebPushPayload.Build(PushNotification.ToDevice(Token, "Hi")));

        Assert.Equal("""{"notification":{"title":"Hi"}}""", payload);
    }

    [Fact]
    public void Data_only_notification_has_no_notification_member()
    {
        var notification = PushNotification.ToDevice(Token) with
        {
            Data = new Dictionary<string, string> { ["type"] = "sync" },
        };

        var payload = Encoding.UTF8.GetString(WebPushPayload.Build(notification));

        Assert.Equal("""{"data":{"type":"sync"}}""", payload);
    }

    [Fact]
    public void Indian_language_text_is_written_as_utf8_not_escaped()
    {
        var payload = WebPushPayload.Build(PushNotification.ToDevice(Token, "இன்று புதிய மாம்பழம்", "आज ताज़े आम"));

        var text = Encoding.UTF8.GetString(payload);
        Assert.Contains("இன்று புதிய மாம்பழம்", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\\u", text, StringComparison.Ordinal);
    }

    [Fact]
    public void Limits_validator_measures_the_real_payload()
    {
        var validator = new WebPushLimitsValidator();
        var fixedPart = WebPushPayload.Build(PushNotification.ToDevice(Token, string.Empty)).Length;
        var fits = PushNotification.ToDevice(Token, new string('a', WebPushEncryptor.MaxPlaintextLength - fixedPart));
        var tooBig = fits with { Title = fits.Title + "a" };

        Assert.Equal(WebPushEncryptor.MaxPlaintextLength, WebPushPayload.Build(fits).Length);
        Assert.Null(validator.Validate(fits));
        var error = validator.Validate(tooBig);
        Assert.Equal(PushErrorCategory.InvalidRequest, error?.Category);
        Assert.Contains("3993", error!.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("https://shop.example.com/orders/1", true)]
    [InlineData("http://localhost:5080/orders/1", true)]
    [InlineData("http://shop.example.com/orders/1", false)]
    [InlineData("myapp://orders/1", false)]
    public void Links_must_be_web_addresses(string link, bool valid)
    {
        var error = new WebPushLimitsValidator().Validate(PushNotification.ToDevice(Token, "Hi") with { Link = new Uri(link) });

        Assert.Equal(valid, error is null);
    }

    [Fact]
    public void The_tap_action_data_key_is_reserved()
    {
        var notification = PushNotification.ToDevice(Token, "Hi") with
        {
            Data = new Dictionary<string, string> { ["onActionClick"] = "x" },
        };

        Assert.Equal(PushErrorCategory.InvalidRequest, new WebPushLimitsValidator().Validate(notification)?.Category);
    }

    [Fact]
    public void Subscription_token_round_trips_and_matches_the_browser_json()
    {
        var subscription = WebPushSubscription.Parse(Token);

        Assert.Equal(new Uri("https://fcm.googleapis.com/fcm/send/abc"), subscription.Endpoint);
        Assert.Equal(Token, subscription.ToToken());
        Assert.Equal(subscription, WebPushSubscription.Parse(subscription.ToToken()));
        Assert.Equal("WebPushSubscription", subscription.ToString());
    }

    [Fact]
    public void Every_spelling_of_one_subscription_gives_the_same_canonical_token()
    {
        const string Keys = "\"keys\":{\"p256dh\":\"BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4\",\"auth\":\"BTBZMqHH6r4Tts7J_aSIgg\"}";
        const string Canonical = "{\"endpoint\":\"https://web.push.apple.com/QAbc\"," + Keys + "}";
        string[] spellings =
        [
            "{\"endpoint\":\"https://Web.Push.Apple.com:443/QAbc\",\"expirationTime\":null," + Keys + "}",
            " {\"keys\":{\"auth\":\"BTBZMqHH6r4Tts7J_aSIgg\",\"p256dh\":\"BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4\"},\"endpoint\":\"https://web.push.apple.com/QAbc\"} ",
            Canonical,
        ];

        foreach (var spelling in spellings)
        {
            Assert.Equal(Canonical, PushDeviceTokens.Normalize(spelling));
            Assert.Equal(Canonical, WebPushSubscription.Parse(spelling.Trim()).ToToken());
        }

        Assert.Equal(Canonical, new WebPushSubscription(new Uri("https://WEB.push.apple.com:443/QAbc"), " BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4", "BTBZMqHH6r4Tts7J_aSIgg ").ToToken());
        Assert.Equal(Canonical, PushDeviceTokens.TryBrowser("https://web.push.apple.com/QAbc", "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4", "BTBZMqHH6r4Tts7J_aSIgg"));
        Assert.Null(PushDeviceTokens.TryBrowser("http://web.push.apple.com/QAbc", "k", "a"));
        Assert.Equal("fcm-token", PushDeviceTokens.Normalize(" fcm-token "));
    }

    [Fact]
    public void Browser_json_with_expiration_time_is_accepted()
    {
        const string fromBrowser = """{"endpoint":"https://web.push.apple.com/QAbc","expirationTime":null,"keys":{"p256dh":"BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4","auth":"BTBZMqHH6r4Tts7J_aSIgg"}}""";

        Assert.True(WebPushSubscription.TryParse(fromBrowser, out var subscription));
        Assert.Equal("web.push.apple.com", subscription.Endpoint.Host);
    }

    [Theory]
    [InlineData("")]
    [InlineData("fcm-registration-token")]
    [InlineData("{not json")]
    [InlineData("""{"endpoint":"https://fcm.googleapis.com/x"}""")]
    [InlineData("""{"endpoint":"http://fcm.googleapis.com/x","keys":{"p256dh":"BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4","auth":"BTBZMqHH6r4Tts7J_aSIgg"}}""")]
    [InlineData("""{"endpoint":"https://fcm.googleapis.com/x","keys":{"p256dh":"AAAA","auth":"BTBZMqHH6r4Tts7J_aSIgg"}}""")]
    [InlineData("""{"endpoint":"https://fcm.googleapis.com/x","keys":{"p256dh":"BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4","auth":"BTBZ"}}""")]
    [InlineData("""{"endpoint":42,"keys":{}}""")]
    public void Invalid_tokens_do_not_parse(string token)
    {
        Assert.False(WebPushSubscription.TryParse(token, out _));
        var error = Assert.Throws<FormatException>(() => WebPushSubscription.Parse(token));
        if (token.Length > 0)
        {
            Assert.DoesNotContain(token, error.Message, StringComparison.Ordinal);
        }
    }
}

using FirebaseAdmin.Messaging;
using Hexta.PushCampaigns.Firebase.Internal;

namespace Hexta.PushCampaigns.Firebase.Tests;

public sealed class MessageMappingTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Device_message_carries_token_notification_and_data()
    {
        var notification = PushNotification.ToDevice("token-a", "Order ready", "Your order #1042 is packed") with
        {
            ImageUrl = new Uri("https://cdn.example.com/order.png"),
            Data = new Dictionary<string, string> { ["orderId"] = "1042" },
        };

        var message = FirebaseMessageMapper.ToMessage(notification, Now);

        Assert.Equal("token-a", FakeFirebaseClient.TokenOf(message));
        Assert.Null(message.Topic);
        Assert.Equal("Order ready", message.Notification.Title);
        Assert.Equal("Your order #1042 is packed", message.Notification.Body);
        Assert.Equal("https://cdn.example.com/order.png", message.Notification.ImageUrl);
        Assert.Equal("1042", message.Data["orderId"]);
        Assert.True(message.Apns.Aps.MutableContent); // needed for the image on iPhones
        Assert.Null(message.Android);
        Assert.Null(message.Webpush);
    }

    [Fact]
    public void Topic_and_condition_messages_set_the_right_field()
    {
        var topic = FirebaseMessageMapper.ToMessage(PushNotification.ToTopic("offers", "Hi"), Now);
        var condition = FirebaseMessageMapper.ToMessage(PushNotification.ToCondition("'offers' in topics", "Hi"), Now);

        Assert.Equal("offers", topic.Topic);
        Assert.Null(FakeFirebaseClient.TokenOf(topic));
        Assert.Equal("'offers' in topics", condition.Condition);
    }

    [Fact]
    public void Data_only_message_has_no_notification_block()
    {
        var message = FirebaseMessageMapper.ToMessage(
            PushNotification.ToDevice("token") with { Data = new Dictionary<string, string> { ["type"] = "sync" }, Sound = "default" },
            Now);

        Assert.Null(message.Notification);
        Assert.Null(message.Android);
        Assert.Null(message.Apns);
        Assert.Equal("sync", message.Data["type"]);
    }

    [Fact]
    public void Background_push_to_apple_uses_priority_five_and_push_type_background()
    {
        var message = FirebaseMessageMapper.ToMessage(
            PushNotification.ToDevice("token") with
            {
                Data = new Dictionary<string, string> { ["type"] = "sync" },
                Priority = PushPriority.High,
                Apple = new ApplePushOptions { ContentAvailable = true },
            },
            Now);

        Assert.Equal("5", message.Apns.Headers["apns-priority"]);
        Assert.Equal("background", message.Apns.Headers["apns-push-type"]);
        Assert.True(message.Apns.Aps.ContentAvailable);
        Assert.Null(message.Apns.Aps.Sound);
    }

    [Fact]
    public void Https_link_goes_to_browsers_and_to_the_link_data_key()
    {
        var message = FirebaseMessageMapper.ToMessage(
            PushNotification.ToDevice("token", "Hi") with { Link = new Uri("https://example.com/orders/1042") },
            Now);

        Assert.Equal("https://example.com/orders/1042", message.Webpush.FcmOptions.Link);
        Assert.Equal("https://example.com/orders/1042", message.Data["link"]);
    }

    [Fact]
    public void App_link_goes_only_to_the_data_payload()
    {
        var message = FirebaseMessageMapper.ToMessage(
            PushNotification.ToDevice("token", "Hi") with { Link = new Uri("myapp://orders/1042") },
            Now);

        Assert.Null(message.Webpush);
        Assert.Equal("myapp://orders/1042", message.Data["link"]);
    }

    [Fact]
    public void Delivery_options_map_to_every_platform()
    {
        var message = FirebaseMessageMapper.ToMessage(
            PushNotification.ToDevice("token", "Invoice paid", "INV-1042") with
            {
                Priority = PushPriority.High,
                TimeToLive = TimeSpan.FromHours(2),
                CollapseKey = "invoice-1042",
                Sound = "default",
            },
            Now);

        Assert.Equal(Priority.High, message.Android.Priority);
        Assert.Equal(TimeSpan.FromHours(2), message.Android.TimeToLive);
        Assert.Equal("invoice-1042", message.Android.CollapseKey);
        Assert.Equal("default", message.Android.Notification.Sound);

        Assert.Equal("10", message.Apns.Headers["apns-priority"]);
        Assert.Equal("invoice-1042", message.Apns.Headers["apns-collapse-id"]);
        Assert.Equal(Now.AddHours(2).ToUnixTimeSeconds().ToString(System.Globalization.CultureInfo.InvariantCulture), message.Apns.Headers["apns-expiration"]);
        Assert.Equal("default", message.Apns.Aps.Sound);

        Assert.Equal("high", message.Webpush.Headers["Urgency"]);
        Assert.Equal("7200", message.Webpush.Headers["TTL"]);
        Assert.Equal("invoice-1042", message.Webpush.Headers["Topic"]);
    }

    [Fact]
    public void Normal_priority_maps_to_normal_everywhere()
    {
        var message = FirebaseMessageMapper.ToMessage(PushNotification.ToDevice("token", "Hi") with { Priority = PushPriority.Normal }, Now);

        Assert.Equal(Priority.Normal, message.Android.Priority);
        Assert.Equal("5", message.Apns.Headers["apns-priority"]);
        Assert.Equal("normal", message.Webpush.Headers["Urgency"]);
    }

    [Theory]
    [InlineData("has space")]
    [InlineData("a-collapse-key-that-is-longer-than-32-characters")]
    public void Collapse_keys_not_allowed_as_web_push_topics_are_left_out_for_browsers(string collapseKey)
    {
        var message = FirebaseMessageMapper.ToMessage(PushNotification.ToDevice("token", "Hi") with { CollapseKey = collapseKey }, Now);

        Assert.Null(message.Webpush);
        Assert.Equal(collapseKey, message.Android.CollapseKey);
    }

    [Fact]
    public void Platform_options_are_mapped()
    {
        var message = FirebaseMessageMapper.ToMessage(
            PushNotification.ToDevice("token", "Hi") with
            {
                Android = new AndroidPushOptions { ChannelId = "payments", Tag = "invoice", Color = "#1a2b3c", Icon = "ic_payment", ClickAction = "OPEN_INVOICE" },
                Apple = new ApplePushOptions { Badge = 3, Category = "INVOICE", ThreadId = "invoices", MutableContent = true },
                Web = new WebPushOptions
                {
                    Icon = new Uri("https://cdn.example.com/icon.png"),
                    Badge = new Uri("https://cdn.example.com/badge.png"),
                    RequireInteraction = true,
                },
            },
            Now);

        var android = message.Android.Notification;
        Assert.Equal(("payments", "invoice", "#1a2b3c", "ic_payment", "OPEN_INVOICE"), (android.ChannelId, android.Tag, android.Color, android.Icon, android.ClickAction));
        Assert.Null(message.Android.Priority);
        var aps = message.Apns.Aps;
        Assert.Equal((3, "INVOICE", "invoices", true, false), (aps.Badge, aps.Category, aps.ThreadId, aps.MutableContent, aps.ContentAvailable));
        Assert.Null(message.Apns.Headers);
        var web = message.Webpush.Notification;
        Assert.Equal(("https://cdn.example.com/icon.png", "https://cdn.example.com/badge.png", true), (web.Icon, web.Badge, web.RequireInteraction));
        Assert.Null(message.Webpush.Headers);
    }

    [Fact]
    public void Web_require_interaction_is_left_unset_when_false()
    {
        var message = FirebaseMessageMapper.ToMessage(
            PushNotification.ToDevice("token", "Hi") with { Web = new WebPushOptions { Icon = new Uri("https://cdn.example.com/i.png") } },
            Now);

        Assert.Null(message.Webpush.Notification.RequireInteraction);
    }

    [Fact]
    public void Multicast_message_carries_all_tokens_and_the_shared_content()
    {
        var notification = PushNotification.ToDevices(["a", "b", "c"], "Weekend offer", "20% off") with
        {
            Data = new Dictionary<string, string> { ["offer"] = "weekend" },
            Priority = PushPriority.High,
        };

        var message = FirebaseMessageMapper.ToMulticast(notification, Now);

        Assert.Equal(["a", "b", "c"], FakeFirebaseClient.TokensOf(message));
        Assert.Equal("Weekend offer", message.Notification.Title);
        Assert.Equal("weekend", message.Data["offer"]);
        Assert.Equal(Priority.High, message.Android.Priority);
        Assert.Equal("10", message.Apns.Headers["apns-priority"]);
        Assert.Equal("high", message.Webpush.Headers["Urgency"]);
    }

    [Fact]
    public void Wrong_target_kinds_are_programming_errors()
    {
        Assert.Throws<ArgumentException>(() => FirebaseMessageMapper.ToMessage(PushNotification.ToDevices(["a"], "Hi"), Now));
        Assert.Throws<ArgumentException>(() => FirebaseMessageMapper.ToMulticast(PushNotification.ToDevice("a", "Hi"), Now));
    }
}

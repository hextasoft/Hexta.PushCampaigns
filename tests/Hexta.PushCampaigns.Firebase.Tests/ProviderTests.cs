using FirebaseAdmin;
using FirebaseAdmin.Messaging;
using Hexta.PushCampaigns.Firebase.Internal;
using Microsoft.Extensions.Options;

namespace Hexta.PushCampaigns.Firebase.Tests;

public sealed class ProviderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static FirebasePushProvider Provider(FakeFirebaseClient client, bool dryRun = false) =>
        new(client, Options.Create(new FirebasePushOptions { DryRun = dryRun }), TimeProvider.System);

    [Fact]
    public void Declares_what_firebase_supports()
    {
        var provider = Provider(new FakeFirebaseClient());

        Assert.Equal("Firebase", provider.Name);
        Assert.Equal(500, provider.MaxDevicesPerRequest);
        Assert.Equal(
            PushProviderCapabilities.Devices | PushProviderCapabilities.DeviceLists | PushProviderCapabilities.Topics | PushProviderCapabilities.Conditions,
            provider.Capabilities);
    }

    [Fact]
    public async Task Single_device_success_returns_the_message_id()
    {
        var client = new FakeFirebaseClient();

        var deliveries = await Provider(client).SendAsync(PushNotification.ToDevice("token-a", "Hi"), Ct);

        var delivery = Assert.Single(deliveries);
        Assert.Equal("token-a", delivery.Recipient);
        Assert.Equal("projects/demo/messages/token-a", delivery.MessageId);
        Assert.False(Assert.Single(client.Singles).DryRun);
    }

    [Fact]
    public async Task Dry_run_is_passed_to_firebase()
    {
        var client = new FakeFirebaseClient();

        await Provider(client, dryRun: true).SendAsync(PushNotification.ToTopic("news", "Hi"), Ct);
        await Provider(client, dryRun: true).SendAsync(PushNotification.ToDevices(["a", "b"], "Hi"), Ct);

        Assert.True(Assert.Single(client.Singles).DryRun);
        Assert.True(Assert.Single(client.Multicasts).DryRun);
    }

    [Fact]
    public async Task Topic_and_condition_deliveries_name_the_topic_or_condition()
    {
        var client = new FakeFirebaseClient();

        var topic = await Provider(client).SendAsync(PushNotification.ToTopic("news", "Hi"), Ct);
        var condition = await Provider(client).SendAsync(PushNotification.ToCondition("'news' in topics", "Hi"), Ct);

        Assert.Equal("news", Assert.Single(topic).Recipient);
        Assert.Equal("'news' in topics", Assert.Single(condition).Recipient);
    }

    [Fact]
    public async Task Multicast_outcomes_are_mapped_per_token_in_order()
    {
        var client = new FakeFirebaseClient
        {
            Outcome = (token, _) => token switch
            {
                "gone" => Failures.Messaging(MessagingErrorCode.Unregistered),
                "other-project" => Failures.Messaging(MessagingErrorCode.SenderIdMismatch),
                "busy" => Failures.Messaging(MessagingErrorCode.QuotaExceeded),
                _ => FirebaseSendOutcome.Success("id-" + token),
            },
        };

        var deliveries = await Provider(client).SendAsync(PushNotification.ToDevices(["ok", "gone", "other-project", "busy"], "Hi"), Ct);

        Assert.Equal(["ok", "gone", "other-project", "busy"], deliveries.Select(x => x.Recipient));
        Assert.True(deliveries[0].Succeeded);
        Assert.True(deliveries[1].ShouldRemoveToken);
        Assert.True(deliveries[2].ShouldRemoveToken);
        Assert.Equal(PushErrorCategory.RateLimited, deliveries[3].Error!.Category);
        Assert.False(deliveries[3].ShouldRemoveToken);
    }

    [Fact]
    public async Task Cancellation_hidden_inside_a_multicast_is_reported_as_cancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var client = new FakeFirebaseClient
        {
            // The SDK turns cancellation into per-token Unknown failures; simulate that.
            DuringMulticast = _ => cancellation.Cancel(),
            Outcome = (_, _) => FirebaseSendOutcome.Failed(Failures.Platform(ErrorCode.Unknown)),
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Provider(client).SendAsync(PushNotification.ToDevices(["a", "b"], "Hi"), cancellation.Token));
    }

    [Fact]
    public async Task More_than_500_tokens_in_one_call_is_a_programming_error()
    {
        var tokens = Enumerable.Range(0, 501).Select(index => $"t{index}").ToList();

        await Assert.ThrowsAsync<ArgumentException>(() =>
            Provider(new FakeFirebaseClient()).SendAsync(PushNotification.ToDevices(tokens, "Hi"), Ct));
    }

    [Fact]
    public async Task A_wrong_number_of_firebase_responses_is_reported()
    {
        var provider = new FirebasePushProvider(new ShortClient(), Options.Create(new FirebasePushOptions()), TimeProvider.System);

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.SendAsync(PushNotification.ToDevices(["a", "b"], "Hi"), Ct));
    }

    [Fact]
    public async Task Null_notification_throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Provider(new FakeFirebaseClient()).SendAsync(null!, Ct));
    }

    private sealed class ShortClient : IFirebaseMessagingClient
    {
        public Task<FirebaseSendOutcome> SendAsync(Message message, bool dryRun, CancellationToken cancellationToken) =>
            Task.FromResult(FirebaseSendOutcome.Success("id"));

        public Task<IReadOnlyList<FirebaseSendOutcome>> SendMulticastAsync(MulticastMessage message, bool dryRun, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FirebaseSendOutcome>>([FirebaseSendOutcome.Success("id")]);
    }
}

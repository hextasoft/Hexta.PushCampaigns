import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hexta_push/hexta_push.dart';

void main() {
  late List<String> opened;
  late List<String> links;

  setUp(() {
    opened = [];
    links = [];
  });

  void recordOpen(String campaignId, {String? openToken, String? link}) =>
      opened.add('$campaignId $openToken $link');

  HextaPushMessage message({
    String? link = 'plan',
    String? openToken = 'tok',
    String? messageId = 'm1',
  }) => HextaPushMessage.fromData({
    'campaignId': 'cmp_1',
    'title': 'Pongal offer',
    'link': ?link,
    'openToken': ?openToken,
  }, messageId: messageId)!;

  HextaPushTapRouter router({bool holdLinks = false}) => HextaPushTapRouter(
    onOpen: recordOpen,
    onLink: links.add,
    holdLinks: holdLinks,
  );

  group('HextaPushTapRouter', () {
    test('reports opened with the open token and passes the link', () {
      expect(router().route(message()), isTrue);
      expect(opened, ['cmp_1 tok plan']);
      expect(links, ['plan']);
    });

    test('a push without a link only reports opened', () {
      router().route(message(link: null, openToken: null));
      expect(opened, ['cmp_1 null null']);
      expect(links, isEmpty);
    });

    test('the same tap reported twice counts once', () {
      final tapRouter = router();
      expect(tapRouter.route(message()), isTrue);
      expect(tapRouter.route(message()), isFalse);
      expect(opened, hasLength(1));
      expect(links, hasLength(1));
    });

    test('without a message id, the same campaign counts once', () {
      final tapRouter = router();
      expect(tapRouter.route(message(messageId: null)), isTrue);
      expect(tapRouter.route(message(messageId: null)), isFalse);
    });

    test('two deliveries of a campaign are two taps', () {
      router()
        ..route(message())
        ..route(message(messageId: 'm2'));
      expect(opened, hasLength(2));
    });

    test('holds the link until ready, but reports opened at once', () {
      final tapRouter = router(holdLinks: true)..route(message());
      expect(opened, ['cmp_1 tok plan']);
      expect(links, isEmpty);
      expect(tapRouter.heldLink, 'plan');

      tapRouter.ready();
      expect(links, ['plan']);
      expect(tapRouter.heldLink, isNull);

      tapRouter.route(message(messageId: 'm2', link: '/items'));
      expect(links, ['plan', '/items']);
    });

    test("a failing app callback doesn't stop the link", () {
      HextaPushTapRouter(
        onOpen: (_, {openToken, link}) => throw StateError('offline'),
        onLink: links.add,
      ).route(message());
      expect(links, ['plan']);
    });

    test('an asynchronous failure is swallowed too', () async {
      HextaPushTapRouter(
        onOpen: (_, {openToken, link}) async => throw StateError('offline'),
        onLink: links.add,
      ).route(message());
      await Future<void>.delayed(Duration.zero);
      expect(links, ['plan']);
    });
  });

  group('HextaPush taps', () {
    late HextaPush push;

    setUp(() {
      push = HextaPush(
        HextaPushConfig(
          channels: const [HextaPushChannel(id: 'offers', name: 'Offers')],
          defaultChannelId: 'offers',
          onOpen: recordOpen,
          onLink: links.add,
        ),
      );
    });

    test('routes a tap on a notification the system drew (iPhone)', () {
      final handled = push.handleOpenedMessage(
        const RemoteMessage(
          messageId: 'fcm-1',
          data: {'campaignId': 'cmp_7', 'link': 'plan', 'openToken': 't7'},
          notification: RemoteNotification(title: 'Pongal offer'),
        ),
      );
      expect(handled, isTrue);
      expect(opened, ['cmp_7 t7 plan']);
      expect(links, ['plan']);
    });

    test("leaves the app's own pushes alone", () {
      final handled = push.handleOpenedMessage(
        const RemoteMessage(
          data: {'card': 'new_order', 'orderId': '1008'},
          notification: RemoteNotification(title: 'New order'),
        ),
      );
      expect(handled, isFalse);
      expect(opened, isEmpty);
      expect(links, isEmpty);
    });

    test('routes a tap on a notification this package drew (Android)', () {
      final drawn = HextaPushMessage.fromData(
        {
          'campaignId': 'cmp_8',
          'title': 'Fresh stock',
          'link': 'https://example.com/a?b=1&c=2',
          'openToken': 't8',
        },
        messageId: 'fcm-2',
      )!;
      final handled = push.handleNotificationResponse(
        NotificationResponse(
          notificationResponseType:
              NotificationResponseType.selectedNotification,
          payload: drawn.toPayload(),
        ),
      );
      expect(handled, isTrue);
      expect(opened, ['cmp_8 t8 https://example.com/a?b=1&c=2']);
      expect(links, ['https://example.com/a?b=1&c=2']);
    });

    test('a cold start seen by both routes counts once', () {
      const remote = RemoteMessage(
        messageId: 'fcm-3',
        data: {'campaignId': 'cmp_9', 'title': 'Hi'},
      );
      final payload = HextaPushMessage.fromData(
        remote.data,
        messageId: remote.messageId,
      )!.toPayload();

      push
        ..handleOpenedMessage(remote)
        ..handleNotificationResponse(
          NotificationResponse(
            notificationResponseType:
                NotificationResponseType.selectedNotification,
            payload: payload,
          ),
        );
      expect(opened, hasLength(1));
    });

    test('a response without a campaign payload is not handled', () {
      final handled = push.handleNotificationResponse(
        const NotificationResponse(
          notificationResponseType:
              NotificationResponseType.selectedNotification,
          payload: '{"orderId":"1008"}',
        ),
      );
      expect(handled, isFalse);
    });

    test('setChannelEnabled tells the app and refuses unknown channels', () {
      final changes = <String>[];
      final client = HextaPush(
        HextaPushConfig(
          channels: const [HextaPushChannel(id: 'offers', name: 'Offers')],
          defaultChannelId: 'offers',
          onPreferenceChanged: (channelId, {required enabled}) =>
              changes.add('$channelId $enabled'),
        ),
      );

      expect(client.setChannelEnabled('offers', enabled: false), completes);
      expect(changes, ['offers false']);
      expect(
        () => client.setChannelEnabled('news', enabled: true),
        throwsArgumentError,
      );
    });
  });
}

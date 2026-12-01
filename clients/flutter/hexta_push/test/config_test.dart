import 'package:flutter_test/flutter_test.dart';
import 'package:hexta_push/hexta_push.dart';

void main() {
  const orders = HextaPushChannel(
    id: 'orders',
    name: 'Orders',
    importance: HextaPushImportance.high,
  );
  const offers = HextaPushChannel(
    id: 'offers',
    name: 'Offers and tips',
    description: 'Offers, new features and tips',
  );

  HextaPushConfig configWith({
    List<HextaPushChannel> channels = const [orders, offers],
    String defaultChannelId = 'offers',
    String androidIcon = '@drawable/ic_stat_notify',
    Duration imageTimeout = const Duration(seconds: 8),
    int imageMaxBytes = 1024 * 1024,
  }) => HextaPushConfig(
    channels: channels,
    defaultChannelId: defaultChannelId,
    androidIcon: androidIcon,
    imageTimeout: imageTimeout,
    imageMaxBytes: imageMaxBytes,
  );

  group('validate', () {
    test('accepts a good configuration', () {
      expect(configWith().validate(), isEmpty);
    });

    test('needs at least one channel', () {
      expect(
        configWith(channels: const []).validate(),
        contains('At least one channel is needed.'),
      );
    });

    test('lists every problem at once', () {
      final problems = configWith(
        channels: const [
          HextaPushChannel(id: 'offers', name: 'Offers'),
          HextaPushChannel(id: 'offers', name: ''),
          HextaPushChannel(id: '', name: 'Blank'),
          HextaPushChannel(id: ' news', name: 'News'),
        ],
        defaultChannelId: 'missing',
        androidIcon: ' ',
        imageTimeout: Duration.zero,
        imageMaxBytes: 0,
      ).validate();

      expect(problems, [
        'Channel id "offers" is used twice.',
        'Channel "offers" has no name.',
        'A channel has an empty id.',
        'Channel id " news" has spaces around it.',
        'The default channel "missing" is not one of the channels.',
        'The Android icon is empty.',
        'The picture download time limit must be above zero.',
        'The picture size limit must be above zero.',
      ]);
    });

    test('HextaPush refuses an invalid configuration', () {
      expect(
        () => HextaPush(configWith(defaultChannelId: 'missing')),
        throwsA(
          isA<HextaPushConfigException>().having(
            (exception) => exception.problems,
            'problems',
            ['The default channel "missing" is not one of the channels.'],
          ),
        ),
      );
    });
  });

  group('channelFor', () {
    test('uses the channel the message names', () {
      expect(configWith().channelFor('orders'), same(orders));
    });

    test('falls back to the default for none or an unknown one', () {
      expect(configWith().channelFor(null), same(offers));
      expect(configWith().channelFor('festival'), same(offers));
    });
  });

  test('platform names match the server configuration', () {
    expect(HextaPushPlatform.android.wireName, 'android');
    expect(HextaPushPlatform.ios.wireName, 'ios');
  });

  group('delivered reports', () {
    HextaPushConfig withDelivered(Uri? url, {Duration? timeout}) =>
        HextaPushConfig(
          channels: const [offers],
          defaultChannelId: 'offers',
          deliveredUrl: url,
          receiptTimeout: timeout ?? const Duration(seconds: 5),
        );

    test('are off by default', () {
      expect(configWith().deliveredUrl, isNull);
      expect(configWith().receiptTimeout, const Duration(seconds: 5));
    });

    test('accept an https address', () {
      expect(
        withDelivered(
          Uri.parse('https://api.example.com/push/delivered'),
        ).validate(),
        isEmpty,
      );
    });

    test('refuse an address that is not https', () {
      for (final url in ['http://api.example.com/delivered', '/delivered']) {
        expect(
          withDelivered(Uri.parse(url)).validate(),
          contains('The "delivered" address must be an https address.'),
          reason: url,
        );
      }
    });

    test('need a short time limit', () {
      for (final timeout in [Duration.zero, const Duration(minutes: 1)]) {
        expect(
          withDelivered(null, timeout: timeout).validate(),
          hasLength(1),
          reason: '$timeout',
        );
      }
    });
  });
}

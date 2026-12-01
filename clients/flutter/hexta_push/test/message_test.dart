import 'package:flutter_test/flutter_test.dart';
import 'package:hexta_push/hexta_push.dart';

void main() {
  Map<String, dynamic> campaignData([Map<String, dynamic> extra = const {}]) =>
      {
        'campaignId': 'cmp_42',
        'title': 'Pongal offer',
        'body': 'Gold plan at 20% off till 15 Jan',
        'image': 'https://cdn.example.com/pongal.jpg',
        'link': 'plan',
        'channel': 'offers',
        'openToken': 'v1.cmp_42.abc123',
        ...extra,
      };

  group('HextaPushMessage.fromData', () {
    test('reads every key of the contract', () {
      final message = HextaPushMessage.fromData(
        campaignData(),
        messageId: 'm1',
      )!;

      expect(message.campaignId, 'cmp_42');
      expect(message.title, 'Pongal offer');
      expect(message.body, 'Gold plan at 20% off till 15 Jan');
      expect(message.imageUrl, 'https://cdn.example.com/pongal.jpg');
      expect(message.link, 'plan');
      expect(message.channelId, 'offers');
      expect(message.openToken, 'v1.cmp_42.abc123');
      expect(message.messageId, 'm1');
    });

    test('ignores pushes without a campaign id (the app keeps them)', () {
      final orderPush = {'card': 'new_order', 'orderId': '1008', 'title': 'x'};
      expect(HextaPushMessage.fromData(orderPush), isNull);
      expect(HextaPushMessage.isCampaignPush(orderPush), isFalse);
      expect(
        HextaPushMessage.fromData(campaignData({'campaignId': ' '})),
        isNull,
      );
      expect(
        HextaPushMessage.fromData(campaignData({'campaignId': 7})),
        isNull,
      );
      expect(HextaPushMessage.fromData(null), isNull);
      expect(HextaPushMessage.isCampaignPush(campaignData()), isTrue);
    });

    test('needs a title or a body', () {
      expect(
        HextaPushMessage.fromData({'campaignId': 'c1', 'title': '  '}),
        isNull,
      );
      final bodyOnly = HextaPushMessage.fromData({
        'campaignId': 'c1',
        'body': 'Fresh stock in',
      })!;
      expect(bodyOnly.title, isNull);
      expect(bodyOnly.body, 'Fresh stock in');
    });

    test('takes the alert title and body when the data has none (iPhone)', () {
      final message = HextaPushMessage.fromData(
        {'campaignId': 'c1'},
        notificationTitle: 'New invoice themes',
        notificationBody: 'Five new looks',
      )!;
      expect(message.title, 'New invoice themes');
      expect(message.body, 'Five new looks');
    });

    test('prefers the data title over the alert title', () {
      final message = HextaPushMessage.fromData(
        campaignData(),
        notificationTitle: 'Other',
      )!;
      expect(message.title, 'Pongal offer');
    });

    test('trims values and treats empty ones as missing', () {
      final message = HextaPushMessage.fromData(
        campaignData({
          'campaignId': ' cmp_42 ',
          'channel': '',
          'openToken': ' ',
          'title': ' Hi ',
        }),
      )!;
      expect(message.campaignId, 'cmp_42');
      expect(message.channelId, isNull);
      expect(message.openToken, isNull);
      expect(message.title, 'Hi');
    });

    test('drops a picture that is not https', () {
      for (final image in [
        'http://cdn.example.com/a.jpg',
        'ftp://cdn.example.com/a.jpg',
        '/a.jpg',
        'https://',
      ]) {
        final message = HextaPushMessage.fromData(
          campaignData({'image': image}),
        )!;
        expect(message.imageUrl, isNull, reason: image);
      }
    });

    test('passes link keys and safe links as they are, drops unsafe ones', () {
      const safe = [
        'plan',
        'plan-billing',
        '/plan',
        '/items/42?tab=stock',
        'https://example.com/offer?a=1&b=2',
        'myapp://orders/1042',
      ];
      const unsafe = [
        'http://example.com',
        'javascript:alert(1)',
        'JavaScript:alert(1)',
        'data:text/html,hi',
        'file:///etc/passwd',
        'intent://scan#Intent;end',
        '//evil.example.com',
        'https:///no-host',
      ];
      for (final link in safe) {
        expect(
          HextaPushMessage.fromData(campaignData({'link': link}))!.link,
          link,
          reason: link,
        );
      }
      for (final link in unsafe) {
        expect(
          HextaPushMessage.fromData(campaignData({'link': link}))!.link,
          isNull,
          reason: link,
        );
      }
    });

    test('skips values that are not strings', () {
      final message = HextaPushMessage.fromData(
        campaignData({'openToken': 7}),
      )!;
      expect(message.openToken, isNull);
      expect(message.data.containsKey('openToken'), isFalse);
    });
  });

  group('payload', () {
    test('round-trips through a local notification payload', () {
      final message = HextaPushMessage.fromData(
        campaignData({'link': 'https://example.com/a?b=1&c=2'}),
        messageId: 'm9',
      )!;
      final back = HextaPushMessage.fromPayload(message.toPayload())!;

      expect(back.campaignId, 'cmp_42');
      expect(back.link, 'https://example.com/a?b=1&c=2');
      expect(back.openToken, 'v1.cmp_42.abc123');
      expect(back.messageId, 'm9');
      expect(back.tapKey, message.tapKey);
    });

    test('is null for a payload this package did not write', () {
      expect(HextaPushMessage.fromPayload(null), isNull);
      expect(HextaPushMessage.fromPayload(''), isNull);
      expect(HextaPushMessage.fromPayload('not json'), isNull);
      expect(HextaPushMessage.fromPayload('[1,2]'), isNull);
      expect(HextaPushMessage.fromPayload('{"orderId":"1008"}'), isNull);
    });
  });

  group('notificationId', () {
    test('is the same for the same campaign, and differs between them', () {
      final first = HextaPushMessage.fromData(campaignData())!;
      final again = HextaPushMessage.fromData(
        campaignData({'title': 'Changed'}),
        messageId: 'other',
      )!;
      final other = HextaPushMessage.fromData(
        campaignData({'campaignId': 'cmp_43'}),
      )!;

      expect(again.notificationId, first.notificationId);
      expect(other.notificationId, isNot(first.notificationId));
      expect(first.notificationId, greaterThanOrEqualTo(0));
    });
  });

  group('light and dark pictures', () {
    const light = 'https://cdn.example.com/pongal-light.jpg';
    const dark = 'https://cdn.example.com/pongal-dark.jpg';

    HextaPushMessage withImages(Map<String, String> images) =>
        HextaPushMessage.fromData(campaignData({'image': '', ...images}))!;

    test('picks the dark picture in dark mode and the light one otherwise', () {
      final message = withImages({'image': light, 'imageDark': dark});
      expect(message.imageUrlFor(isDarkMode: true), dark);
      expect(message.imageUrlFor(isDarkMode: false), light);
    });

    test('dark mode falls back to the light picture', () {
      final message = withImages({'image': light});
      expect(message.imageUrlFor(isDarkMode: true), light);
    });

    test('light mode falls back to the dark picture', () {
      final message = withImages({'imageDark': dark});
      expect(message.imageUrlFor(isDarkMode: false), dark);
    });

    test('no picture without either', () {
      final message = withImages({});
      expect(message.imageUrlFor(isDarkMode: true), isNull);
      expect(message.imageUrlFor(isDarkMode: false), isNull);
    });

    test('a dark picture that is not https is dropped', () {
      final message = withImages({
        'image': light,
        'imageDark': 'http://cdn.example.com/dark.jpg',
      });
      expect(message.imageDarkUrl, isNull);
      expect(message.imageUrlFor(isDarkMode: true), light);
    });

    test('survives a local notification payload', () {
      final message = withImages({'image': light, 'imageDark': dark});
      final back = HextaPushMessage.fromPayload(message.toPayload())!;
      expect(back.imageDarkUrl, dark);
    });
  });
}

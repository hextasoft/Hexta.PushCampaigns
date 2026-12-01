import 'package:flutter_test/flutter_test.dart';
import 'package:hexta_push/hexta_push.dart';

void main() {
  Map<String, dynamic> campaignData([Map<String, dynamic> extra = const {}]) =>
      {
        'hextaPush': '1',
        'campaignId': 'cmp_42',
        'title': 'Pongal offer',
        'body': 'Gold plan at 20% off till 15 Jan',
        'image': 'https://cdn.example.com/pongal.jpg',
        'link': '/plan?from=push&offer=pongal',
        'channel': 'offers',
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
      expect(message.link, '/plan?from=push&offer=pongal');
      expect(message.channelId, 'offers');
      expect(message.messageId, 'm1');
    });

    test('ignores pushes without the marker (the app keeps them)', () {
      final data = campaignData()..remove('hextaPush');
      expect(HextaPushMessage.fromData(data), isNull);
      expect(HextaPushMessage.fromData(null), isNull);
    });

    test('ignores a contract version it does not read', () {
      expect(
        HextaPushMessage.fromData(campaignData({'hextaPush': '2'})),
        isNull,
      );
    });

    test('needs a title or a body', () {
      expect(
        HextaPushMessage.fromData({'hextaPush': '1', 'title': '  '}),
        isNull,
      );
      final bodyOnly = HextaPushMessage.fromData({
        'hextaPush': '1',
        'body': 'Fresh stock in',
      })!;
      expect(bodyOnly.title, isNull);
      expect(bodyOnly.body, 'Fresh stock in');
    });

    test('takes the alert title and body when the data has none (iPhone)', () {
      final message = HextaPushMessage.fromData(
        {'hextaPush': '1', 'campaignId': 'c1'},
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
        campaignData({'campaignId': ' ', 'channel': '', 'title': ' Hi '}),
      )!;
      expect(message.campaignId, isNull);
      expect(message.channelId, isNull);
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

    test('keeps safe links and drops unsafe ones', () {
      const safe = [
        '/plan',
        '/items/42?tab=stock',
        'https://example.com/offer',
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
        'plan',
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
        campaignData({'campaignId': 7}),
      )!;
      expect(message.campaignId, isNull);
      expect(message.data.containsKey('campaignId'), isFalse);
    });
  });

  group('payload', () {
    test('round-trips through a local notification payload', () {
      final message = HextaPushMessage.fromData(
        campaignData(),
        messageId: 'm9',
      )!;
      final back = HextaPushMessage.fromPayload(message.toPayload())!;

      expect(back.campaignId, 'cmp_42');
      expect(back.link, '/plan?from=push&offer=pongal');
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
}

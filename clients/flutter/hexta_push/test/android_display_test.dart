import 'dart:io';
import 'dart:typed_data';

import 'package:flutter/painting.dart' show Color;
import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hexta_push/hexta_push.dart';
import 'package:hexta_push/src/android_display.dart';

void main() {
  const config = HextaPushConfig(
    channels: [
      HextaPushChannel(
        id: 'orders',
        name: 'Orders',
        importance: HextaPushImportance.high,
      ),
      HextaPushChannel(
        id: 'offers',
        name: 'Offers and tips',
        description: 'Offers, new features and tips',
      ),
    ],
    defaultChannelId: 'offers',
    androidIcon: '@drawable/ic_stat_notify',
    color: Color(0xFF1565C0),
  );

  HextaPushMessage message([Map<String, String> extra = const {}]) =>
      HextaPushMessage.fromData({
        'hextaPush': '1',
        'campaignId': 'cmp_1',
        'title': 'Pongal offer',
        'body': 'Gold plan at 20% off',
        ...extra,
      })!;

  group('androidDetailsFor', () {
    test('uses the channel the message names', () {
      final android = androidDetailsFor(
        message({'channel': 'orders'}),
        config,
      ).android!;
      expect(android.channelId, 'orders');
      expect(android.importance, Importance.high);
      expect(android.priority, Priority.high);
    });

    test('falls back to the default channel', () {
      final android = androidDetailsFor(
        message({'channel': 'unknown'}),
        config,
      ).android!;
      expect(android.channelId, 'offers');
      expect(android.channelName, 'Offers and tips');
      expect(android.channelDescription, 'Offers, new features and tips');
      expect(android.importance, Importance.defaultImportance);
      expect(android.icon, '@drawable/ic_stat_notify');
      expect(android.color, const Color(0xFF1565C0));
    });

    test('shows a big picture when there is one', () {
      final picture = Uint8List.fromList([1, 2, 3]);
      final android = androidDetailsFor(
        message(),
        config,
        picture: picture,
      ).android!;
      final style = android.styleInformation! as BigPictureStyleInformation;
      expect((style.bigPicture as ByteArrayAndroidBitmap).data, picture);
      expect(style.contentTitle, 'Pongal offer');
      expect(style.summaryText, 'Gold plan at 20% off');
      expect(android.largeIcon, isNotNull);
    });

    test('shows big text without a picture', () {
      final android = androidDetailsFor(message(), config).android!;
      final style = android.styleInformation! as BigTextStyleInformation;
      expect(style.bigText, 'Gold plan at 20% off');
      expect(android.largeIcon, isNull);
    });
  });

  test('drawsOnAndroid avoids showing a push twice', () {
    expect(
      drawsOnAndroid(inForeground: true, hasNotificationBlock: true),
      isTrue,
    );
    expect(
      drawsOnAndroid(inForeground: true, hasNotificationBlock: false),
      isTrue,
    );
    expect(
      drawsOnAndroid(inForeground: false, hasNotificationBlock: false),
      isTrue,
    );
    expect(
      drawsOnAndroid(inForeground: false, hasNotificationBlock: true),
      isFalse,
    );
  });

  group('fetchNotificationImage', () {
    late HttpServer server;
    late String baseUrl;

    setUp(() async {
      server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
      baseUrl = 'http://${server.address.address}:${server.port}';
      server.listen((request) async {
        switch (request.uri.path) {
          case '/small.jpg':
            request.response.add(List.filled(100, 7));
          case '/big.jpg':
            request.response.add(List.filled(5000, 7));
          case '/slow.jpg':
            await Future<void>.delayed(const Duration(seconds: 2));
            request.response.add(List.filled(10, 7));
          default:
            request.response.statusCode = HttpStatus.notFound;
        }
        await request.response.close();
      });
    });

    tearDown(() => server.close(force: true));

    Future<Uint8List?> fetch(
      String path, {
      Duration timeout = const Duration(seconds: 5),
      int maxBytes = 1000,
    }) => fetchNotificationImage(
      '$baseUrl$path',
      timeout: timeout,
      maxBytes: maxBytes,
      requireHttps: false,
    );

    test('returns the bytes', () async {
      expect(await fetch('/small.jpg'), hasLength(100));
    });

    test('skips a picture over the size limit', () async {
      expect(await fetch('/big.jpg'), isNull);
    });

    test('gives up after the time limit', () async {
      expect(
        await fetch(
          '/slow.jpg',
          timeout: const Duration(milliseconds: 200),
        ),
        isNull,
      );
    });

    test('returns null for a missing picture', () async {
      expect(await fetch('/missing.jpg'), isNull);
    });

    test('refuses plain http unless told otherwise', () async {
      expect(
        await fetchNotificationImage(
          '$baseUrl/small.jpg',
          timeout: const Duration(seconds: 5),
          maxBytes: 1000,
        ),
        isNull,
      );
    });
  });
}

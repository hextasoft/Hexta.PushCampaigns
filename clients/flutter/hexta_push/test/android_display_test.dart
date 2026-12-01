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

  group('plain text and picture files', () {
    test('shows a picture from a downloaded file', () {
      final android = androidDetailsFor(
        message(),
        config,
        picture: Uint8List.fromList([1, 2, 3]),
        picturePath: '/cache/hexta_push/abc.img',
      ).android!;
      final style = android.styleInformation! as BigPictureStyleInformation;
      expect(
        (style.bigPicture as FilePathAndroidBitmap).data,
        '/cache/hexta_push/abc.img',
      );
      expect(android.largeIcon, isA<FilePathAndroidBitmap>());
    });

    test('never reads campaign text as HTML', () {
      final html = message({'title': '<b>Sale</b>', 'body': '<i>50%</i>'});
      final text =
          androidDetailsFor(html, config).android!.styleInformation!
              as BigTextStyleInformation;
      expect(text.htmlFormatBigText, isFalse);
      expect(text.htmlFormatContentTitle, isFalse);
      expect(text.htmlFormatSummaryText, isFalse);
      expect(text.htmlFormatContent, isFalse);
      expect(text.htmlFormatTitle, isFalse);

      final picture =
          androidDetailsFor(
                html,
                config,
                picture: Uint8List.fromList([1]),
              ).android!.styleInformation!
              as BigPictureStyleInformation;
      expect(picture.htmlFormatContentTitle, isFalse);
      expect(picture.htmlFormatSummaryText, isFalse);
      expect(picture.htmlFormatContent, isFalse);
      expect(picture.htmlFormatTitle, isFalse);
    });
  });

  group('drawOnAndroid', () {
    late _FakeNotifications plugin;
    late List<String> fetched;
    late Directory temp;

    setUp(() async {
      plugin = _FakeNotifications();
      fetched = [];
      temp = await Directory.systemTemp.createTemp('hexta_push_draw');
    });

    tearDown(() => temp.delete(recursive: true));

    Future<Uint8List?> fetchImage(
      String url, {
      required Duration timeout,
      required int maxBytes,
    }) async {
      fetched.add(url);
      return Uint8List.fromList([9, 9, 9]);
    }

    final both = {
      'image': 'https://cdn.example.com/light.jpg',
      'imageDark': 'https://cdn.example.com/dark.jpg',
    };

    test('a phone in dark mode gets the dark picture', () async {
      await drawOnAndroid(
        plugin,
        message(both),
        config,
        fetchImage: fetchImage,
        isDarkMode: true,
      );
      expect(fetched, ['https://cdn.example.com/dark.jpg']);
      expect(plugin.shown, hasLength(1));
    });

    test('a phone in light mode gets the light picture', () async {
      await drawOnAndroid(
        plugin,
        message(both),
        config,
        fetchImage: fetchImage,
      );
      expect(fetched, ['https://cdn.example.com/light.jpg']);
    });

    test('saves the picture in the cache and draws it from there', () async {
      final cache = HextaPushPictureCache(temp);
      await drawOnAndroid(
        plugin,
        message(both),
        config,
        fetchImage: fetchImage,
        cache: cache,
      );
      final file = cache.fileFor('https://cdn.example.com/light.jpg');
      expect(file.readAsBytesSync(), [9, 9, 9]);
      final style =
          plugin.shown.single.android!.styleInformation!
              as BigPictureStyleInformation;
      expect((style.bigPicture as FilePathAndroidBitmap).data, file.path);
    });

    test('draws text only when the picture fails', () async {
      await drawOnAndroid(
        plugin,
        message(both),
        config,
        fetchImage: (url, {required timeout, required maxBytes}) async => null,
      );
      expect(
        plugin.shown.single.android!.styleInformation,
        isA<BigTextStyleInformation>(),
      );
    });

    test('skips a channel the person turned off, unfetched', () async {
      final drawn = await drawOnAndroid(
        plugin,
        message(both),
        HextaPushConfig(
          channels: config.channels,
          defaultChannelId: 'offers',
          isChannelEnabled: (channelId) => channelId != 'offers',
        ),
        fetchImage: fetchImage,
      );
      expect(drawn, isFalse);
      expect(fetched, isEmpty);
      expect(plugin.shown, isEmpty);
    });
  });
}

class _FakeNotifications extends Fake
    implements FlutterLocalNotificationsPlugin {
  final shown = <NotificationDetails>[];

  @override
  Future<void> show({
    required int id,
    String? title,
    String? body,
    NotificationDetails? notificationDetails,
    String? payload,
  }) async {
    shown.add(notificationDetails!);
  }
}

import 'dart:async';
import 'dart:developer' as developer;
import 'dart:typed_data';

import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:hexta_push/src/config.dart';
import 'package:hexta_push/src/message.dart';
import 'package:hexta_push/src/picture.dart';

/// The Android channel for [channel].
AndroidNotificationChannel androidChannelFor(HextaPushChannel channel) =>
    AndroidNotificationChannel(
      channel.id,
      channel.name,
      description: channel.description,
      importance: _importance(channel.importance),
    );

/// How [message] is drawn on Android: on its channel (or the default), with a
/// big picture when there is one — read from [picturePath] (a downloaded
/// file) or else from [picture] (its bytes) — as big text otherwise.
///
/// Campaign text is always shown as plain text: never read as HTML, so a
/// campaign can't change how the notification looks or hide text in markup.
NotificationDetails androidDetailsFor(
  HextaPushMessage message,
  HextaPushConfig config, {
  Uint8List? picture,
  String? picturePath,
}) {
  final channel = config.channelFor(message.channelId);
  final bitmap = _bitmap(picture: picture, picturePath: picturePath);
  final StyleInformation style;
  if (bitmap != null) {
    style = BigPictureStyleInformation(
      bitmap,
      contentTitle: message.title,
      summaryText: message.body,
      largeIcon: bitmap,
      hideExpandedLargeIcon: true,
    );
  } else {
    style = BigTextStyleInformation(
      message.body ?? '',
      contentTitle: message.title,
    );
  }
  return NotificationDetails(
    android: AndroidNotificationDetails(
      channel.id,
      channel.name,
      channelDescription: channel.description,
      importance: _importance(channel.importance),
      priority: _priority(channel.importance),
      icon: config.androidIcon,
      color: config.color,
      largeIcon: bitmap,
      styleInformation: style,
    ),
  );
}

/// Whether this package draws a campaign push on Android.
///
/// In the foreground nothing is shown unless the app draws it, so it always
/// does. In the background a message with a `notification` block has already
/// been drawn by Android (Firebase), so drawing it again would show it twice.
bool drawsOnAndroid({
  required bool inForeground,
  required bool hasNotificationBlock,
}) => inForeground || !hasNotificationBlock;

/// Draws [message] on Android with [plugin]: checks the channel is wanted,
/// fetches the picture for the screen's mode ([isDarkMode]: the dark picture
/// if there is one), saves it in [cache] when given, and shows it. Never
/// throws; returns whether it was shown.
Future<bool> drawOnAndroid(
  FlutterLocalNotificationsPlugin plugin,
  HextaPushMessage message,
  HextaPushConfig config, {
  HextaPushImageFetcher fetchImage = fetchNotificationImage,
  bool isDarkMode = false,
  HextaPushPictureCache? cache,
}) async {
  try {
    final channel = config.channelFor(message.channelId);
    final isWanted = await config.isChannelEnabled?.call(channel.id) ?? true;
    if (!isWanted) return false;
    final imageUrl = message.imageUrlFor(isDarkMode: isDarkMode);
    final picture = imageUrl == null
        ? null
        : await fetchImage(
            imageUrl,
            timeout: config.imageTimeout,
            maxBytes: config.imageMaxBytes,
          );
    final pictureFile = picture == null || imageUrl == null
        ? null
        : await cache?.save(imageUrl, picture);
    await plugin.show(
      id: message.notificationId,
      title: message.title,
      body: message.body,
      notificationDetails: androidDetailsFor(
        message,
        config,
        picture: picture,
        picturePath: pictureFile?.path,
      ),
      payload: message.toPayload(),
    );
    return true;
  } on Object catch (error, stackTrace) {
    developer.log(
      'Campaign push not drawn',
      name: 'hexta_push',
      error: error,
      stackTrace: stackTrace,
    );
    return false;
  }
}

AndroidBitmap<Object>? _bitmap({Uint8List? picture, String? picturePath}) {
  if (picturePath != null) return FilePathAndroidBitmap(picturePath);
  if (picture != null) return ByteArrayAndroidBitmap(picture);
  return null;
}

Importance _importance(HextaPushImportance importance) => switch (importance) {
  HextaPushImportance.low => Importance.low,
  HextaPushImportance.normal => Importance.defaultImportance,
  HextaPushImportance.high => Importance.high,
};

Priority _priority(HextaPushImportance importance) => switch (importance) {
  HextaPushImportance.low => Priority.low,
  HextaPushImportance.normal => Priority.defaultPriority,
  HextaPushImportance.high => Priority.high,
};

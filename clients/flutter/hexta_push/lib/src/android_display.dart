import 'dart:async';
import 'dart:developer' as developer;
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:hexta_push/src/config.dart';
import 'package:hexta_push/src/message.dart';

/// Downloads a picture; null when it can't be had in time or is too big.
typedef HextaPushImageFetcher =
    Future<Uint8List?> Function(
      String url, {
      required Duration timeout,
      required int maxBytes,
    });

/// Downloads the picture at [url] for a notification: https only (unless
/// [requireHttps] is false, for tests), within [timeout], at most [maxBytes].
/// Returns null on any failure, so the notification is shown without the
/// picture rather than late or not at all.
Future<Uint8List?> fetchNotificationImage(
  String url, {
  required Duration timeout,
  required int maxBytes,
  bool requireHttps = true,
}) async {
  final uri = Uri.tryParse(url);
  if (uri == null || uri.host.isEmpty) return null;
  final isAllowed = isHttpsUrl(url) || (!requireHttps && uri.isScheme('http'));
  if (!isAllowed) return null;
  final client = HttpClient()..connectionTimeout = timeout;
  try {
    return await () async {
      final request = await client.getUrl(uri);
      final response = await request.close();
      if (response.statusCode != HttpStatus.ok) return null;
      if (response.contentLength > maxBytes) return null;
      final bytes = BytesBuilder(copy: false);
      await for (final chunk in response) {
        bytes.add(chunk);
        if (bytes.length > maxBytes) return null;
      }
      return bytes.isEmpty ? null : bytes.takeBytes();
    }().timeout(timeout);
  } on Object catch (error) {
    developer.log('Picture not fetched', name: 'hexta_push', error: error);
    return null;
  } finally {
    client.close(force: true);
  }
}

/// The Android channel for [channel].
AndroidNotificationChannel androidChannelFor(HextaPushChannel channel) =>
    AndroidNotificationChannel(
      channel.id,
      channel.name,
      description: channel.description,
      importance: _importance(channel.importance),
    );

/// How [message] is drawn on Android: on its channel (or the default), with
/// [picture] as a big picture when there is one, as big text otherwise.
NotificationDetails androidDetailsFor(
  HextaPushMessage message,
  HextaPushConfig config, {
  Uint8List? picture,
}) {
  final channel = config.channelFor(message.channelId);
  final StyleInformation style;
  if (picture != null) {
    style = BigPictureStyleInformation(
      ByteArrayAndroidBitmap(picture),
      contentTitle: message.title,
      summaryText: message.body,
      largeIcon: ByteArrayAndroidBitmap(picture),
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
      largeIcon: picture == null ? null : ByteArrayAndroidBitmap(picture),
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

/// Draws [message] on Android with [plugin]: fetches its picture, checks the
/// channel is wanted, and shows it. Never throws; returns whether it was
/// shown.
Future<bool> drawOnAndroid(
  FlutterLocalNotificationsPlugin plugin,
  HextaPushMessage message,
  HextaPushConfig config, {
  HextaPushImageFetcher fetchImage = fetchNotificationImage,
}) async {
  try {
    final channel = config.channelFor(message.channelId);
    final isWanted = await config.isChannelEnabled?.call(channel.id) ?? true;
    if (!isWanted) return false;
    final imageUrl = message.imageUrl;
    final picture = imageUrl == null
        ? null
        : await fetchImage(
            imageUrl,
            timeout: config.imageTimeout,
            maxBytes: config.imageMaxBytes,
          );
    await plugin.show(
      id: message.notificationId,
      title: message.title,
      body: message.body,
      notificationDetails: androidDetailsFor(message, config, picture: picture),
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

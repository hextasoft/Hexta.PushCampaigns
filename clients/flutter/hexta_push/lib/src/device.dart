import 'dart:developer' as developer;
import 'dart:ui' show Brightness, PlatformDispatcher;

import 'package:flutter/services.dart';

/// What the phone's native side says about itself. Any value may be null when
/// it can't be known (tests, or a platform without the native part).
class HextaPushDeviceInfo {
  /// Device information; normally from [readDeviceInfo].
  const HextaPushDeviceInfo({this.timeZone, this.isDarkMode, this.cacheDir});

  /// Nothing known.
  static const unknown = HextaPushDeviceInfo();

  /// The phone's IANA time zone, such as `Asia/Kolkata`.
  final String? timeZone;

  /// Whether the phone is in dark mode. Read natively, so it is right in the
  /// background isolate too, where Flutter has no screen to ask.
  final bool? isDarkMode;

  /// The app's cache folder (pictures are downloaded under it).
  final String? cacheDir;

  /// [isDarkMode], or Flutter's own view of the screen when unknown.
  bool get resolvedIsDarkMode =>
      isDarkMode ??
      PlatformDispatcher.instance.platformBrightness == Brightness.dark;
}

/// Reads [HextaPushDeviceInfo]; replaced in tests.
typedef HextaPushDeviceInfoReader = Future<HextaPushDeviceInfo> Function();

const _channel = MethodChannel('com.hextasoft.hexta_push');

/// Asks the native side for the time zone, dark mode and cache folder. Never
/// throws: [HextaPushDeviceInfo.unknown] when the native part is missing.
Future<HextaPushDeviceInfo> readDeviceInfo() async {
  try {
    final info = await _channel.invokeMapMethod<String, Object?>('deviceInfo');
    if (info == null) return HextaPushDeviceInfo.unknown;
    final timeZone = info['timeZone'];
    final isDarkMode = info['isDarkMode'];
    final cacheDir = info['cacheDir'];
    return HextaPushDeviceInfo(
      timeZone: timeZone is String && isIanaTimeZone(timeZone)
          ? timeZone
          : null,
      isDarkMode: isDarkMode is bool ? isDarkMode : null,
      cacheDir: cacheDir is String && cacheDir.isNotEmpty ? cacheDir : null,
    );
  } on Object catch (error) {
    developer.log(
      'Device information not read',
      name: 'hexta_push',
      error: error,
    );
    return HextaPushDeviceInfo.unknown;
  }
}

/// Whether [value] looks like an IANA time zone id (`Asia/Kolkata`, `UTC`),
/// rather than an abbreviation (`IST`) or an offset (`GMT+05:30`).
bool isIanaTimeZone(String value) =>
    value == 'UTC' ||
    RegExp(r'^[A-Za-z]+(?:/[A-Za-z0-9_+\-]+)+$').hasMatch(value);

import 'dart:async';
import 'dart:developer' as developer;
import 'dart:ui' show Locale;

import 'package:flutter/foundation.dart' show immutable;
import 'package:hexta_push/src/config.dart';

/// What the app registers with its server for this phone (`PUT /devices`).
@immutable
class HextaPushRegistration {
  /// A registration; normally built by `HextaPushRegistrar`.
  const HextaPushRegistration({
    required this.token,
    required this.platform,
    required this.language,
    this.timeZone,
  });

  /// The push token.
  final String token;

  /// Android or iPhone.
  final HextaPushPlatform platform;

  /// The language to send campaigns in, as a BCP 47 tag such as `ta-IN`: the
  /// app's own language setting when it has one, the phone's otherwise.
  final String language;

  /// The phone's IANA time zone, such as `Asia/Kolkata`, or null when unknown.
  final String? timeZone;

  /// The body of `PUT /devices`:
  /// `{ "token", "platform", "language", "timeZone" }` (no `timeZone` when
  /// unknown).
  Map<String, String> toJson() => {
    'token': token,
    'platform': platform.wireName,
    'language': language,
    'timeZone': ?timeZone,
  };

  @override
  bool operator ==(Object other) =>
      other is HextaPushRegistration &&
      other.token == token &&
      other.platform == platform &&
      other.language == language &&
      other.timeZone == timeZone;

  @override
  int get hashCode => Object.hash(token, platform, language, timeZone);

  @override
  String toString() => 'HextaPushRegistration(${toJson()})';
}

/// [locale] as a BCP 47 tag (`ta-IN`, `en`, `zh-Hant-TW`); `und` when it has
/// no language.
String languageTag(Locale locale) {
  if (locale.languageCode.isEmpty) return 'und';
  return locale.toLanguageTag();
}

/// Sends the registration through [HextaPushConfig.onToken], and again only
/// when the token, language or time zone has changed since the last
/// successful one.
class HextaPushRegistrar {
  /// A registrar for [platform] that reads the current [language] and
  /// [timeZone] each time it builds a registration.
  HextaPushRegistrar({
    required this.platform,
    required this.language,
    required this.timeZone,
    this.onToken,
    bool enabled = true,
  }) : _isEnabled = enabled;

  /// The platform reported.
  final HextaPushPlatform platform;

  /// The current language tag.
  final String Function() language;

  /// The current IANA time zone, or null when unknown.
  final Future<String?> Function() timeZone;

  /// Where the registration goes; nothing is sent when null.
  final HextaPushTokenCallback? onToken;

  /// Whether registrations are sent. While false, [register] only keeps the
  /// token and [registerIfChanged] does nothing (for example while nobody is
  /// signed in, when the server would refuse the registration).
  bool get isEnabled => _isEnabled;
  bool _isEnabled;

  /// Turns sending on or off. Turning it on sends the registration for the
  /// newest token at once (returns whether it was sent); turning it off
  /// forgets the last registration, so the next one is always sent.
  Future<bool> setEnabled({required bool enabled}) async {
    _isEnabled = enabled;
    if (!enabled) {
      _lastSent = null;
      return false;
    }
    final token = _token;
    return token == null ? false : _send(await build(token));
  }

  /// The newest token seen, or null.
  String? get token => _token;
  String? _token;

  /// The registration last sent without an error, or null.
  HextaPushRegistration? get lastSent => _lastSent;
  HextaPushRegistration? _lastSent;

  /// The registration for [token] as things are now.
  Future<HextaPushRegistration> build(String token) async =>
      HextaPushRegistration(
        token: token,
        platform: platform,
        language: language(),
        timeZone: await timeZone(),
      );

  /// Sends the registration for [token], changed or not (start-up, a new
  /// token, after sign-in). Never throws; returns whether it was sent.
  Future<bool> register(String token) async {
    _token = token;
    return _send(await build(token));
  }

  /// Sends the registration again if the language or time zone changed since
  /// the last one (called when the app comes back to the foreground and when
  /// the phone's language changes). Returns whether it was sent.
  Future<bool> registerIfChanged() async {
    final token = _token;
    if (token == null) return false;
    final registration = await build(token);
    if (registration == _lastSent) return false;
    return _send(registration);
  }

  /// Forgets the token and the last registration (sign-out).
  void forget() {
    _token = null;
    _lastSent = null;
  }

  Future<bool> _send(HextaPushRegistration registration) async {
    final callback = onToken;
    if (!_isEnabled) return false;
    if (callback == null) return false;
    try {
      await callback(registration);
      _lastSent = registration;
      return true;
    } on Object catch (error, stackTrace) {
      developer.log(
        'onToken failed',
        name: 'hexta_push',
        error: error,
        stackTrace: stackTrace,
      );
      return false;
    }
  }
}

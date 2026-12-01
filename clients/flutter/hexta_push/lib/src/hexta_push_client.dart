import 'dart:async';
import 'dart:developer' as developer;
import 'dart:ui' show DartPluginRegistrant, PlatformDispatcher;

import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:hexta_push/src/android_display.dart';
import 'package:hexta_push/src/config.dart';
import 'package:hexta_push/src/message.dart';
import 'package:hexta_push/src/tap_router.dart';

/// Push campaigns in a Flutter app: channels, drawing campaign pushes (with a
/// picture) on Android, iPhone foreground presentation, tap → "opened" and
/// link, and the device token for the app to register.
///
/// Create one after `Firebase.initializeApp`, then call [init]:
///
/// ```dart
/// final push = HextaPush(buildPushConfig());
/// await push.init();
/// ```
///
/// For pushes that arrive while the app is in the background or closed, call
/// [handleBackgroundMessage] from the app's own top-level Firebase background
/// handler.
class HextaPush {
  /// A client for [config]. Throws [HextaPushConfigException] when the
  /// configuration is not valid. [messaging], [notifications] and
  /// [fetchImage] replace the real ones (tests).
  HextaPush(
    this.config, {
    FirebaseMessaging? messaging,
    FlutterLocalNotificationsPlugin? notifications,
    HextaPushImageFetcher? fetchImage,
  }) : _messagingOverride = messaging,
       _notifications = notifications ?? FlutterLocalNotificationsPlugin(),
       _fetchImage = fetchImage ?? fetchNotificationImage,
       _router = HextaPushTapRouter(
         onOpen: config.onOpen,
         onLink: config.onLink,
         holdLinks: config.holdLinksUntilReady,
       ) {
    _throwIfInvalid(config);
  }

  /// The configuration this client was built with.
  final HextaPushConfig config;

  final FirebaseMessaging? _messagingOverride;
  final FlutterLocalNotificationsPlugin _notifications;
  final HextaPushImageFetcher _fetchImage;
  final HextaPushTapRouter _router;
  final _subscriptions = <StreamSubscription<Object?>>[];
  bool _isInitialised = false;

  /// The newest token seen, or null until Firebase has one.
  String? get token => _token;
  String? _token;

  FirebaseMessaging get _messaging =>
      _messagingOverride ?? FirebaseMessaging.instance;

  static bool get _isAndroid =>
      !kIsWeb && defaultTargetPlatform == TargetPlatform.android;

  static bool get _isApple =>
      !kIsWeb && defaultTargetPlatform == TargetPlatform.iOS;

  /// Sets everything up: notification plugin and Android channels,
  /// permission (unless [HextaPushConfig.requestPermissionOnInit] is false),
  /// iPhone foreground presentation, the token, and taps — including the one
  /// that started the app. Does nothing on web or when already done.
  Future<void> init() async {
    if (_isInitialised || kIsWeb) return;
    _isInitialised = true;

    if (!config.appForwardsEvents) {
      await _notifications.initialize(
        settings: _initializationSettings(config),
        onDidReceiveNotificationResponse: handleNotificationResponse,
      );
    }
    await _createChannels(_notifications, config);

    if (config.requestPermissionOnInit) await requestPermission();

    if (_isApple) {
      await _messaging.setForegroundNotificationPresentationOptions(
        alert: config.showInForegroundOnIos,
        badge: config.showInForegroundOnIos,
        sound: config.showInForegroundOnIos,
      );
    }

    _subscriptions.add(_messaging.onTokenRefresh.listen(_onToken));
    // Fetching the first token can wait seconds for Apple's token; don't hold
    // up start-up for it.
    unawaited(refreshRegistration());

    if (config.appForwardsEvents) return;

    _subscriptions
      ..add(FirebaseMessaging.onMessage.listen(handleForegroundMessage))
      ..add(FirebaseMessaging.onMessageOpenedApp.listen(handleOpenedMessage));

    // A notification this package drew (Android) whose tap started the app.
    final launch = await _notifications.getNotificationAppLaunchDetails();
    if (launch != null && launch.didNotificationLaunchApp) {
      final response = launch.notificationResponse;
      if (response != null) handleNotificationResponse(response);
    }
    // A notification the system drew (iPhone, or Android with a notification
    // block) whose tap started the app.
    final initialMessage = await _messaging.getInitialMessage();
    if (initialMessage != null) handleOpenedMessage(initialMessage);
  }

  /// Asks the person to allow notifications (iPhone, and Android 13 and
  /// later). Returns whether they are allowed.
  Future<bool> requestPermission() async {
    if (kIsWeb) return false;
    final settings = await _messaging.requestPermission();
    return settings.authorizationStatus == AuthorizationStatus.authorized ||
        settings.authorizationStatus == AuthorizationStatus.provisional;
  }

  /// Gets the token and calls [HextaPushConfig.onToken] again: after sign-in,
  /// or when the person changes the app's language.
  Future<void> refreshRegistration() async {
    if (kIsWeb) return;
    try {
      if (_isApple && !await _waitForApnsToken()) return;
      final token = await _messaging.getToken();
      if (token != null) await _onToken(token);
    } on Object catch (error, stackTrace) {
      developer.log(
        'Push token not fetched',
        name: 'hexta_push',
        error: error,
        stackTrace: stackTrace,
      );
    }
  }

  /// Forgets this device's token (on sign-out), so pushes for the person who
  /// signed out stop arriving here. The app also removes it on its server.
  Future<void> unregister() async {
    _token = null;
    await _messaging.deleteToken();
  }

  /// The app can navigate now: hands over a link held since start-up (see
  /// [HextaPushConfig.holdLinksUntilReady]).
  void ready() => _router.ready();

  /// A push that arrived while the app is open. On Android a campaign push is
  /// drawn (iPhone shows it itself, see
  /// [HextaPushConfig.showInForegroundOnIos]). Returns whether it was a
  /// campaign push; other pushes are left to the app.
  Future<bool> handleForegroundMessage(RemoteMessage message) async {
    final campaign = _parse(message);
    if (campaign == null) return false;
    if (_isAndroid &&
        drawsOnAndroid(
          inForeground: true,
          hasNotificationBlock: message.notification != null,
        )) {
      await drawOnAndroid(
        _notifications,
        campaign,
        config,
        fetchImage: _fetchImage,
      );
    }
    return true;
  }

  /// A tap on a notification the system drew (Firebase's opened or initial
  /// message). Returns whether it was a campaign push.
  bool handleOpenedMessage(RemoteMessage message) {
    final campaign = _parse(message);
    if (campaign == null) return false;
    _router.route(campaign);
    return true;
  }

  /// A tap on a notification drawn by the local notifications plugin.
  /// Returns whether it was a campaign push this package drew.
  bool handleNotificationResponse(NotificationResponse response) {
    final campaign = HextaPushMessage.fromPayload(response.payload);
    if (campaign == null) return false;
    _router.route(campaign);
    return true;
  }

  /// The person turned [channelId] on or off in the app: tells the app's
  /// server through [HextaPushConfig.onPreferenceChanged]. The server stops
  /// sending; Android's own channel switch can only be changed by the person,
  /// in [openNotificationSettings].
  Future<void> setChannelEnabled(
    String channelId, {
    required bool enabled,
  }) async {
    if (config.channelById(channelId) == null) {
      throw ArgumentError.value(channelId, 'channelId', 'Unknown channel');
    }
    await config.onPreferenceChanged?.call(channelId, enabled: enabled);
  }

  /// Whether the system lets [channelId] show notifications: false when the
  /// person blocked the channel or the app in Android settings. Null where
  /// that can't be known (iPhone, or before the channel exists).
  Future<bool?> isChannelAllowedBySystem(String channelId) async {
    final android = _notifications
        .resolvePlatformSpecificImplementation<
          AndroidFlutterLocalNotificationsPlugin
        >();
    if (android == null) return null;
    if (await android.areNotificationsEnabled() == false) return false;
    final channels = await android.getNotificationChannels();
    for (final channel in channels ?? const <AndroidNotificationChannel>[]) {
      if (channel.id == channelId) {
        return channel.importance != Importance.none;
      }
    }
    return null;
  }

  /// Opens the system's notification settings for this app, where the person
  /// can switch channels (Android) or notifications (iPhone) on and off.
  /// Returns whether a settings screen opened.
  Future<bool> openNotificationSettings() async {
    final android = _notifications
        .resolvePlatformSpecificImplementation<
          AndroidFlutterLocalNotificationsPlugin
        >();
    if (android != null) {
      return await android.openAppNotificationSettings() ?? false;
    }
    final ios = _notifications
        .resolvePlatformSpecificImplementation<
          IOSFlutterLocalNotificationsPlugin
        >();
    return await ios?.openAppNotificationSettings() ?? false;
  }

  /// Stops listening to Firebase.
  Future<void> dispose() async {
    for (final subscription in _subscriptions) {
      await subscription.cancel();
    }
    _subscriptions.clear();
  }

  /// Draws a campaign push that arrived while the app was in the background
  /// or closed. Call it from the app's top-level background handler, with the
  /// same configuration the app uses (its callbacks are not called here: this
  /// runs in a separate isolate). Returns whether it was a campaign push.
  /// Never throws.
  ///
  /// ```dart
  /// @pragma('vm:entry-point')
  /// Future<void> onBackgroundPush(RemoteMessage message) async {
  ///   final config = buildPushConfig();
  ///   if (await HextaPush.handleBackgroundMessage(message, config)) return;
  ///   // the app's own pushes
  /// }
  /// ```
  static Future<bool> handleBackgroundMessage(
    RemoteMessage message,
    HextaPushConfig config, {
    FlutterLocalNotificationsPlugin? notifications,
    HextaPushImageFetcher fetchImage = fetchNotificationImage,
  }) async {
    final campaign = _parse(message);
    if (campaign == null) return false;
    if (!_isAndroid ||
        !drawsOnAndroid(
          inForeground: false,
          hasNotificationBlock: message.notification != null,
        )) {
      return true;
    }
    try {
      _throwIfInvalid(config);
      DartPluginRegistrant.ensureInitialized();
      final plugin = notifications ?? FlutterLocalNotificationsPlugin();
      await plugin.initialize(settings: _initializationSettings(config));
      await _createChannels(plugin, config);
      await drawOnAndroid(plugin, campaign, config, fetchImage: fetchImage);
    } on Object catch (error, stackTrace) {
      developer.log(
        'Campaign push not drawn in the background',
        name: 'hexta_push',
        error: error,
        stackTrace: stackTrace,
      );
    }
    return true;
  }

  Future<void> _onToken(String token) async {
    _token = token;
    final platform = _isApple
        ? HextaPushPlatform.ios
        : HextaPushPlatform.android;
    try {
      await config.onToken?.call(token, platform, currentLanguage());
    } on Object catch (error, stackTrace) {
      developer.log(
        'onToken failed',
        name: 'hexta_push',
        error: error,
        stackTrace: stackTrace,
      );
    }
  }

  /// The language sent with the token: the app's override, or the device
  /// language (such as `en` or `ta`).
  String currentLanguage() {
    final override = config.language?.call().trim();
    if (override != null && override.isNotEmpty) return override;
    return PlatformDispatcher.instance.locale.languageCode;
  }

  /// Waits for Apple's token, without which Firebase can't give one; false
  /// when it never comes (a simulator, or offline).
  Future<bool> _waitForApnsToken() async {
    final deadline = DateTime.now().add(const Duration(seconds: 10));
    while (DateTime.now().isBefore(deadline)) {
      if (await _messaging.getAPNSToken() != null) return true;
      await Future<void>.delayed(const Duration(milliseconds: 500));
    }
    return false;
  }

  static HextaPushMessage? _parse(RemoteMessage message) =>
      HextaPushMessage.fromData(
        message.data,
        notificationTitle: message.notification?.title,
        notificationBody: message.notification?.body,
        messageId: message.messageId,
      );

  static void _throwIfInvalid(HextaPushConfig config) {
    final problems = config.validate();
    if (problems.isNotEmpty) throw HextaPushConfigException(problems);
  }

  static InitializationSettings _initializationSettings(
    HextaPushConfig config,
  ) => InitializationSettings(
    android: AndroidInitializationSettings(config.androidIcon),
    // Permission is asked through Firebase (requestPermission), not here.
    iOS: const DarwinInitializationSettings(
      requestAlertPermission: false,
      requestBadgePermission: false,
      requestSoundPermission: false,
    ),
  );

  static Future<void> _createChannels(
    FlutterLocalNotificationsPlugin plugin,
    HextaPushConfig config,
  ) async {
    final android = plugin
        .resolvePlatformSpecificImplementation<
          AndroidFlutterLocalNotificationsPlugin
        >();
    if (android == null) return;
    for (final channel in config.channels) {
      await android.createNotificationChannel(androidChannelFor(channel));
    }
  }
}

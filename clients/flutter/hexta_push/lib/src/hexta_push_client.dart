import 'dart:async';
import 'dart:developer' as developer;
import 'dart:io' show Directory, Platform;
import 'dart:ui' show DartPluginRegistrant;

import 'package:firebase_messaging/firebase_messaging.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_local_notifications/flutter_local_notifications.dart';
import 'package:hexta_push/src/android_display.dart';
import 'package:hexta_push/src/config.dart';
import 'package:hexta_push/src/device.dart';
import 'package:hexta_push/src/message.dart';
import 'package:hexta_push/src/picture.dart';
import 'package:hexta_push/src/receipts.dart';
import 'package:hexta_push/src/registration.dart';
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
  /// configuration is not valid.
  ///
  /// [notifications] is the app's own `FlutterLocalNotificationsPlugin`
  /// when it has one (with [HextaPushConfig.appForwardsEvents] the app
  /// initialises it and forwards its taps): channels are created and campaign
  /// pushes drawn through that instance. [messaging], [fetchImage] and
  /// [deviceInfo] replace the real ones (tests).
  HextaPush(
    this.config, {
    FirebaseMessaging? messaging,
    FlutterLocalNotificationsPlugin? notifications,
    HextaPushImageFetcher? fetchImage,
    HextaPushDeviceInfoReader? deviceInfo,
  }) : _messagingOverride = messaging,
       _notifications = notifications ?? FlutterLocalNotificationsPlugin(),
       _fetchImage = fetchImage ?? fetchNotificationImage,
       _deviceInfo = deviceInfo ?? readDeviceInfo,
       _router = HextaPushTapRouter(
         onOpen: config.onOpen,
         onLink: config.onLink,
         onTap: config.onTap,
         holdLinks: config.holdLinksUntilReady,
       ) {
    _throwIfInvalid(config);
    _registrar = HextaPushRegistrar(
      platform: _isApple ? HextaPushPlatform.ios : HextaPushPlatform.android,
      language: currentLanguage,
      timeZone: () async => (await _deviceInfo()).timeZone,
      onToken: config.onToken,
      enabled: config.registrationEnabled,
    );
  }

  /// The configuration this client was built with.
  final HextaPushConfig config;

  final FirebaseMessaging? _messagingOverride;
  final FlutterLocalNotificationsPlugin _notifications;
  final HextaPushImageFetcher _fetchImage;
  final HextaPushDeviceInfoReader _deviceInfo;
  final HextaPushTapRouter _router;
  late final HextaPushRegistrar _registrar;
  final _subscriptions = <StreamSubscription<Object?>>[];
  _RegistrationObserver? _observer;
  bool _isInitialised = false;

  /// The newest token seen, or null until Firebase has one.
  String? get token => _registrar.token;

  /// The registration last handed to [HextaPushConfig.onToken] without an
  /// error, or null.
  HextaPushRegistration? get lastRegistration => _registrar.lastSent;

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

    _subscriptions.add(
      _messaging.onTokenRefresh.listen(
        (token) => unawaited(_registrar.register(token)),
      ),
    );
    // Fetching the first token can wait seconds for Apple's token; don't hold
    // up start-up for it.
    unawaited(refreshRegistration());
    // The phone's language or time zone may change while the app is away;
    // register again when it comes back if either did.
    _observer = _RegistrationObserver(
      () => unawaited(_registrar.registerIfChanged()),
    );
    WidgetsBinding.instance.addObserver(_observer!);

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

  /// Gets the token and calls [HextaPushConfig.onToken] again, changed or
  /// not: after sign-in, or when the person changes the app's language.
  Future<void> refreshRegistration() async {
    if (kIsWeb) return;
    try {
      if (_isApple && !await _waitForApnsToken()) return;
      final token = await _messaging.getToken();
      if (token != null) await _registrar.register(token);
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
    _registrar.forget();
    await _messaging.deleteToken();
  }

  /// Calls [HextaPushConfig.onToken] only if the language or time zone has
  /// changed since the last registration (the package already checks when the
  /// app comes back to the foreground). Returns whether it was called.
  Future<bool> registerIfChanged() => _registrar.registerIfChanged();

  /// The app can navigate now: hands over a link held since start-up (see
  /// [HextaPushConfig.holdLinksUntilReady]).
  void ready() => _router.ready();

  /// A push that arrived while the app is open. On Android a campaign push is
  /// reported as delivered (see [HextaPushConfig.deliveredUrl], not waited
  /// for) and drawn (iPhone shows it itself, see
  /// [HextaPushConfig.showInForegroundOnIos], and its extension reports it).
  /// Returns whether it was a campaign push; other pushes are left to the
  /// app.
  Future<bool> handleForegroundMessage(RemoteMessage message) async {
    final campaign = _parse(message);
    if (campaign == null) return false;
    if (!_isAndroid) return true;
    unawaited(_reportDelivered(campaign, config));
    if (drawsOnAndroid(
      inForeground: true,
      hasNotificationBlock: message.notification != null,
    )) {
      final device = await _deviceInfo();
      await drawOnAndroid(
        _notifications,
        campaign,
        config,
        fetchImage: _fetchImage,
        isDarkMode: device.resolvedIsDarkMode,
        cache: _pictureCache(device),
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

  /// A tap the app received from its own local notifications plugin, given
  /// as the notification's payload (`NotificationResponse.payload`, or a
  /// payload the app kept): the same as [handleNotificationResponse] without
  /// building a `NotificationResponse`. Returns whether it was a campaign push
  /// this package drew; other payloads are left to the app.
  bool handleNotificationPayload(String? payload) {
    final campaign = HextaPushMessage.fromPayload(payload);
    if (campaign == null) return false;
    _router.route(campaign);
    return true;
  }

  /// Whether registrations are sent to [HextaPushConfig.onToken] (see
  /// [HextaPushConfig.registrationEnabled] and [setRegistrationEnabled]).
  bool get isRegistrationEnabled => _registrar.isEnabled;

  /// Pauses or resumes registration: false after sign-out (the package keeps
  /// the token but stops calling [HextaPushConfig.onToken], so it doesn't fail
  /// on every return to the foreground), true after sign-in, which sends the
  /// registration at once (fetching the token if there is none yet).
  Future<void> setRegistrationEnabled({required bool enabled}) async {
    if (kIsWeb) return;
    final sent = await _registrar.setEnabled(enabled: enabled);
    if (enabled && !sent && _registrar.token == null && _isInitialised) {
      await refreshRegistration();
    }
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

  /// Stops listening to Firebase and to the app's lifecycle.
  Future<void> dispose() async {
    final observer = _observer;
    if (observer != null) WidgetsBinding.instance.removeObserver(observer);
    _observer = null;
    for (final subscription in _subscriptions) {
      await subscription.cancel();
    }
    _subscriptions.clear();
  }

  /// A campaign push that arrived while the app was in the background or
  /// closed: on Android it is reported as delivered (see
  /// [HextaPushConfig.deliveredUrl]) and drawn, unless Android already drew it
  /// from a `notification` block. Call it from the app's top-level background
  /// handler, with the same configuration the app uses (its callbacks are not
  /// called here: this runs in a separate isolate). Waits for the report and
  /// the drawing, as the isolate may stop as soon as this returns. Returns
  /// whether it was a campaign push. Never throws.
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
    HextaPushDeviceInfoReader deviceInfo = readDeviceInfo,
  }) async {
    final campaign = _parse(message);
    if (campaign == null) return false;
    if (!_isAndroid) return true;
    try {
      _throwIfInvalid(config);
      DartPluginRegistrant.ensureInitialized();
      // Started first, so it runs while the picture downloads.
      final delivered = _reportDelivered(campaign, config);
      if (drawsOnAndroid(
        inForeground: false,
        hasNotificationBlock: message.notification != null,
      )) {
        final plugin = notifications ?? FlutterLocalNotificationsPlugin();
        await plugin.initialize(settings: _initializationSettings(config));
        await _createChannels(plugin, config);
        final device = await deviceInfo();
        await drawOnAndroid(
          plugin,
          campaign,
          config,
          fetchImage: fetchImage,
          isDarkMode: device.resolvedIsDarkMode,
          cache: _pictureCache(device),
        );
      }
      await delivered;
    } on Object catch (error, stackTrace) {
      developer.log(
        'Campaign push not handled in the background',
        name: 'hexta_push',
        error: error,
        stackTrace: stackTrace,
      );
    }
    return true;
  }

  /// The language sent with the token: the app's override, or the phone's
  /// language as a BCP 47 tag (such as `ta-IN`).
  String currentLanguage() {
    final override = config.language?.call().trim();
    if (override != null && override.isNotEmpty) return override;
    return languageTag(WidgetsBinding.instance.platformDispatcher.locale);
  }

  /// Reports [campaign] as delivered when the configuration has an address.
  static Future<bool> _reportDelivered(
    HextaPushMessage campaign,
    HextaPushConfig config,
  ) async {
    final url = config.deliveredUrl;
    if (url == null) return false;
    return sendDeliveryReceipt(url, campaign, timeout: config.receiptTimeout);
  }

  /// Pictures go under the app's cache folder; null when it is unknown (the
  /// picture is then handed over as bytes).
  static HextaPushPictureCache? _pictureCache(HextaPushDeviceInfo device) {
    final cacheDir = device.cacheDir;
    if (cacheDir == null) return null;
    return HextaPushPictureCache(
      Directory('$cacheDir${Platform.pathSeparator}hexta_push'),
    );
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

/// Tells the package when the phone's language may have changed, or the app
/// came back to the foreground (the time zone may have changed meanwhile).
class _RegistrationObserver with WidgetsBindingObserver {
  _RegistrationObserver(this._onChange);

  final void Function() _onChange;

  @override
  void didChangeLocales(List<Locale>? locales) => _onChange();

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.resumed) _onChange();
  }
}

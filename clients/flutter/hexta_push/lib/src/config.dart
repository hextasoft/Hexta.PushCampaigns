import 'dart:async';
import 'dart:ui' show Color;

/// How strongly a channel's notifications interrupt the person (Android 8 and
/// later; ignored on iPhone).
///
/// Android fixes a channel's importance when the channel is first created: a
/// later change in configuration does not reach phones that already have it.
/// To change it, use a new channel id.
enum HextaPushImportance {
  /// Shown in the tray without sound.
  low,

  /// Shown in the tray with sound.
  normal,

  /// Pops up at the top of the screen with sound.
  high,
}

/// The device platform reported with a token. [wireName] matches the device
/// names the server uses (`PUT /devices` platform: `android`, `ios`).
enum HextaPushPlatform {
  /// An Android phone or tablet.
  android('android'),

  /// An iPhone or iPad.
  ios('ios');

  const HextaPushPlatform(this.wireName);

  /// The name sent to the server.
  final String wireName;
}

/// One notification channel: what the person sees in the system settings
/// (for example "Offers and tips"), and how loud it is.
class HextaPushChannel {
  /// A channel with a stable [id] and the [name] shown in system settings.
  const HextaPushChannel({
    required this.id,
    required this.name,
    this.description,
    this.importance = HextaPushImportance.normal,
  });

  /// The channel id the server names in a message's `channel` data key.
  /// Never change it once shipped; Android keeps the old channel.
  final String id;

  /// The name shown in the system notification settings.
  final String name;

  /// The line shown under the name in the system notification settings.
  final String? description;

  /// How strongly the channel interrupts. Fixed on Android once created.
  final HextaPushImportance importance;
}

/// Called with this device's push token: the app registers it with its own
/// server, together with the platform and the language to send campaigns in.
/// Called at start-up, when Firebase replaces the token, and on
/// `refreshRegistration`.
typedef HextaPushTokenCallback =
    FutureOr<void> Function(
      String token,
      HextaPushPlatform platform,
      String language,
    );

/// Called when the person taps a campaign notification: the app reports
/// "opened" to its server (`POST /opened` with [campaignId] and [openToken]).
/// [link] is the message's link, if any.
typedef HextaPushOpenCallback =
    FutureOr<void> Function(
      String campaignId, {
      String? openToken,
      String? link,
    });

/// Called with a tapped notification's link: the app navigates to it. A link
/// is passed as the server sent it: a link key configured on the server (such
/// as `plan`, which the app maps to a screen), an https address, an in-app
/// path or an app link.
typedef HextaPushLinkCallback = FutureOr<void> Function(String link);

/// Called when the person turns a channel on or off in the app (for example
/// "Offers and tips"): the app saves the choice on its server, which is what
/// actually stops campaigns being sent.
typedef HextaPushPreferenceCallback =
    FutureOr<void> Function(String channelId, {required bool enabled});

/// Whether the person still wants notifications on a channel. The package asks
/// before drawing a message on Android and skips it when this says no. It also
/// runs in the background handler, so read the choice from storage, not from
/// state that only exists while the app is open.
typedef HextaPushChannelEnabledCheck =
    FutureOr<bool> Function(String channelId);

/// Everything the package needs from the app. Nothing in the package names a
/// product: channels, icon, colour and what to do on a token or a tap all come
/// from here.
///
/// ```dart
/// final config = HextaPushConfig(
///   channels: const [
///     HextaPushChannel(
///       id: 'orders',
///       name: 'Orders',
///       importance: HextaPushImportance.high,
///     ),
///     HextaPushChannel(id: 'offers', name: 'Offers and tips'),
///   ],
///   defaultChannelId: 'offers',
///   androidIcon: '@drawable/ic_stat_notify',
///   onToken: (token, platform, language) => api.registerDevice(...),
///   onOpen: (campaignId, {openToken, link}) =>
///       api.reportOpened(campaignId, openToken),
///   onLink: (link) => router.go(routeForLink(link)),
/// );
/// ```
class HextaPushConfig {
  /// A configuration; check it with [validate] (the `HextaPush` constructor
  /// does).
  const HextaPushConfig({
    required this.channels,
    required this.defaultChannelId,
    this.androidIcon = '@mipmap/ic_launcher',
    this.color,
    this.onToken,
    this.onOpen,
    this.onLink,
    this.onPreferenceChanged,
    this.isChannelEnabled,
    this.language,
    this.imageTimeout = const Duration(seconds: 8),
    this.imageMaxBytes = 1024 * 1024,
    this.requestPermissionOnInit = true,
    this.showInForegroundOnIos = true,
    this.holdLinksUntilReady = false,
    this.appForwardsEvents = false,
  });

  /// The channels the app offers. Created on Android at start-up.
  final List<HextaPushChannel> channels;

  /// The channel used when a message names none, or one the app doesn't have.
  final String defaultChannelId;

  /// The Android small icon, a drawable resource such as
  /// `@drawable/ic_stat_notify` (white on transparent).
  final String androidIcon;

  /// The Android accent colour of the icon and app name.
  final Color? color;

  /// See [HextaPushTokenCallback].
  final HextaPushTokenCallback? onToken;

  /// See [HextaPushOpenCallback].
  final HextaPushOpenCallback? onOpen;

  /// See [HextaPushLinkCallback].
  final HextaPushLinkCallback? onLink;

  /// See [HextaPushPreferenceCallback].
  final HextaPushPreferenceCallback? onPreferenceChanged;

  /// See [HextaPushChannelEnabledCheck]. Null: every channel is drawn.
  final HextaPushChannelEnabledCheck? isChannelEnabled;

  /// The language to send campaigns in, such as `ta` (the person's choice in
  /// the app). Null: the device language.
  final String Function()? language;

  /// How long a message's picture may take to download before the
  /// notification is shown without it.
  final Duration imageTimeout;

  /// The largest picture downloaded, in bytes; bigger ones are skipped.
  final int imageMaxBytes;

  /// Whether `init` asks for notification permission. False: the app asks
  /// later, at a better moment, with `requestPermission`.
  final bool requestPermissionOnInit;

  /// Whether an iPhone shows a campaign that arrives while the app is open.
  final bool showInForegroundOnIos;

  /// Whether links wait for `ready()` (for example until the app's router and
  /// sign-in are set up after a cold start). "Opened" is reported at once.
  final bool holdLinksUntilReady;

  /// For apps that already have push code: the package then neither listens
  /// to Firebase nor initialises the local notifications plugin, and the app
  /// forwards messages and taps to it (`handleForegroundMessage`,
  /// `handleOpenedMessage`, `handleNotificationResponse`).
  final bool appForwardsEvents;

  /// The channel with [id], or null when the app has none by that id.
  HextaPushChannel? channelById(String? id) {
    if (id == null) return null;
    for (final channel in channels) {
      if (channel.id == id) return channel;
    }
    return null;
  }

  /// The channel a message naming [id] is shown on: that channel when the app
  /// has it, otherwise the default.
  HextaPushChannel channelFor(String? id) =>
      channelById(id) ?? channelById(defaultChannelId)!;

  /// Every problem with this configuration, or an empty list.
  List<String> validate() {
    final problems = <String>[];
    if (channels.isEmpty) {
      problems.add('At least one channel is needed.');
    }
    final seenIds = <String>{};
    for (final channel in channels) {
      if (channel.id.trim().isEmpty) {
        problems.add('A channel has an empty id.');
      } else if (channel.id.trim() != channel.id) {
        problems.add('Channel id "${channel.id}" has spaces around it.');
      } else if (!seenIds.add(channel.id)) {
        problems.add('Channel id "${channel.id}" is used twice.');
      }
      if (channel.name.trim().isEmpty) {
        problems.add('Channel "${channel.id}" has no name.');
      }
    }
    if (channels.isNotEmpty && channelById(defaultChannelId) == null) {
      problems.add(
        'The default channel "$defaultChannelId" is not one of the channels.',
      );
    }
    if (androidIcon.trim().isEmpty) {
      problems.add('The Android icon is empty.');
    }
    if (imageTimeout <= Duration.zero) {
      problems.add('The picture download time limit must be above zero.');
    }
    if (imageMaxBytes <= 0) {
      problems.add('The picture size limit must be above zero.');
    }
    return problems;
  }
}

/// Thrown when a [HextaPushConfig] is not valid; [problems] lists every one.
class HextaPushConfigException implements Exception {
  /// An exception listing [problems].
  const HextaPushConfigException(this.problems);

  /// What is wrong, one sentence each.
  final List<String> problems;

  @override
  String toString() =>
      'HextaPushConfigException: invalid push configuration: '
      '${problems.join(' ')}';
}

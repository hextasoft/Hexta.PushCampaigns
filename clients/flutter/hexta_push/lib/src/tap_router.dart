import 'dart:async';
import 'dart:developer' as developer;

import 'package:hexta_push/src/config.dart';
import 'package:hexta_push/src/message.dart';

/// Turns a tapped campaign notification into the app's callbacks: "opened"
/// (always) and the link (when the message has one).
///
/// A tap that reaches the app twice — a cold start reported both by Firebase
/// and by the local notifications plugin — is handled once. Links can be held
/// until [ready] when the app isn't able to navigate yet.
class HextaPushTapRouter {
  /// A router calling [onOpen], [onTap] and [onLink]; links wait for [ready]
  /// when [holdLinks] is true.
  HextaPushTapRouter({
    this.onOpen,
    this.onLink,
    this.onTap,
    bool holdLinks = false,
  }) : _isReady = !holdLinks;

  /// See `HextaPushConfig.onOpen`.
  final HextaPushOpenCallback? onOpen;

  /// See `HextaPushConfig.onLink`.
  final HextaPushLinkCallback? onLink;

  /// See `HextaPushConfig.onTap`.
  final HextaPushTapCallback? onTap;

  bool _isReady;
  String? _heldLink;
  final _handledTaps = <String>{};

  /// The link waiting for [ready], if any (only the latest tap's is kept).
  String? get heldLink => _heldLink;

  /// Routes a tap on [message]. Returns false when this tap was already
  /// handled.
  bool route(HextaPushMessage message) {
    if (!_handledTaps.add(message.tapKey)) return false;
    _call(
      () => onOpen?.call(
        message.campaignId,
        openToken: message.openToken,
        link: message.link,
      ),
      'onOpen',
    );
    _call(() => onTap?.call(message), 'onTap');
    final link = message.link;
    if (link != null) {
      if (_isReady) {
        _call(() => onLink?.call(link), 'onLink');
      } else {
        _heldLink = link;
      }
    }
    return true;
  }

  /// The app can navigate now: hands over the held link, and passes later
  /// links on at once.
  void ready() {
    _isReady = true;
    final link = _heldLink;
    _heldLink = null;
    if (link != null) _call(() => onLink?.call(link), 'onLink');
  }

  /// Runs an app callback so that its failure (thrown or asynchronous) is
  /// logged and never breaks the push handling.
  static void _call(FutureOr<void> Function() callback, String name) {
    try {
      final result = callback();
      if (result is Future<void>) {
        unawaited(
          result.catchError((Object error, StackTrace stackTrace) {
            _log(name, error, stackTrace);
          }),
        );
      }
    } on Object catch (error, stackTrace) {
      _log(name, error, stackTrace);
    }
  }

  static void _log(String name, Object error, StackTrace stackTrace) =>
      developer.log(
        '$name failed',
        name: 'hexta_push',
        error: error,
        stackTrace: stackTrace,
      );
}

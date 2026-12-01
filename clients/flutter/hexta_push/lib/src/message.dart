import 'dart:convert';

/// The data keys of a campaign push: the contract between the server and this
/// package (docs/http-api.md, "Push payload"). Every value is a string
/// (Firebase data values always are).
abstract final class HextaPushKeys {
  /// The campaign's id. A message with it is a campaign push; messages without
  /// it are left to the app.
  static const campaignId = 'campaignId';

  /// The title (Android draws it from here; iPhone shows the alert's title).
  static const title = 'title';

  /// The text under the title.
  static const body = 'body';

  /// An https address of the picture (optional), made for a light screen. Also
  /// used in dark mode when there is no [imageDark].
  static const image = 'image';

  /// An https address of the picture for a phone in dark mode (optional).
  /// Used in light mode only when there is no [image].
  static const imageDark = 'imageDark';

  /// Where a tap takes the person: a link key configured on the server (such
  /// as `plan`, which the app maps to a screen) or an https address.
  static const link = 'link';

  /// The id of the Android channel to show the message on (`offers` for
  /// campaigns).
  static const channel = 'channel';

  /// A signed token sent back with "delivered" (`POST /delivered`) and
  /// "opened" (`POST /opened`), so both can be reported without sign-in.
  static const openToken = 'openToken';
}

/// A campaign push read from a message's data.
class HextaPushMessage {
  /// A message; normally built by [fromData].
  const HextaPushMessage({
    required this.data,
    required this.campaignId,
    this.title,
    this.body,
    this.imageUrl,
    this.imageDarkUrl,
    this.link,
    this.channelId,
    this.openToken,
    this.messageId,
  });

  /// The campaign's id, reported back with "opened".
  final String campaignId;

  /// The title, or null.
  final String? title;

  /// The text, or null.
  final String? body;

  /// The picture's https address, or null (also when the server sent an
  /// address that isn't https).
  final String? imageUrl;

  /// The dark-mode picture's https address, or null (likewise).
  final String? imageDarkUrl;

  /// The picture to show: in dark mode the dark picture, else the light one;
  /// each falls back to the other. Null when the message has neither.
  String? imageUrlFor({required bool isDarkMode}) =>
      isDarkMode ? imageDarkUrl ?? imageUrl : imageUrl ?? imageDarkUrl;

  /// The link as the server sent it (see [isSafeLink]), or null.
  final String? link;

  /// The channel id the message names, or null.
  final String? channelId;

  /// The signed token for the "opened" report, or null.
  final String? openToken;

  /// Firebase's id for this delivery, when known. Used to count one tap once.
  final String? messageId;

  /// The message's data as received, kept as the notification's tap payload.
  final Map<String, String> data;

  /// Reads a campaign push from a message's [data]. Null when the data has no
  /// [HextaPushKeys.campaignId] (not a campaign push), or nothing to show.
  ///
  /// On iPhone the title and body usually come in the alert rather than the
  /// data; pass them as [notificationTitle] and [notificationBody]. The data's
  /// own values win when both are present.
  static HextaPushMessage? fromData(
    Map<String, dynamic>? data, {
    String? notificationTitle,
    String? notificationBody,
    String? messageId,
  }) {
    if (data == null) return null;
    final strings = <String, String>{
      for (final entry in data.entries)
        if (entry.value is String) entry.key: entry.value as String,
    };
    final campaignId = _text(strings[HextaPushKeys.campaignId]);
    if (campaignId == null) return null;
    final title =
        _text(strings[HextaPushKeys.title]) ?? _text(notificationTitle);
    final body = _text(strings[HextaPushKeys.body]) ?? _text(notificationBody);
    if (title == null && body == null) return null;
    final image = _text(strings[HextaPushKeys.image]);
    final imageDark = _text(strings[HextaPushKeys.imageDark]);
    final link = _text(strings[HextaPushKeys.link]);
    return HextaPushMessage(
      data: strings,
      campaignId: campaignId,
      title: title,
      body: body,
      imageUrl: image != null && isHttpsUrl(image) ? image : null,
      imageDarkUrl: imageDark != null && isHttpsUrl(imageDark)
          ? imageDark
          : null,
      link: link != null && isSafeLink(link) ? link : null,
      channelId: _text(strings[HextaPushKeys.channel]),
      openToken: _text(strings[HextaPushKeys.openToken]),
      messageId: _text(messageId),
    );
  }

  /// Whether [data] is a campaign push (it has a campaign id).
  static bool isCampaignPush(Map<String, dynamic> data) {
    final campaignId = data[HextaPushKeys.campaignId];
    return campaignId is String && campaignId.trim().isNotEmpty;
  }

  /// The data as a local notification's payload: JSON, so links with `?` and
  /// `&` come back intact on a tap.
  String toPayload() => jsonEncode({
    ...data,
    if (messageId != null) _messageIdPayloadKey: messageId,
  });

  /// The message back from a tapped local notification's [payload]; null when
  /// it isn't a campaign push this package drew.
  static HextaPushMessage? fromPayload(String? payload) {
    if (payload == null || payload.isEmpty) return null;
    final Object? decoded;
    try {
      decoded = jsonDecode(payload);
    } on FormatException {
      return null;
    }
    if (decoded is! Map<String, dynamic>) return null;
    final messageId = decoded.remove(_messageIdPayloadKey);
    return fromData(
      decoded,
      messageId: messageId is String ? messageId : null,
    );
  }

  /// A stable notification id: the same campaign always replaces its own
  /// notification instead of showing twice. FNV-1a, because String.hashCode
  /// may differ between isolates and runs.
  int get notificationId {
    var hash = 0x811c9dc5;
    for (final unit in campaignId.codeUnits) {
      hash = ((hash ^ unit) * 0x01000193) & 0x7fffffff;
    }
    return hash;
  }

  /// What identifies one tap of this message, so one tap reported through two
  /// routes (Firebase and the local plugin) counts once.
  String get tapKey => messageId ?? 'c$campaignId';

  static const _messageIdPayloadKey = '_hextaPushMessageId';

  static String? _text(String? value) {
    final trimmed = value?.trim();
    return trimmed == null || trimmed.isEmpty ? null : trimmed;
  }
}

/// Whether [url] is an absolute https address.
bool isHttpsUrl(String url) {
  final uri = Uri.tryParse(url);
  return uri != null && uri.scheme == 'https' && uri.host.isNotEmpty;
}

/// Whether [link] may be handed to the app as it is. Accepted: a link key
/// (`plan`), an in-app path (`/plan`), an https address, or an app link
/// (`myapp://orders/1042`). Refused, as a safety net: plain http, script,
/// data, file and Android intent links, and protocol-relative addresses
/// (`//host`).
bool isSafeLink(String link) {
  if (link.startsWith('//')) return false;
  final uri = Uri.tryParse(link);
  if (uri == null) return false;
  if (!uri.hasScheme) return true;
  const refused = {'http', 'javascript', 'data', 'file', 'vbscript', 'intent'};
  if (refused.contains(uri.scheme)) return false;
  if (uri.scheme == 'https') return uri.host.isNotEmpty;
  return true;
}

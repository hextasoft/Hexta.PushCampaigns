import 'dart:async';
import 'dart:developer' as developer;
import 'dart:io';
import 'dart:typed_data';

import 'package:hexta_push/src/message.dart';

/// Downloads a picture; null when it can't be had in time, is too big or is
/// not a picture.
typedef HextaPushImageFetcher =
    Future<Uint8List?> Function(
      String url, {
      required Duration timeout,
      required int maxBytes,
    });

/// Picture types Android and iOS notifications can show. SVG is not one.
const _pictureTypes = {
  'image/jpeg',
  'image/jpg',
  'image/png',
  'image/webp',
  'image/gif',
  'image/bmp',
};

/// Types some servers and buckets send for any file; the address's extension
/// decides then.
const _genericTypes = {'application/octet-stream', 'binary/octet-stream'};

const _pictureExtensions = {'jpg', 'jpeg', 'png', 'webp', 'gif', 'bmp'};

/// Whether a response with [mimeType] (`image/png`, or null when the server
/// sent none) for [uri] is a picture a notification can show. A generic or
/// missing type is accepted only when the address ends in a picture extension.
bool isPictureResponse(String? mimeType, Uri uri) {
  final type = mimeType?.toLowerCase();
  if (type != null && _pictureTypes.contains(type)) return true;
  if (type != null && !_genericTypes.contains(type)) return false;
  final path = uri.path.toLowerCase();
  final dot = path.lastIndexOf('.');
  return dot >= 0 && _pictureExtensions.contains(path.substring(dot + 1));
}

/// Downloads the picture at [url] for a notification: https only (unless
/// [requireHttps] is false, for tests), status 200, a picture type, within
/// [timeout] in all, at most [maxBytes] (stopped as soon as it is bigger).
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
      if (!isPictureResponse(response.headers.contentType?.mimeType, uri)) {
        return null;
      }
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

/// Downloaded pictures in the app's cache folder. Android reads the picture
/// from the file when it draws the notification (so the bytes don't cross to
/// the native side twice, as picture and as icon). Old files are removed on
/// every save, so the folder never grows.
class HextaPushPictureCache {
  /// A cache in [directory] (normally `<cache folder>/hexta_push`).
  HextaPushPictureCache(
    this.directory, {
    this.maxAge = const Duration(days: 1),
    this.maxFiles = 20,
    DateTime Function()? now,
  }) : _now = now ?? DateTime.now;

  /// The folder the pictures are saved in.
  final Directory directory;

  /// Files older than this are removed.
  final Duration maxAge;

  /// At most this many pictures are kept; the oldest go first.
  final int maxFiles;

  final DateTime Function() _now;

  /// The file the picture from [url] is saved as.
  File fileFor(String url) =>
      File('${directory.path}${Platform.pathSeparator}${_hash(url)}.img');

  /// Saves [bytes] downloaded from [url] and removes old pictures. Written to
  /// a temporary name first, so a reader never sees half a file. Returns the
  /// file, or null when it can't be written.
  Future<File?> save(String url, Uint8List bytes) async {
    try {
      await directory.create(recursive: true);
      final file = fileFor(url);
      final partial = File(
        '${file.path}.${_now().microsecondsSinceEpoch}.part',
      );
      await partial.writeAsBytes(bytes, flush: true);
      await partial.rename(file.path);
      await cleanUp(keep: file.path);
      return file;
    } on Object catch (error) {
      developer.log('Picture not saved', name: 'hexta_push', error: error);
      return null;
    }
  }

  /// Removes files older than [maxAge], then the oldest beyond [maxFiles].
  /// [keep] is never removed. Never throws.
  Future<void> cleanUp({String? keep}) async {
    try {
      if (!directory.existsSync()) return;
      final files = <File, DateTime>{};
      await for (final entity in directory.list()) {
        if (entity is! File || entity.path == keep) continue;
        files[entity] = entity.statSync().modified;
      }
      final oldest = _now().subtract(maxAge);
      final kept = <MapEntry<File, DateTime>>[];
      for (final entry in files.entries) {
        if (entry.value.isBefore(oldest)) {
          await _delete(entry.key);
        } else {
          kept.add(entry);
        }
      }
      final room = keep == null ? maxFiles : maxFiles - 1;
      if (kept.length > room) {
        kept.sort((a, b) => a.value.compareTo(b.value));
        for (final entry in kept.take(kept.length - room)) {
          await _delete(entry.key);
        }
      }
    } on Object catch (error) {
      developer.log('Pictures not cleaned', name: 'hexta_push', error: error);
    }
  }

  static Future<void> _delete(File file) async {
    try {
      await file.delete();
    } on FileSystemException {
      // Already gone (another isolate cleaned it).
    }
  }

  /// FNV-1a, stable across isolates and runs (String.hashCode is not).
  static String _hash(String value) {
    var hash = 0x811c9dc5;
    for (final unit in value.codeUnits) {
      hash = ((hash ^ unit) * 0x01000193) & 0xffffffff;
    }
    return hash.toRadixString(16).padLeft(8, '0');
  }
}

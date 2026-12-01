import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:hexta_push/hexta_push.dart';

void main() {
  group('isPictureResponse', () {
    final jpg = Uri.parse('https://cdn.example.com/a/pongal.JPG');
    final noExtension = Uri.parse('https://cdn.example.com/a/pongal');

    test('accepts picture types notifications can show', () {
      for (final type in [
        'image/jpeg',
        'image/png',
        'image/webp',
        'IMAGE/GIF',
      ]) {
        expect(isPictureResponse(type, noExtension), isTrue, reason: type);
      }
    });

    test('refuses pages, SVG and other files', () {
      for (final type in ['text/html', 'image/svg+xml', 'application/json']) {
        expect(isPictureResponse(type, jpg), isFalse, reason: type);
      }
    });

    test('a generic or missing type needs a picture extension', () {
      expect(isPictureResponse('application/octet-stream', jpg), isTrue);
      expect(isPictureResponse(null, jpg), isTrue);
      expect(isPictureResponse('binary/octet-stream', noExtension), isFalse);
      expect(isPictureResponse(null, noExtension), isFalse);
    });
  });

  group('fetchNotificationImage', () {
    late HttpServer server;
    late String baseUrl;

    setUp(() async {
      server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
      baseUrl = 'http://${server.address.address}:${server.port}';
      server.listen((request) async {
        final response = request.response;
        switch (request.uri.path) {
          case '/small.jpg':
            response.headers.contentType = ContentType('image', 'jpeg');
            response.add(List.filled(100, 7));
          case '/generic.png':
            response.headers.contentType = ContentType(
              'application',
              'octet-stream',
            );
            response.add(List.filled(50, 7));
          case '/page.jpg':
            // A login or error page served with 200 at the picture's address.
            response.headers.contentType = ContentType.html;
            response.write('<html>Sign in</html>');
          case '/big.jpg':
            response.headers.contentType = ContentType('image', 'jpeg');
            response.add(List.filled(5000, 7));
          case '/big-streamed.jpg':
            // No length up front: the limit must stop the download midway.
            response.headers.contentType = ContentType('image', 'jpeg');
            response.bufferOutput = false;
            for (var i = 0; i < 10; i++) {
              response.add(List.filled(400, 7));
              await response.flush();
            }
          case '/slow.jpg':
            response.headers.contentType = ContentType('image', 'jpeg');
            await Future<void>.delayed(const Duration(seconds: 2));
            response.add(List.filled(10, 7));
          case '/moved.jpg':
            response.statusCode = HttpStatus.noContent;
          default:
            response.statusCode = HttpStatus.notFound;
            response.headers.contentType = ContentType('image', 'jpeg');
            response.add(List.filled(10, 7));
        }
        await response.close();
      });
    });

    tearDown(() => server.close(force: true));

    Future<Uint8List?> fetch(
      String path, {
      Duration timeout = const Duration(seconds: 5),
      int maxBytes = 1000,
    }) => fetchNotificationImage(
      '$baseUrl$path',
      timeout: timeout,
      maxBytes: maxBytes,
      requireHttps: false,
    );

    test('returns the bytes of a picture', () async {
      expect(await fetch('/small.jpg'), hasLength(100));
    });

    test('accepts a generic type when the address names a picture', () async {
      expect(await fetch('/generic.png'), hasLength(50));
    });

    test('refuses a page served at a picture address', () async {
      expect(await fetch('/page.jpg'), isNull);
    });

    test('skips a picture over the size limit', () async {
      expect(await fetch('/big.jpg'), isNull);
    });

    test('stops a download without a length once it is too big', () async {
      expect(await fetch('/big-streamed.jpg'), isNull);
      expect(await fetch('/big-streamed.jpg', maxBytes: 4000), hasLength(4000));
    });

    test('gives up after the time limit', () async {
      final watch = Stopwatch()..start();
      expect(
        await fetch('/slow.jpg', timeout: const Duration(milliseconds: 200)),
        isNull,
      );
      expect(watch.elapsed, lessThan(const Duration(seconds: 2)));
    });

    test('needs status 200', () async {
      expect(await fetch('/missing.jpg'), isNull);
      expect(await fetch('/moved.jpg'), isNull);
    });

    test('refuses plain http unless told otherwise', () async {
      expect(
        await fetchNotificationImage(
          '$baseUrl/small.jpg',
          timeout: const Duration(seconds: 5),
          maxBytes: 1000,
        ),
        isNull,
      );
    });
  });

  group('HextaPushPictureCache', () {
    late Directory temp;
    late Directory folder;

    setUp(() async {
      temp = await Directory.systemTemp.createTemp('hexta_push_cache');
      folder = Directory('${temp.path}${Platform.pathSeparator}hexta_push');
    });

    tearDown(() => temp.delete(recursive: true));

    List<String> names() =>
        folder.listSync().map((x) => x.uri.pathSegments.last).toList()..sort();

    test('saves the picture whole, under a stable name', () async {
      final cache = HextaPushPictureCache(folder);
      const url = 'https://cdn.example.com/pongal.jpg';
      final file = await cache.save(url, Uint8List.fromList([1, 2, 3]));
      expect(file!.path, cache.fileFor(url).path);
      expect(file.readAsBytesSync(), [1, 2, 3]);
      expect(names(), [file.uri.pathSegments.last]);
      expect(names().single, isNot(endsWith('.part')));
    });

    test('removes pictures older than the age limit', () async {
      final cache = HextaPushPictureCache(folder);
      final old = await cache.save('https://x.example/old.jpg', Uint8List(1));
      old!.setLastModifiedSync(
        DateTime.now().subtract(const Duration(days: 2)),
      );
      final fresh = await cache.save(
        'https://x.example/new.jpg',
        Uint8List(1),
      );
      expect(old.existsSync(), isFalse);
      expect(fresh!.existsSync(), isTrue);
    });

    test('keeps at most the file limit, the newest and the new one', () async {
      final cache = HextaPushPictureCache(folder, maxFiles: 3);
      final start = DateTime.now().subtract(const Duration(hours: 5));
      final files = <File>[];
      for (var i = 0; i < 5; i++) {
        final file = await cache.save('https://x.example/$i.jpg', Uint8List(1));
        file!.setLastModifiedSync(start.add(Duration(hours: i)));
        files.add(file);
      }
      final newest = await cache.save(
        'https://x.example/newest.jpg',
        Uint8List(1),
      );
      expect(names(), hasLength(3));
      expect(newest!.existsSync(), isTrue);
      expect(files[4].existsSync(), isTrue);
      expect(files[3].existsSync(), isTrue);
      expect(files[0].existsSync(), isFalse);
    });

    test('cleaning a folder that does not exist does nothing', () async {
      await HextaPushPictureCache(folder).cleanUp();
      expect(folder.existsSync(), isFalse);
    });
  });
}

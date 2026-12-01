import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:hexta_push/hexta_push.dart';
import 'package:hexta_push/src/receipts.dart' show debugForgetDeliveryReceipts;

void main() {
  late HttpServer server;
  late Uri delivered;
  late List<Map<String, Object?>> received;
  late List<String?> contentTypes;
  late int status;
  late Duration delay;

  setUp(() async {
    debugForgetDeliveryReceipts();
    received = [];
    contentTypes = [];
    status = HttpStatus.noContent;
    delay = Duration.zero;
    server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    delivered = Uri.parse(
      'http://${server.address.address}:${server.port}/push/delivered',
    );
    server.listen((request) async {
      final body = await utf8.decoder.bind(request).join();
      contentTypes.add(request.headers.contentType?.mimeType);
      received.add({
        'method': request.method,
        'path': request.uri.path,
        ...(jsonDecode(body) as Map<String, Object?>),
      });
      await Future<void>.delayed(delay);
      request.response.statusCode = status;
      await request.response.close();
    });
  });

  tearDown(() => server.close(force: true));

  HextaPushMessage message({String? openToken = 'signed-token-1'}) =>
      HextaPushMessage.fromData({
        'campaignId': 'cmp_42',
        'title': 'Pongal offer',
        'openToken': ?openToken,
      })!;

  Future<bool> send(
    HextaPushMessage message, {
    Duration timeout = const Duration(seconds: 5),
  }) => sendDeliveryReceipt(
    delivered,
    message,
    timeout: timeout,
    requireHttps: false,
  );

  test('posts the campaign and its open token as JSON', () async {
    expect(await send(message()), isTrue);
    expect(received, [
      {
        'method': 'POST',
        'path': '/push/delivered',
        'campaignId': 'cmp_42',
        'openToken': 'signed-token-1',
      },
    ]);
    expect(contentTypes, ['application/json']);
  });

  test('sends one token once, however often the message comes', () async {
    expect(await send(message()), isTrue);
    expect(await send(message()), isFalse);
    expect(await send(message(openToken: 'signed-token-2')), isTrue);
    expect(received.map((x) => x['openToken']), [
      'signed-token-1',
      'signed-token-2',
    ]);
  });

  test('sends nothing without an open token', () async {
    expect(await send(message(openToken: null)), isFalse);
    expect(received, isEmpty);
  });

  test('a refused report is not tried again', () async {
    status = HttpStatus.internalServerError;
    expect(await send(message()), isFalse);
    expect(await send(message()), isFalse);
    expect(received, hasLength(1));
  });

  test('gives up after the time limit', () async {
    delay = const Duration(seconds: 2);
    final watch = Stopwatch()..start();
    expect(
      await send(message(), timeout: const Duration(milliseconds: 200)),
      isFalse,
    );
    expect(watch.elapsed, lessThan(const Duration(seconds: 2)));
  });

  test('needs https unless told otherwise', () async {
    expect(await sendDeliveryReceipt(delivered, message()), isFalse);
    expect(received, isEmpty);
  });

  test('a server that is not there is not an error', () async {
    await server.close(force: true);
    expect(await send(message()), isFalse);
  });
}

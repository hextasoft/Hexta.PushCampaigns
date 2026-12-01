import 'dart:async';
import 'dart:convert';
import 'dart:developer' as developer;
import 'dart:io';

import 'package:flutter/foundation.dart';
import 'package:hexta_push/src/message.dart';

/// The open tokens already reported as delivered in this isolate, newest
/// last, so one message reported through two routes goes once.
final _reported = <String>{};
const _reportedLimit = 200;

/// Reports that [message] reached this phone: `POST url` with
/// `{ "campaignId", "openToken" }`. No sign-in is needed: the server checks
/// the signed open token, and counts each token once however often it comes.
///
/// One attempt, within [timeout], no retries: a lost receipt only makes the
/// "delivered" count low, and an opened message counts as delivered anyway.
/// Messages without an open token, and tokens already reported in this
/// isolate, are not sent. Never throws; returns whether the server accepted
/// it (any 2xx). [requireHttps] is false only in tests.
Future<bool> sendDeliveryReceipt(
  Uri url,
  HextaPushMessage message, {
  Duration timeout = const Duration(seconds: 5),
  bool requireHttps = true,
}) async {
  final openToken = message.openToken;
  if (openToken == null) return false;
  if (url.host.isEmpty) return false;
  if (!(url.isScheme('https') || (!requireHttps && url.isScheme('http')))) {
    return false;
  }
  if (!_reported.add(openToken)) return false;
  if (_reported.length > _reportedLimit) _reported.remove(_reported.first);

  final client = HttpClient()..connectionTimeout = timeout;
  try {
    return await () async {
      final request = await client.postUrl(url);
      request.headers.contentType = ContentType.json;
      request.write(
        jsonEncode({'campaignId': message.campaignId, 'openToken': openToken}),
      );
      final response = await request.close();
      await response.drain<void>();
      return response.statusCode >= 200 && response.statusCode < 300;
    }().timeout(timeout);
  } on Object catch (error) {
    developer.log('Delivery not reported', name: 'hexta_push', error: error);
    return false;
  } finally {
    client.close(force: true);
  }
}

/// Forgets which tokens were reported (tests only).
@visibleForTesting
void debugForgetDeliveryReceipts() => _reported.clear();

import 'dart:ui' show Locale;

import 'package:flutter/services.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:hexta_push/hexta_push.dart';

void main() {
  TestWidgetsFlutterBinding.ensureInitialized();

  group('HextaPushRegistration', () {
    test('is the PUT /devices body', () {
      const registration = HextaPushRegistration(
        token: 'fcm-token',
        platform: HextaPushPlatform.android,
        language: 'ta-IN',
        timeZone: 'Asia/Kolkata',
      );
      expect(registration.toJson(), {
        'token': 'fcm-token',
        'platform': 'android',
        'language': 'ta-IN',
        'timeZone': 'Asia/Kolkata',
      });
    });

    test('leaves out a time zone that is not known', () {
      const registration = HextaPushRegistration(
        token: 'apns-backed-token',
        platform: HextaPushPlatform.ios,
        language: 'en',
      );
      expect(registration.toJson(), {
        'token': 'apns-backed-token',
        'platform': 'ios',
        'language': 'en',
      });
    });
  });

  test('languageTag gives BCP 47 tags', () {
    expect(languageTag(const Locale('ta', 'IN')), 'ta-IN');
    expect(languageTag(const Locale('hi')), 'hi');
    expect(
      languageTag(
        const Locale.fromSubtags(
          languageCode: 'zh',
          scriptCode: 'Hant',
          countryCode: 'TW',
        ),
      ),
      'zh-Hant-TW',
    );
  });

  group('HextaPushRegistrar', () {
    late List<HextaPushRegistration> sent;
    late String language;
    late String? timeZone;
    late bool serverDown;
    late HextaPushRegistrar registrar;

    setUp(() {
      sent = [];
      language = 'ta-IN';
      timeZone = 'Asia/Kolkata';
      serverDown = false;
      registrar = HextaPushRegistrar(
        platform: HextaPushPlatform.android,
        language: () => language,
        timeZone: () async => timeZone,
        onToken: (registration) {
          if (serverDown) throw Exception('offline');
          sent.add(registration);
        },
      );
    });

    test('register always sends, with language and time zone', () async {
      expect(await registrar.register('t1'), isTrue);
      expect(await registrar.register('t1'), isTrue);
      expect(sent, hasLength(2));
      expect(sent.first.toJson(), {
        'token': 't1',
        'platform': 'android',
        'language': 'ta-IN',
        'timeZone': 'Asia/Kolkata',
      });
    });

    test('nothing to re-send before there is a token', () async {
      expect(await registrar.registerIfChanged(), isFalse);
      expect(sent, isEmpty);
    });

    test('re-sends only when the language or time zone changed', () async {
      await registrar.register('t1');
      expect(await registrar.registerIfChanged(), isFalse);

      language = 'en-IN';
      expect(await registrar.registerIfChanged(), isTrue);
      expect(sent.last.language, 'en-IN');
      expect(await registrar.registerIfChanged(), isFalse);

      timeZone = 'Asia/Dubai';
      expect(await registrar.registerIfChanged(), isTrue);
      expect(sent.last.timeZone, 'Asia/Dubai');
      expect(sent, hasLength(3));
    });

    test('a failed send is tried again on the next check', () async {
      serverDown = true;
      expect(await registrar.register('t1'), isFalse);
      expect(registrar.lastSent, isNull);

      serverDown = false;
      expect(await registrar.registerIfChanged(), isTrue);
      expect(registrar.lastSent?.token, 't1');
    });

    test('while paused nothing is sent; resuming sends at once', () async {
      final paused = HextaPushRegistrar(
        platform: HextaPushPlatform.android,
        language: () => language,
        timeZone: () async => timeZone,
        onToken: sent.add,
        enabled: false,
      );
      expect(paused.isEnabled, isFalse);
      expect(await paused.register('t1'), isFalse);
      expect(paused.token, 't1');
      language = 'hi-IN';
      expect(await paused.registerIfChanged(), isFalse);
      expect(sent, isEmpty);

      expect(await paused.setEnabled(enabled: true), isTrue);
      expect(sent.single.language, 'hi-IN');
      expect(await paused.registerIfChanged(), isFalse);

      expect(await paused.setEnabled(enabled: false), isFalse);
      language = 'ta-IN';
      expect(await paused.registerIfChanged(), isFalse);
      expect(sent, hasLength(1));
    });

    test('resuming before there is a token sends nothing yet', () async {
      final paused = HextaPushRegistrar(
        platform: HextaPushPlatform.ios,
        language: () => language,
        timeZone: () async => timeZone,
        onToken: sent.add,
        enabled: false,
      );
      expect(await paused.setEnabled(enabled: true), isFalse);
      expect(await paused.register('t2'), isTrue);
      expect(sent.single.token, 't2');
    });

    test('forget drops the token (sign-out)', () async {
      await registrar.register('t1');
      registrar.forget();
      language = 'hi-IN';
      expect(await registrar.registerIfChanged(), isFalse);
      expect(registrar.token, isNull);
    });
  });

  group('HextaPush registration switch', () {
    test('starts paused when the configuration says so and resumes', () async {
      final push = HextaPush(
        const HextaPushConfig(
          channels: [HextaPushChannel(id: 'offers', name: 'Offers')],
          defaultChannelId: 'offers',
          registrationEnabled: false,
        ),
      );
      expect(push.isRegistrationEnabled, isFalse);
      await push.setRegistrationEnabled(enabled: true);
      expect(push.isRegistrationEnabled, isTrue);
      await push.setRegistrationEnabled(enabled: false);
      expect(push.isRegistrationEnabled, isFalse);
    });
  });

  group('HextaPush.currentLanguage', () {
    HextaPush client({String Function()? language}) => HextaPush(
      HextaPushConfig(
        channels: const [HextaPushChannel(id: 'offers', name: 'Offers')],
        defaultChannelId: 'offers',
        language: language,
      ),
    );

    testWidgets('is the phone language as a BCP 47 tag', (tester) async {
      tester.platformDispatcher.localeTestValue = const Locale('ta', 'IN');
      addTearDown(tester.platformDispatcher.clearLocaleTestValue);
      expect(client().currentLanguage(), 'ta-IN');
      expect(client(language: () => ' ').currentLanguage(), 'ta-IN');
    });

    testWidgets('is the app language when it has one', (tester) async {
      tester.platformDispatcher.localeTestValue = const Locale('ta', 'IN');
      addTearDown(tester.platformDispatcher.clearLocaleTestValue);
      expect(client(language: () => 'hi').currentLanguage(), 'hi');
    });
  });

  group('readDeviceInfo', () {
    const channel = MethodChannel('com.hextasoft.hexta_push');
    final messenger =
        TestDefaultBinaryMessengerBinding.instance.defaultBinaryMessenger;

    tearDown(() => messenger.setMockMethodCallHandler(channel, null));

    test('reads time zone, dark mode and cache folder', () async {
      messenger.setMockMethodCallHandler(channel, (call) async {
        expect(call.method, 'deviceInfo');
        return {
          'timeZone': 'Asia/Kolkata',
          'isDarkMode': true,
          'cacheDir': '/data/user/0/com.example/cache',
        };
      });
      final info = await readDeviceInfo();
      expect(info.timeZone, 'Asia/Kolkata');
      expect(info.isDarkMode, isTrue);
      expect(info.resolvedIsDarkMode, isTrue);
      expect(info.cacheDir, '/data/user/0/com.example/cache');
    });

    test('drops a time zone that is not an IANA id', () async {
      messenger.setMockMethodCallHandler(
        channel,
        (call) async => {'timeZone': 'GMT+05:30', 'isDarkMode': false},
      );
      final info = await readDeviceInfo();
      expect(info.timeZone, isNull);
      expect(info.isDarkMode, isFalse);
      expect(info.cacheDir, isNull);
    });

    test('knows nothing when the native part is missing', () async {
      final info = await readDeviceInfo();
      expect(info.timeZone, isNull);
      expect(info.isDarkMode, isNull);
    });

    test('a native error is not thrown', () async {
      messenger.setMockMethodCallHandler(
        channel,
        (call) async => throw PlatformException(code: 'boom'),
      );
      expect((await readDeviceInfo()).timeZone, isNull);
    });
  });
}

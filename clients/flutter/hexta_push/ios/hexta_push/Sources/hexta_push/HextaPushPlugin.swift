import Flutter
import UIKit

/// The native part of hexta_push: the phone's IANA time zone, whether it is in dark mode, and the app's cache
/// folder.
public final class HextaPushPlugin: NSObject, FlutterPlugin {
    public static func register(with registrar: FlutterPluginRegistrar) {
        let channel = FlutterMethodChannel(name: "com.hextasoft.hexta_push", binaryMessenger: registrar.messenger())
        registrar.addMethodCallDelegate(HextaPushPlugin(), channel: channel)
    }

    public func handle(_ call: FlutterMethodCall, result: @escaping FlutterResult) {
        guard call.method == "deviceInfo" else {
            result(FlutterMethodNotImplemented)
            return
        }
        let cacheDir = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask).first?.path
        result([
            "timeZone": TimeZone.current.identifier,
            "isDarkMode": UITraitCollection.current.userInterfaceStyle == .dark,
            "cacheDir": cacheDir as Any,
        ])
    }
}

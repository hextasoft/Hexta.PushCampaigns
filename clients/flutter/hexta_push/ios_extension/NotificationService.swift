// Notification Service Extension for hexta_push campaign pushes.
//
// Copy this file into the app's NotificationService target (see README.md in this folder). For each campaign push it:
//
// 1. Picks the picture for the phone's mode: `imageDark` in dark mode, `image` otherwise; each falls back to the
//    other, then to Firebase's `fcm_options.image`. Downloads it (https, status 200, a JPEG, PNG or GIF, at most
//    `maxBytes`, within `timeout`) and attaches it. Anything that goes wrong shows the notification without it.
// 2. Reports "delivered" to the product (`POST` to `HextaPushDeliveredURL` from this target's Info.plist, with
//    `{ "campaignId", "openToken" }`): one attempt, `receiptTimeout`, no retries. Best effort: iOS may stop the
//    extension first, and a push without `mutable-content: 1` never reaches it. Leave the key out to switch it off.
//
// iOS gives the extension about 30 seconds in all; when it is about to stop it, the notification is shown as it is.
// Only Apple frameworks are used: no pods are needed.

import UIKit
import UserNotifications

final class NotificationService: UNNotificationServiceExtension {
    /// Data keys of the hexta_push payload contract.
    private enum Key {
        static let campaignId = "campaignId"
        static let image = "image"
        static let imageDark = "imageDark"
        static let openToken = "openToken"
    }

    /// The Info.plist key with the product's "delivered" address (https).
    private static let deliveredURLKey = "HextaPushDeliveredURL"

    /// The largest picture attached, in bytes. Keep in step with HextaPushConfig.imageMaxBytes.
    private static let maxBytes = 1_048_576

    /// How long the picture download may take.
    private static let timeout: TimeInterval = 15

    /// How long the "delivered" report may take. The notification waits for it (and for the picture), so keep it
    /// short.
    private static let receiptTimeout: TimeInterval = 4

    /// Downloaded pictures live in folders named with this prefix; old ones are removed on the next push.
    private static let folderPrefix = "hexta_push-"

    private var contentHandler: ((UNNotificationContent) -> Void)?
    private var bestAttemptContent: UNMutableNotificationContent?
    private var tasks: [URLSessionTask] = []
    private let lock = NSLock()

    override func didReceive(
        _ request: UNNotificationRequest,
        withContentHandler contentHandler: @escaping (UNNotificationContent) -> Void
    ) {
        self.contentHandler = contentHandler
        guard let content = request.content.mutableCopy() as? UNMutableNotificationContent else {
            contentHandler(request.content)
            return
        }
        bestAttemptContent = content
        Self.removeOldFolders()

        let userInfo = content.userInfo
        let group = DispatchGroup()

        if let receipt = Self.receiptRequest(for: userInfo) {
            group.enter()
            start(Self.session(timeout: Self.receiptTimeout).dataTask(with: receipt) { _, _, _ in
                // Fire and forget: the answer doesn't change what is shown.
                group.leave()
            })
        }

        let isDarkMode = UITraitCollection.current.userInterfaceStyle == .dark
        if let url = Self.imageURL(in: userInfo, isDarkMode: isDarkMode) {
            group.enter()
            start(Self.session(timeout: Self.timeout).downloadTask(with: url) { [weak self] location, response, error in
                if error == nil, let location, let response,
                   let attachment = Self.attachment(from: location, response: response) {
                    self?.setAttachment(attachment)
                }
                group.leave()
            })
        }

        group.notify(queue: .main) { [weak self] in self?.deliver() }
    }

    /// iOS is about to stop the extension: show the notification as it is.
    override func serviceExtensionTimeWillExpire() {
        lock.lock()
        let running = tasks
        lock.unlock()
        running.forEach { $0.cancel() }
        deliver()
    }

    private func start(_ task: URLSessionTask) {
        lock.lock()
        tasks.append(task)
        lock.unlock()
        task.resume()
    }

    private func setAttachment(_ attachment: UNNotificationAttachment) {
        lock.lock()
        bestAttemptContent?.attachments = [attachment]
        lock.unlock()
    }

    /// Hands the content to iOS once.
    private func deliver() {
        lock.lock()
        let handler = contentHandler
        let content = bestAttemptContent
        contentHandler = nil
        lock.unlock()
        guard let handler, let content else { return }
        handler(content)
    }

    private static func session(timeout: TimeInterval) -> URLSession {
        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = timeout
        configuration.timeoutIntervalForResource = timeout
        configuration.waitsForConnectivity = false
        return URLSession(configuration: configuration)
    }

    // MARK: - Picture

    /// The picture for the phone's mode: dark → `imageDark`, else `image`; each falls back to the other, then to
    /// Firebase's `fcm_options.image`. https only.
    static func imageURL(in userInfo: [AnyHashable: Any], isDarkMode: Bool) -> URL? {
        let keys = isDarkMode ? [Key.imageDark, Key.image] : [Key.image, Key.imageDark]
        var candidates = keys.map { userInfo[$0] as? String }
        if let options = userInfo["fcm_options"] as? [String: Any] {
            candidates.append(options["image"] as? String)
        }
        for candidate in candidates {
            if let url = httpsURL(candidate) { return url }
        }
        return nil
    }

    private static func httpsURL(_ address: String?) -> URL? {
        guard let trimmed = address?.trimmingCharacters(in: .whitespacesAndNewlines), !trimmed.isEmpty,
              let url = URL(string: trimmed),
              url.scheme?.lowercased() == "https",
              url.host?.isEmpty == false else {
            return nil
        }
        return url
    }

    /// The downloaded file as an attachment, or nil when it is not a successful, small enough JPEG, PNG or GIF.
    private static func attachment(from location: URL, response: URLResponse) -> UNNotificationAttachment? {
        guard let http = response as? HTTPURLResponse, http.statusCode == 200 else { return nil }
        guard let fileExtension = fileExtension(for: response) else { return nil }

        let fileManager = FileManager.default
        guard let attributes = try? fileManager.attributesOfItem(atPath: location.path),
              let size = attributes[.size] as? NSNumber,
              size.intValue > 0, size.intValue <= maxBytes else {
            return nil
        }

        // iOS needs the right file extension to read the picture; the attachment takes the file over.
        let folder = fileManager.temporaryDirectory
            .appendingPathComponent(folderPrefix + UUID().uuidString, isDirectory: true)
        let file = folder.appendingPathComponent("image.\(fileExtension)")
        do {
            try fileManager.createDirectory(at: folder, withIntermediateDirectories: true)
            try fileManager.moveItem(at: location, to: file)
            return try UNNotificationAttachment(identifier: "image", url: file, options: nil)
        } catch {
            try? fileManager.removeItem(at: folder)
            return nil
        }
    }

    /// The file extension for the response's picture type, or nil for a type notifications can't show.
    private static func fileExtension(for response: URLResponse) -> String? {
        switch response.mimeType?.lowercased() {
        case "image/jpeg", "image/jpg": return "jpg"
        case "image/png": return "png"
        case "image/gif": return "gif"
        case nil, "application/octet-stream", "binary/octet-stream":
            // A generic type: trust a known extension in the address instead.
            switch response.url?.pathExtension.lowercased() ?? "" {
            case "jpg", "jpeg": return "jpg"
            case "png": return "png"
            case "gif": return "gif"
            default: return nil
            }
        default:
            return nil
        }
    }

    /// Removes picture folders older than a day (iOS has taken the picture over by then), so they never pile up.
    private static func removeOldFolders() {
        let fileManager = FileManager.default
        let oldest = Date().addingTimeInterval(-24 * 60 * 60)
        guard let folders = try? fileManager.contentsOfDirectory(
            at: fileManager.temporaryDirectory,
            includingPropertiesForKeys: [.contentModificationDateKey]
        ) else { return }
        for folder in folders where folder.lastPathComponent.hasPrefix(folderPrefix) {
            let values = try? folder.resourceValues(forKeys: [.contentModificationDateKey])
            if let modified = values?.contentModificationDate, modified < oldest {
                try? fileManager.removeItem(at: folder)
            }
        }
    }

    // MARK: - Delivered

    /// `POST HextaPushDeliveredURL` with `{ "campaignId", "openToken" }`, or nil when the push is not a campaign
    /// push, has no open token, or the app hasn't set the address.
    static func receiptRequest(for userInfo: [AnyHashable: Any], bundle: Bundle = .main) -> URLRequest? {
        guard let campaignId = text(userInfo[Key.campaignId]),
              let openToken = text(userInfo[Key.openToken]),
              let url = httpsURL(bundle.object(forInfoDictionaryKey: deliveredURLKey) as? String),
              let body = try? JSONSerialization.data(
                  withJSONObject: ["campaignId": campaignId, "openToken": openToken]
              ) else {
            return nil
        }
        var request = URLRequest(url: url, timeoutInterval: receiptTimeout)
        request.httpMethod = "POST"
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = body
        return request
    }

    private static func text(_ value: Any?) -> String? {
        guard let trimmed = (value as? String)?.trimmingCharacters(in: .whitespacesAndNewlines),
              !trimmed.isEmpty else {
            return nil
        }
        return trimmed
    }
}

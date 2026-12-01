// Notification Service Extension for hexta_push campaign pictures.
//
// Copy this file into the app's NotificationService target (see README.md in this folder). It downloads the
// picture named in the push's `image` data key (or Firebase's `fcm_options.image`) and attaches it, so the
// notification shows it. Anything that goes wrong — no picture, not https, too big, too slow, unsupported type —
// shows the notification without the picture. Only Apple frameworks are used: no pods are needed.
//
// The push must carry `"mutable-content": 1` in `aps`, or iOS never runs this extension.

import UserNotifications

final class NotificationService: UNNotificationServiceExtension {
    /// The data key with the picture's https address (hexta_push payload contract).
    private static let imageKey = "image"

    /// The largest picture attached, in bytes. Keep in step with HextaPushConfig.imageMaxBytes.
    private static let maxBytes = 1_048_576

    /// How long the download may take. iOS gives the extension about 30 seconds in all.
    private static let timeout: TimeInterval = 15

    private var contentHandler: ((UNNotificationContent) -> Void)?
    private var bestAttemptContent: UNMutableNotificationContent?
    private var downloadTask: URLSessionDownloadTask?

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

        guard let url = Self.imageURL(in: content.userInfo) else {
            deliver()
            return
        }

        let configuration = URLSessionConfiguration.ephemeral
        configuration.timeoutIntervalForRequest = Self.timeout
        configuration.timeoutIntervalForResource = Self.timeout
        let session = URLSession(configuration: configuration)
        downloadTask = session.downloadTask(with: url) { [weak self] location, response, error in
            defer { session.finishTasksAndInvalidate() }
            guard let self else { return }
            if error == nil, let location, let response,
               let attachment = Self.attachment(from: location, response: response) {
                self.bestAttemptContent?.attachments = [attachment]
            }
            self.deliver()
        }
        downloadTask?.resume()
    }

    /// iOS is about to stop the extension: show the notification as it is, without the picture.
    override func serviceExtensionTimeWillExpire() {
        downloadTask?.cancel()
        deliver()
    }

    /// Hands the content to iOS once.
    private func deliver() {
        guard let contentHandler, let content = bestAttemptContent else { return }
        self.contentHandler = nil
        contentHandler(content)
    }

    /// The picture's address: the `image` data key, else Firebase's `fcm_options.image`. https only.
    private static func imageURL(in userInfo: [AnyHashable: Any]) -> URL? {
        var address = userInfo[imageKey] as? String
        if address == nil, let options = userInfo["fcm_options"] as? [String: Any] {
            address = options["image"] as? String
        }
        guard let trimmed = address?.trimmingCharacters(in: .whitespacesAndNewlines),
              let url = URL(string: trimmed),
              url.scheme?.lowercased() == "https",
              url.host?.isEmpty == false else {
            return nil
        }
        return url
    }

    /// The downloaded file as an attachment, or nil when it is not a successful, small enough JPEG, PNG or GIF.
    private static func attachment(from location: URL, response: URLResponse) -> UNNotificationAttachment? {
        if let http = response as? HTTPURLResponse, http.statusCode != 200 { return nil }
        guard let fileExtension = fileExtension(for: response) else { return nil }

        let fileManager = FileManager.default
        guard let attributes = try? fileManager.attributesOfItem(atPath: location.path),
              let size = attributes[.size] as? NSNumber,
              size.intValue > 0, size.intValue <= maxBytes else {
            return nil
        }

        // iOS needs the right file extension to read the picture; the attachment takes the file over.
        let folder = fileManager.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        let file = folder.appendingPathComponent("image.\(fileExtension)")
        do {
            try fileManager.createDirectory(at: folder, withIntermediateDirectories: true)
            try fileManager.moveItem(at: location, to: file)
            return try UNNotificationAttachment(identifier: "image", url: file, options: nil)
        } catch {
            return nil
        }
    }

    /// The file extension for the response's picture type, or nil for a type notifications can't show.
    private static func fileExtension(for response: URLResponse) -> String? {
        switch response.mimeType?.lowercased() {
        case "image/jpeg", "image/jpg": return "jpg"
        case "image/png": return "png"
        case "image/gif": return "gif"
        default:
            // Some servers send a generic type; trust a known extension in the address instead.
            let pathExtension = response.url?.pathExtension.lowercased() ?? ""
            switch pathExtension {
            case "jpg", "jpeg": return "jpg"
            case "png": return "png"
            case "gif": return "gif"
            default: return nil
            }
        }
    }
}

import AppKit
import CoreImage
import Foundation

/// Decodes QR codes containing `otpauth://totp/...` URIs using macOS CoreImage (zero dependencies).
enum QrTotpImporter {
    static func decodeFromPasteboard() -> String? {
        guard let image = NSImage(pasteboard: NSPasteboard.general) else { return nil }
        return decode(nsImage: image)
    }

    static func decode(fromFileURL url: URL) -> String? {
        guard let ciImage = CIImage(contentsOf: url) else { return nil }
        return decode(ciImage: ciImage)
    }

    static func decode(nsImage: NSImage) -> String? {
        guard let tiff = nsImage.tiffRepresentation,
              let ciImage = CIImage(data: tiff) else {
            return nil
        }
        return decode(ciImage: ciImage)
    }

    static func decode(ciImage: CIImage) -> String? {
        let context = CIContext()
        let options: [String: Any] = [CIDetectorAccuracy: CIDetectorAccuracyHigh]
        guard let detector = CIDetector(ofType: CIDetectorTypeQRCode, context: context, options: options) else {
            return nil
        }
        let features = detector.features(in: ciImage).compactMap { $0 as? CIQRCodeFeature }
        // Prefer otpauth:// payloads first if multiple QR codes appear on screen
        if let otp = features.compactMap(\.messageString).first(where: { $0.lowercased().hasPrefix("otpauth://") }) {
            return otp
        }
        return features.compactMap(\.messageString).first
    }
}

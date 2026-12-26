import AppKit
import ApplicationServices

enum AccessibilityManager {
    private static var permissionTimer: Timer?
    static func isAccessibilityGranted() -> Bool {
        AXIsProcessTrustedWithOptions(
            [kAXTrustedCheckOptionPrompt.takeUnretainedValue(): false] as CFDictionary
        )
    }

    static func promptForAccessibility() {
        if !isAccessibilityGranted() {
            let alert = NSAlert()
            alert.messageText = "Permission Required"
            alert.informativeText = "Clipper Zero needs your permission to:\n\n• Register the global hotkey (⌘⇧V)\n• Paste clips into other apps\n\nPlease grant access in System Settings → Privacy & Security → \(settingsPageName). If Clipper Zero isn't listed there, add it with the + button."
            alert.alertStyle = .informational
            alert.addButton(withTitle: "Open System Settings")
            alert.addButton(withTitle: "Later")

            if alert.runModal() == .alertFirstButtonReturn {
                openAccessibilitySettings()
            }
        }
    }

    /// What System Settings calls the page for this permission. macOS 27 renamed it twice.
    private static var settingsPageName: String {
        if #available(macOS 27.3, *) {
            "System & App Protection Override"
        } else if #available(macOS 27.0, *) {
            "Device Control and Data Access"
        } else {
            "Accessibility"
        }
    }

    static func openAccessibilitySettings() {
        let url = URL(string: "x-apple.systempreferences:com.apple.preference.security?Privacy_Accessibility")!
        NSWorkspace.shared.open(url)
    }

    /// Polls for accessibility permission and calls the handler when granted
    static func waitForPermission(completion: @escaping () -> Void) {
        permissionTimer?.invalidate()
        permissionTimer = Timer.scheduledTimer(withTimeInterval: 1.0, repeats: true) { timer in
            if isAccessibilityGranted() {
                timer.invalidate()
                permissionTimer = nil
                completion()
            }
        }
    }
}

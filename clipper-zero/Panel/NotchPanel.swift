import AppKit

/// A borderless panel that can cover the menu bar and notch.
final class NotchPanel: NSPanel {
    private var acceptsKey: Bool

    /// Pass false for `acceptsKey` when the panel must never take keyboard focus from the app in use.
    init(contentRect: NSRect, acceptsKey: Bool = true) {
        self.acceptsKey = acceptsKey
        super.init(
            contentRect: contentRect,
            styleMask: [.nonactivatingPanel, .borderless],
            backing: .buffered,
            defer: false
        )

        isFloatingPanel = true
        level = .statusBar // Above the menu bar
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary]
        hidesOnDeactivate = false
        backgroundColor = .clear
        isOpaque = false
        hasShadow = false // The shadow is drawn in SwiftUI so it follows the morph
        appearance = NSAppearance(named: .darkAqua)
        isReleasedWhenClosed = false
        animationBehavior = .none // The system's own window fade would show as a flicker
        becomesKeyOnlyIfNeeded = false
    }

    // Borderless windows refuse key status by default, which would block the search field.
    override var canBecomeKey: Bool { acceptsKey }
    override var canBecomeMain: Bool { false }

    // AppKit otherwise pushes windows below the menu bar.
    override func constrainFrameRect(_ frameRect: NSRect, to screen: NSScreen?) -> NSRect {
        frameRect
    }

    func present() {
        acceptsKey = true
        ignoresMouseEvents = false
        makeKeyAndOrderFront(nil)
    }

    /// Hands keyboard focus back to the previous app at once while staying on screen, so a
    /// paste sent right after closing doesn't have to wait for the closing animation.
    func releaseFocus() {
        acceptsKey = false
        ignoresMouseEvents = true
        // Doesn't show on screen, because `animationBehavior` is off.
        orderOut(nil)
        orderFrontRegardless()
    }
}

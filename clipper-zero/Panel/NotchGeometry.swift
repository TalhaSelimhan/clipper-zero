import AppKit

/// Where the camera housing sits on a screen, and the frames the panel uses when it opens out of it.
struct NotchGeometry: Equatable {
    /// Transparent space around the open panel for its shadow, flared corners and spring overshoot.
    static let sideMargin: CGFloat = 48
    static let bottomMargin: CGFloat = 72

    /// The camera housing, in global screen coordinates.
    let notchFrame: NSRect

    var notchSize: CGSize { notchFrame.size }

    /// The fully open panel. It includes the strip level with the notch, which holds no content.
    var openFrame: NSRect {
        let height = notchFrame.height + PanelMetrics.height
        return NSRect(
            x: notchFrame.midX - PanelMetrics.width / 2,
            y: notchFrame.maxY - height,
            width: PanelMetrics.width,
            height: height
        )
    }

    /// The window never resizes. Only the shape drawn inside it morphs.
    var windowFrame: NSRect {
        NSRect(
            x: openFrame.minX - Self.sideMargin,
            y: openFrame.minY - Self.bottomMargin,
            width: openFrame.width + Self.sideMargin * 2,
            height: openFrame.height + Self.bottomMargin
        )
    }
}

extension NotchGeometry {
    /// Returns nil when the screen has no notch.
    init?(screen: NSScreen) {
        guard screen.safeAreaInsets.top > 0,
              let left = screen.auxiliaryTopLeftArea,
              let right = screen.auxiliaryTopRightArea else { return nil }

        let width = screen.frame.width - left.width - right.width
        guard width > 0 else { return nil }

        let height = screen.safeAreaInsets.top
        self.init(notchFrame: NSRect(
            x: screen.frame.minX + left.width,
            y: screen.frame.maxY - height,
            width: width,
            height: height
        ))
    }
}

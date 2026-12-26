import AppKit

enum ShelfPhase {
    /// Shrunk into the notch. Shows a count beside it while the shelf holds something.
    case closed
    /// Slightly larger than the notch, to show that it can catch what is being dragged.
    case swollen
    case open
}

/// The black shape drawn around the notch, measured from the notch's center and the screen's top edge.
struct ShelfSurface: Equatable {
    var width: CGFloat
    var height: CGFloat
    var offset: CGFloat
}

/// Sizes and frames of the shelf in each phase. Frames are in global screen coordinates.
struct ShelfGeometry: Equatable {
    /// The open shelf, not counting the strip level with the notch.
    static let contentSize = CGSize(width: 440, height: 116)
    /// Room to the right of the notch for the item count.
    static let countWidth: CGFloat = 30

    /// How much the notch grows on each side, and downwards, while something is being dragged.
    private static let swell = CGSize(width: 12, height: 6)
    /// How near a drag has to come, on each side and below, before the shelf opens.
    private static let catchDistance = CGSize(width: 48, height: 24)
    /// Transparent space around the open shelf for its shadow, flared corners and spring overshoot.
    private static let margin = CGSize(width: 32, height: 48)

    let notch: NotchGeometry

    var openSize: CGSize {
        CGSize(width: Self.contentSize.width, height: notch.notchSize.height + Self.contentSize.height)
    }

    func surface(for phase: ShelfPhase, holdsItems: Bool) -> ShelfSurface {
        let count = holdsItems ? Self.countWidth : 0
        switch phase {
        case .closed:
            return ShelfSurface(
                width: notch.notchSize.width + count,
                height: notch.notchSize.height,
                offset: count / 2
            )
        case .swollen:
            return ShelfSurface(
                width: notch.notchSize.width + count + Self.swell.width * 2,
                height: notch.notchSize.height + Self.swell.height,
                offset: count / 2
            )
        case .open:
            return ShelfSurface(width: openSize.width, height: openSize.height, offset: 0)
        }
    }

    func visibleFrame(for phase: ShelfPhase, holdsItems: Bool) -> NSRect {
        let surface = surface(for: phase, holdsItems: holdsItems)
        return NSRect(
            x: notch.notchFrame.midX + surface.offset - surface.width / 2,
            y: notch.notchFrame.maxY - surface.height,
            width: surface.width,
            height: surface.height
        )
    }

    /// The area the window covers. It takes every click inside it, so it is kept as small as
    /// each phase allows: the shelf must not block the menu bar while it is closed.
    func windowFrame(for phase: ShelfPhase, holdsItems: Bool) -> NSRect {
        switch phase {
        case .closed: visibleFrame(for: .closed, holdsItems: holdsItems)
        case .swollen: expand(notch.notchFrame, by: Self.catchDistance)
        case .open: canvasFrame
        }
    }

    /// The area the shelf is drawn in. It is the same in every phase, so resizing the window
    /// around it never moves what is on screen.
    var canvasFrame: NSRect {
        expand(visibleFrame(for: .open, holdsItems: true), by: Self.margin)
    }

    private func expand(_ frame: NSRect, by amount: CGSize) -> NSRect {
        NSRect(
            x: frame.minX - amount.width,
            y: frame.minY - amount.height,
            width: frame.width + amount.width * 2,
            height: frame.height + amount.height
        )
    }
}

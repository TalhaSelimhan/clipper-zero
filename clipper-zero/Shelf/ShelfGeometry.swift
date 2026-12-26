import AppKit

enum ShelfPhase {
    /// Shrunk into the notch. Shows a count beside it while the shelf holds something.
    case closed
    /// Slightly larger than the notch, to show that it can catch what is being dragged.
    case swollen
    case open
}

/// How far along each part of the shelf's shape is, from 0 to 1. Springs can push these slightly past either end.
struct ShelfMorph: Equatable {
    /// From the notch to the open shelf.
    var openness: CGFloat
    /// From the plain notch to the slightly larger one shown during a drag.
    var swell: CGFloat
    /// Room for the item count beside the notch.
    var count: CGFloat

    init(openness: CGFloat, swell: CGFloat, count: CGFloat) {
        self.openness = openness
        self.swell = swell
        self.count = count
    }

    init(phase: ShelfPhase, holdsItems: Bool) {
        self.init(
            openness: phase == .open ? 1 : 0,
            swell: phase == .swollen ? 1 : 0,
            count: holdsItems ? 1 : 0
        )
    }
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
    private static let catchDistance = CGSize(width: 60, height: 24)
    /// Transparent space around the open shelf for its shadow, flared corners and spring overshoot.
    private static let margin = CGSize(width: 56, height: 48)

    let notch: NotchGeometry

    var openSize: CGSize {
        CGSize(width: Self.contentSize.width, height: notch.notchSize.height + Self.contentSize.height)
    }

    /// The black shape around the notch, and how far its center sits to the right of the notch's.
    func shape(for morph: ShelfMorph) -> (shape: NotchShape, offset: CGFloat) {
        // Springs may undershoot, but nothing should ever get smaller than the notch.
        let swell = max(morph.swell, 0)
        let count = max(morph.count, 0) * Self.countWidth

        let shape = NotchShape(
            from: CGSize(
                width: notch.notchSize.width + count + Self.swell.width * 2 * swell,
                height: notch.notchSize.height + Self.swell.height * swell
            ),
            to: openSize,
            notchHeight: notch.notchSize.height,
            progress: morph.openness
        )
        // The count sits on the right of the notch only. The open shelf is centered.
        let offset = count / 2 * (1 - min(max(morph.openness, 0), 1))
        return (shape, offset)
    }

    func visibleFrame(for phase: ShelfPhase, holdsItems: Bool) -> NSRect {
        let (shape, offset) = shape(for: ShelfMorph(phase: phase, holdsItems: holdsItems))
        return NSRect(
            x: notch.notchFrame.midX + offset - shape.width / 2,
            y: notch.notchFrame.maxY - shape.height,
            width: shape.width,
            height: shape.height
        )
    }

    /// The area the window covers. It takes every click inside it, so it is kept as small as
    /// each phase allows: the shelf must not block the menu bar while it is closed.
    func windowFrame(for phase: ShelfPhase, holdsItems: Bool) -> NSRect {
        switch phase {
        case .closed:
            // The top corners flare out past the shape's width by about a quarter of its height.
            expand(
                visibleFrame(for: .closed, holdsItems: holdsItems),
                by: CGSize(width: (notch.notchSize.height * 0.25).rounded(.up), height: 0)
            )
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

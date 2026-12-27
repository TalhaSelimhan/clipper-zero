import AppKit

enum ShelfPhase {
    /// Shrunk into the notch. Shows a count beside it while the shelf holds something.
    case closed
    /// Slightly larger than the notch, to show that it can catch what is being dragged.
    case swollen
    case open
}

/// How far along each part of the shelf's shape is, from 0 to 1. Springs can push these slightly past either end.
/// Every value animates on its own, so a new phase carries on from whatever shape is on screen.
struct ShelfMorph: Equatable {
    /// From the notch to the open shelf.
    var openness: CGFloat
    /// From the plain notch to the slightly larger one shown during a drag.
    var swell: CGFloat
    /// Room for the item count beside the notch.
    var count: CGFloat
    var pull: ShelfPull

    init(openness: CGFloat, swell: CGFloat, count: CGFloat, pull: ShelfPull = .none) {
        self.openness = openness
        self.swell = swell
        self.count = count
        self.pull = pull
    }

    init(phase: ShelfPhase, showsCount: Bool, pull: ShelfPull = .none) {
        self.init(
            openness: phase == .open ? 1 : 0,
            swell: phase == .swollen ? 1 : 0,
            count: showsCount ? 1 : 0,
            pull: pull
        )
    }
}

/// Sizes and frames of the shelf in each phase. Frames are in global screen coordinates.
struct ShelfGeometry: Equatable {
    /// The open shelf, not counting the strip level with the notch.
    static let contentSize = CGSize(width: 440, height: 132)
    /// Room to the right of the notch for the item count.
    static let countWidth: CGFloat = 30
    /// How far the count is from the right edge of the open shelf.
    private static let openCountInset: CGFloat = 28

    /// How much the notch grows on each side, and downwards, while something is being dragged.
    private static let swell = CGSize(width: 20, height: 11)
    /// How near a drag has to come, on each side and below, before the shelf opens.
    private static let catchDistance = CGSize(width: 68, height: 30)
    /// How far outside that area a drag starts to pull on the notch.
    private static let pullRange: CGFloat = 290
    /// Transparent space around the open shelf for its shadow, flared corners and spring overshoot.
    private static let margin = CGSize(width: 56, height: 48)

    let notch: NotchGeometry

    var openSize: CGSize {
        CGSize(width: Self.contentSize.width, height: notch.notchSize.height + Self.contentSize.height)
    }

    /// The black shape around the notch.
    func shape(for morph: ShelfMorph, wobble: ShelfWobble = .none) -> ShelfShape {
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
        return ShelfShape(
            notch: shape,
            offset: offset,
            anchor: morph.pull.anchor,
            direction: morph.pull.direction,
            strength: morph.pull.strength,
            // Only the swollen notch is large enough to wobble without uncovering the real one.
            // Limited first, so that a hard shake can't outrun a swell that is still growing.
            sway: ShelfShape.limit(wobble.sway, to: ShelfShape.maxSway) * min(swell, 1),
            ripple: ShelfShape.limit(wobble.ripple, to: ShelfShape.maxRipple) * min(swell, 1)
        )
    }

    /// How far right of the notch's center the item count is. It rides along with the shape's right
    /// edge, so it stays in view all the way between the open shelf and its place beside the notch.
    func countOffset(for morph: ShelfMorph) -> CGFloat {
        let shape = shape(for: morph)
        let rightEdge = shape.offset + shape.notch.width / 2
        // In the middle of the room beside the notch, also while the swollen notch makes that wider.
        let closedInset = (Self.countWidth + Self.swell.width * max(morph.swell, 0)) / 2
        let openness = min(max(morph.openness, 0), 1)
        return rightEdge - closedInset - (Self.openCountInset - closedInset) * openness
    }

    func visibleFrame(for phase: ShelfPhase, holdsItems: Bool) -> NSRect {
        let shape = shape(for: ShelfMorph(phase: phase, showsCount: holdsItems))
        return NSRect(
            x: notch.notchFrame.midX + shape.offset - shape.notch.width / 2,
            y: notch.notchFrame.maxY - shape.notch.height,
            width: shape.notch.width,
            height: shape.notch.height
        )
    }

    /// The shelf opens when a drag enters this area.
    var catchFrame: NSRect {
        expand(notch.notchFrame, by: Self.catchDistance)
    }

    /// The pull of a drag at `location`, or nil when it is too far away to have any.
    func pull(towards location: NSPoint, holdsItems: Bool) -> ShelfPull? {
        let distanceToCatch = offset(from: nearestPoint(to: location, in: catchFrame), to: location).length
        guard distanceToCatch < Self.pullRange else { return nil }

        let anchor = nearestPoint(to: location, in: visibleFrame(for: .swollen, holdsItems: holdsItems))
        let (direction, distance) = offset(from: anchor, to: location)
        guard distance > 0 else { return nil }

        // Squared, so the notch barely reacts at first and reaches out as the drag gets close.
        let closeness = 1 - distanceToCatch / Self.pullRange
        return ShelfPull(
            anchor: CGPoint(x: anchor.x - notch.notchFrame.midX, y: notch.notchFrame.maxY - anchor.y),
            direction: CGVector(dx: direction.dx / distance, dy: -direction.dy / distance),
            strength: closeness * closeness
        )
    }

    private func nearestPoint(to point: NSPoint, in frame: NSRect) -> NSPoint {
        NSPoint(x: min(max(point.x, frame.minX), frame.maxX), y: min(max(point.y, frame.minY), frame.maxY))
    }

    private func offset(from start: NSPoint, to end: NSPoint) -> (vector: CGVector, length: CGFloat) {
        let vector = CGVector(dx: end.x - start.x, dy: end.y - start.y)
        return (vector, hypot(vector.dx, vector.dy))
    }

    /// The area the window covers. A closed shelf's window takes every click inside it, so it is
    /// no larger than what is visible and doesn't block the menu bar.
    func windowFrame(for phase: ShelfPhase, holdsItems: Bool) -> NSRect {
        switch phase {
        case .closed:
            // The top corners flare out past the shape's width by about a quarter of its height.
            expand(
                visibleFrame(for: .closed, holdsItems: holdsItems),
                by: CGSize(width: (notch.notchSize.height * 0.25).rounded(.up), height: 0)
            )
        case .swollen, .open: canvasFrame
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

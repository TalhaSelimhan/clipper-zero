import SwiftUI

/// How the notch stretches towards something being dragged nearby.
/// Positions are measured from the notch's center and down from the screen's top edge.
struct ShelfPull: Equatable {
    static let none = ShelfPull(anchor: .zero, direction: .zero, strength: 0)

    /// The spot on the notch's edge nearest to the drag, where the stretch is centered.
    var anchor: CGPoint
    /// Points from the anchor to the drag, with a length of 1.
    var direction: CGVector
    /// From 0, no stretch, to 1, when the drag is about to be caught.
    var strength: CGFloat
}

/// The notch shape, shifted sideways, stretched towards a drag and wobbling as the drag moves.
nonisolated struct ShelfShape: Shape {
    /// How far the edge reaches out at full strength.
    private static let reach: CGFloat = 26
    /// How far along the edge the stretch spreads. Well above `reach`, so the outline can't fold over itself.
    private static let spread: CGFloat = 44
    /// Length of the pieces the outline is cut into before it is bent.
    private static let step: CGFloat = 2
    /// The most the wobble can bend the shape. Less than the swollen notch adds on each side and
    /// below, so the wobble never uncovers the real notch.
    private static let maxSway: CGFloat = 16
    private static let maxRipple: CGFloat = 8

    var notch: NotchShape
    var offset: CGFloat
    var anchor: CGPoint
    var direction: CGVector
    var strength: CGFloat
    var sway: CGFloat
    var ripple: CGFloat

    func path(in rect: CGRect) -> Path {
        let outline = notch.path(in: rect.offsetBy(dx: offset, dy: 0))
        // A spring easing back can dip below 0, which would dent the notch instead.
        guard strength > 0.001 || abs(sway) > 0.05 || abs(ripple) > 0.05 else { return outline }

        var path = Path()
        var start = CGPoint.zero

        func addPieces(_ length: CGFloat, _ point: (CGFloat) -> CGPoint) {
            let count = max(Int((length / Self.step).rounded(.up)), 1)
            for index in 1...count {
                path.addLine(to: bend(point(CGFloat(index) / CGFloat(count)), in: rect))
            }
        }

        outline.forEach { element in
            switch element {
            case .move(let end):
                path.move(to: bend(end, in: rect))
                start = end
            case .line(let end):
                let from = start
                addPieces(hypot(end.x - from.x, end.y - from.y)) { t in
                    CGPoint(x: from.x + (end.x - from.x) * t, y: from.y + (end.y - from.y) * t)
                }
                start = end
            case .curve(let end, let control1, let control2):
                let from = start
                let length = hypot(control1.x - from.x, control1.y - from.y)
                    + hypot(control2.x - control1.x, control2.y - control1.y)
                    + hypot(end.x - control2.x, end.y - control2.y)
                addPieces(length) { t in
                    let u = 1 - t
                    let a = u * u * u, b = 3 * u * u * t, c = 3 * u * t * t, d = t * t * t
                    return CGPoint(
                        x: a * from.x + b * control1.x + c * control2.x + d * end.x,
                        y: a * from.y + b * control1.y + c * control2.y + d * end.y
                    )
                }
                start = end
            case .quadCurve(let end, _):
                // The notch outline has none of these.
                path.addLine(to: bend(end, in: rect))
                start = end
            case .closeSubpath:
                path.closeSubpath()
            }
        }
        return path
    }

    private func bend(_ point: CGPoint, in rect: CGRect) -> CGPoint {
        let stretched = stretch(point, in: rect)
        // The shape hangs from the screen's top edge: the lower a point is, the further it swings.
        let hang = max(stretched.y - rect.minY, 0) / max(notch.height, 1)
        let across = min(max((point.x - rect.midX - offset) / max(notch.width, 1), -0.5), 0.5)

        return CGPoint(
            x: stretched.x + Self.limit(sway, to: Self.maxSway) * min(hang, 1.5),
            y: stretched.y + Self.limit(ripple, to: Self.maxRipple) * min(hang, 1) * sin(2 * .pi * across)
        )
    }

    /// Flattens out towards the limit instead of stopping there abruptly.
    private static func limit(_ value: CGFloat, to limit: CGFloat) -> CGFloat {
        limit * tanh(value / limit)
    }

    /// Moves a point of the outline towards the drag, less the further it is from the anchor.
    private func stretch(_ point: CGPoint, in rect: CGRect) -> CGPoint {
        // Points above the screen edge move with the edge, so the shape stays flush with it.
        let depth = max(point.y - rect.minY, 0)
        let x = point.x - rect.midX - anchor.x
        let y = depth - anchor.y
        let amount = Self.reach * max(strength, 0) * exp(-(x * x + y * y) / (2 * Self.spread * Self.spread))

        return CGPoint(
            x: point.x + direction.dx * amount,
            y: point.y + direction.dy * amount * min(depth / max(anchor.y, 1), 1)
        )
    }
}

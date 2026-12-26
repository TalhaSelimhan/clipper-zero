import SwiftUI

// MARK: - Presentation State

@Observable
final class NotchPresentation {
    var isOpen = false
    /// The way back is animated on its own, so it can move differently from the opening. Reopening
    /// halfway lets go of it, and the shape continues from where it is.
    var isClosing = false
}

enum NotchMotion {
    // Both settle in under 400 ms, bounce included. More bounce than this takes longer to settle.
    static let open: Animation = .spring(duration: 0.32, bounce: 0.3)
    static let close: Animation = .spring(duration: 0.3, bounce: 0.3)
    /// The clipboard panel closes without a bounce. That much shape springing back looks like a hiccup.
    static let closePanel: Animation = .timingCurve(0.32, 0, 0.2, 1, duration: 0.3)
}

// MARK: - Shape

/// The notch silhouette: flush with the top of the screen, with corners that flare
/// outwards at the top and round inwards at the bottom. Centered at the top of its rect.
nonisolated struct NotchShape: Shape {
    /// How far the shape continues above the screen edge. Without it, antialiasing and the
    /// shadow both end at the edge and leave a light seam there.
    private static let overscan: CGFloat = 40

    var width: CGFloat
    var height: CGFloat
    var flareRadius: CGFloat
    var cornerRadius: CGFloat

    func path(in rect: CGRect) -> Path {
        let left = rect.midX - width / 2
        let right = rect.midX + width / 2
        let top = rect.minY
        let bottom = top + height

        // Corners ease into the straight edges, like the hardware notch, instead of
        // switching abruptly to a circular arc. That takes 1.3 times the radius.
        let flare = min(flareRadius * 1.3, height / 2)
        let corner = min(cornerRadius * 1.3, height - flare, width / 2)
        let flareHandle = flare * 0.27
        let cornerHandle = corner * 0.27

        var path = Path()
        path.move(to: CGPoint(x: left - flare, y: top - Self.overscan))
        path.addLine(to: CGPoint(x: left - flare, y: top))
        path.addCurve(
            to: CGPoint(x: left, y: top + flare),
            control1: CGPoint(x: left - flareHandle, y: top),
            control2: CGPoint(x: left, y: top + flareHandle)
        )
        path.addLine(to: CGPoint(x: left, y: bottom - corner))
        path.addCurve(
            to: CGPoint(x: left + corner, y: bottom),
            control1: CGPoint(x: left, y: bottom - cornerHandle),
            control2: CGPoint(x: left + cornerHandle, y: bottom)
        )
        path.addLine(to: CGPoint(x: right - corner, y: bottom))
        path.addCurve(
            to: CGPoint(x: right, y: bottom - corner),
            control1: CGPoint(x: right - cornerHandle, y: bottom),
            control2: CGPoint(x: right, y: bottom - cornerHandle)
        )
        path.addLine(to: CGPoint(x: right, y: top + flare))
        path.addCurve(
            to: CGPoint(x: right + flare, y: top),
            control1: CGPoint(x: right, y: top + flareHandle),
            control2: CGPoint(x: right + flareHandle, y: top)
        )
        path.addLine(to: CGPoint(x: right + flare, y: top - Self.overscan))
        path.closeSubpath()
        return path
    }
}

extension NotchShape {
    /// The shape part way from `closed` (progress 0) to `open` (1). Springs push progress past
    /// both ends: past 1 the shape stretches, and below 0 it rebounds off the notch.
    /// Shared by everything that opens out of the notch, so it all moves the same way.
    init(from closed: CGSize, to open: CGSize, notchHeight: CGFloat, progress: CGFloat) {
        let target = max(progress, 0)
        // Width leads and height follows, so the notch swells sideways before it drops.
        let widthProgress = target + 0.35 * target * (1 - target)
        let heightProgress = pow(target, 1.25)
        // Nothing can get smaller than the notch, so the overshoot on closing turns into a small bulge.
        let rebound = max(-progress, 0)

        // Sized from the notch's height, because its size in points depends on the display scaling.
        let closedFlare = notchHeight * 0.18
        let closedCorner = notchHeight * 0.3

        self.init(
            width: closed.width + (open.width - closed.width) * widthProgress + 240 * rebound,
            height: closed.height + (open.height - closed.height) * heightProgress + 160 * rebound,
            flareRadius: closedFlare + (20 - closedFlare) * widthProgress,
            cornerRadius: closedCorner + (28 - closedCorner) * widthProgress
        )
    }
}

// MARK: - Morph

/// Interpolates between the closed notch (0) and the open panel (1).
struct NotchMorphModifier: ViewModifier, Animatable {
    var progress: CGFloat
    /// How much of the way back is left: 1 until the panel closes, then down to 0.
    var remaining: CGFloat
    let notchSize: CGSize
    let reduceMotion: Bool

    var animatableData: AnimatablePair<CGFloat, CGFloat> {
        get { AnimatablePair(progress, remaining) }
        set { (progress, remaining) = (newValue.first, newValue.second) }
    }

    func body(content: Content) -> some View {
        let silhouette = shape
        let reveal = contentReveal

        content
            // Scales with the shape, so its sides are never cut off on the way.
            .scaleEffect(silhouette.width / PanelMetrics.width, anchor: .top)
            .blur(radius: reduceMotion ? 0 : 10 * (1 - reveal))
            .opacity(reduceMotion ? 1 : reveal)
            .padding(.top, notchSize.height)
            .background(Color.black)
            .clipShape(silhouette)
            // Drawn behind the clipped content so the overshoot below it is filled too.
            .background {
                silhouette
                    .fill(.black)
                    .shadow(color: .black.opacity(0.45 * clampedProgress), radius: 18, y: 8)
            }
            .opacity(reduceMotion ? clampedProgress : 1)
    }

    private var clampedProgress: CGFloat { min(max(progress * remaining, 0), 1) }

    /// Content appears once the shape is large enough to hold it, and fades over most of the way back.
    private var contentReveal: CGFloat {
        min(max((progress - 0.2) / 0.6, 0), 1) * min(max((remaining - 0.1) / 0.9, 0), 1)
    }

    private var shape: NotchShape {
        // With Reduce Motion the panel fades at full size instead of morphing.
        var shape = NotchShape(
            from: notchSize,
            to: CGSize(width: PanelMetrics.width, height: notchSize.height + PanelMetrics.height),
            notchHeight: notchSize.height,
            progress: reduceMotion ? 1 : progress * remaining
        )
        if !reduceMotion {
            // Gone by the time the shape is back at the notch, so nothing pops when the panel is removed.
            shape.flareRadius *= min(max(remaining / 0.12, 0), 1)
        }
        return shape
    }
}

// MARK: - Container

struct NotchPanelView<Content: View>: View {
    let presentation: NotchPresentation
    let notchSize: CGSize
    let content: Content

    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    init(presentation: NotchPresentation, notchSize: CGSize, @ViewBuilder content: () -> Content) {
        self.presentation = presentation
        self.notchSize = notchSize
        self.content = content()
    }

    var body: some View {
        content
            // The scroll bar would flash as the panel gives up keyboard focus.
            .scrollIndicators(presentation.isClosing ? .never : .automatic)
            .modifier(NotchMorphModifier(
                progress: presentation.isOpen ? 1 : 0,
                remaining: presentation.isClosing ? 0 : 1,
                notchSize: notchSize,
                reduceMotion: reduceMotion
            ))
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            // The panel has to match the notch, so it is dark in both system appearances.
            .environment(\.colorScheme, .dark)
    }
}

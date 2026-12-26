import SwiftUI

// MARK: - Presentation State

@Observable
final class NotchPresentation {
    var isOpen = false
}

enum NotchMotion {
    // Settles in under 400 ms, bounce included.
    static let open: Animation = .spring(duration: 0.3, bounce: 0.2)
    // The slight bounce makes it reach the notch at speed instead of creeping the last few points.
    static let close: Animation = .spring(duration: 0.32, bounce: 0.15)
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
    /// The shape part way from `closed` (progress 0) to `open` (1). Past 1 only the height grows.
    /// Shared by everything that opens out of the notch, so it all moves the same way.
    init(from closed: CGSize, to open: CGSize, notchHeight: CGFloat, progress: CGFloat) {
        let target = max(progress, 0)
        let clamped = min(target, 1)
        // Width leads and height follows, so the notch swells sideways before it drops.
        let widthProgress = 1 - pow(1 - clamped, 1.4)
        let heightProgress = pow(target, 1.25)

        // Sized from the notch's height, because its size in points depends on the display scaling.
        let closedFlare = notchHeight * 0.18
        let closedCorner = notchHeight * 0.3

        self.init(
            width: closed.width + (open.width - closed.width) * widthProgress,
            height: closed.height + (open.height - closed.height) * heightProgress,
            flareRadius: closedFlare + (20 - closedFlare) * widthProgress,
            cornerRadius: closedCorner + (28 - closedCorner) * widthProgress
        )
    }
}

// MARK: - Morph

/// Interpolates between the closed notch (0) and the open panel (1). A spring may push
/// progress slightly past 1, which stretches the height but not the width.
struct NotchMorphModifier: ViewModifier, Animatable {
    var progress: CGFloat
    let notchSize: CGSize
    let reduceMotion: Bool

    var animatableData: CGFloat {
        get { progress }
        set { progress = newValue }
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

    private var clampedProgress: CGFloat { min(max(progress, 0), 1) }

    /// Content appears once the shape is large enough to hold it, and leaves first on the way back.
    private var contentReveal: CGFloat { min(max((progress - 0.2) / 0.6, 0), 1) }

    private var shape: NotchShape {
        // With Reduce Motion the panel fades at full size instead of morphing.
        NotchShape(
            from: notchSize,
            to: CGSize(width: PanelMetrics.width, height: notchSize.height + PanelMetrics.height),
            notchHeight: notchSize.height,
            progress: reduceMotion ? 1 : progress
        )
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
            .modifier(NotchMorphModifier(
                progress: presentation.isOpen ? 1 : 0,
                notchSize: notchSize,
                reduceMotion: reduceMotion
            ))
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            // The panel has to match the notch, so it is dark in both system appearances.
            .environment(\.colorScheme, .dark)
    }
}

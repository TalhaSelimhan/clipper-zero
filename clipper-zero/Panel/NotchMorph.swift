import SwiftUI

// MARK: - Presentation State

@Observable
final class NotchPresentation {
    var isOpen = false
}

enum NotchMotion {
    static let open: Animation = .spring(duration: 0.45, bounce: 0.24)
    static let close: Animation = .spring(duration: 0.34, bounce: 0)
}

// MARK: - Shape

/// The notch silhouette: flush with the top of the screen, with corners that flare
/// outwards at the top and round inwards at the bottom. Centered at the top of its rect.
nonisolated struct NotchShape: Shape {
    var width: CGFloat
    var height: CGFloat
    var flareRadius: CGFloat
    var cornerRadius: CGFloat

    func path(in rect: CGRect) -> Path {
        let left = rect.midX - width / 2
        let right = rect.midX + width / 2
        let top = rect.minY
        let bottom = top + height
        let flare = min(flareRadius, height / 2)
        let corner = min(cornerRadius, height - flare, width / 2)

        var path = Path()
        path.move(to: CGPoint(x: left - flare, y: top))
        path.addArc(
            tangent1End: CGPoint(x: left, y: top),
            tangent2End: CGPoint(x: left, y: bottom),
            radius: flare
        )
        path.addArc(
            tangent1End: CGPoint(x: left, y: bottom),
            tangent2End: CGPoint(x: right, y: bottom),
            radius: corner
        )
        path.addArc(
            tangent1End: CGPoint(x: right, y: bottom),
            tangent2End: CGPoint(x: right, y: top),
            radius: corner
        )
        path.addArc(
            tangent1End: CGPoint(x: right, y: top),
            tangent2End: CGPoint(x: right + flare, y: top),
            radius: flare
        )
        path.closeSubpath()
        return path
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
            .scaleEffect(reduceMotion ? 1 : 0.9 + 0.1 * reveal, anchor: .top)
            .blur(radius: reduceMotion ? 0 : 14 * (1 - reveal))
            .opacity(reduceMotion ? 1 : reveal)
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
    private var contentReveal: CGFloat { min(max((progress - 0.35) / 0.55, 0), 1) }

    private var shape: NotchShape {
        // With Reduce Motion the panel fades at full size instead of morphing.
        let target = reduceMotion ? 1 : max(progress, 0)
        let clamped = min(target, 1)
        // Width leads and height follows, so the notch swells sideways before it drops.
        let widthProgress = 1 - pow(1 - clamped, 1.7)
        let heightProgress = pow(target, 1.35)

        return NotchShape(
            width: notchSize.width + (PanelMetrics.width - notchSize.width) * widthProgress,
            height: notchSize.height + PanelMetrics.height * heightProgress,
            flareRadius: 14 * clamped,
            cornerRadius: 10 + 14 * clamped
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
            .padding(.top, notchSize.height)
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

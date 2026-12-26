import AppKit
import SwiftUI

@Observable
final class ShelfPresentation {
    var phase = ShelfPhase.closed
    /// True while something is being dragged over the shelf.
    var isTargeted = false
}

// MARK: - Shelf

struct ShelfView: View {
    let presentation: ShelfPresentation
    let store: ShelfStore
    let geometry: ShelfGeometry
    let onDelivered: (ShelfItem.ID) -> Void

    private var notchSize: CGSize { geometry.notch.notchSize }

    var body: some View {
        ZStack(alignment: .top) {
            // Always present, because a tile has to outlive the drag that started from it.
            shelf
                .frame(width: geometry.openSize.width, height: geometry.openSize.height)
                .modifier(ShelfMorphModifier(
                    surface: geometry.surface(for: presentation.phase, holdsItems: !store.items.isEmpty),
                    closedHeight: notchSize.height,
                    openHeight: geometry.openSize.height
                ))
                .accessibilityHidden(presentation.phase != .open)

            count
        }
        .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
        // The shelf has to match the notch, so it is dark in both system appearances.
        .environment(\.colorScheme, .dark)
    }

    private var count: some View {
        Text("\(store.items.count)")
            .font(.system(size: 12, weight: .semibold))
            .monospacedDigit()
            .foregroundStyle(.white)
            .frame(width: ShelfGeometry.countWidth, height: notchSize.height)
            .offset(x: (notchSize.width + ShelfGeometry.countWidth) / 2)
            .opacity(presentation.phase == .open || store.items.isEmpty ? 0 : 1)
            .accessibilityLabel("\(store.items.count) items on the shelf")
    }

    private var shelf: some View {
        VStack(spacing: 0) {
            // Level with the notch, so only its two ends are visible.
            HStack {
                Text("Shelf")
                    .foregroundStyle(.secondary)
                Spacer()
                if !store.items.isEmpty {
                    Button("Clear") {
                        withAnimation(.easeOut(duration: 0.2)) { store.removeAll() }
                    }
                    .buttonStyle(.plain)
                    .foregroundStyle(.secondary)
                }
            }
            .font(.system(size: 12, weight: .medium))
            .padding(.horizontal, 20)
            .frame(height: notchSize.height)

            Group {
                if store.items.isEmpty {
                    Text("Drop files or links here")
                        .font(.callout)
                        .foregroundStyle(.secondary)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                } else {
                    tiles
                }
            }
            .background {
                RoundedRectangle(cornerRadius: 14)
                    .fill(.white.opacity(presentation.isTargeted ? 0.12 : 0.05))
            }
            .clipShape(.rect(cornerRadius: 14))
            .padding(10)
        }
    }

    private var tiles: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 4) {
                ForEach(store.items) { item in
                    ShelfTile(
                        item: item,
                        url: store.url(for: item),
                        onDelivered: { onDelivered(item.id) },
                        onRemove: {
                            withAnimation(.easeOut(duration: 0.2)) { store.remove(item.id) }
                        }
                    )
                }
            }
            .padding(.horizontal, 8)
            .frame(maxHeight: .infinity)
        }
    }
}

// MARK: - Tile

private struct ShelfTile: View {
    let item: ShelfItem
    let url: URL?
    let onDelivered: () -> Void
    let onRemove: () -> Void

    private var isMissing: Bool { url == nil }

    private var icon: NSImage {
        if let url, url.isFileURL {
            return NSWorkspace.shared.icon(forFile: url.path(percentEncoded: false))
        }
        let symbol = isMissing ? "questionmark.folder" : "link.circle.fill"
        return NSImage(systemSymbolName: symbol, accessibilityDescription: nil) ?? NSImage()
    }

    var body: some View {
        let icon = icon

        VStack(spacing: 4) {
            Image(nsImage: icon)
                .resizable()
                .scaledToFit()
                .frame(width: 40, height: 40)
            Text(isMissing ? "Missing" : item.name)
                .font(.caption2)
                .lineLimit(1)
                .truncationMode(.middle)
        }
        .foregroundStyle(.white)
        .opacity(isMissing ? 0.5 : 1)
        .frame(width: 80, height: 76)
        .overlay(alignment: .topTrailing) {
            // Only drawn here. The drag layer above it handles the click.
            Image(systemName: "xmark.circle.fill")
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
                .frame(width: ShelfDragSource.removeButtonSize, height: ShelfDragSource.removeButtonSize)
        }
        .overlay {
            ShelfDragSource(
                url: url,
                name: item.name,
                image: icon,
                onDelivered: onDelivered,
                onRemove: onRemove
            )
        }
        .help(item.name)
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(isMissing ? "\(item.name), missing" : item.name)
        .accessibilityAction(named: "Remove", onRemove)
    }
}

// MARK: - Morph

/// Draws its content inside the black notch shape and animates between the shelf's phases.
private struct ShelfMorphModifier: ViewModifier, Animatable {
    var surface: ShelfSurface
    let closedHeight: CGFloat
    let openHeight: CGFloat

    var animatableData: AnimatablePair<AnimatablePair<CGFloat, CGFloat>, CGFloat> {
        get { AnimatablePair(AnimatablePair(surface.width, surface.height), surface.offset) }
        set {
            surface = ShelfSurface(
                width: newValue.first.first,
                height: newValue.first.second,
                offset: newValue.second
            )
        }
    }

    /// 0 at the height of the notch, 1 when fully open.
    private var openness: CGFloat {
        min(max((surface.height - closedHeight) / (openHeight - closedHeight), 0), 1)
    }

    func body(content: Content) -> some View {
        // Content appears once the shape is large enough to hold it, and leaves first on the way back.
        let reveal = min(max((openness - 0.35) / 0.55, 0), 1)
        let silhouette: OffsetShape<NotchShape> = NotchShape(
            width: max(surface.width, 0),
            height: max(surface.height, 0),
            flareRadius: 14 * openness,
            cornerRadius: 10 + 14 * openness
        )
        .offset(x: surface.offset)

        content
            .scaleEffect(0.9 + 0.1 * reveal, anchor: .top)
            .blur(radius: 14 * (1 - reveal))
            .opacity(reveal)
            .background(Color.black)
            .clipShape(silhouette)
            // Drawn behind the clipped content so the overshoot below it is filled too.
            .background {
                silhouette
                    .fill(.black)
                    .shadow(color: .black.opacity(0.45 * openness), radius: 14, y: 6)
            }
    }
}

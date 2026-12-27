import AppKit
import SwiftUI

@Observable
final class ShelfPresentation {
    var phase = ShelfPhase.closed
    /// True while something is being dragged over the shelf.
    var isTargeted = false
    var pull = ShelfPull.none
    var jelly = ShelfJelly.still
}

// MARK: - Shelf

struct ShelfView: View {
    let presentation: ShelfPresentation
    let store: ShelfStore
    let geometry: ShelfGeometry
    let onDragStarted: () -> Void
    let onDelivered: (Set<ShelfItem.ID>) -> Void

    /// Groups whose files are shown one by one.
    @State private var expandedGroups: Set<ShelfGroup.ID> = []

    private var notchSize: CGSize { geometry.notch.notchSize }

    var body: some View {
        // Always present, because a tile has to outlive the drag that started from it.
        shelf
            .frame(width: geometry.openSize.width, height: geometry.openSize.height)
            .accessibilityHidden(presentation.phase != .open)
            .modifier(ShelfMotionModifier(presentation: presentation, store: store, geometry: geometry))
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            // The shelf has to match the notch, so it is dark in both system appearances.
            .environment(\.colorScheme, .dark)
    }

    private var shelf: some View {
        VStack(spacing: 0) {
            // Level with the notch, so only its two ends are visible. The item count is on the right.
            HStack {
                if store.items.isEmpty {
                    Text("Shelf")
                } else {
                    Button("Clear") {
                        withAnimation(.easeOut(duration: 0.2)) { store.removeAll() }
                    }
                    .buttonStyle(.plain)
                }
                Spacer()
            }
            .foregroundStyle(.secondary)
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
                ForEach(store.groups) { group in
                    if group.items.count > 1 && expandedGroups.contains(group.id) {
                        expanded(group)
                    } else {
                        tile(for: group.items) { toggle(group) }
                    }
                }
            }
            .padding(.horizontal, 8)
            .frame(maxHeight: .infinity)
        }
    }

    private func expanded(_ group: ShelfGroup) -> some View {
        HStack(spacing: 4) {
            Button {
                toggle(group)
            } label: {
                Image(systemName: "chevron.left")
                    .font(.system(size: 11, weight: .semibold))
                    .foregroundStyle(.secondary)
                    .frame(width: 20, height: ShelfTile.size.height)
                    .contentShape(.rect)
            }
            .buttonStyle(.plain)
            .accessibilityLabel("Show as one group")

            ForEach(group.items) { item in
                tile(for: [item])
            }
        }
        .background {
            RoundedRectangle(cornerRadius: 10)
                .fill(.white.opacity(0.08))
        }
    }

    private func tile(for items: [ShelfItem], onClick: @escaping () -> Void = {}) -> some View {
        ShelfTile(
            items: items,
            store: store,
            onDragStarted: onDragStarted,
            onDelivered: onDelivered,
            onClick: onClick
        )
    }

    private func toggle(_ group: ShelfGroup) {
        guard group.items.count > 1 else { return }
        withAnimation(.easeOut(duration: 0.2)) {
            if expandedGroups.remove(group.id) == nil {
                expandedGroups.insert(group.id)
            }
        }
    }
}

// MARK: - Tile

/// One item, or a pile of items that were dropped together.
private struct ShelfTile: View {
    static let size = CGSize(width: 96, height: 92)

    /// How the first three items of a pile are turned, from the front to the back.
    private static let pileAngles: [Double] = [0, -8, 7]

    let items: [ShelfItem]
    let store: ShelfStore
    let onDragStarted: () -> Void
    let onDelivered: (Set<ShelfItem.ID>) -> Void
    let onClick: () -> Void

    private var isPile: Bool { items.count > 1 }

    private var title: String {
        if isPile { return "\(items.count) items" }
        return items.first.map { isMissing($0) ? "Missing" : $0.name } ?? ""
    }

    private var dragItems: [ShelfDragSource.Item] {
        items.compactMap { item in
            store.url(for: item).map { url in
                let image = store.previews[item.id] ?? icon(for: item)
                return ShelfDragSource.Item(id: item.id, url: url, name: item.name, image: image)
            }
        }
    }

    var body: some View {
        VStack(spacing: 4) {
            ZStack {
                ForEach(items.prefix(Self.pileAngles.count).reversed()) { item in
                    picture(of: item)
                        .scaleEffect(isPile ? 0.85 : 1)
                        .rotationEffect(.degrees(angle(of: item)))
                }
            }
            .frame(width: ShelfStore.previewSize.width, height: ShelfStore.previewSize.height)

            Text(title)
                .font(.caption2)
                .lineLimit(1)
                .truncationMode(.middle)
        }
        .foregroundStyle(.white)
        .frame(width: Self.size.width, height: Self.size.height)
        .overlay(alignment: .topTrailing) {
            // Only drawn here. The drag layer above it handles the click.
            Image(systemName: "xmark.circle.fill")
                .font(.system(size: 12))
                .foregroundStyle(.white, .black.opacity(0.6))
                .frame(width: ShelfDragSource.removeButtonSize, height: ShelfDragSource.removeButtonSize)
        }
        .overlay {
            ShelfDragSource(
                items: dragItems,
                onDragStarted: onDragStarted,
                onDelivered: onDelivered,
                onClick: onClick,
                onRemove: remove
            )
        }
        .help(items.map(\.name).joined(separator: "\n"))
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(accessibilityTitle)
        .accessibilityActions {
            if isPile { Button("Show items", action: onClick) }
            Button("Remove", action: remove)
        }
    }

    private var accessibilityTitle: String {
        guard !isPile, let item = items.first else { return title }
        return isMissing(item) ? "\(item.name), missing" : item.name
    }

    /// What is in the file, or its icon if there is nothing to show.
    private func picture(of item: ShelfItem) -> some View {
        Group {
            if let preview = store.previews[item.id] {
                Image(nsImage: preview)
                    .resizable()
                    .scaledToFit()
                    .clipShape(.rect(cornerRadius: 4))
                    .overlay {
                        // Keeps dark pictures apart from the dark shelf.
                        RoundedRectangle(cornerRadius: 4)
                            .strokeBorder(.white.opacity(0.25), lineWidth: 0.5)
                    }
            } else {
                Image(nsImage: icon(for: item))
                    .resizable()
                    .scaledToFit()
                    .frame(width: 48, height: 48)
            }
        }
        .opacity(isMissing(item) ? 0.5 : 1)
    }

    private func icon(for item: ShelfItem) -> NSImage {
        let url = store.url(for: item)
        if let url, url.isFileURL {
            return NSWorkspace.shared.icon(forFile: url.path(percentEncoded: false))
        }
        let symbol = url == nil ? "questionmark.folder" : "link.circle.fill"
        return NSImage(systemSymbolName: symbol, accessibilityDescription: nil) ?? NSImage()
    }

    private func isMissing(_ item: ShelfItem) -> Bool {
        store.url(for: item) == nil
    }

    private func angle(of item: ShelfItem) -> Double {
        items.firstIndex(of: item).map { Self.pileAngles[$0] } ?? 0
    }

    private func remove() {
        withAnimation(.easeOut(duration: 0.2)) {
            store.remove(Set(items.map(\.id)))
        }
    }
}

// MARK: - Count

private struct ShelfCount: View {
    let store: ShelfStore
    let height: CGFloat

    var body: some View {
        // The last number stays while it fades out, instead of changing to 0.
        let count = max(store.items.count, 1)

        Text("\(count)")
            .font(.system(size: 12, weight: .semibold))
            .monospacedDigit()
            .contentTransition(.numericText(value: Double(count)))
            .foregroundStyle(.white)
            .frame(width: ShelfGeometry.countWidth, height: height)
            .accessibilityLabel("\(count) items on the shelf")
            .accessibilityHidden(store.items.isEmpty)
    }
}

// MARK: - Morph

/// Reads everything that changes while something is being dragged. It is separate from the view,
/// so that following a drag doesn't rebuild the shelf's items 60 times a second.
private struct ShelfMotionModifier: ViewModifier {
    let presentation: ShelfPresentation
    let store: ShelfStore
    let geometry: ShelfGeometry

    func body(content: Content) -> some View {
        let morph = ShelfMorph(
            phase: presentation.phase,
            showsCount: !store.items.isEmpty,
            pull: presentation.pull
        )
        let jelly = presentation.jelly

        TimelineView(.animation(paused: jelly == .still)) { timeline in
            content.modifier(ShelfCountModifier(
                morph: morph,
                wobble: jelly.wobble(at: timeline.date.timeIntervalSinceReferenceDate),
                store: store,
                geometry: geometry
            ))
        }
    }
}

/// Animates only the room for the item count. SwiftUI runs one spring for everything a modifier
/// animates, and the count can change while the shelf is still opening or closing.
private struct ShelfCountModifier: ViewModifier, Animatable {
    var morph: ShelfMorph
    let wobble: ShelfWobble
    let store: ShelfStore
    let geometry: ShelfGeometry

    var animatableData: CGFloat {
        get { morph.count }
        set { morph.count = newValue }
    }

    func body(content: Content) -> some View {
        content.modifier(ShelfMorphModifier(
            morph: morph,
            wobble: wobble,
            store: store,
            geometry: geometry
        ))
    }
}

/// Draws its content inside the black notch shape and animates between the shelf's phases.
private struct ShelfMorphModifier: ViewModifier, Animatable {
    var morph: ShelfMorph
    /// Not part of `animatableData`, like `morph.count`, because it already changes smoothly on its own.
    let wobble: ShelfWobble
    let store: ShelfStore
    let geometry: ShelfGeometry

    typealias Pair = AnimatablePair<CGFloat, CGFloat>

    var animatableData: AnimatablePair<AnimatablePair<Pair, CGFloat>, AnimatablePair<Pair, Pair>> {
        get {
            let pull = morph.pull
            return AnimatablePair(
                AnimatablePair(Pair(morph.openness, morph.swell), pull.strength),
                AnimatablePair(Pair(pull.anchor.x, pull.anchor.y), Pair(pull.direction.dx, pull.direction.dy))
            )
        }
        set {
            let (phase, strength) = (newValue.first.first, newValue.first.second)
            let (anchor, direction) = (newValue.second.first, newValue.second.second)
            morph = ShelfMorph(
                openness: phase.first,
                swell: phase.second,
                count: morph.count,
                pull: ShelfPull(
                    anchor: CGPoint(x: anchor.first, y: anchor.second),
                    direction: CGVector(dx: direction.first, dy: direction.second),
                    strength: strength
                )
            )
        }
    }

    func body(content: Content) -> some View {
        let silhouette = geometry.shape(for: morph, wobble: wobble)
        // Content appears once the shape is large enough to hold it, and leaves first on the way back.
        let reveal = min(max((morph.openness - 0.2) / 0.6, 0), 1)
        let countReveal = min(max(morph.count / 0.5, 0), 1)

        content
            // Scales with the shape, so its sides are never cut off on the way.
            .scaleEffect(silhouette.notch.width / geometry.openSize.width, anchor: .top)
            .blur(radius: 10 * (1 - reveal))
            .opacity(reveal)
            .overlay(alignment: .top) {
                ShelfCount(store: store, height: geometry.notch.notchSize.height)
                    .offset(x: geometry.countOffset(for: morph))
                    .opacity(countReveal)
            }
            .background(Color.black)
            .clipShape(silhouette)
            // Drawn behind the clipped content so the overshoot below it is filled too.
            .background {
                silhouette
                    .fill(.black)
                    .shadow(color: .black.opacity(0.45 * min(max(morph.openness, 0), 1)), radius: 14, y: 6)
            }
    }
}

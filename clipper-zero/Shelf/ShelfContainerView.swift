import AppKit
import SwiftUI

/// The shelf window's content view. Receives drops and notices the pointer arriving.
///
/// Drops are handled here because SwiftUI's `onDrop` misses some of what other apps drag,
/// such as web addresses from Safari.
final class ShelfContainerView: NSView {
    var onPointerEntered: () -> Void = {}
    var onDragEntered: () -> Void = {}
    var onDragExited: () -> Void = {}
    /// Returns whether anything was kept.
    var onDrop: ([ShelfDrop]) -> Bool = { _ in false }
    /// The shelf's own items were dropped back on it.
    var onReturn: () -> Void = {}

    override init(frame: NSRect) {
        super.init(frame: frame)
        // The shelf's view keeps its size and is moved by hand when the window resizes around it.
        autoresizesSubviews = false
        registerForDraggedTypes(ShelfDrop.pasteboardTypes)
        addTrackingArea(NSTrackingArea(
            rect: .zero,
            options: [.mouseEnteredAndExited, .activeAlways, .inVisibleRect],
            owner: self,
            userInfo: nil
        ))
    }

    @available(*, unavailable)
    required init?(coder: NSCoder) {
        fatalError("init(coder:) has not been implemented")
    }

    override func mouseEntered(with event: NSEvent) {
        onPointerEntered()
    }

    // MARK: - NSDraggingDestination

    override func draggingEntered(_ sender: any NSDraggingInfo) -> NSDragOperation {
        let operation = operation(for: sender)
        if !operation.isEmpty { onDragEntered() }
        return operation
    }

    override func draggingUpdated(_ sender: any NSDraggingInfo) -> NSDragOperation {
        operation(for: sender)
    }

    override func draggingExited(_ sender: (any NSDraggingInfo)?) {
        onDragExited()
    }

    override func performDragOperation(_ sender: any NSDraggingInfo) -> Bool {
        if let ownItem = sender.draggingSource as? ShelfDragSourceView {
            ownItem.dragReturned()
            onReturn()
            return true
        }
        let kept = onDrop(ShelfDrop.read(from: sender.draggingPasteboard))
        if !kept { onDragExited() }
        return kept
    }

    private func operation(for sender: any NSDraggingInfo) -> NSDragOperation {
        // The shelf's own items can be dropped back on it, which ends the drag and changes nothing.
        if sender.draggingSource is ShelfDragSourceView { return .private }
        guard sender.draggingSource == nil, ShelfDrop.canRead(sender.draggingPasteboard) else { return [] }

        // Never answer with a move: the source app could then delete the original.
        let offered = sender.draggingSourceOperationMask
        let accepted: [NSDragOperation] = [.copy, .link, .generic]
        return accepted.first { offered.contains($0) } ?? []
    }
}

/// The shelf never takes keyboard focus, so its first click has to count.
final class ShelfHostingView: NSHostingView<ShelfView> {
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }
}

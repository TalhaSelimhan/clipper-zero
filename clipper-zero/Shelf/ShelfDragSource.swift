import AppKit
import SwiftUI

/// An invisible layer over a shelf item that handles its mouse input: dragging it into
/// another app, and clicking the remove button in its top right corner.
///
/// SwiftUI's own drag support gives the receiving app a temporary copy of a file. This uses
/// AppKit, which hands over the original.
struct ShelfDragSource: NSViewRepresentable {
    /// Nil when the item's file can't be found. It can then be removed but not dragged.
    let url: URL?
    let name: String
    let image: NSImage
    /// Called when another app has accepted the item.
    let onDelivered: () -> Void
    let onRemove: () -> Void

    static let removeButtonSize: CGFloat = 20

    func makeNSView(context: Context) -> ShelfDragSourceView {
        ShelfDragSourceView()
    }

    func updateNSView(_ view: ShelfDragSourceView, context: Context) {
        view.source = self
    }
}

final class ShelfDragSourceView: NSView, NSDraggingSource {
    /// How far the mouse has to move before a press counts as a drag.
    private static let dragThreshold: CGFloat = 4
    private static let imageSize = NSSize(width: 48, height: 48)

    var source: ShelfDragSource?
    private var pressLocation: NSPoint?
    /// Kept for the length of a drag, because the view may show a different item by the end of it.
    private var onDelivered: (() -> Void)?

    override var isFlipped: Bool { true }

    // The shelf never takes keyboard focus, so its first click has to count.
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    override func mouseDown(with event: NSEvent) {
        pressLocation = event.locationInWindow
    }

    override func mouseUp(with event: NSEvent) {
        // Still set only if the press didn't turn into a drag.
        guard let pressLocation else { return }
        self.pressLocation = nil

        let size = ShelfDragSource.removeButtonSize
        let removeButton = NSRect(x: bounds.maxX - size, y: 0, width: size, height: size)
        if removeButton.contains(convert(pressLocation, from: nil)),
           removeButton.contains(convert(event.locationInWindow, from: nil)) {
            source?.onRemove()
        }
    }

    override func mouseDragged(with event: NSEvent) {
        guard let source, let url = source.url, let pressLocation else { return }

        let location = event.locationInWindow
        let distance = hypot(location.x - pressLocation.x, location.y - pressLocation.y)
        guard distance >= Self.dragThreshold else { return }
        self.pressLocation = nil

        let item = NSDraggingItem(pasteboardWriter: ShelfDrop.pasteboardWriter(for: url, name: source.name))
        let center = convert(location, from: nil)
        item.setDraggingFrame(
            NSRect(
                x: center.x - Self.imageSize.width / 2,
                y: center.y - Self.imageSize.height / 2,
                width: Self.imageSize.width,
                height: Self.imageSize.height
            ),
            contents: source.image
        )

        onDelivered = source.onDelivered
        beginDraggingSession(with: [item], event: event, source: self)
    }

    // MARK: - NSDraggingSource

    func draggingSession(
        _ session: NSDraggingSession,
        sourceOperationMaskFor context: NSDraggingContext
    ) -> NSDragOperation {
        // Nothing inside Clipper Zero takes items, so dropping one back on the shelf leaves it there.
        context == .outsideApplication ? [.copy, .move, .link, .generic] : []
    }

    func draggingSession(
        _ session: NSDraggingSession,
        endedAt screenPoint: NSPoint,
        operation: NSDragOperation
    ) {
        if !operation.isEmpty {
            onDelivered?()
        }
        onDelivered = nil
    }
}

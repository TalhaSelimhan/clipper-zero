import AppKit
import SwiftUI

/// An invisible layer over a tile that handles its mouse input: dragging it into another app,
/// clicking it, and clicking the remove button in its top right corner.
///
/// SwiftUI's own drag support gives the receiving app a temporary copy of a file. This uses
/// AppKit, which hands over the original.
struct ShelfDragSource: NSViewRepresentable {
    struct Item {
        let id: ShelfItem.ID
        let url: URL
        let name: String
        let image: NSImage
    }

    /// Everything that is dragged out together. Files that can't be found are left out, so this
    /// can be empty. The tile can then be removed but not dragged.
    let items: [Item]
    let onDragStarted: () -> Void
    /// Called with the dragged items when another app has accepted them.
    let onDelivered: (Set<ShelfItem.ID>) -> Void
    let onClick: () -> Void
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

    var source: ShelfDragSource?
    private var pressLocation: NSPoint?
    /// Kept for the length of a drag, because the view may show something else by the end of it.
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
        let pressedButton = removeButton.contains(convert(pressLocation, from: nil))
        let releasedButton = removeButton.contains(convert(event.locationInWindow, from: nil))
        if pressedButton && releasedButton {
            source?.onRemove()
        } else if !pressedButton && !releasedButton {
            source?.onClick()
        }
    }

    override func mouseDragged(with event: NSEvent) {
        guard let source, !source.items.isEmpty, let pressLocation else { return }

        let location = event.locationInWindow
        let distance = hypot(location.x - pressLocation.x, location.y - pressLocation.y)
        guard distance >= Self.dragThreshold else { return }
        self.pressLocation = nil

        let center = convert(location, from: nil)
        let draggingItems = source.items.map { item in
            let draggingItem = NSDraggingItem(
                pasteboardWriter: ShelfDrop.pasteboardWriter(for: item.url, name: item.name)
            )
            draggingItem.setDraggingFrame(Self.frame(for: item.image, around: center), contents: item.image)
            return draggingItem
        }

        let ids = Set(source.items.map(\.id))
        onDelivered = { source.onDelivered(ids) }
        let session = beginDraggingSession(with: draggingItems, event: event, source: self)
        if draggingItems.count > 1 {
            session.draggingFormation = .pile
        }
        source.onDragStarted()
    }

    /// As large as in the shelf, without distorting it.
    private static func frame(for image: NSImage, around center: NSPoint) -> NSRect {
        let limit = ShelfStore.previewSize
        guard image.size.width > 0, image.size.height > 0 else {
            return NSRect(x: center.x - 24, y: center.y - 24, width: 48, height: 48)
        }
        let scale = min(limit.width / image.size.width, limit.height / image.size.height)
        let size = NSSize(width: image.size.width * scale, height: image.size.height * scale)
        return NSRect(
            x: center.x - size.width / 2,
            y: center.y - size.height / 2,
            width: size.width,
            height: size.height
        )
    }

    /// The items were dropped back on the shelf, so they stay there.
    func dragReturned() {
        onDelivered = nil
    }

    // MARK: - NSDraggingSource

    func draggingSession(
        _ session: NSDraggingSession,
        sourceOperationMaskFor context: NSDraggingContext
    ) -> NSDragOperation {
        // Inside Clipper Zero only the shelf understands `.private`, and takes its items back.
        context == .outsideApplication ? [.copy, .move, .link, .generic] : .private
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

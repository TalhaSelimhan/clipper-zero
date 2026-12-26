import AppKit

/// Notices when the user drags something the shelf can keep, in any app.
///
/// macOS doesn't announce drags that belong to other apps. A drag is recognised by the drag
/// pasteboard changing while the mouse button is held down.
final class DragMonitor {
    private let onStart: () -> Void
    private let onMove: (NSPoint) -> Void
    private let onEnd: () -> Void

    private let pasteboard = NSPasteboard(name: .drag)
    private var eventMonitor: Any?
    private var dragTimer: Timer?
    private var lastChangeCount = 0

    /// The closures are called on the main thread. Every start is followed by exactly one end.
    /// `onMove` gets the pointer's position on screen 60 times a second, also while it is still.
    init(
        onStart: @escaping () -> Void,
        onMove: @escaping (NSPoint) -> Void,
        onEnd: @escaping () -> Void
    ) {
        self.onStart = onStart
        self.onMove = onMove
        self.onEnd = onEnd
    }

    func start() {
        guard eventMonitor == nil else { return }
        lastChangeCount = pasteboard.changeCount

        eventMonitor = NSEvent.addGlobalMonitorForEvents(
            matching: [.leftMouseDown, .leftMouseDragged]
        ) { [weak self] event in
            guard let self else { return }
            if event.type == .leftMouseDown {
                self.lastChangeCount = self.pasteboard.changeCount
            } else {
                self.checkForDrag()
            }
        }
    }

    func stop() {
        if let eventMonitor {
            NSEvent.removeMonitor(eventMonitor)
        }
        eventMonitor = nil
        endDrag()
    }

    /// Follows a drag out of the shelf the same way. The event monitor only notices other apps.
    func followOwnDrag() {
        guard eventMonitor != nil, dragTimer == nil else { return }
        onStart()
        followDrag()
    }

    private func checkForDrag() {
        guard dragTimer == nil else { return }

        let changeCount = pasteboard.changeCount
        guard changeCount != lastChangeCount else { return }
        lastChangeCount = changeCount

        guard ShelfDrop.canRead(pasteboard) else { return }
        onStart()
        followDrag()
    }

    /// The mouse-up that ends another app's drag often never reaches a global monitor,
    /// so the button and the pointer are polled instead, only while a drag is under way.
    private func followDrag() {
        let timer = Timer(timeInterval: 1 / 60, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.checkDrag() }
        }
        RunLoop.main.add(timer, forMode: .common)
        dragTimer = timer
        checkDrag()
    }

    private func checkDrag() {
        guard NSEvent.pressedMouseButtons & 1 != 0 else {
            endDrag()
            return
        }
        onMove(NSEvent.mouseLocation)
    }

    private func endDrag() {
        guard let dragTimer else { return }
        dragTimer.invalidate()
        self.dragTimer = nil
        lastChangeCount = pasteboard.changeCount
        onEnd()
    }
}

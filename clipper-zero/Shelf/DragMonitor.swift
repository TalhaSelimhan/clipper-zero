import AppKit

/// Notices when the user drags something the shelf can keep, in any app.
///
/// macOS doesn't announce drags that belong to other apps. A drag is recognised by the drag
/// pasteboard changing while the mouse button is held down.
final class DragMonitor {
    private let onStart: () -> Void
    private let onEnd: () -> Void

    private let pasteboard = NSPasteboard(name: .drag)
    private var eventMonitor: Any?
    private var endTimer: Timer?
    private var lastChangeCount = 0

    /// Both closures are called on the main thread. Every start is followed by exactly one end.
    init(onStart: @escaping () -> Void, onEnd: @escaping () -> Void) {
        self.onStart = onStart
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

    private func checkForDrag() {
        guard endTimer == nil else { return }

        let changeCount = pasteboard.changeCount
        guard changeCount != lastChangeCount else { return }
        lastChangeCount = changeCount

        guard ShelfDrop.canRead(pasteboard) else { return }
        watchForEnd()
        onStart()
    }

    /// The mouse-up that ends another app's drag often never reaches a global monitor,
    /// so the button is polled instead, only while a drag is under way.
    private func watchForEnd() {
        let timer = Timer(timeInterval: 0.05, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard NSEvent.pressedMouseButtons & 1 == 0 else { return }
                self?.endDrag()
            }
        }
        RunLoop.main.add(timer, forMode: .common)
        endTimer = timer
    }

    private func endDrag() {
        guard let endTimer else { return }
        endTimer.invalidate()
        self.endTimer = nil
        lastChangeCount = pasteboard.changeCount
        onEnd()
    }
}

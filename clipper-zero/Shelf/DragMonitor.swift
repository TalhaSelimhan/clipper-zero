import AppKit

/// Notices when the user drags something the shelf can keep, in any app.
///
/// macOS doesn't announce drags that belong to other apps. A drag is recognised by the drag
/// pasteboard changing while the mouse button is held down.
final class DragMonitor {
    /// A mouse-down handled later than this may arrive after the drag has already begun.
    private static let maxEventDelay: TimeInterval = 0.03
    /// How far the pointer has to move, in points, before a press counts as a drag.
    private static let dragThreshold: CGFloat = 3

    private let onStart: () -> Void
    private let onMove: (NSPoint) -> Void
    private let onEnd: () -> Void

    private let pasteboard = NSPasteboard(name: .drag)
    private var eventMonitor: Any?
    /// Runs while the mouse button is held down.
    private var pressTimer: Timer?
    private var isDragging = false
    /// Where the pointer was when the current press was first noticed.
    private var pressLocation = NSPoint.zero
    /// The drag pasteboard's change count before the current press.
    private var initialChangeCount = 0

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
        initialChangeCount = pasteboard.changeCount

        eventMonitor = NSEvent.addGlobalMonitorForEvents(
            matching: [.leftMouseDown, .leftMouseDragged]
        ) { [weak self] event in
            guard let self, self.pressTimer == nil else { return }

            // Otherwise the count from the end of the last press still holds.
            let delay = ProcessInfo.processInfo.systemUptime - event.timestamp
            if event.type == .leftMouseDown, delay < Self.maxEventDelay {
                self.initialChangeCount = self.pasteboard.changeCount
            }
            self.followPress()
        }
    }

    func stop() {
        if let eventMonitor {
            NSEvent.removeMonitor(eventMonitor)
        }
        eventMonitor = nil
        endPress()
    }

    /// Follows a drag out of the shelf the same way. The event monitor only notices other apps.
    func followOwnDrag() {
        guard eventMonitor != nil, pressTimer == nil else { return }
        isDragging = true
        onStart()
        followPress()
    }

    /// Mouse events often stop reaching a global monitor once another app's drag begins, and what
    /// is dragged can appear on the pasteboard a moment after its change count goes up. So the
    /// button, the pasteboard and the pointer are polled instead, only while the button is down.
    private func followPress() {
        pressLocation = NSEvent.mouseLocation
        let timer = Timer(timeInterval: 1 / 60, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.checkPress() }
        }
        RunLoop.main.add(timer, forMode: .common)
        pressTimer = timer
        checkPress()
    }

    private func checkPress() {
        guard NSEvent.pressedMouseButtons & 1 != 0 else {
            endPress()
            return
        }
        let location = NSEvent.mouseLocation
        if !isDragging {
            // A click can come right after something else has changed the pasteboard.
            guard hypot(location.x - pressLocation.x, location.y - pressLocation.y) >= Self.dragThreshold,
                  pasteboard.changeCount != initialChangeCount,
                  ShelfDrop.canRead(pasteboard) else { return }
            isDragging = true
            onStart()
        }
        onMove(location)
    }

    private func endPress() {
        guard let pressTimer else { return }
        pressTimer.invalidate()
        self.pressTimer = nil
        initialChangeCount = pasteboard.changeCount

        if isDragging {
            isDragging = false
            onEnd()
        }
    }
}

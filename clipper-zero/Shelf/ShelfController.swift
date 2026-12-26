import AppKit
import SwiftUI

/// Runs the shelf: the notch swells when a drag starts anywhere, stretches towards it as it
/// approaches, opens when it comes near, keeps what is dropped, and opens again when the pointer rests on it.
///
/// Only screens with a notch have a shelf.
final class ShelfController {
    static let enabledKey = "shelfEnabled"

    private struct Window {
        let panel: NotchPanel
        let content: ShelfHostingView
        let geometry: ShelfGeometry
    }

    /// How long the pointer has to rest on the notch before the shelf opens.
    private static let hoverDelay: TimeInterval = 0.15
    /// How long the pointer can be off the open shelf before it closes.
    private static let closeDelay: TimeInterval = 0.4
    /// Restarted on every movement of the drag, so the notch trails it softly.
    private static let pullAnimation: Animation = .spring(duration: 0.35, bounce: 0.3)
    /// Long enough for the animation into each phase to finish.
    private static func settleDelay(for phase: ShelfPhase) -> TimeInterval {
        phase == .closed ? 0.4 : 0.6
    }

    private let store: ShelfStore
    private let presentation = ShelfPresentation()
    private let isNotchInUse: () -> Bool

    private var dragMonitor: DragMonitor?
    private var window: Window?
    private var isDragging = false
    private var dragSpeed = DragSpeed()
    private var transitionCount = 0
    private var pointerTimer: Timer?
    private var pointerLeftAt: Date?
    private var wasEnabled = false
    private var observers: [any NSObjectProtocol] = []

    private var isEnabled: Bool {
        UserDefaults.standard.object(forKey: Self.enabledKey) as? Bool ?? true
    }

    private var holdsItems: Bool { !store.items.isEmpty }

    private var reduceMotion: Bool { NSWorkspace.shared.accessibilityDisplayShouldReduceMotion }

    /// `isNotchInUse` tells whether the clipboard panel is open, which the shelf must stay out of the way of.
    init(store: ShelfStore = ShelfStore(), isNotchInUse: @escaping () -> Bool) {
        self.store = store
        self.isNotchInUse = isNotchInUse
    }

    func start() {
        guard dragMonitor == nil else { return }

        dragMonitor = DragMonitor(
            onStart: { [weak self] in self?.dragStarted() },
            onMove: { [weak self] location in self?.dragMoved(to: location) },
            onEnd: { [weak self] in self?.dragEnded() }
        )
        applySetting()

        observers = [
            NotificationCenter.default.addObserver(
                forName: UserDefaults.didChangeNotification, object: nil, queue: .main
            ) { [weak self] _ in
                MainActor.assumeIsolated { self?.applySetting() }
            },
            NotificationCenter.default.addObserver(
                forName: NSApplication.didChangeScreenParametersNotification, object: nil, queue: .main
            ) { [weak self] _ in
                MainActor.assumeIsolated { self?.rebuildWindow() }
            },
        ]
    }

    private func applySetting() {
        guard isEnabled != wasEnabled else { return }
        wasEnabled = isEnabled
        rebuildWindow()
    }

    /// Without a notch there is nothing to drag to, so other apps' drags are not watched either.
    private func updateDragMonitor() {
        if isEnabled, NSScreen.screens.contains(where: { NotchGeometry(screen: $0) != nil }) {
            dragMonitor?.start()
        } else {
            dragMonitor?.stop()
        }
    }

    // MARK: - Drags

    private func dragStarted() {
        guard !isNotchInUse() else { return }
        isDragging = true
        dragSpeed = DragSpeed()
        // An open shelf now follows the drag instead of the pointer.
        stopWatchingPointer()
        if presentation.phase == .closed {
            show(.swollen)
        }
    }

    private func dragMoved(to location: NSPoint) {
        guard isDragging, let geometry = window?.geometry else { return }
        let now = Date().timeIntervalSinceReferenceDate
        let speed = dragSpeed.update(x: location.x, at: now)

        switch presentation.phase {
        case .closed:
            break
        case .swollen where isNotchInUse():
            pull(nil)
        case .swollen where geometry.catchFrame.insetBy(dx: 0, dy: -1).contains(location):
            // The window takes the drag from here on, now that it is open.
            store.refresh()
            show(.open)
        case .swollen:
            let newPull = geometry.pull(towards: location, holdsItems: holdsItems)
            pull(newPull)
            wobble(speed, closeness: (newPull?.strength ?? 0).squareRoot(), at: now)
        case .open:
            // Normally the window reports the drag leaving. This is for a drag that passed by
            // too quickly for the window to have noticed it at all.
            if !presentation.isTargeted, !geometry.canvasFrame.contains(location) {
                show(.swollen)
            }
        }
    }

    /// Stretches the notch towards the drag, or lets it ease back when there is nothing to reach for.
    private func pull(_ pull: ShelfPull?) {
        guard !reduceMotion else { return }

        guard let pull else {
            release()
            return
        }
        guard pull != presentation.pull else { return }
        if presentation.pull.strength == 0 {
            // Start on the side the drag is on, instead of sliding there from the last one.
            presentation.pull = ShelfPull(anchor: pull.anchor, direction: pull.direction, strength: 0)
        }
        withAnimation(Self.pullAnimation) {
            presentation.pull = pull
        }
    }

    /// Lets the notch wobble along with the drag's sideways speed, more the closer the drag is.
    private func wobble(_ speed: (sway: CGFloat, ripple: CGFloat), closeness: CGFloat, at time: TimeInterval) {
        guard !reduceMotion else { return }

        var jelly = presentation.jelly
        jelly.follow(sway: speed.sway * closeness, ripple: speed.ripple * closeness, at: time)
        // A drag that is held still must not keep the shelf redrawing.
        if jelly != presentation.jelly {
            presentation.jelly = jelly
        }
    }

    private func release() {
        guard presentation.pull.strength != 0 else { return }
        withAnimation(Self.pullAnimation) {
            presentation.pull.strength = 0
        }
    }

    private func dragEnded() {
        isDragging = false
        switch presentation.phase {
        case .closed: break
        case .swollen: show(.closed)
        case .open: watchPointer()
        }
    }

    private func dragEntered() {
        stopWatchingPointer()
        presentation.isTargeted = true
        if presentation.phase != .open {
            store.refresh()
            show(.open)
        }
    }

    private func dragExited() {
        show(isDragging ? .swollen : .closed)
    }

    private func keep(_ drops: [ShelfDrop]) -> Bool {
        let kept = withAnimation(.easeOut(duration: 0.2)) {
            store.add(drops)
        }
        presentation.isTargeted = false
        // The pointer is still over the shelf, so it stays open until the pointer leaves.
        watchPointer()
        return kept
    }

    /// The shelf's own items were dropped back on it.
    private func takeBack() {
        presentation.isTargeted = false
        watchPointer()
    }

    // MARK: - Pointer

    private func pointerEntered() {
        guard canOpenOnHover else { return }

        DispatchQueue.main.asyncAfter(deadline: .now() + Self.hoverDelay) { [weak self] in
            guard let self, self.canOpenOnHover, self.isPointerOverShelf else { return }
            self.store.refresh()
            self.show(.open)
            self.watchPointer()
        }
    }

    private var canOpenOnHover: Bool {
        presentation.phase == .closed && holdsItems && NSEvent.pressedMouseButtons == 0 && !isNotchInUse()
    }

    private var isPointerOverShelf: Bool {
        guard let geometry = window?.geometry else { return false }
        return geometry.visibleFrame(for: presentation.phase, holdsItems: holdsItems)
            // The pointer can sit exactly on the screen's top edge, which `contains` leaves out.
            .insetBy(dx: -4, dy: -4)
            .contains(NSEvent.mouseLocation)
    }

    /// Closes the shelf once the pointer has been off it for a moment. Polled, because resizing
    /// the window under the pointer makes its enter and exit events unreliable.
    private func watchPointer() {
        stopWatchingPointer()

        let timer = Timer(timeInterval: 0.1, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated { self?.checkPointer() }
        }
        RunLoop.main.add(timer, forMode: .common)
        pointerTimer = timer
    }

    private func stopWatchingPointer() {
        pointerTimer?.invalidate()
        pointerTimer = nil
        pointerLeftAt = nil
    }

    private func checkPointer() {
        guard !isPointerOverShelf else {
            pointerLeftAt = nil
            return
        }
        guard let pointerLeftAt else {
            self.pointerLeftAt = Date()
            return
        }
        if Date().timeIntervalSince(pointerLeftAt) >= Self.closeDelay {
            show(.closed)
        }
    }

    // MARK: - Items

    private func itemsDelivered(_ ids: Set<ShelfItem.ID>) {
        withAnimation(.easeOut(duration: 0.2)) {
            store.handOver(ids)
        }
        // The shelf may have closed already. Hide it if those were the last ones.
        if presentation.phase == .closed {
            show(.closed)
        }
    }

    // MARK: - Window

    private func show(_ phase: ShelfPhase) {
        guard isEnabled, let window = window ?? makeWindow() else { return }
        self.window = window

        if phase != .open {
            stopWatchingPointer()
            presentation.isTargeted = false
        }
        transitionCount += 1
        let thisTransition = transitionCount

        // Make room before growing, and give it up only after shrinking.
        let target = window.geometry.windowFrame(for: phase, holdsItems: holdsItems)
        // Only an open shelf takes the mouse while it moves. Until then, drags and clicks near
        // the notch still reach whatever is underneath.
        window.panel.ignoresMouseEvents = phase != .open
        let isOnScreen = window.panel.isVisible
        place(window, at: isOnScreen ? window.panel.frame.union(target) : target)
        if !isOnScreen {
            window.panel.orderFrontRegardless()
            // Lay out the closed state first, so there is something to animate from.
            window.content.layoutSubtreeIfNeeded()
        }

        let animation = switch phase {
        case .swollen, .open: NotchMotion.open
        // Like the clipboard panel, the open shelf closes without a bounce.
        case .closed: presentation.phase == .open ? NotchMotion.closePanel : NotchMotion.close
        }
        withAnimation(reduceMotion ? nil : animation) {
            presentation.phase = phase
            // Part of the same animation, so the stretch flows into the new shape.
            presentation.pull.strength = 0
        }

        DispatchQueue.main.asyncAfter(deadline: .now() + Self.settleDelay(for: phase)) { [weak self] in
            guard let self, self.transitionCount == thisTransition, let window = self.window else { return }
            // Any wobble left over has faded together with the swell by now.
            if phase != .swollen { self.presentation.jelly = .still }
            if phase == .closed && !self.holdsItems {
                window.panel.orderOut(nil)
            } else {
                self.place(window, at: window.geometry.windowFrame(for: phase, holdsItems: self.holdsItems))
                // Closed, it has to notice the pointer arriving.
                if phase == .closed { window.panel.ignoresMouseEvents = false }
            }
        }
    }

    private func place(_ window: Window, at frame: NSRect) {
        let canvas = window.geometry.canvasFrame
        // Not drawn until the shelf is back in its place inside the resized window.
        window.panel.setFrame(frame, display: false)
        window.content.setFrameOrigin(NSPoint(x: canvas.minX - frame.minX, y: canvas.minY - frame.minY))
    }

    private func makeWindow() -> Window? {
        guard let notch = NSScreen.screens.lazy.compactMap({ NotchGeometry(screen: $0) }).first else { return nil }
        let geometry = ShelfGeometry(notch: notch)

        let content = ShelfHostingView(rootView: ShelfView(
            presentation: presentation,
            store: store,
            geometry: geometry,
            onDragStarted: { [weak self] in self?.dragMonitor?.followOwnDrag() },
            onDelivered: { [weak self] ids in self?.itemsDelivered(ids) }
        ))
        // The window covers the notch on purpose, so its safe area must not push content down.
        content.safeAreaRegions = []
        content.sizingOptions = []
        content.frame = NSRect(origin: .zero, size: geometry.canvasFrame.size)

        let container = ShelfContainerView(frame: NSRect(origin: .zero, size: geometry.canvasFrame.size))
        container.onPointerEntered = { [weak self] in self?.pointerEntered() }
        container.onDragEntered = { [weak self] in self?.dragEntered() }
        container.onDragExited = { [weak self] in self?.dragExited() }
        container.onDrop = { [weak self] drops in self?.keep(drops) ?? false }
        container.onReturn = { [weak self] in self?.takeBack() }
        container.addSubview(content)

        let panel = NotchPanel(contentRect: geometry.canvasFrame, acceptsKey: false)
        panel.contentView = container
        return Window(panel: panel, content: content, geometry: geometry)
    }

    /// Starts over after the screens or the setting changed.
    private func rebuildWindow() {
        updateDragMonitor()
        stopWatchingPointer()
        transitionCount += 1
        window?.panel.orderOut(nil)
        window = nil
        isDragging = false
        presentation.isTargeted = false
        presentation.pull = .none
        presentation.jelly = .still
        presentation.phase = .closed

        if holdsItems {
            show(.closed)
        }
    }
}

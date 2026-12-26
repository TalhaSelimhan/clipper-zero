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
    /// Closes an open shelf that holds something. It doesn't bounce, because the count coming out does.
    private static let closeToCountAnimation: Animation = .spring(duration: 0.28, bounce: 0)
    private static let countAnimation: Animation = .spring(duration: 0.3, bounce: 0.35)
    /// How long after the shelf starts closing the count comes out, just before the notch's size is reached.
    private static let countDelay: TimeInterval = 0.2
    /// How long after the count starts coming out its number changes, once the old one can be read.
    private static let numberDelay: TimeInterval = 0.16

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

    // MARK: - Drags from other apps

    private func dragStarted() {
        guard !isNotchInUse() else { return }
        isDragging = true
        dragSpeed = DragSpeed()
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

    private func itemDelivered(_ id: ShelfItem.ID) {
        withAnimation(.easeOut(duration: 0.2)) {
            store.handOver(id)
        }
        // The shelf usually closed while the item was on its way. Hide it if that was the last one.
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
        // The count is hidden while the shelf is open, so it has to come out again.
        let bringsOutCount = phase != .open && presentation.phase == .open && holdsItems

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

        let closeAnimation = bringsOutCount ? Self.closeToCountAnimation : NotchMotion.close
        withAnimation(reduceMotion ? nil : phase == .closed ? closeAnimation : NotchMotion.open) {
            presentation.phase = phase
            // Part of the same animation, so the stretch flows into the new shape.
            presentation.pull.strength = 0
            if phase == .open || !holdsItems {
                presentation.isCountOut = false
            }
        }
        if phase != .open && holdsItems {
            showCount(after: bringsOutCount && !reduceMotion ? Self.countDelay : 0)
        }

        // Long enough for the animation to finish.
        let settleDelay = phase == .closed && !bringsOutCount ? 0.4 : 0.65
        afterDelay(settleDelay) { [weak self] in
            guard let self, let window = self.window else { return }
            // Any wobble left over has faded together with the swell by now.
            if phase != .swollen { self.presentation.jelly = .still }
            if phase == .closed && !self.holdsItems {
                self.presentation.shownCount = 0
                window.panel.orderOut(nil)
            } else {
                self.place(window, at: window.geometry.windowFrame(for: phase, holdsItems: self.holdsItems))
                // Closed, it has to notice the pointer arriving.
                if phase == .closed { window.panel.ignoresMouseEvents = false }
            }
        }
    }

    /// Slides the count out from behind the notch if it isn't out yet, and then updates its number.
    private func showCount(after delay: TimeInterval) {
        if presentation.shownCount == 0 {
            presentation.shownCount = store.items.count
        }
        let wasOut = presentation.isCountOut

        afterDelay(delay) { [weak self] in
            guard let self else { return }
            withAnimation(self.reduceMotion ? nil : Self.countAnimation) {
                self.presentation.isCountOut = true
            }
            self.afterDelay(wasOut || self.reduceMotion ? 0 : Self.numberDelay) { [weak self] in
                guard let self else { return }
                withAnimation(self.reduceMotion ? nil : .easeOut(duration: 0.22)) {
                    self.presentation.shownCount = self.store.items.count
                }
            }
        }
    }

    /// Runs `action` after a delay, unless the shelf has moved on to another phase by then.
    private func afterDelay(_ delay: TimeInterval, _ action: @escaping () -> Void) {
        guard delay > 0 else { return action() }
        let thisTransition = transitionCount

        DispatchQueue.main.asyncAfter(deadline: .now() + delay) { [weak self] in
            guard self?.transitionCount == thisTransition else { return }
            action()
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
            onDelivered: { [weak self] id in self?.itemDelivered(id) }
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
        presentation.isCountOut = holdsItems
        presentation.shownCount = store.items.count

        if holdsItems {
            show(.closed)
        }
    }
}

import AppKit
import Carbon.HIToolbox
import SwiftUI
import SwiftData

final class PanelController {
    static let openFromNotchKey = "openFromNotch"

    private var panel: NSPanel?
    /// Set only while the current panel is one that opens from the notch.
    private var notch: (geometry: NotchGeometry, presentation: NotchPresentation)?
    /// True while the notch panel is animating shut. It is still on screen but no longer in use.
    private var isClosing = false
    private var closeCount = 0
    private var dismissMonitors: [Any] = []
    private var appActivationObserver: NSObjectProtocol?
    private let modelContainer: ModelContainer
    private let notchGeometry: (NSScreen) -> NotchGeometry?

    private var sharedModelContext: ModelContext {
        modelContainer.mainContext
    }

    private var opensFromNotch: Bool {
        UserDefaults.standard.object(forKey: Self.openFromNotchKey) as? Bool ?? true
    }

    init(
        modelContainer: ModelContainer,
        notchGeometry: @escaping (NSScreen) -> NotchGeometry? = { NotchGeometry(screen: $0) }
    ) {
        self.modelContainer = modelContainer
        self.notchGeometry = notchGeometry
    }

    deinit {
        dismissMonitors.forEach(NSEvent.removeMonitor)
        if let observer = appActivationObserver {
            NSWorkspace.shared.notificationCenter.removeObserver(observer)
        }
    }

    var isVisible: Bool {
        !isClosing && panel?.isVisible ?? false
    }

    func togglePanel() {
        if isVisible {
            hidePanel()
        } else {
            showPanel()
        }
    }

    func showPanel() {
        let geometry = opensFromNotch ? NSScreen.main.flatMap(notchGeometry) : nil

        // Reopening mid-close reverses the animation, unless the panel now belongs elsewhere.
        if isClosing, notch?.geometry != geometry {
            removePanel()
        }
        isClosing = false

        if panel == nil {
            if let geometry {
                createNotchPanel(geometry)
            } else {
                createFloatingPanel()
            }
        }

        if let notchPanel = panel as? NotchPanel, let notch {
            notchPanel.present()
            // Lay out the closed state first, so there is something to animate from.
            notchPanel.contentView?.layoutSubtreeIfNeeded()
            withAnimation(NotchMotion.open) {
                notch.presentation.isOpen = true
                notch.presentation.isClosing = false
            }
        } else if let panel {
            positionPanel(panel)

            panel.alphaValue = 0
            panel.makeKeyAndOrderFront(nil)

            NSAnimationContext.runAnimationGroup { context in
                context.duration = 0.15
                context.timingFunction = CAMediaTimingFunction(name: .easeOut)
                panel.animator().alphaValue = 1
            }
        }

        focusSearch()
        startDismissMonitoring()
    }

    /// Search is the first field in the panel. SwiftUI could only focus it a moment later, or not
    /// at all while the notch panel is being laid out, and keys typed until then would be lost.
    private func focusSearch() {
        // A panel reopened in mid-close still has its focus.
        guard let panel, panel.firstResponder === panel else { return }
        panel.contentView?.layoutSubtreeIfNeeded()
        panel.selectNextKeyView(nil)
    }

    func hidePanel() {
        stopDismissMonitoring()

        guard let panel, isVisible else { return }

        if let notchPanel = panel as? NotchPanel, let notch {
            isClosing = true
            closeCount += 1
            let thisClose = closeCount

            notchPanel.releaseFocus()
            withAnimation(NotchMotion.closePanel, completionCriteria: .removed) {
                notch.presentation.isClosing = true
            } completion: { [weak self] in
                guard let self, self.isClosing, self.closeCount == thisClose else { return }
                self.removePanel()
            }
        } else {
            removePanel()
        }
    }

    private func removePanel() {
        panel?.orderOut(nil)
        panel = nil
        notch = nil
        isClosing = false
    }

    // MARK: - Dismissal

    private func startDismissMonitoring() {
        stopDismissMonitoring()

        let clicks: NSEvent.EventTypeMask = [.leftMouseDown, .rightMouseDown]

        let globalMonitor = NSEvent.addGlobalMonitorForEvents(matching: clicks) { [weak self] _ in
            self?.hidePanelIfClickedOutside()
        }
        // The notch panel's window is larger than what it draws, so clicks beside
        // the visible shape can arrive here instead of at the app underneath.
        let localMonitor = NSEvent.addLocalMonitorForEvents(matching: clicks) { [weak self] event in
            if let self, event.window === self.panel {
                self.hidePanelIfClickedOutside()
            }
            return event
        }
        // The panel's own Esc handling needs something inside it to have focus.
        let escapeMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard event.keyCode == kVK_Escape, let self, let panel = self.panel,
                  event.window === panel, !(panel.firstResponder is NSText) else { return event }
            self.hidePanel()
            return nil
        }
        dismissMonitors = [globalMonitor, localMonitor, escapeMonitor].compactMap { $0 }

        appActivationObserver = NSWorkspace.shared.notificationCenter.addObserver(
            forName: NSWorkspace.didActivateApplicationNotification,
            object: nil,
            queue: .main
        ) { [weak self] _ in
            self?.hidePanel()
        }
    }

    private func stopDismissMonitoring() {
        dismissMonitors.forEach(NSEvent.removeMonitor)
        dismissMonitors = []

        if let observer = appActivationObserver {
            NSWorkspace.shared.notificationCenter.removeObserver(observer)
            appActivationObserver = nil
        }
    }

    private func hidePanelIfClickedOutside() {
        guard let panel, isVisible else { return }
        let visibleFrame = notch?.geometry.openFrame ?? panel.frame
        if !visibleFrame.contains(NSEvent.mouseLocation) {
            hidePanel()
        }
    }

    // MARK: - Panel Creation

    private func makeContentView() -> some View {
        ClipboardPanel(
            onDismiss: { [weak self] in self?.hidePanel() }
        )
        .modelContainer(modelContainer)
        .modelContext(sharedModelContext)
    }

    private func createNotchPanel(_ geometry: NotchGeometry) {
        let presentation = NotchPresentation()
        let hostingView = NSHostingView(rootView: NotchPanelView(
            presentation: presentation,
            notchSize: geometry.notchSize
        ) {
            makeContentView()
        })
        // The window covers the notch on purpose, so its safe area must not push content down.
        hostingView.safeAreaRegions = []
        hostingView.sizingOptions = []

        let panel = NotchPanel(contentRect: geometry.windowFrame)
        panel.contentView = hostingView
        panel.setFrame(geometry.windowFrame, display: false)

        self.panel = panel
        self.notch = (geometry, presentation)
    }

    private func createFloatingPanel() {
        let hostingView = NSHostingView(rootView: makeContentView().floatingPanelChrome())
        hostingView.frame = NSRect(x: 0, y: 0, width: PanelMetrics.width, height: PanelMetrics.height)

        let panel = NSPanel(
            contentRect: NSRect(x: 0, y: 0, width: PanelMetrics.width, height: PanelMetrics.height),
            styleMask: [.nonactivatingPanel, .titled, .fullSizeContentView],
            backing: .buffered,
            defer: false
        )

        panel.isFloatingPanel = true
        panel.level = .floating
        panel.titleVisibility = .hidden
        panel.titlebarAppearsTransparent = true
        panel.isMovableByWindowBackground = true
        panel.backgroundColor = .clear
        panel.isOpaque = false
        panel.hasShadow = true
        panel.contentView = hostingView
        panel.isReleasedWhenClosed = false

        // Allow the panel to become key so the search field can receive input
        panel.becomesKeyOnlyIfNeeded = false

        self.panel = panel
    }

    private func positionPanel(_ panel: NSPanel) {
        guard let screen = NSScreen.main else { return }
        let screenFrame = screen.visibleFrame
        let panelSize = panel.frame.size

        let x = screenFrame.midX - panelSize.width / 2
        let y = screenFrame.midY - panelSize.height / 2 + screenFrame.height * 0.1 // slightly above center

        panel.setFrameOrigin(NSPoint(x: x, y: y))
    }
}

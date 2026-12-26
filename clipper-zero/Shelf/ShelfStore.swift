import Foundation
import Observation
import os

/// The items on the shelf, newest first.
///
/// They live in their own small file instead of the SwiftData store: clipboard history
/// deletes its oldest entries past a limit, and the shelf must never lose items that way.
@Observable
final class ShelfStore {
    private(set) var items: [ShelfItem] = []

    /// Where each file is now. A file item without an entry here can't be found.
    private(set) var fileURLs: [ShelfItem.ID: URL] = [:]

    private let storageURL: URL
    private static let logger = Logger(subsystem: "com.talhaselimhan.Clipper-Zero", category: "ShelfStore")

    init(storageURL: URL = URL.applicationSupportDirectory.appending(path: "ClipperZeroShelf.json")) {
        self.storageURL = storageURL
        load()
    }

    // MARK: - Reading

    /// What to hand over when the item is dragged out, or nil if its file can't be found.
    func url(for item: ShelfItem) -> URL? {
        switch item.content {
        case .file: fileURLs[item.id]
        case .link(let url): url
        }
    }

    /// Looks every file up again. Call before showing the shelf, since files move while it is closed.
    func refresh() {
        var found: [ShelfItem.ID: URL] = [:]
        var renewedBookmark = false

        for index in items.indices {
            guard case .file(let bookmark) = items[index].content,
                  let (url, isStale) = resolve(bookmark) else { continue }
            found[items[index].id] = url

            if isStale, let renewed = try? url.bookmarkData() {
                items[index].content = .file(bookmark: renewed)
                renewedBookmark = true
            }
        }

        fileURLs = found
        if renewedBookmark { save() }
    }

    // MARK: - Changing

    /// Adds what was dropped. Anything already on the shelf moves to the front instead of appearing twice.
    /// Returns false if nothing could be kept.
    @discardableResult
    func add(_ drops: [ShelfDrop]) -> Bool {
        var added: [ShelfItem] = []

        for drop in drops {
            if let index = items.firstIndex(where: { holds(drop, $0) }) {
                added.append(items.remove(at: index))
            } else if !added.contains(where: { holds(drop, $0) }), let item = makeItem(from: drop) {
                added.append(item)
            }
        }

        guard !added.isEmpty else { return false }
        items.insert(contentsOf: added, at: 0)
        save()
        return true
    }

    func remove(_ id: ShelfItem.ID) {
        items.removeAll { $0.id == id }
        fileURLs[id] = nil
        save()
    }

    /// Empties the shelf. The original files are not touched.
    func removeAll() {
        items = []
        fileURLs = [:]
        save()
    }

    private func holds(_ drop: ShelfDrop, _ item: ShelfItem) -> Bool {
        guard let url = url(for: item), url.isFileURL == drop.url.isFileURL else { return false }
        // Folder URLs can differ by a trailing slash, so files are compared by path.
        return url.isFileURL ? url.path == drop.url.path : url == drop.url
    }

    private func makeItem(from drop: ShelfDrop) -> ShelfItem? {
        guard drop.url.isFileURL else {
            return ShelfItem(name: drop.name, content: .link(drop.url))
        }
        do {
            let item = ShelfItem(name: drop.name, content: .file(bookmark: try drop.url.bookmarkData()))
            fileURLs[item.id] = drop.url
            return item
        } catch {
            Self.logger.error("Could not keep a dropped file: \(error.localizedDescription)")
            return nil
        }
    }

    // MARK: - Storage

    private func resolve(_ bookmark: Data) -> (url: URL, isStale: Bool)? {
        var isStale = false
        // Never mount a disk or ask for a password just to draw the shelf.
        guard let url = try? URL(
            resolvingBookmarkData: bookmark,
            options: [.withoutUI, .withoutMounting],
            relativeTo: nil,
            bookmarkDataIsStale: &isStale
        ) else { return nil }
        return (url.standardizedFileURL, isStale)
    }

    private func load() {
        guard FileManager.default.fileExists(atPath: storageURL.path(percentEncoded: false)) else { return }
        do {
            items = try JSONDecoder().decode([ShelfItem].self, from: Data(contentsOf: storageURL))
            refresh()
        } catch {
            Self.logger.error("Could not read the shelf: \(error.localizedDescription)")
        }
    }

    private func save() {
        do {
            try FileManager.default.createDirectory(
                at: storageURL.deletingLastPathComponent(),
                withIntermediateDirectories: true
            )
            try JSONEncoder().encode(items).write(to: storageURL, options: .atomic)
        } catch {
            Self.logger.error("Could not save the shelf: \(error.localizedDescription)")
        }
    }
}

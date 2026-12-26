import AppKit
import Observation
import QuickLookThumbnailing
import UniformTypeIdentifiers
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

    /// A small picture of what is in each file. Files without one, such as folders, show their icon.
    private(set) var previews: [ShelfItem.ID: NSImage] = [:]

    static let previewSize = CGSize(width: 84, height: 60)

    private let storageURL: URL
    /// Holds what the shelf makes itself, named after the item it belongs to: a folder with a copy
    /// of a temporary file, and a preview image.
    private let ownFilesURL: URL
    private static let logger = Logger(subsystem: "com.talhaselimhan.Clipper-Zero", category: "ShelfStore")

    init(storageURL: URL = URL.applicationSupportDirectory.appending(path: "ClipperZeroShelf.json")) {
        self.storageURL = storageURL
        ownFilesURL = storageURL.deletingPathExtension()
        load()
    }

    // MARK: - Reading

    /// The items as they were dropped, with files that arrived together in one group.
    var groups: [ShelfGroup] {
        var groups: [ShelfGroup] = []
        for item in items {
            let id = item.dropID ?? item.id
            // Items of one drop are always next to each other.
            if groups.last?.id == id {
                groups[groups.count - 1].items.append(item)
            } else {
                groups.append(ShelfGroup(id: id, items: [item]))
            }
        }
        return groups
    }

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

    /// Adds what was dropped, also if the same file is already on the shelf.
    /// Returns false if nothing could be kept.
    @discardableResult
    func add(_ drops: [ShelfDrop]) -> Bool {
        let dropID = drops.count > 1 ? UUID() : nil
        let added = drops.compactMap { makeItem(from: $0, dropID: dropID) }
        guard !added.isEmpty else { return false }
        items.insert(contentsOf: added, at: 0)
        save()
        return true
    }

    /// Takes items off the shelf because the user doesn't want them there. The original files are not touched.
    func remove(_ ids: Set<ShelfItem.ID>) {
        takeOff(ids)
        ids.forEach(deleteOwnFiles)
    }

    /// Takes items off the shelf because another app has accepted them. That app may still be
    /// reading the files, so a copy the shelf made stays until Clipper Zero starts again.
    func handOver(_ ids: Set<ShelfItem.ID>) {
        takeOff(ids)
    }

    /// Empties the shelf. The original files are not touched.
    func removeAll() {
        remove(Set(items.map(\.id)))
    }

    private func takeOff(_ ids: Set<ShelfItem.ID>) {
        items.removeAll { ids.contains($0.id) }
        for id in ids {
            fileURLs[id] = nil
            previews[id] = nil
        }
        save()
    }

    private func makeItem(from drop: ShelfDrop, dropID: UUID?) -> ShelfItem? {
        guard drop.url.isFileURL else {
            return ShelfItem(name: drop.name, content: .link(drop.url), dropID: dropID)
        }
        let id = UUID()
        do {
            let url = try drop.isTemporaryFile ? copy(drop.url, for: id) : drop.url
            let bookmark = try url.bookmarkData()
            let item = ShelfItem(id: id, name: drop.name, content: .file(bookmark: bookmark), dropID: dropID)
            fileURLs[id] = url
            makePreview(of: url, for: id)
            return item
        } catch {
            deleteOwnFiles(for: id)
            Self.logger.error("Could not keep a dropped file: \(error.localizedDescription)")
            return nil
        }
    }

    // MARK: - Copies and previews

    private func copyFolder(for id: ShelfItem.ID) -> URL {
        ownFilesURL.appending(path: id.uuidString, directoryHint: .isDirectory)
    }

    private func previewURL(for id: ShelfItem.ID) -> URL {
        ownFilesURL.appending(path: "\(id.uuidString).png")
    }

    private func copy(_ url: URL, for id: ShelfItem.ID) throws -> URL {
        let folder = copyFolder(for: id)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let copy = folder.appending(path: url.lastPathComponent)
        try FileManager.default.copyItem(at: url, to: copy)
        return copy
    }

    /// Makes the preview once, right after the drop, and keeps it on disk. macOS lets the app read
    /// what was just dropped, but reading it again after a restart could bring up a request for
    /// access to the whole folder it is in.
    private func makePreview(of url: URL, for id: ShelfItem.ID) {
        let request = QLThumbnailGenerator.Request(
            fileAt: url,
            size: Self.previewSize,
            scale: 2,
            representationTypes: .thumbnail
        )
        let previewURL = previewURL(for: id)

        Task {
            do {
                try FileManager.default.createDirectory(at: ownFilesURL, withIntermediateDirectories: true)
                try await QLThumbnailGenerator.shared.saveBestRepresentation(for: request, to: previewURL, as: .png)
            } catch {
                // Normal for files that have nothing to show.
                return
            }
            guard items.contains(where: { $0.id == id }) else {
                try? FileManager.default.removeItem(at: previewURL)
                return
            }
            previews[id] = NSImage(contentsOf: previewURL)
        }
    }

    private func loadPreviews() {
        for item in items {
            previews[item.id] = NSImage(contentsOf: previewURL(for: item.id))
        }
    }

    /// Never touches an original file.
    private func deleteOwnFiles(for id: ShelfItem.ID) {
        try? FileManager.default.removeItem(at: copyFolder(for: id))
        try? FileManager.default.removeItem(at: previewURL(for: id))
    }

    /// Deletes copies and previews whose item has left the shelf.
    private func deleteUnusedFiles() {
        let used = Set(items.map(\.id.uuidString))
        let files = (try? FileManager.default.contentsOfDirectory(at: ownFilesURL, includingPropertiesForKeys: nil)) ?? []
        for file in files where !used.contains(file.deletingPathExtension().lastPathComponent) {
            try? FileManager.default.removeItem(at: file)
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
            loadPreviews()
            deleteUnusedFiles()
        } catch {
            Self.logger.error("Could not read the shelf: \(error.localizedDescription)")
            // The next save would overwrite the list, so set it aside.
            let unreadable = storageURL.deletingPathExtension().appendingPathExtension("unreadable.json")
            try? FileManager.default.removeItem(at: unreadable)
            try? FileManager.default.moveItem(at: storageURL, to: unreadable)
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

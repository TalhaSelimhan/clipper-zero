import AppKit

/// A file or link read from a drag.
struct ShelfDrop: Equatable {
    let url: URL
    let name: String
}

extension ShelfDrop {
    /// Whether the file is somewhere that gets cleaned up without the user asking, so a reference
    /// to it isn't enough. A screenshot dragged from its floating thumbnail is one example.
    var isTemporaryFile: Bool {
        guard url.isFileURL else { return false }
        var path = url.resolvingSymlinksInPath().path(percentEncoded: false)
        if path.hasPrefix("/private/") {
            path.removeFirst("/private".count)
        }
        return path.hasPrefix("/var/folders/")
            || path.hasPrefix("/tmp/")
            || path.contains("/TemporaryItems/")
            || path.contains("/.TemporaryItems/")
            // Where sandboxed apps keep their temporary files.
            || (path.contains("/Library/Containers/") && path.contains("/Data/tmp/"))
    }

    static let pasteboardTypes: [NSPasteboard.PasteboardType] = [.fileURL, .URL]

    private static let linkTitleType = NSPasteboard.PasteboardType("public.url-name")

    /// Whether the shelf can keep what is on the pasteboard. Looks at the declared types only,
    /// so nothing is read until the user drops it on the shelf.
    static func canRead(_ pasteboard: NSPasteboard) -> Bool {
        pasteboard.availableType(from: pasteboardTypes) != nil
    }

    static func read(from pasteboard: NSPasteboard) -> [ShelfDrop] {
        let urls = pasteboard.readObjects(forClasses: [NSURL.self]) as? [URL] ?? []

        let files = urls.filter(\.isFileURL)
        if !files.isEmpty {
            return files.map { url in
                // Finder can hand over an ID-based URL that stops working once the file moves.
                let path = ((url as NSURL).filePathURL ?? url).standardizedFileURL
                return ShelfDrop(url: path, name: FileManager.default.displayName(atPath: path.path(percentEncoded: false)))
            }
        }

        // The pasteboard carries one title, so it can only be trusted for a single link.
        let title = urls.count == 1 ? pasteboard.string(forType: linkTitleType) : nil
        return urls.map { url in
            let name = title.flatMap { $0.isEmpty ? nil : $0 } ?? url.host() ?? url.absoluteString
            return ShelfDrop(url: url, name: name)
        }
    }

    /// What the receiving app gets when an item is dragged out.
    static func pasteboardWriter(for url: URL, name: String) -> any NSPasteboardWriting {
        // The real file URL, not a copy of the file, so the receiving app can move or open the original.
        if url.isFileURL { return url as NSURL }

        let item = NSPasteboardItem()
        item.setString(url.absoluteString, forType: .URL)
        item.setString(url.absoluteString, forType: .string)
        item.setString(name, forType: linkTitleType)
        return item
    }
}

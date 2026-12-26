import Foundation

/// Something the shelf is holding until it is dragged out again.
struct ShelfItem: Codable, Identifiable, Equatable {
    enum Content: Codable, Equatable {
        /// A bookmark to the original file, so the shelf can still find it after a move or rename.
        /// For a temporary file, it points to the shelf's own copy instead.
        case file(bookmark: Data)
        case link(URL)
    }

    let id: UUID
    let name: String
    let addedAt: Date
    /// Shared by files that were dropped together. Nil for one that was dropped on its own.
    let dropID: UUID?
    var content: Content

    init(id: UUID = UUID(), name: String, content: Content, dropID: UUID? = nil) {
        self.id = id
        self.name = name
        self.addedAt = Date()
        self.content = content
        self.dropID = dropID
    }
}

/// The items of one drop that are still on the shelf.
struct ShelfGroup: Identifiable, Equatable {
    let id: UUID
    var items: [ShelfItem]
}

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
    var content: Content

    init(id: UUID = UUID(), name: String, content: Content) {
        self.id = id
        self.name = name
        self.addedAt = Date()
        self.content = content
    }
}

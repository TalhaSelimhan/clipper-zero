import Foundation

/// Something the shelf is holding until it is dragged out again.
struct ShelfItem: Codable, Identifiable, Equatable {
    enum Content: Codable, Equatable {
        /// A bookmark to the original file, so the shelf can still find it after a move or rename.
        case file(bookmark: Data)
        case link(URL)
    }

    let id: UUID
    let name: String
    let addedAt: Date
    var content: Content

    init(name: String, content: Content) {
        self.id = UUID()
        self.name = name
        self.addedAt = Date()
        self.content = content
    }
}

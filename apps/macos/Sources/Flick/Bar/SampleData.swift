import Foundation

/// Placeholder rows so the bar has something to draw. Real results arrive with the app and file index (3.1).
enum SampleData {
    struct Row {
        let title: String
        let kind: String
    }

    struct Group {
        let name: String
        let rows: [Row]
    }

    static let groups = [
        Group(
            name: "Apps",
            rows: [
                Row(title: "Safari", kind: "app"), Row(title: "Slack", kind: "app"),
                Row(title: "Calendar", kind: "app"),
            ]),
        Group(
            name: "Commands",
            rows: [
                Row(title: "Lock screen", kind: "command"), Row(title: "Empty Trash", kind: "command"),
                Row(title: "Toggle dark mode", kind: "command"),
            ]),
        Group(
            name: "Recent",
            rows: [Row(title: "Quarterly notes.md", kind: "file"), Row(title: "Screenshot.png", kind: "file")]),
    ]

    /// Every row, in list order.
    static var rows: [Row] {
        groups.flatMap(\.rows)
    }
}

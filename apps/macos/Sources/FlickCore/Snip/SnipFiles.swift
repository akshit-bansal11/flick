import Foundation

/// Capture files (`crates/snip/src/files.rs`): unique names that never overwrite, and the capture-folder rules.
public enum SnipFiles {
    /// Names tried per second: the bare stem, then `-1` to `-99`.
    public static let maxTries = 100

    /// `YYYYMMDD-HHMMSS` from `[year, month, day, hour, minute, second]`.
    public static func stamp(_ parts: [Int]) -> String {
        guard parts.count == 6 else { return "" }
        return String(format: "%04d%02d%02d-%02d%02d%02d", parts[0], parts[1], parts[2], parts[3], parts[4], parts[5])
    }

    /// `YYYYMMDD-HHMMSS` of `date` in the local time zone.
    public static func stamp(_ date: Date, calendar: Calendar = .current) -> String {
        let c = calendar.dateComponents([.year, .month, .day, .hour, .minute, .second], from: date)
        return stamp([c.year, c.month, c.day, c.hour, c.minute, c.second].map { $0 ?? 0 })
    }

    /// Try `index` of `stem.ext`: the bare name, then `stem-<index>.ext`.
    public static func name(_ stem: String, _ index: Int, _ ext: String) -> String {
        index == 0 ? "\(stem).\(ext)" : "\(stem)-\(index).\(ext)"
    }

    /// Writes `data` to `dir/stem.ext`, or to `stem-1` up to `stem-99` when the name is taken, and returns the file.
    /// Never overwrites: `put` must fail with `CocoaError.fileWriteFileExists` on a taken name, as
    /// `Data.write(options: .withoutOverwriting)` does. Any other failure removes what was written and is a `save`
    /// error; all 100 names taken is one too.
    public static func write(
        _ data: Data, in dir: URL, stem: String, ext: String,
        failure: (String) -> SnipError = SnipError.save,
        put: (Data, URL) throws -> Void = { try $0.write(to: $1, options: .withoutOverwriting) },
        remove: (URL) -> Void = { try? FileManager.default.removeItem(at: $0) }
    ) throws -> URL {
        for index in 0..<maxTries {
            let file = dir.appendingPathComponent(name(stem, index, ext))
            do {
                try put(data, file)
                return file
            } catch CocoaError.fileWriteFileExists {
                continue
            } catch {
                remove(file)
                throw failure(error.localizedDescription)
            }
        }
        throw failure("too many captures saved this second")
    }

    /// True when `folder` is `other` or inside it: both standardized (`.` and `..` resolved, links not followed),
    /// compared by whole components and without case, as the Mac's default file system compares names.
    /// `/Users/a/Flick2` is not inside `/Users/a/Flick`. An empty `other` holds nothing.
    public static func isInside(_ folder: String, _ other: String) -> Bool {
        // ponytail: case-insensitive on every volume; a case-sensitive volume would need its own rule.
        guard !folder.isEmpty, !other.isEmpty else { return false }
        let parts = { (path: String) in
            URL(fileURLWithPath: path).standardizedFileURL.pathComponents.map { $0.lowercased() }
        }
        let (inner, outer) = (parts(folder), parts(other))
        return inner.count >= outer.count && Array(inner.prefix(outer.count)) == outer
    }

    /// The default capture folder: `<Pictures>/<App>`.
    public static func defaultDir(pictures: URL, app: String) -> URL {
        pictures.appendingPathComponent(app, isDirectory: true)
    }
}

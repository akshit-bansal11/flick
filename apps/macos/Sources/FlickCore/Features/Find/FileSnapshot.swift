import Foundation

/// The store as a versioned little-endian file, laid out as the Windows snapshot (`index-files/src/snapshot.rs`).
/// Magic `FLKI`, version u32, root count u32, roots (id u8, path and label as u32 length + bytes), name arena (u64
/// length + bytes), entry count u32, entries of 16 bytes (name offset u32, name length u16, is-dir u8, root u8,
/// parent u32, modified minutes u32).
public enum FileSnapshot {
    private static let magic: [UInt8] = Array("FLKI".utf8)
    private static let version: UInt32 = 1

    /// The bytes of `store`.
    public static func encode(_ store: FileStore) -> Data {
        var out = Data(magic)
        out.append(le: version)
        out.append(le: UInt32(store.roots.count))
        for root in store.roots {
            out.append(root.id)
            out.append(sized: Data(root.path.utf8))
            out.append(sized: Data(root.label.utf8))
        }
        var arena = Data()
        var offsets: [UInt32] = []
        offsets.reserveCapacity(store.count)
        for name in store.names {
            offsets.append(UInt32(arena.count))
            arena.append(contentsOf: name.utf8)
        }
        out.append(le: UInt64(arena.count))
        out.append(arena)
        out.append(le: UInt32(store.count))
        for at in 0..<store.count {
            out.append(le: offsets[at])
            out.append(le: UInt16(store.names[at].utf8.count))
            out.append(UInt8(store.isDir[at] ? 1 : 0))
            out.append(store.rootIds[at])
            out.append(le: store.parents[at])
            out.append(le: store.minutes[at])
        }
        return out
    }

    /// The store in `data`; `nil` for another version or damaged data (the caller rescans).
    public static func decode(_ data: Data) -> FileStore? {
        var reader = ByteReader(bytes: [UInt8](data))
        guard reader.take(4) == magic, reader.u32() == version, let rootCount = reader.u32() else { return nil }
        var roots: [FileRoot] = []
        for _ in 0..<rootCount {
            guard let id = reader.u8(), let path = reader.text(), let label = reader.text() else { return nil }
            roots.append(FileRoot(id: id, path: path, label: label))
        }
        guard let arenaSize = reader.u64(), arenaSize <= UInt64(reader.remaining),
            let arena = reader.take(Int(arenaSize)), let count = reader.u32(),
            Int(count) <= reader.remaining / 16
        else { return nil }
        var builder = FileStoreBuilder()
        for at in 0..<Int(count) {
            guard let offset = reader.u32(), let length = reader.u16(), let dir = reader.u8(), let root = reader.u8(),
                let parent = reader.u32(), let minutes = reader.u32(), Int(offset) + Int(length) <= arena.count,
                parent == noParent || Int(parent) < at,
                let name = String(bytes: arena[Int(offset)..<(Int(offset) + Int(length))], encoding: .utf8)
            else { return nil }
            _ = builder.push(name: name, parent: parent, isDir: dir != 0, minutes: minutes, root: root)
        }
        return builder.finish(roots: roots)
    }
}

extension Data {
    fileprivate mutating func append<Value: FixedWidthInteger>(le value: Value) {
        var little = value.littleEndian
        Swift.withUnsafeBytes(of: &little) { append(contentsOf: $0) }
    }

    fileprivate mutating func append(sized bytes: Data) {
        append(le: UInt32(bytes.count))
        append(bytes)
    }
}

private struct ByteReader {
    let bytes: [UInt8]
    var position = 0

    var remaining: Int { bytes.count - position }

    mutating func take(_ count: Int) -> [UInt8]? {
        guard count >= 0, count <= remaining else { return nil }
        defer { position += count }
        return Array(bytes[position..<(position + count)])
    }

    mutating func u8() -> UInt8? { take(1)?[0] }

    mutating func u16() -> UInt16? { integer(UInt16.self) }

    mutating func u32() -> UInt32? { integer(UInt32.self) }

    mutating func u64() -> UInt64? { integer(UInt64.self) }

    mutating func text() -> String? {
        guard let size = u32(), let raw = take(Int(size)) else { return nil }
        return String(bytes: raw, encoding: .utf8)
    }

    private mutating func integer<Value: FixedWidthInteger>(_ type: Value.Type) -> Value? {
        guard let raw = take(MemoryLayout<Value>.size) else { return nil }
        return raw.reversed().reduce(Value(0)) { ($0 << 8) | Value($1) }
    }
}


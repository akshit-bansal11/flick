import Darwin
import FlickCore
import Foundation

/// The Spotify sign-in's listener: a TCP socket on 127.0.0.1 only, on the configured port, open for one sign-in
/// and closed after it (`wait_callback` in `crates/features/src/media/spotify.rs`).
struct MacLoopback: LoopbackListener {
    func open(port: UInt16, seconds: Int) throws -> LoopbackSession {
        let listener = socket(AF_INET, SOCK_STREAM, 0)
        guard listener >= 0 else { throw LoopbackError.failed }
        // A retry right after a sign-in finds the port in TIME_WAIT; another app listening on it still fails.
        var reuse: Int32 = 1
        setsockopt(listener, SOL_SOCKET, SO_REUSEADDR, &reuse, socklen_t(MemoryLayout<Int32>.size))
        var address = sockaddr_in()
        address.sin_len = UInt8(MemoryLayout<sockaddr_in>.size)
        address.sin_family = sa_family_t(AF_INET)
        address.sin_port = port.bigEndian
        address.sin_addr.s_addr = inet_addr("127.0.0.1")
        let length = socklen_t(MemoryLayout<sockaddr_in>.size)
        let failure = withUnsafeMutablePointer(to: &address) { pointer in
            pointer.withMemoryRebound(to: sockaddr.self, capacity: 1) { raw -> LoopbackError? in
                if bind(listener, raw, length) != 0 {
                    return errno == EADDRINUSE ? .portBusy : .failed
                }
                return listen(listener, 4) == 0 ? nil : .failed
            }
        }
        if let failure {
            Darwin.close(listener)
            throw failure
        }
        let deadline = Date().addingTimeInterval(TimeInterval(seconds))
        return MacLoopbackSession(listener: listener, deadline: deadline)
    }
}

/// One open listener. Requests are read on a utility thread; nothing runs once it is closed.
final class MacLoopbackSession: LoopbackSession, @unchecked Sendable {
    private let deadline: Date
    /// The listening socket; -1 once closed.
    private let listener: Locked<Int32>
    /// The connection whose request line was handed out and not answered yet; -1 for none.
    private let client = Locked<Int32>(-1)

    init(listener: Int32, deadline: Date) {
        self.listener = Locked(listener)
        self.deadline = deadline
    }

    func nextRequestLine() async -> String? {
        await onBackground { [self] in self.acceptLine() }
    }

    /// Waits for a connection until the deadline (in one-second slices, so a close is noticed) and reads the
    /// first line of its request; a connection that sends nothing in 5 s gives an empty line.
    private func acceptLine() -> String? {
        while true {
            let remaining = deadline.timeIntervalSinceNow
            let socket = listener.withLock { $0 }
            guard remaining > 0, socket >= 0 else { return nil }
            var waiting = pollfd(fd: socket, events: Int16(POLLIN), revents: 0)
            let ready = poll(&waiting, 1, Int32(min(remaining, 1) * 1000))
            if ready < 0 && errno != EINTR {
                return nil
            }
            guard ready > 0 else { continue }
            let connection = Darwin.accept(socket, nil, nil)
            guard connection >= 0 else { continue }
            var timeout = timeval(tv_sec: 5, tv_usec: 0)
            setsockopt(connection, SOL_SOCKET, SO_RCVTIMEO, &timeout, socklen_t(MemoryLayout<timeval>.size))
            var noSignal: Int32 = 1
            setsockopt(connection, SOL_SOCKET, SO_NOSIGPIPE, &noSignal, socklen_t(MemoryLayout<Int32>.size))
            var buffer = [UInt8](repeating: 0, count: 8192)
            let count = read(connection, &buffer, buffer.count)
            let previous = client.withLock { held -> Int32 in
                let old = held
                held = connection
                return old
            }
            if previous >= 0 {
                Darwin.close(previous)
            }
            let head = count > 0 ? String(decoding: buffer[0..<count], as: UTF8.self) : ""
            return head.split(whereSeparator: \.isNewline).first.map(String.init) ?? ""
        }
    }

    func reply(status: String, body: String) async {
        let connection = client.withLock { held -> Int32 in
            let old = held
            held = -1
            return old
        }
        guard connection >= 0 else { return }
        let head =
            "HTTP/1.1 \(status)\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: \(body.utf8.count)\r\n"
            + "Connection: close\r\n\r\n"
        let bytes = Array((head + body).utf8)
        await onBackground {
            // Best effort: the browser may have gone away.
            _ = bytes.withUnsafeBytes { write(connection, $0.baseAddress, $0.count) }
            Darwin.close(connection)
        }
    }

    func close() {
        let sockets = [listener, client].map { box in
            box.withLock { held -> Int32 in
                let old = held
                held = -1
                return old
            }
        }
        for socket in sockets where socket >= 0 {
            Darwin.close(socket)
        }
    }
}

import Darwin
import FlickCore
import Foundation

/// Reads listeners with `lsof`, processes with `ps`, and ends one with `SIGTERM`.
struct MacProcesses: PortsOS {
    private static let maxCommandLines = 50

    /// A tool did not start or failed. Never shown: the feature turns every read error into one message.
    private struct ToolFailed: Error {}

    func byPort(_ port: Int?) async throws -> [ProcRow] {
        let tcpFilter = port.map { "-iTCP:\($0)" } ?? "-iTCP"
        let udpFilter = port.map { "-iUDP:\($0)" } ?? "-iUDP"
        // lsof exits 1 when nothing matches, so only a tool that did not start is an error.
        guard let tcp = await Subprocess.run("/usr/sbin/lsof", ["-nP", tcpFilter, "-sTCP:LISTEN", "-F", "pfnT"]),
            let udp = await Subprocess.run("/usr/sbin/lsof", ["-nP", udpFilter, "-F", "pfn"])
        else { throw ToolFailed() }
        var conns = ProcParsers.lsof(tcp.output, proto: "TCP")
        for (pid, lines) in ProcParsers.lsof(udp.output, proto: "UDP") {
            conns[pid, default: []] += lines
        }
        let table = try await processTable()
        let rows = ProcParsers.rows(conns: conns, ps: table, nameFilter: nil)
        return await withCommandLines(rows.sorted { $0.pid < $1.pid })
    }

    func byName(_ needle: String) async throws -> [ProcRow] {
        let table = try await processTable()
        let rows = ProcParsers.rows(conns: [:], ps: table, nameFilter: needle)
        return await withCommandLines(rows.sorted { ($0.memBytes, $1.pid) > ($1.memBytes, $0.pid) })
    }

    func kill(_ pid: Int) async throws {
        // 0 and 1 are the process group and launchd; negative numbers address groups or everything.
        guard pid > 1, let target = pid_t(exactly: pid) else { throw KillError.failed("bad pid") }
        if Darwin.kill(target, SIGTERM) != 0 {
            throw errno == EPERM ? KillError.denied : KillError.failed("kill failed")
        }
    }

    private func processTable() async throws -> [ProcParsers.PsRow] {
        guard let result = await Subprocess.run("/bin/ps", ["-axww", "-o", "pid=,rss=,etime=,comm="]),
            result.status == 0
        else { throw ToolFailed() }
        return ProcParsers.ps(result.output)
    }

    /// Fills in the command line of the first rows only, so a broad name match stays cheap.
    private func withCommandLines(_ rows: [ProcRow]) async -> [ProcRow] {
        let head = Array(rows.prefix(MacProcesses.maxCommandLines))
        guard !head.isEmpty else { return [] }
        let list = head.map { String($0.pid) }.joined(separator: ",")
        let lines = await Subprocess.run("/bin/ps", ["-ww", "-o", "pid=,args=", "-p", list]).map {
            ProcParsers.args($0.output)
        }
        return head.map { row in
            var filled = row
            filled.cmd = lines?[row.pid] ?? ""
            return filled
        }
    }
}

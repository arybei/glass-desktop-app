import Foundation
import Network

/// What the pairing code holds: glassdesktop://pair?h=192.168.1.5&p=47830&k=...
struct Pairing: Codable, Equatable {
    var hosts: [String]
    var port: UInt16
    var key: Data

    init?(_ url: URL) {
        guard url.scheme?.lowercased() == "glassdesktop", url.host == "pair", let q = URLComponents(url: url, resolvingAgainstBaseURL: false)?.queryItems else { return nil }
        func value(_ n: String) -> String { q.first { $0.name == n }?.value ?? "" }
        var k = value("k").replacingOccurrences(of: "-", with: "+").replacingOccurrences(of: "_", with: "/")
        while k.count % 4 != 0 { k += "=" }
        let h = value("h").split(separator: ",").map(String.init)
        guard let p = UInt16(value("p")), p > 0, let d = Data(base64Encoded: k), d.count == 32, !h.isEmpty else { return nil }
        hosts = h; port = p; key = d
    }
}

enum LinkError: LocalizedError {
    case unreachable, wrongKey, refused(String)
    var errorDescription: String? {
        switch self {
        case .unreachable: return "The PC can't be reached"
        case .wrongKey: return "This phone is no longer paired"
        case .refused(let why): return why
        }
    }
}

/// One connection to the PC. Requests go out one after the other, each gets one answer.
actor Link {
    private let pairing: Pairing
    private var connection: NWConnection?
    private var wire: Wire?
    private var count = 0
    private var last: String?
    private var busy = false
    private var queue: [CheckedContinuation<Void, Never>] = []

    init(_ pairing: Pairing) { self.pairing = pairing }

    func close() { connection?.cancel(); connection = nil; wire = nil }

    @discardableResult
    func ask(_ head: [String: Any], body: Data = Data()) async throws -> WireMessage {
        if busy { await withCheckedContinuation { queue.append($0) } } else { busy = true }
        defer { if queue.isEmpty { busy = false } else { queue.removeFirst().resume() } }
        let fresh = connection == nil
        do { return try await exchange(head, body) } catch LinkError.unreachable where !fresh {
            // The PC closes a connection that was quiet for a while.
            return try await exchange(head, body)
        }
    }
    private func exchange(_ head: [String: Any], _ body: Data) async throws -> WireMessage {
        do {
            if connection == nil { try await connect() }
            guard let c = connection, let w = wire else { throw LinkError.unreachable }
            let n = count
            count += 1
            let sealed = try w.seal(WireMessage(head: head, body: body).pack(), fromPhone: true, count: n)
            try await send(c, Wire.size(sealed.count) + sealed)
            let first: Data
            // A PC with another key hangs up without a word.
            do { first = try await take(c, 4) } catch { throw n == 0 ? LinkError.wrongKey : LinkError.unreachable }
            let length = Wire.size(first)
            guard length >= 65, length <= Wire.most else { throw LinkError.unreachable }
            let reply = try WireMessage.unpack(w.open(try await take(c, length), fromPhone: false, count: n))
            guard reply.head["ok"] as? Bool == true else { throw LinkError.refused(reply.head["why"] as? String ?? "That didn't work") }
            return reply
        } catch let e as LinkError {
            if case .refused = e {} else { close() }
            throw e
        } catch { close(); throw LinkError.unreachable }
    }
    private func connect() async throws {
        let hosts = [last].compactMap { $0 } + pairing.hosts.filter { $0 != last }
        for h in hosts {
            let options = NWProtocolTCP.Options()
            options.noDelay = true
            options.connectionTimeout = 4
            let c = NWConnection(host: NWEndpoint.Host(h), port: NWEndpoint.Port(rawValue: pairing.port)!, using: NWParameters(tls: nil, tcp: options))
            do {
                try await start(c)
                wire = Wire(key: pairing.key, hello: try await take(c, Wire.helloLength))
                connection = c; count = 0; last = h
                return
            } catch { c.cancel() }
        }
        throw LinkError.unreachable
    }
    private func start(_ c: NWConnection) async throws {
        let once = Once()
        try await withCheckedThrowingContinuation { (k: CheckedContinuation<Void, Error>) in
            c.stateUpdateHandler = { s in
                switch s {
                case .ready: once.run { k.resume() }
                case .failed, .cancelled: once.run { k.resume(throwing: LinkError.unreachable) }
                default: break
                }
            }
            c.start(queue: .global())
            // Waiting for the permission to use the home network counts too, so give it a while.
            DispatchQueue.global().asyncAfter(deadline: .now() + 8) { once.run { k.resume(throwing: LinkError.unreachable) } }
        }
    }
    private func send(_ c: NWConnection, _ d: Data) async throws {
        try await withCheckedThrowingContinuation { (k: CheckedContinuation<Void, Error>) in
            c.send(content: d, completion: .contentProcessed { e in if let e { k.resume(throwing: e) } else { k.resume() } })
        }
    }
    private func take(_ c: NWConnection, _ n: Int) async throws -> Data {
        let once = Once()
        return try await withCheckedThrowingContinuation { (k: CheckedContinuation<Data, Error>) in
            c.receive(minimumIncompleteLength: n, maximumLength: n) { d, _, _, _ in
                once.run { if let d, d.count == n { k.resume(returning: d) } else { k.resume(throwing: LinkError.unreachable) } }
            }
            DispatchQueue.global().asyncAfter(deadline: .now() + 20) { once.run { k.resume(throwing: LinkError.unreachable); c.cancel() } }
        }
    }

    /// Sends a file in pieces and tells how far it is.
    func put(_ file: URL, name: String, progress: @Sendable (Double) -> Void) async throws {
        let handle = try FileHandle(forReadingFrom: file)
        defer { try? handle.close() }
        let size = Int(try handle.seekToEnd())
        try handle.seek(toOffset: 0)
        let id = UUID().uuidString.replacingOccurrences(of: "-", with: "")
        var at = 0
        repeat {
            try Task.checkCancellation()
            let piece = try handle.read(upToCount: 512 << 10) ?? Data()
            if piece.isEmpty && at < size { throw LinkError.refused("The file could not be read") }
            try await ask(["op": "put", "id": id, "name": name, "size": size, "at": at], body: piece)
            at += piece.count
            progress(size == 0 ? 1 : Double(at) / Double(size))
        } while at < size
    }
    /// Fetches a file into the given place.
    func get(_ id: String, size: Int, to file: URL, progress: @Sendable (Double) -> Void) async throws {
        FileManager.default.createFile(atPath: file.path, contents: nil)
        let handle = try FileHandle(forWritingTo: file)
        defer { try? handle.close() }
        var at = 0
        while at < size {
            let r = try await ask(["op": "get", "id": id, "at": at])
            guard !r.body.isEmpty else { throw LinkError.refused("The file changed on the PC") }
            try handle.write(contentsOf: r.body)
            at += r.body.count
            progress(Double(at) / Double(size))
        }
    }
}

private final class Once: @unchecked Sendable {
    private let lock = NSLock()
    private var done = false
    func run(_ f: () -> Void) { lock.lock(); let first = !done; done = true; lock.unlock(); if first { f() } }
}

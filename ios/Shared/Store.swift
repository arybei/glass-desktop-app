import CryptoKit
import Foundation
import Network
import Security

/// The pairing is kept in the keychain of this phone. The app and the part that sends the screen each have a keychain of their own.
enum Store {
    private static let place: [CFString: Any] = [kSecClass: kSecClassGenericPassword, kSecAttrService: "glassdesktop", kSecAttrAccount: "pairing"]
    static func load() -> Pairing? {
        var q = place, out: CFTypeRef?
        q[kSecReturnData] = true
        guard SecItemCopyMatching(q as CFDictionary, &out) == errSecSuccess, let d = out as? Data else { return nil }
        return try? JSONDecoder().decode(Pairing.self, from: d)
    }
    static func save(_ p: Pairing) {
        clear()
        guard let d = try? JSONEncoder().encode(p) else { return }
        var q = place
        q[kSecValueData] = d
        q[kSecAttrAccessible] = kSecAttrAccessibleAfterFirstUnlockThisDeviceOnly
        SecItemAdd(q as CFDictionary, nil)
    }
    static func clear() { SecItemDelete(place as CFDictionary) }
}

extension Pairing {
    /// A key that can show the screen on the PC and nothing else.
    var forScreen: Pairing {
        var p = self
        p.key = Data(HMAC<SHA256>.authenticationCode(for: Data("glass desktop screen".utf8), using: SymmetricKey(data: key)))
        return p
    }
}

/// How the part that sends the screen learns where the PC is: it asks the open app, on this phone only. It only ever gets the key for the screen.
enum Hand {
    struct Offer: Codable { var pairing: Pairing, onlySound: Bool }
    /// Which of the two buttons in the app was tapped last.
    static var onlySound = false
    static let port: UInt16 = 47831
    static func give(_ p: Pairing, port: UInt16 = port) -> NWListener? {
        let how = NWParameters.tcp
        how.requiredLocalEndpoint = .hostPort(host: "127.0.0.1", port: NWEndpoint.Port(rawValue: port)!)
        how.allowLocalEndpointReuse = true
        guard let l = try? NWListener(using: how) else { return nil }
        l.newConnectionHandler = { c in
            guard let d = try? JSONEncoder().encode(Offer(pairing: p.forScreen, onlySound: onlySound)) else { return c.cancel() }
            c.start(queue: .global())
            c.send(content: d, contentContext: .finalMessage, isComplete: true, completion: .contentProcessed { _ in DispatchQueue.global().asyncAfter(deadline: .now() + 1) { c.cancel() } })
        }
        l.start(queue: .global())
        return l
    }
    static func take(port: UInt16 = port) async -> Offer? {
        let c = NWConnection(host: "127.0.0.1", port: NWEndpoint.Port(rawValue: port)!, using: .tcp)
        defer { c.cancel() }
        let once = Once()
        let d: Data? = await withCheckedContinuation { k in
            c.stateUpdateHandler = { s in
                switch s {
                case .ready: read(c, Data()) { d in once.run { k.resume(returning: d) } }
                case .failed, .waiting: once.run { k.resume(returning: nil) }
                default: break
                }
            }
            c.start(queue: .global())
            DispatchQueue.global().asyncAfter(deadline: .now() + 2) { once.run { k.resume(returning: nil) } }
        }
        return d.flatMap { try? JSONDecoder().decode(Offer.self, from: $0) }
    }
    private static func read(_ c: NWConnection, _ had: Data, _ done: @escaping (Data?) -> Void) {
        c.receive(minimumIncompleteLength: 1, maximumLength: 4096) { d, _, end, e in
            let all = had + (d ?? Data())
            if end { done(all) } else if e != nil || all.count > 8192 { done(nil) } else { read(c, all, done) }
        }
    }
}

// Runs on the Mac: swiftc ios/Sources/Wire.swift ios/Sources/Link.swift ios/Tests/main.swift. Checks the messages against ones the PC made, then talks to a small stand-in for the PC.
import AppKit
import CoreImage
import Foundation
import Network

var bad = 0
func check(_ ok: Bool, _ what: String) { print(ok ? "ok    \(what)" : "FAIL  \(what)"); if !ok { bad += 1 } }
let folder = URL(fileURLWithPath: CommandLine.arguments[1])

struct Vector: Decodable { let key, hello, iv, plain, phone, pc, link: String; let count: Int }
func b(_ s: String) -> Data { Data(base64Encoded: s)! }
let v = try JSONDecoder().decode(Vector.self, from: Data(contentsOf: folder.appendingPathComponent("vector.json")))
let w = Wire(key: b(v.key), hello: b(v.hello))
check(try w.seal(b(v.plain), fromPhone: true, count: v.count, iv: b(v.iv)) == b(v.phone), "phone message is the same as the PC makes it")
check(try w.open(b(v.pc), fromPhone: false, count: v.count) == b(v.plain), "PC message opens")
check((try? w.open(b(v.pc), fromPhone: false, count: v.count + 1)) == nil, "wrong place is refused")
check((try? w.open(b(v.phone), fromPhone: false, count: v.count)) == nil, "wrong direction is refused")
var changed = b(v.pc); changed[20] ^= 1
check((try? w.open(changed, fromPhone: false, count: v.count)) == nil, "changed message is refused")
let m = try WireMessage.unpack(b(v.plain))
check(m.head["name"] as? String == "Grüße 📷" && m.head["at"] as? Int == 5_000_000_000 && m.body == Data([0, 1, 255]), "values and bytes arrive")
let paired = Pairing(URL(string: v.link)!)
check(paired?.key == b(v.key) && paired?.hosts.count == 2 && paired?.port == 47830, "pairing link")
check(Pairing(URL(string: "glassdesktop://pair?h=1.2.3.4&p=1&k=abc")!) == nil, "broken pairing link is refused")
let picture = CIImage(contentsOf: folder.appendingPathComponent("code.png"))!
let found = CIDetector(ofType: CIDetectorTypeQRCode, context: nil, options: [CIDetectorAccuracy: CIDetectorAccuracyHigh])!.features(in: picture).compactMap { ($0 as? CIQRCodeFeature)?.messageString }
check(found == [v.link], "the code on the PC can be scanned")

/// Answers like the PC does; keeps what was put.
final class StandIn: @unchecked Sendable {
    let key: Data, listener: NWListener, file: Data
    var stored = Data(), hangUpAfter = Int.max
    init(key: Data, file: Data) throws { self.key = key; self.file = file; listener = try NWListener(using: .tcp) }
    func start() async -> UInt16 {
        listener.newConnectionHandler = { c in c.start(queue: .global()); let hello = Data((0..<16).map { _ in UInt8.random(in: 0...255) }); c.send(content: hello, completion: .contentProcessed { _ in }); self.serve(c, Wire(key: self.key, hello: hello), 0) }
        await withCheckedContinuation { k in listener.stateUpdateHandler = { if case .ready = $0 { k.resume() } }; listener.start(queue: .global()) }
        return listener.port!.rawValue
    }
    func serve(_ c: NWConnection, _ w: Wire, _ n: Int) {
        if n >= hangUpAfter { hangUpAfter = .max; c.cancel(); return }
        c.receive(minimumIncompleteLength: 4, maximumLength: 4) { d, _, _, _ in
            guard let d, d.count == 4 else { return c.cancel() }
            let size = Wire.size(d)
            c.receive(minimumIncompleteLength: size, maximumLength: size) { d, _, _, _ in
                guard let d, let p = try? w.open(d, fromPhone: true, count: n), let q = try? WireMessage.unpack(p) else { return c.cancel() }
                var r = WireMessage(head: ["ok": true])
                switch q.head["op"] as? String {
                case "put": if q.head["at"] as? Int == self.stored.count { self.stored += q.body } else { r.head = ["ok": false, "why": "order"] }
                case "get": let at = q.head["at"] as? Int ?? 0; r.body = self.file.subdata(in: at..<min(self.file.count, at + (512 << 10)))
                case "no": r.head = ["ok": false, "why": "Not possible"]
                default: r.head["pc"] = "PC"
                }
                let s = try! w.seal(r.pack(), fromPhone: false, count: n)
                c.send(content: Wire.size(s.count) + s, completion: .contentProcessed { _ in self.serve(c, w, n + 1) })
            }
        }
    }
}
let big = Data((0..<1_700_000).map { UInt8(truncatingIfNeeded: $0 &* 31 >> 3) })
let pc = try StandIn(key: b(v.key), file: big)
let port = await pc.start()
func pairing(_ key: Data, _ port: UInt16) -> Pairing { Pairing(URL(string: "glassdesktop://pair?h=127.0.0.1&p=\(port)&k=" + key.base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: ""))!)! }
let link = Link(pairing(b(v.key), port))
do {
    let r = try await link.ask(["op": "hello"])
    check(r.head["pc"] as? String == "PC", "hello is answered")
    async let one = link.ask(["op": "hello"]), two = link.ask(["op": "hello"]), three = link.ask(["op": "hello"])
    _ = try await (one, two, three)
    check(true, "three at once wait for each other")
    let source = FileManager.default.temporaryDirectory.appendingPathComponent("big.bin"), target = FileManager.default.temporaryDirectory.appendingPathComponent("back.bin")
    try big.write(to: source)
    try await link.put(source, name: "big.bin") { _ in }
    check(pc.stored == big, "file goes out in pieces")
    try await link.get("x", size: big.count, to: target) { _ in }
    check(try Data(contentsOf: target) == big, "file comes back in pieces")
    do { try await link.ask(["op": "no"]); check(false, "refusal") } catch { check(error.localizedDescription == "Not possible", "refusal is told") }
    await link.close()
    pc.hangUpAfter = 1
    try await link.ask(["op": "hello"])
    try await Task.sleep(nanoseconds: 300_000_000)
    let again = try await link.ask(["op": "hello"])
    check(again.head["pc"] != nil, "a connection that was closed is made again")
} catch { check(false, "link: \(error)") }
do { try await Link(pairing(Data(repeating: 7, count: 32), port)).ask(["op": "hello"]); check(false, "wrong key") } catch LinkError.wrongKey { check(true, "wrong key is told apart") } catch { check(false, "wrong key: \(error)") }
do { try await Link(pairing(b(v.key), 1)).ask(["op": "hello"]); check(false, "no PC") } catch LinkError.unreachable { check(true, "no PC is told") } catch { check(false, "no PC: \(error)") }
print(bad == 0 ? "all passed" : "\(bad) failed")
exit(Int32(bad))

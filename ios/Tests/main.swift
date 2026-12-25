// Runs on the Mac: swiftc ios/Shared/*.swift ios/Tests/main.swift. Checks the messages against ones the PC made, then talks to a small stand-in for the PC.
import AppKit
import AudioToolbox
import CoreImage
import CoreMedia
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
    var beats: [[String: Any]] = [], stored = Data(), hangUpAfter = Int.max, screen: [(Bool, Int, Int, Data)] = [], ended = false, sound = Data(), soundHead: [String: Any] = [:], askKeyAt = -1, refuseAt = Int.max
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
                case "sound": self.sound += q.body; self.soundHead = q.head
                case "screen":
                    if q.head["end"] as? Bool == true { self.ended = true; break }
                    if self.screen.count >= self.refuseAt { r.head = ["ok": false, "why": "The window on the PC was closed"]; break }
                    self.beats.append(q.head)
                    if !q.body.isEmpty { self.screen.append((q.head["key"] as? Bool ?? false, q.head["w"] as? Int ?? 0, q.head["h"] as? Int ?? 0, q.body)); r.head["key"] = self.screen.count == self.askKeyAt }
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

// ---- the screen, with pictures of a small app that moves
import CoreVideo
func frame(_ w: Int, _ h: Int, _ n: Int) -> CVPixelBuffer {
    var b: CVPixelBuffer?
    CVPixelBufferCreate(nil, w, h, kCVPixelFormatType_32BGRA, [kCVPixelBufferIOSurfacePropertiesKey: [:] as CFDictionary] as CFDictionary, &b)
    CVPixelBufferLockBaseAddress(b!, []); defer { CVPixelBufferUnlockBaseAddress(b!, []) }
    let g = CGContext(data: CVPixelBufferGetBaseAddress(b!), width: w, height: h, bitsPerComponent: 8, bytesPerRow: CVPixelBufferGetBytesPerRow(b!), space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.noneSkipFirst.rawValue | CGBitmapInfo.byteOrder32Little.rawValue)!
    func box(_ x: Double, _ y: Double, _ bw: Double, _ bh: Double, _ r: Double, _ gr: Double, _ bl: Double) { g.setFillColor(CGColor(srgbRed: r, green: gr, blue: bl, alpha: 1)); g.fill(CGRect(x: x * Double(w), y: Double(h) - (y + bh) * Double(h), width: bw * Double(w), height: bh * Double(h))) }
    box(0, 0, 1, 1, 0.94, 0.95, 0.96); box(0, 0, 1, 0.12, 0.8, 0.1, 0.1)
    for i in 0..<8 { box(0.05, 0.2 + Double(i) * 0.09, 0.9, 0.07, 1, 1, 1); box(0.08, 0.215 + Double(i) * 0.09, 0.09, 0.04, 0.1, 0.55, Double(i) / 8); box(0.2, 0.225 + Double(i) * 0.09, 0.3 + Double(i % 3) * 0.1, 0.015, 0.3, 0.3, 0.33) }
    box(Double(n) / 60, 0.94, 0.1, 0.04, 0.1, 0.2, 0.8)
    return b!
}
check(ScreenSender.fit(1179, 2556) == (736, 1600) && ScreenSender.fit(640, 480) == (640, 480), "size of the picture")
do {
    let show = try StandIn(key: pairing(b(v.key), 1).forScreen.key, file: Data()); show.askKeyAt = 20
    let at = await show.start()
    guard let hand = Hand.give(pairing(b(v.key), at), port: 47991) else { check(false, "hand"); exit(1) }
    try await Task.sleep(nanoseconds: 300_000_000)
    let first1 = await Hand.take(port: 47991), got = first1?.pairing
    Hand.onlySound = true
    let second1 = await Hand.take(port: 47991)
    check(first1?.onlySound == false && second1?.onlySound == true, "the tapped button is handed on")
    check(got?.key == show.key && got?.port == at, "the screen part gets its own key from the app")
    hand.cancel()
    check(await Hand.take(port: 47992) == nil, "no app open: no pairing")
    var why: Error?
    /// A tone as iOS delivers it: 44.1 kHz, two channels, high byte first.
    func tone(_ from: Int, _ frames: Int) -> CMSampleBuffer {
        var d = AudioStreamBasicDescription(mSampleRate: 44100, mFormatID: kAudioFormatLinearPCM, mFormatFlags: kAudioFormatFlagIsSignedInteger | kAudioFormatFlagIsPacked | kAudioFormatFlagIsBigEndian, mBytesPerPacket: 4, mFramesPerPacket: 1, mBytesPerFrame: 4, mChannelsPerFrame: 2, mBitsPerChannel: 16, mReserved: 0)
        var f: CMAudioFormatDescription?, b: CMBlockBuffer?, s: CMSampleBuffer?
        CMAudioFormatDescriptionCreate(allocator: nil, asbd: &d, layoutSize: 0, layout: nil, magicCookieSize: 0, magicCookie: nil, extensions: nil, formatDescriptionOut: &f)
        var raw = Data(); for i in from..<from + frames { let v = level(i); for x in [v, -v] { raw += [UInt8(truncatingIfNeeded: x >> 8), UInt8(truncatingIfNeeded: x)] } }
        CMBlockBufferCreateWithMemoryBlock(allocator: nil, memoryBlock: nil, blockLength: raw.count, blockAllocator: nil, customBlockSource: nil, offsetToData: 0, dataLength: raw.count, flags: kCMBlockBufferAssureMemoryNowFlag, blockBufferOut: &b)
        _ = raw.withUnsafeBytes { CMBlockBufferReplaceDataBytes(with: $0.baseAddress!, blockBuffer: b!, offsetIntoDestination: 0, dataLength: raw.count) }
        CMAudioSampleBufferCreateReadyWithPacketDescriptions(allocator: nil, dataBuffer: b!, formatDescription: f!, sampleCount: frames, presentationTimeStamp: CMTime(value: Int64(from), timescale: 44100), packetDescriptions: nil, sampleBufferOut: &s)
        return s!
    }
    func level(_ i: Int) -> Int { Int(sin(Double(i) * 2 * .pi * 440 / 44100) * 9000) + 1 }
    let s = ScreenSender(Link(got!), sound: Link(got!)) { why = $0 }
    for n in 0..<50 { s.show(frame(1179, 2556, n), turn: 1); s.hear(tone(n * 1764, 1764)); try await Task.sleep(nanoseconds: 40_000_000) }
    try await Task.sleep(nanoseconds: 500_000_000)
    print("note  \(show.screen.count) pictures in 2 s, \(show.screen.reduce(0) { $0 + $1.3.count } >> 10) KB, first \(show.screen.first?.3.count ?? 0)")
    check(show.screen.count >= 20 && show.screen.first?.0 == true && show.screen.allSatisfy { $0.1 == 736 && $0.2 == 1600 }, "pictures arrive, the first one whole")
    check(show.screen.dropFirst(1).prefix(19).allSatisfy { !$0.0 } && show.screen.dropFirst(20).prefix(3).contains { $0.0 }, "a whole picture when the PC asks for one")
    let first = (0..<100).map { i in Int(Int16(bitPattern: UInt16(show.sound[i * 4]) | UInt16(show.sound[i * 4 + 1]) << 8)) }
    print("note  \(show.sound.count) bytes of sound")
    check(show.sound.count == 50 * 1764 * 4 && (0..<100).allSatisfy { abs(first[$0] - level($0)) <= 1 }, "all the sound arrives, low byte first")
    check(show.soundHead["rate"] as? Int == 44100 && show.soundHead["channels"] as? Int == 2, "kind of sound")
    s.end(); check(show.ended && why == nil, "the end is told")
    let hears = try StandIn(key: show.key, file: Data())
    var there = got!; there.port = await hears.start()
    let only = ScreenSender(Link(there), sound: Link(there), onlySound: true) { why = $0 }
    for n in 0..<20 { only.show(frame(640, 1280, n), turn: 1); only.hear(tone(n * 1764, 1764)); try await Task.sleep(nanoseconds: 40_000_000) }
    try await Task.sleep(nanoseconds: 300_000_000)
    check(hears.screen.isEmpty && !hears.beats.isEmpty && hears.beats.allSatisfy { $0["sound"] as? Bool == true } && hears.sound.count == 20 * 1764 * 4, "only sound: no picture leaves the phone")
    only.end(); check(hears.ended && why == nil, "only sound ends")
    var tape = Data()
    for p in show.screen { tape += Wire.size(p.3.count) + Data([p.0 ? 1 : 0]) + p.3 }
    try tape.write(to: URL(fileURLWithPath: "/tmp/screen.bin"))
    let shut = try StandIn(key: show.key, file: Data()); shut.refuseAt = 3
    let t = ScreenSender(Link(Pairing(URL(string: "glassdesktop://pair?h=127.0.0.1&p=\(await shut.start())&k=" + show.key.base64EncodedString().replacingOccurrences(of: "+", with: "-").replacingOccurrences(of: "/", with: "_").replacingOccurrences(of: "=", with: ""))!)!)) { why = $0 }
    for n in 0..<12 { t.show(frame(640, 1280, n), turn: 1); try await Task.sleep(nanoseconds: 40_000_000) }
    try await Task.sleep(nanoseconds: 300_000_000)
    check(why?.localizedDescription == "The window on the PC was closed", "closing the window ends it")
} catch { check(false, "screen: \(error)") }
print(bad == 0 ? "all passed" : "\(bad) failed")
exit(Int32(bad))

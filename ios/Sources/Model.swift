import Security
import SwiftUI
import UIKit

struct Incoming: Identifiable, Equatable {
    let id: String, name: String, size: Int, text: String, isFile: Bool
    var file: URL?
    var progress: Double?
}

@MainActor
final class Model: ObservableObject {
    enum State: Equatable { case unpaired, connecting, connected, away(String) }
    @Published var state = State.unpaired
    @Published var pc = ""
    @Published var song = ""
    @Published var artist = ""
    @Published var playing = false
    @Published var volume = -1.0
    @Published var items: [Incoming] = []
    @Published var sending: String?
    @Published var progress = 0.0
    @Published var message: String?
    var dragging = false
    private var link: Link?, files: Link?
    private var loop: Task<Void, Never>?

    init() {
        UIDevice.current.isBatteryMonitoringEnabled = true
        if CommandLine.arguments.contains("-sample") {
            state = .connected; pc = "PC"; song = "Paper boats"; artist = "The Sample Band"; playing = true; volume = 42
            items = [Incoming(id: "1", name: "Notes.pdf", size: 482_000, text: "", isFile: true, file: URL(fileURLWithPath: "/tmp/Notes.pdf")), Incoming(id: "2", name: "Text", size: 0, text: "Meet at the old bridge at 6", isFile: false)]
        } else if let p = Store.load() { Store.save(p); use(p) }
    }
    func pair(_ url: URL) {
        guard let p = Pairing(url) else { message = "This is not a pairing code from Glass Desktop"; return }
        Store.save(p); use(p); start()
    }
    func forget() { stop(); Store.clear(); link = nil; files = nil; items = []; pc = ""; song = ""; state = .unpaired }
    private func use(_ p: Pairing) { stop(); link = Link(p); files = Link(p); state = .connecting }

    func start() {
        // Started by a shortcut before the first unlock, the pairing could not be read yet.
        if link == nil, state == .unpaired, let p = Store.load() { use(p) }
        guard loop == nil, link != nil else { return }
        loop = Task { [weak self] in
            while !Task.isCancelled { await self?.look(); try? await Task.sleep(nanoseconds: 2_000_000_000) }
        }
    }
    func stop() {
        loop?.cancel(); loop = nil
        let a = link
        Task { await a?.close() }
    }
    private func look() async {
        guard let link else { return }
        let d = UIDevice.current
        do {
            let r = try await link.ask(["op": "hello", "name": d.name, "battery": d.batteryLevel < 0 ? -1 : Int((d.batteryLevel * 100).rounded()), "charging": d.batteryState == .charging || d.batteryState == .full])
            state = .connected
            pc = r.head["pc"] as? String ?? "PC"
            song = r.head["song"] as? String ?? ""
            artist = r.head["artist"] as? String ?? ""
            playing = r.head["playing"] as? Bool ?? false
            if !dragging { volume = Double(r.head["volume"] as? Int ?? -1) }
            for o in r.head["out"] as? [[String: Any]] ?? [] {
                guard let id = o["id"] as? String, !items.contains(where: { $0.id == id }) else { continue }
                items.insert(Incoming(id: id, name: o["name"] as? String ?? "File", size: o["size"] as? Int ?? 0, text: o["text"] as? String ?? "", isFile: o["file"] as? Bool ?? false), at: 0)
                await fetch(id)
            }
        } catch { if !Task.isCancelled { state = .away(error.localizedDescription) } }
    }
    private func fetch(_ id: String) async {
        guard let item = items.first(where: { $0.id == id }), let files, let link else { return }
        if item.isFile {
            Task {
                do {
                    let folder = FileManager.default.temporaryDirectory.appendingPathComponent(id, isDirectory: true)
                    try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
                    let to = folder.appendingPathComponent(item.name.replacingOccurrences(of: "/", with: "-"))
                    try await files.get(id, size: item.size, to: to) { p in Task { @MainActor in self.change(id) { $0.progress = p } } }
                    change(id) { $0.file = to; $0.progress = nil }
                    try await files.ask(["op": "done", "id": id])
                } catch { message = error.localizedDescription; items.removeAll { $0.id == id && $0.file == nil } }
            }
        } else { _ = try? await link.ask(["op": "done", "id": id]) }
    }
    private func change(_ id: String, _ f: (inout Incoming) -> Void) { if let i = items.firstIndex(where: { $0.id == id }) { f(&items[i]) } }

    func press(_ key: String, _ value: Int = 0) {
        guard let link else { return }
        Task { do { try await link.ask(["op": "press", "key": key, "value": value]); if key != "volume" { try? await Task.sleep(nanoseconds: 300_000_000); await look() } } catch { message = error.localizedDescription } }
    }
    func send(text: String) async -> Bool {
        guard let link else { return false }
        let t = text.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !t.isEmpty else { return false }
        let isLink = !t.contains(where: \.isWhitespace) && (t.lowercased().hasPrefix("https://") || t.lowercased().hasPrefix("http://"))
        do { try await link.ask(["op": isLink ? "link" : "text", "text": t]); return true } catch { message = error.localizedDescription; return false }
    }
    func send(files urls: [(URL, String)]) async {
        guard let files, sending == nil else { return }
        for (i, u) in urls.enumerated() {
            sending = urls.count == 1 ? u.1 : "\(i + 1) of \(urls.count)"; progress = 0
            do { try await files.put(u.0, name: u.1) { p in Task { @MainActor in self.progress = p } } } catch { message = error.localizedDescription; break }
        }
        sending = nil
    }
}

/// The pairing is kept in the keychain of this phone.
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

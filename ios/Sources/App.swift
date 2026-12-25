import PhotosUI
import ReplayKit
import SwiftUI
import UniformTypeIdentifiers

@main
struct GlassDesktopApp: App {
    @StateObject private var model = Model()
    @Environment(\.scenePhase) private var phase
    var body: some Scene {
        WindowGroup {
            Group { if model.state == .unpaired { PairView() } else { MainView() } }
                .environmentObject(model)
                .tint(Color(red: 0.24, green: 0.55, blue: 0.62))
                .onOpenURL { model.pair($0) }
                .alert(model.message ?? "", isPresented: Binding(get: { model.message != nil }, set: { if !$0 { model.message = nil } })) { Button("OK") {} }
        }
        .onChange(of: phase) { p in if p == .active { model.start() } else if p == .background { model.stop() } }
    }
}

struct PairView: View {
    var body: some View {
        VStack(alignment: .leading, spacing: 20) {
            Image(systemName: "desktopcomputer").font(.system(size: 44, weight: .light)).foregroundStyle(.tint)
            Text("Connect to your PC").font(.title.bold())
            VStack(alignment: .leading, spacing: 14) {
                Text("1. On the PC, open the search with Alt+Space, type iPhone and press Enter.")
                Text("2. Open the Camera on this phone and point it at the code.")
                Text("3. Tap the link, and allow Glass Desktop to find devices in your network.")
            }
            .foregroundStyle(.secondary)
            Text("Phone and PC have to be in the same home network.").font(.footnote).foregroundStyle(.secondary)
        }
        .padding(28)
        .frame(maxWidth: 480, maxHeight: .infinity, alignment: .leading)
    }
}

struct MainView: View {
    @EnvironmentObject private var model: Model
    @State private var text = ""
    @State private var photos: [PhotosPickerItem] = []
    @State private var choosing = false
    @State private var forgetting = false
    @State private var preparing = false
    @FocusState private var typing: Bool

    private var ready: Bool { model.state == .connected }
    private var status: String {
        switch model.state {
        case .connected: return "Connected"
        case .away(let why): return why
        default: return "Connecting"
        }
    }

    var body: some View {
        NavigationStack {
            List {
                Section { Label(status, systemImage: ready ? "checkmark.circle" : "wifi.exclamationmark").foregroundStyle(ready ? .primary : .secondary) } footer: { if case .away = model.state { Text("Check that the PC is on, Glass Desktop is running and both are in the same network.") } }
                Section("Send to the PC") {
                    if let name = model.sending {
                        VStack(alignment: .leading, spacing: 8) { Text("Sending \(name)").lineLimit(1); ProgressView(value: model.progress) }
                    } else if preparing {
                        HStack { Text("Preparing"); Spacer(); ProgressView() }
                    } else {
                        PhotosPicker(selection: $photos, matching: .any(of: [.images, .videos])) { Label("Photos and videos", systemImage: "photo") }
                        Button { choosing = true } label: { Label("Files", systemImage: "doc") }
                    }
                    HStack {
                        TextField("Text or link", text: $text, axis: .vertical).lineLimit(1...5).focused($typing)
                        Button("Send") { let t = text; Task { if await model.send(text: t) { text = ""; typing = false } } }.disabled(text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty).buttonStyle(.borderless)
                    }
                }
                .disabled(!ready)
                if ready {
                    Section {
                        Label("Show my screen", systemImage: "rectangle.on.rectangle").frame(maxWidth: .infinity, alignment: .leading).accessibilityHidden(true).overlay { BroadcastButton(onlySound: false) }
                    } footer: { Text("Everything on this phone is visible on the PC until you stop, notifications too. The sound of your apps plays there as well.") }
                    Section {
                        Label("Play my sound", systemImage: "speaker.wave.2").frame(maxWidth: .infinity, alignment: .leading).accessibilityHidden(true).overlay { BroadcastButton(onlySound: true) }
                    } footer: { Text("The sound of your apps on the PC, without Bluetooth. iOS calls it a screen broadcast, but no picture leaves this phone.") }
                }
                if ready { Section("Playing on the PC") { player } }
                if !model.items.isEmpty { Section("From the PC") { ForEach(model.items) { ItemRow(item: $0) }.onDelete { model.items.remove(atOffsets: $0) } } }
            }
            .navigationTitle(model.pc.isEmpty ? "Your PC" : model.pc)
            .toolbar { Menu { Button("Forget this PC", role: .destructive) { forgetting = true } } label: { Image(systemName: "ellipsis.circle") }.accessibilityLabel("More") }
            .confirmationDialog("Forget this PC?", isPresented: $forgetting, titleVisibility: .visible) { Button("Forget", role: .destructive) { model.forget() } } message: { Text("To connect again you scan the code on the PC.") }
            .fileImporter(isPresented: $choosing, allowedContentTypes: [.item], allowsMultipleSelection: true) { r in if case .success(let urls) = r { Task { await send(urls) } } }
            .onChange(of: photos) { p in guard !p.isEmpty else { return }; photos = []; Task { await send(p) } }
        }
    }
    @ViewBuilder private var player: some View {
        VStack(alignment: .leading, spacing: 2) {
            Text(model.song.isEmpty ? "Nothing is playing" : model.song).lineLimit(1)
            if !model.artist.isEmpty { Text(model.artist).font(.subheadline).foregroundStyle(.secondary).lineLimit(1) }
        }
        HStack {
            Spacer()
            control("backward.fill", "Previous", "previous"); Spacer()
            control(model.playing ? "pause.fill" : "play.fill", model.playing ? "Pause" : "Play", "play"); Spacer()
            control("forward.fill", "Next", "next")
            Spacer()
        }
        .disabled(model.song.isEmpty)
        if model.volume >= 0 {
            HStack(spacing: 12) {
                Image(systemName: "speaker.fill").foregroundStyle(.secondary)
                Slider(value: $model.volume, in: 0...100) { Text("Volume") } onEditingChanged: { on in model.dragging = on; if !on { model.press("volume", Int(model.volume)) } }
                Text("\(Int(model.volume))").monospacedDigit().foregroundStyle(.secondary).frame(width: 32, alignment: .trailing)
            }
        }
    }
    private func control(_ icon: String, _ name: String, _ key: String) -> some View {
        Button { model.press(key) } label: { Image(systemName: icon).font(.title2).frame(width: 56, height: 44) }.buttonStyle(.borderless).accessibilityLabel(name)
    }
    private func send(_ urls: [URL]) async {
        let open = urls.map { ($0, $0.startAccessingSecurityScopedResource()) }
        await model.send(files: urls.map { ($0, $0.lastPathComponent) })
        for (u, on) in open where on { u.stopAccessingSecurityScopedResource() }
    }
    private func send(_ picked: [PhotosPickerItem]) async {
        preparing = true
        var ready: [(URL, String)] = []
        for p in picked { if let f = try? await p.loadTransferable(type: Picked.self) { ready.append((f.file, f.file.lastPathComponent)) } }
        preparing = false
        if ready.count < picked.count { model.message = "\(picked.count - ready.count) of the photos could not be read" }
        await model.send(files: ready)
        for r in ready { try? FileManager.default.removeItem(at: r.0.deletingLastPathComponent()) }
    }
}

/// Apple's own button for sharing the screen, invisible on top of our row: iOS starts it only from there.
struct BroadcastButton: UIViewRepresentable {
    let onlySound: Bool
    func makeUIView(context: Context) -> RPSystemBroadcastPickerView {
        let v = Whole()
        v.onlySound = onlySound
        v.showsMicrophoneButton = false
        // The installer changes the name of the app and its parts, so look it up.
        if let parts = Bundle.main.builtInPlugInsURL, let part = Bundle(url: parts.appendingPathComponent("Broadcast.appex")) { v.preferredExtension = part.bundleIdentifier }
        return v
    }
    func updateUIView(_ v: RPSystemBroadcastPickerView, context: Context) {}
    final class Whole: RPSystemBroadcastPickerView {
        var onlySound = false
        @objc private func chosen() { Hand.onlySound = onlySound }
        override func layoutSubviews() {
            super.layoutSubviews()
            for case let b as UIButton in subviews { b.frame = bounds; b.setImage(nil, for: .normal); b.tintColor = .clear; b.accessibilityLabel = onlySound ? "Play my sound on the PC" : "Show my screen on the PC"; b.addTarget(self, action: #selector(chosen), for: [.touchDown, .touchUpInside]) }
        }
    }
}

/// A photo or video as the file it is, with its own name.
struct Picked: Transferable {
    let file: URL
    static var transferRepresentation: some TransferRepresentation {
        FileRepresentation(importedContentType: .movie) { try Picked(copying: $0.file) }
        FileRepresentation(importedContentType: .image) { try Picked(copying: $0.file) }
    }
    init(copying from: URL) throws {
        let folder = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        file = folder.appendingPathComponent(from.lastPathComponent)
        try FileManager.default.copyItem(at: from, to: file)
    }
}

struct ItemRow: View {
    let item: Incoming
    var body: some View {
        HStack {
            VStack(alignment: .leading, spacing: 4) {
                Text(item.isFile ? item.name : item.text).lineLimit(item.isFile ? 1 : 4)
                if let p = item.progress { ProgressView(value: p) } else if item.isFile { Text(ByteCountFormatter.string(fromByteCount: Int64(item.size), countStyle: .file)).font(.footnote).foregroundStyle(.secondary) }
            }
            Spacer()
            if let f = item.file { ShareLink(item: f) { Image(systemName: "square.and.arrow.up") }.labelStyle(.iconOnly).buttonStyle(.borderless).accessibilityLabel("Save or share \(item.name)") }
            if !item.isFile { Button { UIPasteboard.general.string = item.text } label: { Image(systemName: "doc.on.doc") }.buttonStyle(.borderless).accessibilityLabel("Copy") }
        }
    }
}

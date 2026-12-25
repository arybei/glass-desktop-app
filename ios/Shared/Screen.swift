import CoreMedia
import Foundation
import VideoToolbox

/// Compresses the pictures of the screen and sends them to the PC, one after the other. While one is on its way, newer ones replace each other,
/// so a slow network makes the picture less smooth but never late.
final class ScreenSender: @unchecked Sendable {
    static let longest = 1600, apart = 1.0 / 31
    private let queue = DispatchQueue(label: "screen"), link: Link, sound: SoundSender?, onlySound: Bool, failed: (Error) -> Void
    private let id: String
    private var session: VTCompressionSession?, transfer: VTPixelTransferSession?, pool: CVPixelBufferPool?
    private var from = (0, 0), size = (0, 0)
    private var busy = false, over = false, needKey = true, planned = false
    private var waiting: (CVPixelBuffer, Int)?
    private var last = 0.0, trouble = 0, count: Int64 = 0
    private var beat: DispatchSourceTimer?

    /// onlySound: no picture is compressed or sent, the PC only hears.
    init(_ link: Link, sound: Link? = nil, onlySound: Bool = false, failed: @escaping (Error) -> Void) {
        let name = UUID().uuidString
        id = name; self.onlySound = onlySound; self.link = link; self.failed = failed; self.sound = sound.map { SoundSender($0, id: name) }
        let t = DispatchSource.makeTimerSource(queue: queue)
        t.schedule(deadline: .now(), repeating: 3)
        // A screen where nothing moves may send nothing; the PC still wants to know that we are here.
        t.setEventHandler { [weak self] in guard let self, !self.busy, !self.over, self.now - self.last > 2.5 else { return }; self.post(Data(), key: false, turn: 0) }
        t.resume(); beat = t
    }
    private var now: Double { ProcessInfo.processInfo.systemUptime }

    /// turn: how the picture has to be turned, as in CGImagePropertyOrientation.
    func show(_ b: CVPixelBuffer, turn: Int) { if onlySound { return }; queue.async { guard !self.over else { return }; self.waiting = (b, turn); self.next() } }
    /// What the apps play. It never ends the sharing when it fails.
    func hear(_ s: CMSampleBuffer) { sound?.hear(s) }
    /// Tells the PC that it is over, and waits a moment for that.
    func end() {
        let done = DispatchSemaphore(value: 0)
        queue.async {
            if self.over { done.signal(); return }
            self.stop()
            Task { _ = try? await self.link.ask(["op": "screen", "id": self.id, "end": true]); await self.link.close(); done.signal() }
        }
        _ = done.wait(timeout: .now() + 1.5)
    }
    private func stop() { over = true; waiting = nil; sound?.end(); beat?.cancel(); beat = nil; drop() }
    private func drop() { if let s = session { VTCompressionSessionInvalidate(s) }; session = nil }

    private func next() {
        guard !busy, !over, waiting != nil else { return }
        let left = Self.apart - (now - last)
        if left > 0.002 {
            if !planned { planned = true; queue.asyncAfter(deadline: .now() + left) { self.planned = false; self.next() } }
            return
        }
        guard let (b, turn) = waiting else { return }
        waiting = nil; busy = true; last = now
        guard let small = shrink(b), let s = session else { again(); return }
        count += 1
        let time = CMTime(value: count, timescale: 30)
        let options = needKey ? [kVTEncodeFrameOptionKey_ForceKeyFrame: true] as CFDictionary : nil
        let r = VTCompressionSessionEncodeFrame(s, imageBuffer: small, presentationTimeStamp: time, duration: .invalid, frameProperties: options, infoFlagsOut: nil) { [weak self] status, _, sample in
            guard let self else { return }
            let d = status == noErr ? sample.flatMap(Self.stream) : nil
            self.queue.async { if let d { self.post(d.0, key: d.1, turn: turn) } else { self.again() } }
        }
        if r != noErr { again() } else { VTCompressionSessionCompleteFrames(s, untilPresentationTimeStamp: time) }
    }
    /// The phone took the encoder away, for instance for a call. Start a new one a little later.
    private func again() { drop(); from = (0, 0); needKey = true; queue.asyncAfter(deadline: .now() + 0.3) { self.busy = false; self.next() } }

    private func post(_ d: Data, key: Bool, turn: Int) {
        busy = true
        if d.isEmpty { last = now } else if key { needKey = false }
        let head: [String: Any] = ["op": "screen", "id": id, "w": size.0, "h": size.1, "key": key, "turn": turn, "sound": onlySound]
        Task {
            do {
                let r = try await link.ask(head, body: d)
                queue.async { self.trouble = 0; if r.head["key"] as? Bool == true { self.needKey = true }; self.busy = false; self.next() }
            } catch { queue.async { self.lost(error) } }
        }
    }
    private func lost(_ e: Error) {
        guard !over else { return }
        trouble += 1; needKey = true
        if case LinkError.unreachable = e, trouble < 4 { queue.asyncAfter(deadline: .now() + 1) { self.busy = false; self.next() }; return }
        stop(); failed(e)
    }

    /// Makes the picture smaller, and prepares the encoder for this size.
    private func shrink(_ b: CVPixelBuffer) -> CVPixelBuffer? {
        let w = CVPixelBufferGetWidth(b), h = CVPixelBufferGetHeight(b)
        if session == nil || from != (w, h) {
            drop(); from = (w, h); size = Self.fit(w, h); needKey = true; pool = nil
            var s: VTCompressionSession?
            guard VTCompressionSessionCreate(allocator: nil, width: Int32(size.0), height: Int32(size.1), codecType: kCMVideoCodecType_H264, encoderSpecification: nil, imageBufferAttributes: nil, compressedDataAllocator: nil, outputCallback: nil, refcon: nil, compressionSessionOut: &s) == noErr, let s else { return nil }
            for (k, v) in [kVTCompressionPropertyKey_RealTime: true, kVTCompressionPropertyKey_AllowFrameReordering: false, kVTCompressionPropertyKey_ProfileLevel: kVTProfileLevel_H264_High_AutoLevel, kVTCompressionPropertyKey_ExpectedFrameRate: 30, kVTCompressionPropertyKey_AverageBitRate: 8_000_000, kVTCompressionPropertyKey_DataRateLimits: [1_500_000, 1], kVTCompressionPropertyKey_MaxKeyFrameInterval: 600] as [CFString: Any] { VTSessionSetProperty(s, key: k, value: v as CFTypeRef) }
            session = s
            let look = [kCVPixelBufferPixelFormatTypeKey: kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange, kCVPixelBufferWidthKey: size.0, kCVPixelBufferHeightKey: size.1, kCVPixelBufferIOSurfacePropertiesKey: [:] as CFDictionary] as [CFString: Any]
            CVPixelBufferPoolCreate(nil, nil, look as CFDictionary, &pool)
            if transfer == nil {
                VTPixelTransferSessionCreate(allocator: nil, pixelTransferSessionOut: &transfer)
                if let t = transfer { VTSessionSetProperty(t, key: kVTPixelTransferPropertyKey_ScalingMode, value: kVTScalingMode_Normal); VTSessionSetProperty(t, key: kVTPixelTransferPropertyKey_DestinationYCbCrMatrix, value: kCVImageBufferYCbCrMatrix_ITU_R_709_2) }
            }
        }
        guard let pool, let transfer else { return nil }
        var out: CVPixelBuffer?
        guard CVPixelBufferPoolCreatePixelBuffer(nil, pool, &out) == kCVReturnSuccess, let out, VTPixelTransferSessionTransferImage(transfer, from: b, to: out) == noErr else { return nil }
        return out
    }
    /// Whole blocks of 16, at most 1600 long.
    static func fit(_ w: Int, _ h: Int) -> (Int, Int) {
        let k = min(1, Double(longest) / Double(max(w, h, 1)))
        func even(_ n: Int) -> Int { max(16, Int((Double(n) * k / 16).rounded()) * 16) }
        return (even(w), even(h))
    }
    /// The form decoders everywhere read: every part starts with 0 0 0 1, and a whole picture brings its settings along.
    static func stream(_ s: CMSampleBuffer) -> (Data, Bool)? {
        guard let block = CMSampleBufferGetDataBuffer(s), let format = CMSampleBufferGetFormatDescription(s) else { return nil }
        let marks = CMSampleBufferGetSampleAttachmentsArray(s, createIfNecessary: false) as? [[CFString: Any]]
        let key = marks?.first?[kCMSampleAttachmentKey_NotSync] as? Bool != true
        let start = Data([0, 0, 0, 1])
        var out = Data()
        if key {
            for i in 0..<2 {
                var p: UnsafePointer<UInt8>?, n = 0
                guard CMVideoFormatDescriptionGetH264ParameterSetAtIndex(format, parameterSetIndex: i, parameterSetPointerOut: &p, parameterSetSizeOut: &n, parameterSetCountOut: nil, nalUnitHeaderLengthOut: nil) == noErr, let p else { return nil }
                out += start + Data(bytes: p, count: n)
            }
        }
        let length = CMBlockBufferGetDataLength(block)
        var all = Data(count: length)
        guard length > 4, all.withUnsafeMutableBytes({ CMBlockBufferCopyDataBytes(block, atOffset: 0, dataLength: length, destination: $0.baseAddress!) }) == noErr else { return nil }
        var at = 0
        while at + 4 <= length {
            let n = Wire.size(all.subdata(in: at..<at + 4))
            guard n > 0, at + 4 + n <= length else { return nil }
            out += start + all.subdata(in: at + 4..<at + 4 + n)
            at += 4 + n
        }
        return out.count < Wire.most - 4096 ? (out, key) : nil
    }
}

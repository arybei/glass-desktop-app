import AudioToolbox
import CoreMedia
import Foundation

/// Sends what the apps on this phone play, uncompressed, over a connection of its own. When the network is behind, old sound is left out:
/// better a short gap than sound that comes later and later.
final class SoundSender: @unchecked Sendable {
    private let queue = DispatchQueue(label: "sound"), link: Link, id: String
    private var waiting = Data(), busy = false, over = false, silent = 0.0
    private var converter: AudioConverterRef?, from = AudioStreamBasicDescription(), rate = 0, channels = 0

    init(_ link: Link, id: String) { self.link = link; self.id = id }
    deinit { if let c = converter { AudioConverterDispose(c) } }

    func hear(_ s: CMSampleBuffer) {
        queue.async {
            guard !self.over, let d = self.plain(s) else { return }
            // After half a second of silence there is nothing to send.
            self.silent = d.contains { $0 != 0 } ? 0 : self.silent + Double(d.count) / Double(self.second)
            guard self.silent < 0.5 else { return }
            self.waiting += d
            let most = self.second * 3 / 10
            if self.waiting.count > most { let one = self.channels * 2; self.waiting = Data(self.waiting.suffix(most / 3 / one * one)) }
            self.next()
        }
    }
    func end() { queue.async { self.over = true; self.waiting = Data(); Task { await self.link.close() } } }

    private var second: Int { max(1, rate * channels * 2) }
    private func next() {
        guard !busy, !over, !waiting.isEmpty else { return }
        busy = true
        let d = waiting, head: [String: Any] = ["op": "sound", "id": id, "rate": rate, "channels": channels]
        waiting = Data()
        Task {
            var pause = 0.0
            do { try await link.ask(head, body: d) } catch LinkError.unreachable { pause = 1 } catch { queue.async { self.over = true }; return }
            queue.asyncAfter(deadline: .now() + pause) { self.busy = false; self.next() }
        }
    }
    /// 16 bits, low byte first, channels side by side. iOS delivers the high byte first, and may deliver something else tomorrow.
    private func plain(_ s: CMSampleBuffer) -> Data? {
        guard let f = CMSampleBufferGetFormatDescription(s), var now = CMAudioFormatDescriptionGetStreamBasicDescription(f)?.pointee, now.mFormatID == kAudioFormatLinearPCM, now.mChannelsPerFrame == 1 || now.mChannelsPerFrame == 2 else { return nil }
        let frames = CMSampleBufferGetNumSamples(s)
        guard frames > 0, frames < 200_000 else { return nil }
        if converter == nil || now.mSampleRate != from.mSampleRate || now.mFormatFlags != from.mFormatFlags || now.mChannelsPerFrame != from.mChannelsPerFrame || now.mBitsPerChannel != from.mBitsPerChannel {
            if let c = converter { AudioConverterDispose(c) }
            converter = nil; waiting = Data(); from = now; rate = Int(now.mSampleRate); channels = Int(now.mChannelsPerFrame)
            let one = UInt32(channels * 2)
            var want = AudioStreamBasicDescription(mSampleRate: now.mSampleRate, mFormatID: kAudioFormatLinearPCM, mFormatFlags: kAudioFormatFlagIsSignedInteger | kAudioFormatFlagIsPacked, mBytesPerPacket: one, mFramesPerPacket: 1, mBytesPerFrame: one, mChannelsPerFrame: UInt32(channels), mBitsPerChannel: 16, mReserved: 0)
            guard AudioConverterNew(&now, &want, &converter) == noErr else { return nil }
        }
        guard let c = converter else { return nil }
        let size = frames * channels * 2
        var out = Data(count: size)
        let ok = try? s.withAudioBufferList { list, _ in
            out.withUnsafeMutableBytes { p -> Bool in
                var to = AudioBufferList(mNumberBuffers: 1, mBuffers: AudioBuffer(mNumberChannels: UInt32(channels), mDataByteSize: UInt32(size), mData: p.baseAddress))
                return AudioConverterConvertComplexBuffer(c, UInt32(frames), list.unsafePointer, &to) == noErr
            }
        }
        return ok == true ? out : nil
    }
}

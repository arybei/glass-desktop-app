import CoreMedia
import ReplayKit

/// iOS runs this beside all apps while the user shares the screen. It gets the pictures of the screen and the sound of the apps, never the microphone, and passes them on to the PC.
final class SampleHandler: RPBroadcastSampleHandler {
    private var sender: ScreenSender?
    private let lock = NSLock()
    private var over = false

    override func broadcastStarted(withSetupInfo setupInfo: [String: NSObject]?) {
        Task {
            // The open app knows best. Started from the Control Center, the last pairing and the last choice are used.
            var p: Pairing?
            if let o = await Hand.take() { p = o.pairing; Store.save(o.pairing); UserDefaults.standard.set(o.onlySound, forKey: "onlySound") } else { p = Store.load() }
            guard let p else { stop("Open Glass Desktop on this phone and start the sharing there."); return }
            let s = ScreenSender(Link(p), sound: Link(p), onlySound: UserDefaults.standard.bool(forKey: "onlySound")) { [weak self] e in
                if case LinkError.wrongKey = e { self?.stop("The PC does not know this phone. Update Glass Desktop on the PC, or scan its code again.") } else { self?.stop(e.localizedDescription) }
            }
            lock.lock(); let late = over; if !late { sender = s }; lock.unlock()
            if late { s.end() }
        }
    }
    private func stop(_ why: String) { finishBroadcastWithError(NSError(domain: "GlassDesktop", code: 1, userInfo: [NSLocalizedFailureReasonErrorKey: why, NSLocalizedDescriptionKey: why])) }
    override func broadcastFinished() { lock.lock(); over = true; let s = sender; sender = nil; lock.unlock(); s?.end() }
    override func processSampleBuffer(_ sampleBuffer: CMSampleBuffer, with sampleBufferType: RPSampleBufferType) {
        if sampleBufferType == .audioApp { lock.lock(); let s = sender; lock.unlock(); s?.hear(sampleBuffer); return }
        guard sampleBufferType == .video, let b = CMSampleBufferGetImageBuffer(sampleBuffer) else { return }
        let turn = (CMGetAttachment(sampleBuffer, key: RPVideoSampleOrientationKey as CFString, attachmentModeOut: nil) as? NSNumber)?.intValue ?? 1
        lock.lock(); let s = sender; lock.unlock()
        s?.show(b, turn: turn)
    }
}

import AppIntents
import Foundation

/// For a Shortcuts automation on messages: hands the text of a message to the PC, which picks the login code out of it. The app stays closed.
struct SendLoginCode: AppIntent {
    static var title: LocalizedStringResource = "Send login code to PC"
    static var description = IntentDescription("Sends a message with a login code to Glass Desktop on your PC.")
    static var openAppWhenRun = false
    static var authenticationPolicy: IntentAuthenticationPolicy = .alwaysAllowed

    @Parameter(title: "Message") var text: String
    static var parameterSummary: some ParameterSummary { Summary("Send login code from \(\.$text) to the PC") }

    func perform() async throws -> some IntentResult {
        // Without a number there is no code in it, so it stays on the phone.
        guard text.range(of: "[0-9]{3}", options: .regularExpression) != nil else { return .result() }
        guard let p = Store.load() else { throw LinkError.refused("Open Glass Desktop once and connect it to your PC") }
        let link = Link(p)
        do { try await link.ask(["op": "code", "text": String(text.prefix(4000))]) } catch LinkError.unreachable { /* Away from home or the PC is off. */ }
        await link.close()
        return .result()
    }
}

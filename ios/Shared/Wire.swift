// The same as src/PhoneLink/Wire.cs. Every message is encrypted (AES-256-CBC) and signed (HMAC-SHA256) with the key from the pairing code.
import CommonCrypto
import CryptoKit
import Foundation

struct WireMessage {
    var head: [String: Any] = [:]
    var body = Data()

    func pack() throws -> Data {
        let json = try JSONSerialization.data(withJSONObject: head)
        return Wire.size(json.count) + json + body
    }
    static func unpack(_ data: Data) throws -> WireMessage {
        let d = Data(data)
        guard d.count >= 4 else { throw WireError.broken }
        let n = Wire.size(d)
        guard n >= 0, n <= d.count - 4, let head = try JSONSerialization.jsonObject(with: d.subdata(in: 4..<4 + n)) as? [String: Any] else { throw WireError.broken }
        return WireMessage(head: head, body: d.subdata(in: 4 + n..<d.count))
    }
}

enum WireError: Error { case broken, wrongKey }

struct Wire {
    static let most = 2 << 20, helloLength = 16
    private let code: SymmetricKey, sign: SymmetricKey, hello: Data

    init(key: Data, hello: Data) {
        let k = SymmetricKey(data: key)
        code = SymmetricKey(data: Data(HMAC<SHA256>.authenticationCode(for: Data("glass desktop code".utf8), using: k)))
        sign = SymmetricKey(data: Data(HMAC<SHA256>.authenticationCode(for: Data("glass desktop sign".utf8), using: k)))
        self.hello = hello
    }
    static func size(_ n: Int) -> Data { Data([UInt8(n >> 24 & 255), UInt8(n >> 16 & 255), UInt8(n >> 8 & 255), UInt8(n & 255)]) }
    static func size(_ d: Data) -> Int { d.prefix(4).reduce(0) { $0 << 8 | Int($1) } }

    private func context(_ fromPhone: Bool, _ count: Int) -> Data { Data([fromPhone ? 113 : 114]) + hello + Wire.size(count) }

    func seal(_ plain: Data, fromPhone: Bool, count: Int, iv given: Data? = nil) throws -> Data {
        let iv = given ?? Data((0..<16).map { _ in UInt8.random(in: 0...255) })
        var out = Data([1]) + iv
        out += try crypt(CCOperation(kCCEncrypt), plain, iv)
        return out + Data(HMAC<SHA256>.authenticationCode(for: context(fromPhone, count) + out, using: sign))
    }
    func open(_ sealed: Data, fromPhone: Bool, count: Int) throws -> Data {
        let d = Data(sealed)
        guard d.count >= 65, d[0] == 1, (d.count - 49) % 16 == 0 else { throw WireError.broken }
        let part = d.prefix(d.count - 32)
        guard HMAC<SHA256>.isValidAuthenticationCode(d.suffix(32), authenticating: context(fromPhone, count) + part, using: sign) else { throw WireError.wrongKey }
        return try crypt(CCOperation(kCCDecrypt), d.subdata(in: 17..<d.count - 32), d.subdata(in: 1..<17))
    }
    private func crypt(_ way: CCOperation, _ input: Data, _ iv: Data) throws -> Data {
        var out = Data(count: input.count + kCCBlockSizeAES128)
        let room = out.count
        var used = 0
        let key = code.withUnsafeBytes { Data($0) }
        let status = out.withUnsafeMutableBytes { o in input.withUnsafeBytes { i in iv.withUnsafeBytes { v in key.withUnsafeBytes { k in
            CCCrypt(way, CCAlgorithm(kCCAlgorithmAES), CCOptions(kCCOptionPKCS7Padding), k.baseAddress, key.count, v.baseAddress, i.baseAddress, input.count, o.baseAddress, room, &used)
        } } } }
        guard status == kCCSuccess else { throw WireError.broken }
        return out.prefix(used)
    }
}

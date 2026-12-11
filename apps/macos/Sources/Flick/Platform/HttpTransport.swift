import FlickCore
import Foundation

/// Sends capture requests with `URLSession`: 10 s timeout, no cookies, redirects never followed (a redirect would
/// carry a token or a webhook URL elsewhere), bodies capped at `maxBody` bytes (1 MiB unless given).
struct HttpTransport: CaptureTransport {
    /// The request failed or the reply was too large. Never shown: the feature says "Could not reach the service".
    struct Failed: Error {}

    /// Largest reply body accepted; a longer reply fails while it is read.
    var maxBody = 1 << 20
    private static let session = URLSession(configuration: .ephemeral)

    func send(_ request: CaptureRequest) async throws -> CaptureReply {
        var built = URLRequest(url: request.url, timeoutInterval: 10)
        built.httpMethod = request.method
        built.httpBody = request.body
        for (name, value) in request.headers {
            built.setValue(value, forHTTPHeaderField: name)
        }
        let (bytes, response) = try await HttpTransport.session.bytes(for: built, delegate: NoRedirectDelegate())
        guard let http = response as? HTTPURLResponse else { throw Failed() }
        var body = Data()
        for try await byte in bytes {
            body.append(byte)
            if body.count > maxBody {
                throw Failed()
            }
        }
        let wait = http.value(forHTTPHeaderField: "Retry-After").flatMap {
            Int($0.trimmingCharacters(in: .whitespaces))
        }
        return CaptureReply(status: http.statusCode, body: body, retryAfter: wait)
    }
}

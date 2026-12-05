import FlickCore
import Foundation

/// Sends capture requests with `URLSession`: 10 s timeout, no cookies, redirects never followed (a redirect would
/// carry a token or a webhook URL elsewhere), bodies capped at 1 MiB.
struct HttpTransport: CaptureTransport {
    /// The request failed or the reply was too large. Never shown: the feature says "Could not reach the service".
    struct Failed: Error {}

    private static let maxBody = 1 << 20
    private static let session = URLSession(configuration: .ephemeral)

    private final class NoRedirect: NSObject, URLSessionTaskDelegate, @unchecked Sendable {
        func urlSession(
            _ session: URLSession, task: URLSessionTask, willPerformHTTPRedirection response: HTTPURLResponse,
            newRequest request: URLRequest, completionHandler: @escaping (URLRequest?) -> Void
        ) {
            completionHandler(nil)
        }
    }

    func send(_ request: CaptureRequest) async throws -> CaptureReply {
        var built = URLRequest(url: request.url, timeoutInterval: 10)
        built.httpMethod = request.method
        built.httpBody = request.body
        for (name, value) in request.headers {
            built.setValue(value, forHTTPHeaderField: name)
        }
        let (bytes, response) = try await HttpTransport.session.bytes(for: built, delegate: NoRedirect())
        guard let http = response as? HTTPURLResponse else { throw Failed() }
        var body = Data()
        for try await byte in bytes {
            body.append(byte)
            if body.count > HttpTransport.maxBody {
                throw Failed()
            }
        }
        let wait = http.value(forHTTPHeaderField: "Retry-After").flatMap {
            Int($0.trimmingCharacters(in: .whitespaces))
        }
        return CaptureReply(status: http.statusCode, body: body, retryAfter: wait)
    }
}

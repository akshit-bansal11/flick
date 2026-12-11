import Foundation

private struct YoutubeResults: Decodable {
    struct Hit: Decodable {
        struct Id: Decodable { let videoId: String? }
        let id: Id?
    }
    let items: [Hit]?
}

/// The optional YouTube Data API lookup (`youtube_first` in `crates/features/src/media/links.rs`): with the user's
/// own key and `use_api` on, "play x on youtube" opens the first video instead of the results page.
public enum YoutubeSearch {
    /// Base of the YouTube Data API; the key is bound to its host.
    public static let base = "https://www.googleapis.com"

    /// The `search.list` request for the first video of `query`.
    static func request(base: String, key: SecretString, query: String) -> CaptureRequest? {
        let pairs = [("part", "snippet"), ("type", "video"), ("maxResults", "1"), ("q", query), ("key", key.reveal())]
        guard let url = URL(string: base + "/youtube/v3/search?" + SpotifyAuth.form(pairs)) else { return nil }
        return CaptureRequest(method: "GET", url: url)
    }

    /// The watch URL of the first video in a `search.list` reply; `nil` when there is none.
    static func watchURL(_ body: Data) -> String? {
        guard let id = (try? JSONDecoder().decode(YoutubeResults.self, from: body))?.items?.first?.id?.videoId,
            !id.isEmpty, id.allSatisfy({ $0.isASCII && ($0.isLetter || $0.isNumber || $0 == "-" || $0 == "_") })
        else { return nil }
        return "https://www.youtube.com/watch?v=\(id)"
    }

    /// The first video for `query` as a watch URL; `nil` on any failure, so the caller opens the results page. The
    /// key never appears in an error.
    public static func first(
        _ transport: CaptureTransport, base: String = YoutubeSearch.base, key: SecretString, query: String
    ) async -> String? {
        guard let request = request(base: base, key: key, query: query),
            let reply = try? await transport.send(request), (200..<300).contains(reply.status),
            reply.body.count <= SpotifyClient.maxBody
        else { return nil }
        return watchURL(reply.body)
    }
}

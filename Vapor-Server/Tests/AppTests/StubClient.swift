import Foundation
import Vapor
@testable import App

/// Records each request and answers with fixed JSON, so a test can check the
/// method, path, headers and body a resource sends without a network.
final class StubClient: Client, @unchecked Sendable {
    let eventLoop: any EventLoop
    private let json: String
    // Guarded by `lock`: Vapor may call `send` from any thread.
    private let lock = NSLock()
    private var recorded: [ClientRequest] = []

    init(json: String) {
        self.json = json
        self.eventLoop = MultiThreadedEventLoopGroup.singleton.any()
    }

    var requests: [ClientRequest] {
        lock.lock()
        defer { lock.unlock() }
        return recorded
    }

    func delegating(to eventLoop: any EventLoop) -> any Client { self }

    /// A BD client that sends through this stub.
    var bdClient: BdClient {
        BdClient(
            baseURL: "https://businessdash.us/api/package/v1",
            apiKey: "sk_test",
            siteID: "site-123",
            origin: "http://localhost:8080",
            http: self
        )
    }

    func send(_ request: ClientRequest) -> EventLoopFuture<ClientResponse> {
        lock.lock()
        recorded.append(request)
        lock.unlock()
        var headers = HTTPHeaders()
        headers.contentType = .json
        return eventLoop.makeSucceededFuture(
            ClientResponse(status: .ok, headers: headers, body: ByteBuffer(string: json))
        )
    }
}

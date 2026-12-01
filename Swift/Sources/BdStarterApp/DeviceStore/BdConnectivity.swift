// [bd-file:devicestore]
import Foundation
import Network
import Observation

/// Whether the device has a network path, so queued submissions go as soon
/// as it does. "Online" here only means a path exists; a send can still fail,
/// and the queue keeps it.
@MainActor
@Observable
final class BdConnectivity {
    private(set) var isOnline = true
    @ObservationIgnored private let monitor = NWPathMonitor()

    init() {
        monitor.pathUpdateHandler = { [weak self] path in
            let online = path.status == .satisfied
            Task { @MainActor in self?.isOnline = online }
        }
        monitor.start(queue: DispatchQueue(label: "app.bd.connectivity", qos: .utility))
    }
}

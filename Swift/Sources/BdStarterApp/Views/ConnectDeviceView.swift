import BusinessDashKit
import SwiftUI

/// Signs a watch or a TV in as this customer: type the code it shows, check
/// what's asking, say yes. The device gets a session of its own.
struct ConnectDeviceView: View {
    @Environment(BdEnvironment.self) private var bd

    @State private var code = ""
    @State private var device: WaitingDevice?
    @State private var said: String?
    @State private var isBusy = false

    var body: some View {
        Form {
            if let device {
                Section {
                    Button("Connect") { answer(device, approve: true) }
                    Button("It's not mine", role: .destructive) { answer(device, approve: false) }
                } header: {
                    Text("Sign in on \(device.deviceName ?? "this device")?")
                } footer: {
                    Text("It will show your alerts. Only say yes if it's yours and in front of you.")
                }
            } else {
                Section {
                    TextField("Code", text: $code)
                        .font(.title2.monospaced())
                        .autocorrectionDisabled()
                        #if os(iOS) || os(visionOS)
                        .textInputAutocapitalization(.characters)
                        #endif
                        .onSubmit(look)
                    Button("Continue", action: look).disabled(code.filter { $0.isLetter || $0.isNumber }.count != 8)
                } footer: {
                    Text("Open the app on your watch or TV. It shows a code.")
                }
            }
            if let said { Text(said) }
        }
        .formStyle(.grouped)
        .disabled(isBusy)
        .navigationTitle("Connect a device")
    }

    private func look() {
        run { client, token in device = try await client.waitingDevice(code: code, sessionToken: token) }
    }

    private func answer(_ waiting: WaitingDevice, approve: Bool) {
        run { client, token in
            try await client.answerWaitingDevice(userCode: waiting.userCode, approve: approve, sessionToken: token)
            device = nil
            code = ""
            said = approve ? "Connected. It's ready in a few seconds." : "Turned away."
        }
    }

    private func run(_ work: @escaping (BdClient, String) async throws -> Void) {
        guard let client = bd.client, let token = bd.memberSessionToken else { return }
        isBusy = true
        said = nil
        Task {
            defer { isBusy = false }
            do {
                try await work(client, token)
            } catch {
                said = (error as? BdError)?.errorDescription ?? "That didn't work. Try again."
            }
        }
    }
}

import BdBrand
import BdSignIn
import BusinessDashKit
import SwiftUI
#if canImport(UIKit)
import UIKit
#elseif canImport(AppKit)
import AppKit
#endif

/// Customer portal.
///
/// The whole portal is reachable with a **publishable** token —
/// `customer_portal:self` and `tenant_auth:public` are both in the
/// publishable scope set — so this needs no backend-for-frontend. That is the
/// fact that makes a native BD app practical.
///
/// Signed out, it's the SDK's native sign-in (`BdSignInView`): the business's
/// name from BD and the app's "BrandLogo" image, never BD's. What a customer
/// sees here is this business's alone; the login (WorkOS) is one per email.
struct AccountView: View {
    @Environment(BdEnvironment.self) private var bd

    @State private var model = AccountViewModel()
    @State private var reviewing: CustomerJob?
    @State private var confirmingDelete = false
    @State private var deleting = false
    @State private var deleteError: String?
    // [bd:devicestore]
    @State private var confirmingSignOut = false
    // [/bd:devicestore]

    var body: some View {
        Group {
            if bd.session == nil {
                signedOut
            } else {
                signedIn
            }
        }
        .navigationTitle(bd.session == nil ? "Account" : "My account")
        .toolbar {
            if bd.session == nil {
                NavigationLink("Plans") { PlansView() }
            }
        }
    }

    /// The app's own scheme for provider sign-ins: its bundle id.
    private static let oauthScheme = (Bundle.main.bundleIdentifier ?? "bdstarter").lowercased()

    @ViewBuilder
    private var signedOut: some View {
        if let backend = bd.signInBackend {
            BdSignInView(
                brand: BdSignInBrand(
                    logo: Self.brandLogo ?? bd.client.flatMap { BdLogos.shared.image(.app, client: $0) },
                    tagline: "Sign in to see your jobs, quotes and invoices."
                ),
                backend: backend,
                // "Continue with Google / Apple / Discord" come back here,
                // in the system's sign-in sheet (no Info.plist entry needed).
                oauthCallbackScheme: Self.oauthScheme,
                // BD_OAUTH_PROVIDERS (BdStarter.xcconfig): which of them to
                // show. Unset or empty: email and password only.
                oauthProviders: BdOAuthProvider.parse(bd.configuration?.oauthProviders)
            ) { signedIn in
                Task { await bd.adopt(signedIn) }
            }
        } else {
            ContentUnavailableView {
                Label("Not connected to BD", systemImage: "person.crop.circle")
            } description: {
                Text("Set BDPublishableKey and BDSiteID (BdStarter.xcconfig) to turn on sign-in.")
            }
        }
    }

    /// The app's "BrandLogo" image, if its asset catalog has one.
    private static var brandLogo: Image? {
        #if canImport(UIKit)
        UIImage(named: "BrandLogo").map(Image.init(uiImage:))
        #elseif canImport(AppKit)
        NSImage(named: "BrandLogo").map(Image.init(nsImage:))
        #else
        nil
        #endif
    }

    @ViewBuilder
    private var signedIn: some View {
        List {
            Section {
                Text(AccountText.greeting(firstName: bd.session?.user.firstName))
                if let email = bd.session?.user.email {
                    LabeledContent("Signed in as", value: email)
                }
                Button("Sign out", role: .destructive) {
                    // [bd:devicestore]
                    if bd.unsentCount > 0 {
                        confirmingSignOut = true
                        return
                    }
                    // [/bd:devicestore]
                    Task { await bd.signOut() }
                }
                // [bd:devicestore]
                .confirmationDialog(
                    "Some of your changes haven't been sent yet",
                    isPresented: $confirmingSignOut,
                    titleVisibility: .visible
                ) {
                    Button("Sign out and discard them", role: .destructive) {
                        Task { await bd.signOut() }
                    }
                } message: {
                    Text("They're saved on this device until you're back online. Signing out removes them.")
                }
                // [/bd:devicestore]
            }

            if model.showsPlan {
                PlanSection(
                    plan: model.plan,
                    changing: model.changingPlan,
                    error: model.planError
                ) {
                    Task { await model.changePlan() }
                }
            }

            Section {
                NavigationLink {
                    PlansView()
                } label: {
                    Label("See plans", systemImage: "star.circle")
                }
                NavigationLink {
                    MembersView()
                } label: {
                    Label("Members", systemImage: "person.crop.circle.badge.checkmark")
                }
            }

            switch model.state {
            case .loading, nil:
                Section("Current jobs") { ProgressView() }
            case .failed(let message, _):
                Section("Current jobs") { Text(message).foregroundStyle(.secondary) }
            case .loaded(let work):
                jobs(in: work)
                invoices(in: work)
            }

            // Your custom database: the todos this customer added.
            Section {
                NavigationLink {
                    TodosView()
                } label: {
                    Label("My todos", systemImage: "checklist")
                }
                // A watch or a TV signs in with a code approved here.
                NavigationLink {
                    ConnectDeviceView()
                } label: {
                    Label("Connect a device", systemImage: "applewatch")
                }
            }

            // App Store and Google Play require it in the app, not on a website.
            Section {
                Button("Delete my account", role: .destructive) { confirmingDelete = true }
                    .disabled(deleting)
                // A row, not a footer: the Mac cuts those to one line.
                Text("Deletes your account with us. Records of past orders and invoices stay with us, as the law asks.")
                    .font(.footnote)
                    .foregroundStyle(.secondary)
            }
        }
        .readableList()
        .confirmationDialog("Delete your account?", isPresented: $confirmingDelete, titleVisibility: .visible) {
            Button("Delete account", role: .destructive) {
                deleting = true
                Task {
                    defer { deleting = false }
                    do {
                        try await bd.deleteAccount()
                    } catch BdError.http(401, _, _, _) {
                        deleteError = "Your sign-in has expired. Sign in again, then delete your account."
                    } catch {
                        deleteError = "Your account couldn't be deleted just now. Please try again in a minute."
                    }
                }
            }
        } message: {
            Text("Your profile, saved settings and cart are deleted and you're signed out. This can't be undone.")
        }
        .alert("Account not deleted", isPresented: Binding(
            get: { deleteError != nil },
            set: { if !$0 { deleteError = nil } }
        )) {
            Button("OK", role: .cancel) {}
        } message: {
            Text(deleteError ?? "")
        }
        // Re-keyed on the org: a customer who switches company must not be
        // shown the previous one's work while the new load is in flight.
        .task(id: bd.session?.organizationId) {
            model.bind(bd)
            await model.load()
        }
        .refreshable { await model.load() }
        .sheet(item: $reviewing) { job in ReviewWriter(jobId: job.id) }
    }

    @ViewBuilder
    private func jobs(in work: CustomerWorkBundle) -> some View {
        if work.unlinked == true || (work.jobs ?? []).isEmpty {
            Section("Current jobs") {
                Text(work.unlinked == true ? AccountText.unlinked : AccountText.noJobs).foregroundStyle(.secondary)
            }
        } else {
            if !work.currentJobs.isEmpty {
                Section("Current jobs") {
                    ForEach(work.currentJobs) { job in JobRow(job: job) { reviewing = job } }
                }
            }
            if !work.pastJobs.isEmpty {
                Section("Past jobs") {
                    ForEach(work.pastJobs) { job in JobRow(job: job) { reviewing = job } }
                }
            }
        }
    }

    private func invoices(in work: CustomerWorkBundle) -> some View {
        Section("Invoices") {
            let invoices = work.invoices ?? []
            if invoices.isEmpty {
                Text("None outstanding.").foregroundStyle(.secondary)
            } else {
                ForEach(invoices) { invoice in
                    LabeledContent(
                        invoice.invoiceNumber ?? "Invoice",
                        // DECIMAL, not cents — see CustomerQuote.
                        value: Money.amount(invoice.totalAmount)
                    )
                }
            }
        }
    }
}

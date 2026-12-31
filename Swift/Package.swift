// swift-tools-version: 6.2
import PackageDescription

let package = Package(
    name: "BusinessDashKit",
    // BdStarterApp, BdForms and BdSignIn run on iPhone, iPad, Mac and Vision Pro.
    // The TV and Watch apps in Apps/ use BusinessDashKit alone.
    platforms: [.iOS(.v26), .macOS(.v26), .visionOS(.v26), .tvOS(.v26), .watchOS(.v26)],
    products: [
        // The data layer. No dependencies — the BD Package API is plain REST
        // with a bearer key, so URLSession + Codable covers all of it.
        .library(name: "BusinessDashKit", targets: ["BusinessDashKit"]),
        // SwiftUI screens built on BusinessDashKit. A LIBRARY, not an app target:
        // SwiftPM can't build an iOS app bundle, so create-businessdash
        // writes an Xcode project whose apps (in Apps/) import this. It still compiles under
        // `swift build` on macOS, which is what keeps it honest.
        .library(name: "BdStarterApp", targets: ["BdStarterApp"]),
        // Native form renderer: BD forms as SwiftUI, with BD's conditions,
        // validation, calculations and submission. Depends on nothing — not
        // even BusinessDashKit — so any app can embed it, including one that
        // already has a module of that name.
        .library(name: "BdForms", targets: ["BdForms"]),
        // Native sign-in for a business's customers, in the business's own
        // brand: email and password, codes by email, Sign in with Apple and
        // Google. Depends on nothing; talks to BD with the publishable key,
        // or through the app's own server.
        .library(name: "BdSignIn", targets: ["BdSignIn"]),
        // The business's logos as SwiftUI views: kept on the device, and
        // updated when they change in the dashboard.
        .library(name: "BdBrand", targets: ["BdBrand"])
    ],
    targets: [
        .target(
            name: "BusinessDashKit",
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .target(
            name: "BdForms",
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .target(
            name: "BdSignIn",
            // The provider buttons' artwork: the Google "G" and the Discord
            // symbol (an asset catalog), Google Sans Medium and its licence.
            resources: [.process("Resources")],
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .target(
            name: "BdBrand",
            dependencies: ["BusinessDashKit"],
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .target(
            name: "BdStarterApp",
            dependencies: ["BusinessDashKit", "BdForms", "BdSignIn", "BdBrand"],
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .testTarget(
            name: "BusinessDashKitTests",
            dependencies: ["BusinessDashKit"],
            // post-html-parity.json is read by path in PostHtmlTests.
            exclude: ["Fixtures"],
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .testTarget(
            // Screens laid out from BdStarterApp's public parts, as an app would.
            name: "BdStarterAppTests",
            dependencies: ["BdStarterApp", "BusinessDashKit", "BdBrand"],
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .testTarget(
            name: "BdSignInTests",
            dependencies: ["BdSignIn"],
            swiftSettings: [.swiftLanguageMode(.v6)]
        ),
        .testTarget(
            name: "BdFormsTests",
            dependencies: ["BdForms"],
            resources: [.copy("Fixtures")],
            swiftSettings: [.swiftLanguageMode(.v6)]
        )
    ]
)

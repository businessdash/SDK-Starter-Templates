# BusinessDashKit for an app that uses CocoaPods.
#
# A local pod: point your Podfile at this folder.
#
#   pod 'BusinessDashKit', :path => '../businessdash'
#
# BusinessDashKit isn't on CocoaPods trunk, which is read-only now and takes no
# new pods. This file covers the data layer only. The SwiftUI screens, forms
# and sign-in (BdStarterApp, BdForms, BdSignIn, BdBrand) come through Swift
# Package Manager: see Package.swift.
Pod::Spec.new do |s|
  s.name = 'BusinessDashKit'
  # tools/release-sdk.sh keeps this on the SDK's version.
  s.version = '1.2.2'
  s.summary = 'The BusinessDash Package API for Swift apps, with a publishable key.'
  s.description = <<~DESC
    Storefront, cart, checkout, blog, forms, chat, booking and the customer
    portal, read and written through the BusinessDash Package API with a
    publishable key. URLSession and Codable only; no other dependencies.
  DESC
  s.homepage = 'https://businessdash.us/docs'
  s.license = { type: 'MIT', file: 'LICENSE' }
  s.author = 'BusinessDash'
  # CocoaPods requires a source, and reads it only for a pod it downloads. A
  # `:path` pod is built from its folder, so this is never fetched.
  s.source = { git: 'https://github.com/businessdash/platform.git', tag: "sdk-v#{s.version}" }

  # The same platforms as Package.swift.
  s.ios.deployment_target = '26.0'
  s.osx.deployment_target = '26.0'
  s.visionos.deployment_target = '26.0'
  s.tvos.deployment_target = '26.0'
  s.watchos.deployment_target = '26.0'
  s.swift_versions = ['6.0']

  s.source_files = 'Sources/BusinessDashKit/**/*.swift'
end

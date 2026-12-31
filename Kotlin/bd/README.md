# BusinessDash SDK — Kotlin

Official Kotlin/JVM client for the BusinessDash Package API.

It comes inside the Kotlin starter. It isn't on Maven Central or any other
repository, so a build takes it from this folder.

From another Gradle build, include the starter's folder and ask for the module
by name (the starter's README has the details):

```kotlin
// settings.gradle.kts
includeBuild("../businessdash")   // the path to the starter's folder

// app/build.gradle.kts
dependencies {
    implementation("us.businessdash:bd")
}
```

From a Maven build, or a Gradle build that reads `mavenLocal()`, install it into
your local Maven repository (`~/.m2`) first, from the starter's folder:

```sh
./gradlew :bd:publishToMavenLocal
```

Its coordinates are then `us.businessdash:sdk:1.2.3` (group, artifact, version):

```kotlin
implementation("us.businessdash:sdk:1.2.3")
```

Pure Kotlin/JVM — no Android dependency, so it builds and tests without the
Android SDK and stays usable from a server or a Kotlin Multiplatform target.

```kotlin
val client = BdClient(host = HOST, publishableKey = PUBLISHABLE_KEY, siteId = SITE_ID)

val products = client.products(limit = 20)
val portal = client.portal(sessionToken, organizationId = orgId)
val booking = client.scheduling(siteId).eventTypes()
```

The product page's rules are in `ProductView` (`client.productDetail(id)`).
While a product has a running price release, `priceRelease` carries its ladder
of prices and `price(variantId, chosen)` answers the release's price, because
that is what checkout charges.

`Unlocks.alreadyUnlocked(productId, catalog, unlocks)` says whether a product
would give a signed-in customer nothing new (they bought it, or a bundle that
includes it), so an app can hide its "buy"; `Unlocks.unlocked(unlocks)` lists
the unlock names they have unlocked for good. Both read the answers of
`getUnlockCatalog()` and `getUnlocks()`.

See <https://businessdash.us/docs> for the full surface.

## Publishing

Nothing is published to Maven Central yet. When it is, this is the step. It
requires `MAVEN_CENTRAL_USERNAME`, `MAVEN_CENTRAL_PASSWORD`, `SIGNING_KEY` and
`SIGNING_PASSWORD` in the environment. Without them the module still builds and
tests — signing is only needed to publish, and needing a GPG key to compile
would make this hostile to anyone cloning the starter.

```sh
./gradlew :bd:publishAllPublicationsToCentralPortalRepository
```

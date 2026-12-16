// swift-tools-version: 5.9
import PackageDescription

// TOMLDecoder (MIT) parses config.toml. SQLite is the system library, used through `import SQLite3`.
// Every dependency is pinned exactly and recorded in DECISIONS.md.
let toml = Target.Dependency.product(name: "TOMLDecoder", package: "TOMLDecoder")

let package = Package(
    name: "Flick",
    platforms: [.macOS(.v13)],
    dependencies: [.package(url: "https://github.com/dduan/TOMLDecoder", exact: "0.4.5")],
    targets: [
        .target(
            name: "FlickCore", dependencies: [toml],
            resources: [
                .copy("Resources/seeds"),
                .copy("Resources/emoji"),
                .copy("Resources/zones"),
                .copy("Resources/catalog.json"),
            ]),
        .executableTarget(
            name: "Flick", dependencies: ["FlickCore"], resources: [.copy("Resources/fonts")]),
        .testTarget(name: "FlickCoreTests", dependencies: ["FlickCore"]),
    ]
)

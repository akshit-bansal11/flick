// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "Flick",
    platforms: [.macOS(.v13)],
    targets: [
        .target(name: "FlickCore", resources: [.copy("Resources/seeds")]),
        .executableTarget(
            name: "Flick", dependencies: ["FlickCore"], resources: [.copy("Resources/fonts")]),
        .testTarget(name: "FlickCoreTests", dependencies: ["FlickCore"]),
    ]
)

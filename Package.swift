// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "Nook",
    platforms: [
        .macOS(.v14)
    ],
    products: [
        .library(name: "NookCore", targets: ["NookCore"]),
        .executable(name: "Nook", targets: ["Nook"]),
        .executable(name: "nook-cli", targets: ["NookCLI"])
    ],
    targets: [
        .target(
            name: "NookCore",
            dependencies: [],
            resources: [.copy("Resources/eff-large-wordlist.txt")]
        ),
        .executableTarget(
            name: "Nook",
            dependencies: ["NookCore"]
        ),
        .executableTarget(
            name: "NookCLI",
            dependencies: ["NookCore"]
        ),
        .testTarget(
            name: "NookCoreTests",
            dependencies: ["NookCore"]
        )
    ]
)

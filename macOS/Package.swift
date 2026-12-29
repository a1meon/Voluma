// swift-tools-version: 5.9
import PackageDescription

let package = Package(
    name: "Voluma",
    platforms: [.macOS(.v13)],
    products: [.executable(name: "Voluma", targets: ["Voluma"])],
    targets: [
        .target(name: "VolumaSystem"),
        .target(name: "VolumaCore", dependencies: ["VolumaSystem"]),
        .executableTarget(name: "Voluma", dependencies: ["VolumaCore"]),
        .testTarget(name: "VolumaCoreTests", dependencies: ["VolumaCore"])
    ]
)

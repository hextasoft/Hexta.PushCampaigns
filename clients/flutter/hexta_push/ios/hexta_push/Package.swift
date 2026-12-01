// swift-tools-version: 5.9

import PackageDescription

let package = Package(
    name: "hexta_push",
    platforms: [
        .iOS("13.0")
    ],
    products: [
        .library(name: "hexta-push", targets: ["hexta_push"])
    ],
    dependencies: [],
    targets: [
        .target(
            name: "hexta_push",
            dependencies: []
        )
    ]
)

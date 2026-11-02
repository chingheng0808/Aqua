// swift-tools-version: 6.0
import PackageDescription

let package = Package(
    name: "MyAquaWallpaper",
    platforms: [.macOS(.v13)],
    products: [.executable(name: "MyAquaWallpaper", targets: ["WallpaperHost"])],
    targets: [
        .target(name: "WallpaperCore"),
        .executableTarget(name: "WallpaperHost", dependencies: ["WallpaperCore"], resources: [.copy("Shaders"), .copy("Audio")]),
        .testTarget(name: "WallpaperCoreTests", dependencies: ["WallpaperCore"])
    ],
    swiftLanguageModes: [.v5]
)

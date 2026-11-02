import Foundation

enum HostResources {
    /// 打包後只使用 app 內資源，避免 SwiftPM 的開發機絕對路徑掩蓋缺檔。
    static func url(forResource name: String, withExtension ext: String, subdirectory: String) -> URL? {
        if Bundle.main.bundleURL.pathExtension == "app" {
            guard let root = Bundle.main.resourceURL,
                  let bundle = Bundle(url: root.appendingPathComponent("MyAquaWallpaper_WallpaperHost.bundle")) else { return nil }
            return bundle.url(forResource: name, withExtension: ext, subdirectory: subdirectory)
        }
        return Bundle.module.url(forResource: name, withExtension: ext, subdirectory: subdirectory)
    }
}

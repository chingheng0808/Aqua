import AppKit
import MetalKit
import WallpaperCore
import simd

private struct GPUInstance {
    var transform: simd_float4x4
    var tint: SIMD4<Float>
    var atlas: SIMD4<Float>
    var animation: SIMD4<Float>
}

private struct Uniforms {
    var vp: simd_float4x4
    var time: SIMD4<Float>
    var tankMin: SIMD4<Float>
    var tankMax: SIMD4<Float>
    var waterRect: SIMD4<Float>
    var contentRect: SIMD4<Float>
    var effects: SIMD4<Float>
}

private struct MeshBuffers {
    let vertices: MTLBuffer
    let indices: MTLBuffer
    let count: Int
}

private struct DrawBatch {
    let mesh: Int
    let instances: MTLBuffer
    let count: Int
    let kind: Int
}

/// 單一場景的唯讀 GPU 資源；CPU 不執行遊戲迴圈，靜態深度只建置一次。
final class AquariumRenderer: NSObject, MTKViewDelegate {
    let device: MTLDevice
    private let queue: MTLCommandQueue
    private let scene: VisualScene
    private let viewProjection: simd_float4x4
    private let waterRect: SIMD4<Float>
    private let backgroundTexture: MTLTexture
    private let atlas: MTLTexture
    private let atlasArguments: MTLBuffer
    private let geometry: MTLRenderPipelineState
    private let depthPipeline: MTLRenderPipelineState
    private let backgroundPipeline: MTLRenderPipelineState
    private let bubblePipeline: MTLRenderPipelineState
    private let tapPipeline: MTLRenderPipelineState
    private let lessDepth: MTLDepthStencilState
    private let alwaysDepth: MTLDepthStencilState
    private let readDepth: MTLDepthStencilState
    private var meshes: [MeshBuffers] = []
    private var batches: [DrawBatch] = []
    private var cachedDepth: MTLTexture?
    private var timer: DispatchSourceTimer?
    private var displayDriver: AnyObject?
    private var frameSchedule = FrameSchedule()
    private var presentationCadence = PresentationCadence()
    private var pauseTransitions = 0
    private var lastDrawableSize = CGSize.zero
    var frameBatchSize = 1
    private var presentedFrames = 0
    private var firstPresented = Double.infinity
    private var lastPresented: Double = 0
    private var presentationTimes = [Double](repeating: 0, count: 64)
    private var presentationIndex = 0
    private var linkDepth: MTLTexture?
    private weak var view: MTKView?
    private let inFlight = DispatchSemaphore(value: 2)
    private let clockStart = ProcessInfo.processInfo.systemUptime
    private let metricsLock = NSLock()
    private var gpuSeconds: Double = 0
    private var completedFrames = 0
    private var failedFrames = 0
    private var pendingCommandBuffers = 0
    private var gpuWatchdog = GPUProgressWatchdog()
    private var gpuMovingSeconds: Double = 0
    var fps = 30
    var resolutionScale: Double = 0.75
    var particleCount = 48
    var fixedDrawableSize: CGSize?
    private var tapPool = TapEffectPool()
    private var tapLimiter = TapLimiter()
    private var contentRect = SIMD4<Float>(0, 0, 1, 1)
    private var outputAspect: Float = 16.0 / 9.0
    var startleEnabled = true
    var useDisplayLink = false
    var useUnretainedCommands = false
    var fatalFailure: (() -> Void)?
    private var failureReported = false
    var isRunning: Bool { timer != nil || displayDriver != nil }
    private let animatedWater: Bool

    init(directory: URL, quality: String = "high") throws {
        animatedWater = quality != "low"
        let loaded = try VisualScene.load(from: directory.appendingPathComponent("scene.json"))
        scene = loaded
        let vp = AquariumRenderer.matrix(loaded.viewProjection)
        viewProjection = vp
        waterRect = AquariumRenderer.projectedTankRect(scene: loaded, vp: vp)
        guard let device = MTLCreateSystemDefaultDevice(), let queue = device.makeCommandQueue() else {
            throw SceneError.invalid("Metal 裝置不可用")
        }
        self.device = device
        self.queue = queue
        let loader = MTKTextureLoader(device: device)
        let textureOptions: [MTKTextureLoader.Option: Any] = [.origin: MTKTextureLoader.Origin.topLeft, .SRGB: false,
                                                             .generateMipmaps: false]
        for filename in ["background.png", "atlas.png"] {
            let url = directory.appendingPathComponent(filename)
            guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
                  let properties = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
                  let width = properties[kCGImagePropertyPixelWidth] as? Int,
                  let height = properties[kCGImagePropertyPixelHeight] as? Int,
                  width <= 4096, height <= 4096 else { throw SceneError.invalid("貼圖大小") }
        }
        backgroundTexture = try loader.newTexture(URL: directory.appendingPathComponent("background.png"), options: textureOptions)
        atlas = try loader.newTexture(URL: directory.appendingPathComponent("atlas.png"), options: textureOptions)
        guard let shaderURL = HostResources.url(forResource: "Aquarium", withExtension: "metal", subdirectory: "Shaders") else {
            throw SceneError.invalid("shader 資源遺失")
        }
        let library = try device.makeLibrary(source: String(contentsOf: shaderURL, encoding: .utf8), options: nil)
        guard let surface = library.makeFunction(name: "surface") else { throw SceneError.invalid("surface shader") }
        let argumentEncoder = surface.makeArgumentEncoder(bufferIndex: 0)
        guard let arguments = device.makeBuffer(length: argumentEncoder.encodedLength, options: .storageModeShared) else {
            throw SceneError.invalid("材質參數配置")
        }
        argumentEncoder.setArgumentBuffer(arguments, offset: 0)
        argumentEncoder.setTexture(atlas, index: 0)
        atlasArguments = arguments
        func pipeline(_ vertex: String, _ fragment: String?, depthOnly: Bool = false, blend: Bool = false) throws -> MTLRenderPipelineState {
            let descriptor = MTLRenderPipelineDescriptor()
            descriptor.vertexFunction = library.makeFunction(name: vertex)
            descriptor.fragmentFunction = fragment.flatMap { library.makeFunction(name: $0) }
            descriptor.depthAttachmentPixelFormat = .depth32Float
            if !depthOnly {
                descriptor.colorAttachments[0].pixelFormat = .bgra8Unorm
                if blend {
                    descriptor.colorAttachments[0].isBlendingEnabled = true
                    descriptor.colorAttachments[0].sourceRGBBlendFactor = .sourceAlpha
                    descriptor.colorAttachments[0].destinationRGBBlendFactor = .oneMinusSourceAlpha
                    descriptor.colorAttachments[0].sourceAlphaBlendFactor = .one
                    descriptor.colorAttachments[0].destinationAlphaBlendFactor = .oneMinusSourceAlpha
                }
            }
            return try device.makeRenderPipelineState(descriptor: descriptor)
        }
        geometry = try pipeline("geometry", "surface")
        depthPipeline = try pipeline("geometry", nil, depthOnly: true)
        backgroundPipeline = try pipeline("fullscreenVertex", "background")
        bubblePipeline = try pipeline("bubbles", "bubbleColor", blend: true)
        tapPipeline = try pipeline("tapRipple", "tapColor", blend: true)
        func depth(_ comparison: MTLCompareFunction, write: Bool) -> MTLDepthStencilState {
            let descriptor = MTLDepthStencilDescriptor()
            descriptor.depthCompareFunction = comparison
            descriptor.isDepthWriteEnabled = write
            return device.makeDepthStencilState(descriptor: descriptor)!
        }
        lessDepth = depth(.lessEqual, write: true)
        alwaysDepth = depth(.always, write: true)
        readDepth = depth(.lessEqual, write: false)
        super.init()
        for mesh in scene.meshes {
            guard let vertices = device.makeBuffer(bytes: mesh.vertices, length: mesh.vertices.count * 4),
                  let indices = device.makeBuffer(bytes: mesh.indices, length: mesh.indices.count * 4) else {
                throw SceneError.invalid("網格 GPU 配置失敗")
            }
            meshes.append(MeshBuffers(vertices: vertices, indices: indices, count: mesh.indices.count))
        }
        // 依網格與種類批次；1,000 株水草不產生 1,000 個 draw call。
        let maxPlants = quality == "low" ? 256 : quality == "high" ? 8192 : 640
        let maxFish = quality == "low" ? 12 : quality == "high" ? 128 : 24
        let plants = scene.instances.filter { $0.animation[0] == 2 }
        let stride = max(1.0, Double(plants.count) / Double(maxPlants))
        var plantIndex = 0
        var fishIndex = 0
        var selected: [VisualInstance] = []
        for instance in scene.instances {
            if instance.animation[0] == 2 {
                let include = Int(Double(plantIndex) / stride) != Int(Double(plantIndex - 1) / stride) || plantIndex == 0
                plantIndex += 1
                if !include { continue }
            } else if instance.animation[0] == 1 {
                fishIndex += 1
                if fishIndex > maxFish { continue }
            }
            selected.append(instance)
        }
        let groups = Dictionary(grouping: selected) { "\($0.mesh):\(Int($0.animation[0]))" }
        for key in groups.keys.sorted() {
            let entries = groups[key]!
            let data = entries.map { GPUInstance(transform: Self.matrix($0.transform), tint: Self.vector($0.tint),
                                                 atlas: Self.vector($0.atlas), animation: Self.vector($0.animation)) }
            guard let buffer = device.makeBuffer(bytes: data, length: data.count * MemoryLayout<GPUInstance>.stride) else {
                throw SceneError.invalid("實例 GPU 配置失敗")
            }
            batches.append(DrawBatch(mesh: entries[0].mesh, instances: buffer, count: entries.count,
                                     kind: Int(entries[0].animation[0])))
        }
    }

    private static func vector(_ values: [Float]) -> SIMD4<Float> { SIMD4(values[0], values[1], values[2], values[3]) }
    private static func matrix(_ values: [Float]) -> simd_float4x4 {
        simd_float4x4(columns: (SIMD4(values[0], values[1], values[2], values[3]),
                               SIMD4(values[4], values[5], values[6], values[7]),
                               SIMD4(values[8], values[9], values[10], values[11]),
                               SIMD4(values[12], values[13], values[14], values[15])))
    }

    func attach(to view: MTKView) {
        self.view = view
        view.device = device
        view.colorPixelFormat = .bgra8Unorm
        view.depthStencilPixelFormat = .depth32Float
        view.framebufferOnly = true
        view.isPaused = true
        view.enableSetNeedsDisplay = false
        view.autoResizeDrawable = false
        view.delegate = self
        if let layer = view.layer as? CAMetalLayer {
            layer.maximumDrawableCount = frameBatchSize == 2 ? 3 : 2
            layer.displaySyncEnabled = frameBatchSize == 2
        }
        resize(view)
        resume()
    }

    func pause() {
        gpuWatchdog.reset()
        if isRunning { pauseTransitions += 1 }
        timer?.setEventHandler {}
        timer?.cancel()
        timer = nil
        if #available(macOS 14, *), let link = displayDriver as? CAMetalDisplayLink { link.invalidate() }
        displayDriver = nil
    }

    func resume() {
        pause()
        guard let view else { return }
        if #available(macOS 14, *), useDisplayLink, frameBatchSize == 1, fps != 24, let layer = view.layer as? CAMetalLayer {
            let link = CAMetalDisplayLink(metalLayer: layer)
            link.delegate = self
            link.preferredFrameRateRange = CAFrameRateRange(minimum: Float(fps), maximum: Float(fps), preferred: Float(fps))
            link.preferredFrameLatency = 1
            displayDriver = link
            link.add(to: .main, forMode: .common)
            return
        }
        let source = DispatchSource.makeTimerSource(queue: .main)
        source.schedule(deadline: DispatchTime(uptimeNanoseconds: frameSchedule.deadline(now: DispatchTime.now().uptimeNanoseconds, fps: fps, framesPerTick: frameBatchSize)))
        source.setEventHandler { [weak self, weak view] in
            guard let self, let view else { return }
            self.resize(view)
            let now = DispatchTime.now().uptimeNanoseconds
            if self.frameSchedule.begin(at: now, fps: self.fps, framesPerTick: self.frameBatchSize) {
                if self.frameBatchSize == 2 { self.drawFramePair(view) }
                else { view.draw() }
            }
            guard self.timer != nil else { return }
            source.schedule(deadline: DispatchTime(uptimeNanoseconds: self.frameSchedule.deadline(now: DispatchTime.now().uptimeNanoseconds, fps: self.fps, framesPerTick: self.frameBatchSize)))
        }
        timer = source
        source.resume()
    }

    private func resize(_ view: MTKView) {
        if let fixedDrawableSize {
            if view.drawableSize != fixedDrawableSize { view.drawableSize = fixedDrawableSize }
            if let layer = view.layer as? CAMetalLayer, layer.drawableSize != fixedDrawableSize { layer.drawableSize = fixedDrawableSize }
            return
        }
        let available = view.convertToBacking(view.bounds).size
        // 使用共同等比內容，避免不同螢幕長寬比拉扯魚；以黑邊保留完整魚缸。
        let width = max(64, min(3840, Int(available.width * resolutionScale)))
        let height = max(64, min(2160, Int(available.height * resolutionScale)))
        if view.drawableSize != CGSize(width: width, height: height) { view.drawableSize = CGSize(width: width, height: height) }
        // DisplayLink 不呼叫 MTKView.draw()，須同步 layer 本身的 drawable 尺寸。
        if let layer = view.layer as? CAMetalLayer, layer.drawableSize != view.drawableSize { layer.drawableSize = view.drawableSize }
    }

    func mtkView(_ view: MTKView, drawableSizeWillChange size: CGSize) { linkDepth = nil }

    private static func projectedTankRect(scene: VisualScene, vp: simd_float4x4) -> SIMD4<Float> {
        // 相機／缸界只隨快照改變；八角投影與迴圈陣列僅在載入時計算一次。
        var rect = SIMD4<Float>(1, 1, 0, 0)
        for x in [scene.tankMin[0], scene.tankMax[0]] {
            for y in [scene.tankMin[1], scene.tankMax[1]] {
                for z in [scene.tankMin[2], scene.tankMax[2]] {
                    let p = vp * SIMD4(x, y, z, 1)
                    if p.w > 0 {
                        let u = p.x / p.w * 0.5 + 0.5
                        let v = 0.5 - p.y / p.w * 0.5
                        rect = SIMD4(min(rect.x, u), min(rect.y, v), max(rect.z, u), max(rect.w, v))
                    }
                }
            }
        }
        return rect
    }

    private func uniforms(time: Float) -> Uniforms {
        Uniforms(vp: viewProjection, time: SIMD4(time, startleEnabled ? 1 : 0, tapPool.isActive(at: time) ? 1 : 0, outputAspect),
                 tankMin: SIMD4(scene.tankMin[0], scene.tankMin[1], scene.tankMin[2], 0),
                 tankMax: SIMD4(scene.tankMax[0], scene.tankMax[1], scene.tankMax[2], 0), waterRect: waterRect, contentRect: contentRect,
                 effects: SIMD4(animatedWater ? 1 : 0, 0, 0, 0))
    }

    private func bindGeometry(_ encoder: MTLRenderCommandEncoder, uniforms u: inout Uniforms) {
        encoder.setVertexBytes(&u, length: MemoryLayout<Uniforms>.stride, index: 2)
        bindTaps(encoder)
        encoder.setFragmentBuffer(atlasArguments, offset: 0, index: 0)
        encoder.useResource(atlas, usage: .read, stages: .fragment)
        encoder.setCullMode(.none)
    }

    private func encodeBatches(_ encoder: MTLRenderCommandEncoder, kind: (Int) -> Bool, uniforms u: inout Uniforms) {
        bindGeometry(encoder, uniforms: &u)
        for batch in batches where kind(batch.kind) {
            let mesh = meshes[batch.mesh]
            encoder.setVertexBuffer(mesh.vertices, offset: 0, index: 0)
            encoder.setVertexBuffer(batch.instances, offset: 0, index: 1)
            encoder.drawIndexedPrimitives(type: .triangle, indexCount: mesh.count, indexType: .uint32,
                                          indexBuffer: mesh.indices, indexBufferOffset: 0, instanceCount: batch.count)
        }
    }

    private func prepareDepth(_ command: MTLCommandBuffer) throws -> MTLTexture {
        if let cachedDepth { return cachedDepth }
        let descriptor = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .depth32Float,
                                                                 width: scene.width, height: scene.height, mipmapped: false)
        descriptor.usage = [.renderTarget, .shaderRead]
        descriptor.storageMode = .private
        guard let texture = device.makeTexture(descriptor: descriptor) else { throw SceneError.invalid("深度配置") }
        let pass = MTLRenderPassDescriptor()
        pass.depthAttachment.texture = texture
        pass.depthAttachment.loadAction = .clear
        pass.depthAttachment.storeAction = .store
        pass.depthAttachment.clearDepth = 1
        guard let encoder = command.makeRenderCommandEncoder(descriptor: pass) else { throw SceneError.invalid("深度編碼") }
        encoder.setRenderPipelineState(depthPipeline)
        encoder.setDepthStencilState(lessDepth)
        var u = uniforms(time: 0)
        encodeBatches(encoder, kind: { $0 == 0 }, uniforms: &u)
        encoder.endEncoding()
        cachedDepth = texture
        return texture
    }

    private func encode(_ command: MTLCommandBuffer, pass: MTLRenderPassDescriptor, width: Int, height: Int, time: Float) throws {
        let depth = try prepareDepth(command)
        pass.colorAttachments[0].loadAction = .clear
        pass.colorAttachments[0].clearColor = MTLClearColor(red: 0.015, green: 0.04, blue: 0.05, alpha: 1)
        pass.depthAttachment.loadAction = .clear
        pass.depthAttachment.clearDepth = 1
        guard let encoder = command.makeRenderCommandEncoder(descriptor: pass) else { throw SceneError.invalid("畫面編碼") }
        let aspect = Double(scene.width) / Double(scene.height)
        let renderWidth = min(Double(width), Double(height) * aspect)
        let renderHeight = renderWidth / aspect
        outputAspect = Float(width) / Float(height)
        contentRect = SIMD4(Float((Double(width)-renderWidth)/2/Double(width)), Float((Double(height)-renderHeight)/2/Double(height)),
                            Float(renderWidth/Double(width)), Float(renderHeight/Double(height)))
        encoder.setViewport(MTLViewport(originX: (Double(width)-renderWidth)/2, originY: (Double(height)-renderHeight)/2,
                                        width: renderWidth, height: renderHeight, znear: 0, zfar: 1))
        encoder.setRenderPipelineState(backgroundPipeline)
        encoder.setDepthStencilState(alwaysDepth)
        encoder.setFragmentTexture(backgroundTexture, index: 0)
        encoder.setFragmentTexture(depth, index: 1)
        var u = uniforms(time: time)
        encoder.setFragmentBytes(&u, length: MemoryLayout<Uniforms>.stride, index: 2)
        encoder.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: 3)
        encoder.setRenderPipelineState(geometry)
        encoder.setDepthStencilState(lessDepth)
        encodeBatches(encoder, kind: { $0 != 0 }, uniforms: &u)
        encoder.setRenderPipelineState(bubblePipeline)
        encoder.setDepthStencilState(readDepth)
        encoder.setVertexBytes(&u, length: MemoryLayout<Uniforms>.stride, index: 2)
        encoder.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: 6, instanceCount: particleCount)
        if tapPool.isActive(at: time) {
            encoder.setViewport(MTLViewport(originX: 0, originY: 0, width: Double(width), height: Double(height), znear: 0, zfar: 1))
            encoder.setRenderPipelineState(tapPipeline)
            encoder.setVertexBytes(&u, length: MemoryLayout<Uniforms>.stride, index: 2)
            bindTaps(encoder)
            encoder.drawPrimitives(type: .triangle, vertexStart: 0, vertexCount: 6, instanceCount: 8)
        }
        encoder.endEncoding()
    }

    private func bindTaps(_ encoder: MTLRenderCommandEncoder) {
        tapPool.entries.withUnsafeBytes { bytes in
            encoder.setVertexBytes(bytes.baseAddress!, length: bytes.count, index: 3)
        }
    }

    @discardableResult func tap(x: Double, y: Double, width: Double, height: Double) -> Float? {
        guard width > 0, height > 0, x.isFinite, y.isFinite, (0...width).contains(x), (0...height).contains(y),
              let strength = tapLimiter.accept(at: ProcessInfo.processInfo.systemUptime) else { return nil }
        tapPool.insert(x: Float(x/width), y: Float(y/height), time: Float(ProcessInfo.processInfo.systemUptime-clockStart), strength: strength)
        return strength
    }

    func previewTap(time: Float) { tapPool.insert(x: 0.5, y: 0.48, time: time, strength: 1) }

    func draw(in view: MTKView) {
        guard inFlight.wait(timeout: .now()) == .success else { return }
        guard let drawable = view.currentDrawable, let pass = view.currentRenderPassDescriptor else { inFlight.signal(); return }
        submit(drawable: drawable, pass: pass)
    }

    private func drawFramePair(_ view: MTKView) {
        guard let layer = view.layer as? CAMetalLayer, inFlight.wait(timeout: .now()) == .success else { return }
        guard let first = layer.nextDrawable(), let second = layer.nextDrawable(),
              first.texture.width == second.texture.width, first.texture.height == second.texture.height else { inFlight.signal(); return }
        let width = first.texture.width, height = first.texture.height
        lastDrawableSize = CGSize(width: width, height: height)
        if linkDepth?.width != width || linkDepth?.height != height {
            let descriptor = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .depth32Float, width: width, height: height, mipmapped: false)
            descriptor.storageMode = .private
            descriptor.usage = .renderTarget
            linkDepth = device.makeTexture(descriptor: descriptor)
        }
        guard let depth = linkDepth, let command = queue.makeCommandBuffer() else { inFlight.signal(); reportFailure(); return }
        let interval = 1 / Double(fps)
        let presentationTime = CACurrentMediaTime() + interval
        let animationTime = ProcessInfo.processInfo.systemUptime - clockStart + interval
        func encodeFrame(_ drawable: CAMetalDrawable, time: Double) throws {
            let pass = MTLRenderPassDescriptor()
            pass.colorAttachments[0].texture = drawable.texture
            pass.colorAttachments[0].storeAction = .store
            pass.depthAttachment.texture = depth
            pass.depthAttachment.storeAction = .dontCare
            try encode(command, pass: pass, width: width, height: height, time: Float(time))
        }
        do {
            try encodeFrame(first, time: animationTime)
            try encodeFrame(second, time: animationTime + interval)
        } catch { inFlight.signal(); reportFailure(); fputs("\(error)\n", stderr); return }
        finish(command, drawable: first, second: second, frameDepth: depth, presentAt: presentationTime, interval: interval)
    }

    private func submit(drawable: CAMetalDrawable, pass: MTLRenderPassDescriptor) {
        lastDrawableSize = CGSize(width: drawable.texture.width, height: drawable.texture.height)
        guard let command = useUnretainedCommands ? queue.makeCommandBufferWithUnretainedReferences() : queue.makeCommandBuffer() else { inFlight.signal(); return }
        do {
            try encode(command, pass: pass, width: drawable.texture.width, height: drawable.texture.height,
                       time: Float(ProcessInfo.processInfo.systemUptime - clockStart))
        } catch { inFlight.signal(); reportFailure(); fputs("\(error)\n", stderr); return }
        finish(command, drawable: drawable, frameDepth: pass.depthAttachment.texture)
    }

    private func recordPresentation(_ drawable: CAMetalDrawable) {
        drawable.addPresentedHandler { [weak self] presented in
            guard let self, presented.presentedTime > 0 else { return }
            self.metricsLock.lock()
            self.presentedFrames += 1
            self.firstPresented = min(self.firstPresented, presented.presentedTime)
            self.lastPresented = max(self.lastPresented, presented.presentedTime)
            self.presentationTimes[self.presentationIndex] = presented.presentedTime
            self.presentationIndex = (self.presentationIndex + 1) % self.presentationTimes.count
            self.metricsLock.unlock()
        }
    }

    private func finish(_ command: MTLCommandBuffer, drawable: CAMetalDrawable, second: CAMetalDrawable? = nil,
                        frameDepth: MTLTexture?, presentAt: Double? = nil, interval: Double = 0) {
        let semaphore = inFlight
        let count = second == nil ? 1 : 2
        metricsLock.lock()
        pendingCommandBuffers += 1
        metricsLock.unlock()
        command.addCompletedHandler { [self, drawable, second, frameDepth] buffer in
            // unretained command buffer：即使 resize／關窗，也保留該幀的 surface／depth 到 GPU 完成。
            _ = drawable
            _ = second
            _ = frameDepth
            self.metricsLock.lock()
            self.pendingCommandBuffers -= 1
            if buffer.status == .completed {
                self.completedFrames += count
                self.gpuSeconds += max(0, buffer.gpuEndTime - buffer.gpuStartTime)
                if self.completedFrames > 30 {
                    let duration = max(0, buffer.gpuEndTime-buffer.gpuStartTime) / Double(count)
                    let decay = pow(0.95, Double(count))
                    self.gpuMovingSeconds = self.gpuMovingSeconds == 0 ? duration : self.gpuMovingSeconds * decay + duration * (1-decay)
                }
            } else { self.failedFrames += count }
            self.metricsLock.unlock()
            semaphore.signal()
            if buffer.status != .completed {
                DispatchQueue.main.async { [weak self] in self?.reportFailure() }
            }
        }
        if let presentAt, let second {
            recordPresentation(drawable)
            recordPresentation(second)
            command.present(drawable, atTime: presentAt)
            command.present(second, atTime: presentAt + interval)
        } else { command.present(drawable) }
        command.commit()
    }

    private func reportFailure() {
        guard !failureReported else { return }
        failureReported = true
        pause()
        fatalFailure?()
    }

    func checkGPUProgress(at time: Double) -> Bool {
        metricsLock.lock()
        let completed = completedFrames
        let pending = pendingCommandBuffers
        metricsLock.unlock()
        guard gpuWatchdog.isStalled(completed: completed, pending: pending, active: isRunning, now: time) else { return true }
        fputs("GPU 已送出工作長時間未完成，安全還原桌面。\n", stderr)
        reportFailure()
        return false
    }

    func metrics() -> [String: Any] {
        metricsLock.lock()
        defer { metricsLock.unlock() }
        let times = presentationTimes.filter { $0 > 0 }.sorted()
        let gaps = zip(times, times.dropFirst()).map { $1 - $0 }
        let irregular = gaps.filter { $0 < 0.45 / Double(fps) || $0 > 1.55 / Double(fps) }.count
        return ["frames": completedFrames, "failedFrames": failedFrames,
                "pendingCommandBuffers": pendingCommandBuffers,
                "framesPerSubmission": frameBatchSize, "presentedFrames": presentedFrames,
                "presentedFPS": presentedFrames > 1 && lastPresented > firstPresented ? Double(presentedFrames-1)/(lastPresented-firstPresented) : 0,
                "recentPresentationIntervals": gaps.count, "irregularPresentationIntervals": irregular,
                "minimumPresentationInterval": gaps.min() ?? 0, "maximumPresentationInterval": gaps.max() ?? 0,
                "pauseTransitions": pauseTransitions,
                "drawableWidth": Int(lastDrawableSize.width), "drawableHeight": Int(lastDrawableSize.height),
                "gpuCommandMillisecondsPerFrame": completedFrames > 0 ? gpuSeconds * 1000 / Double(completedFrames) : 0,
                "gpuMovingMilliseconds": gpuMovingSeconds * 1000, "displayLink": displayDriver != nil,
                "running": isRunning,
                "allocatedMetalBytes": device.currentAllocatedSize, "drawBatches": batches.filter { $0.kind != 0 }.count,
                "instances": scene.instances.count, "fpsLimit": fps]
    }

    /// 產生此 renderer 的離屏 PNG 供視覺比較；不是擷取使用者桌面。
    func exportPreview(to url: URL, time: Float) throws {
        let descriptor = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .bgra8Unorm, width: scene.width, height: scene.height, mipmapped: false)
        descriptor.usage = [.renderTarget]
        descriptor.storageMode = .shared
        guard let color = device.makeTexture(descriptor: descriptor), let command = queue.makeCommandBuffer() else {
            throw SceneError.invalid("離屏配置")
        }
        descriptor.pixelFormat = .depth32Float
        descriptor.storageMode = .private
        guard let depth = device.makeTexture(descriptor: descriptor) else { throw SceneError.invalid("離屏深度") }
        let pass = MTLRenderPassDescriptor()
        pass.colorAttachments[0].texture = color
        pass.colorAttachments[0].storeAction = .store
        pass.depthAttachment.texture = depth
        pass.depthAttachment.storeAction = .dontCare
        try encode(command, pass: pass, width: scene.width, height: scene.height, time: time)
        command.commit()
        command.waitUntilCompleted()
        guard command.status == .completed else { throw SceneError.invalid("GPU：\(String(describing: command.error))") }
        var bytes = [UInt8](repeating: 0, count: scene.width * scene.height * 4)
        color.getBytes(&bytes, bytesPerRow: scene.width * 4, from: MTLRegionMake2D(0, 0, scene.width, scene.height), mipmapLevel: 0)
        guard let bitmap = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: scene.width, pixelsHigh: scene.height,
                                             bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true, isPlanar: false,
                                             colorSpaceName: .deviceRGB, bytesPerRow: scene.width * 4, bitsPerPixel: 32),
              let destination = bitmap.bitmapData else { throw SceneError.invalid("PNG 配置") }
        for index in stride(from: 0, to: bytes.count, by: 4) {
            destination[index] = bytes[index+2]; destination[index+1] = bytes[index+1]
            destination[index+2] = bytes[index]; destination[index+3] = bytes[index+3]
        }
        guard let png = bitmap.representation(using: .png, properties: [:]) else { throw SceneError.invalid("PNG 編碼") }
        try png.write(to: url, options: .atomic)
    }

    deinit { pause() }
}

@available(macOS 14, *)
extension AquariumRenderer: CAMetalDisplayLinkDelegate {
    func metalDisplayLink(_ link: CAMetalDisplayLink, needsUpdate update: CAMetalDisplayLink.Update) {
        guard (displayDriver as? CAMetalDisplayLink) === link, let view else { return }
        resize(view)
        let timestamp = update.targetPresentationTimestamp
        guard timestamp.isFinite, timestamp > 0,
              presentationCadence.begin(at: timestamp, fps: fps),
              inFlight.wait(timeout: .now()) == .success else { return }
        let color = update.drawable.texture
        if linkDepth?.width != color.width || linkDepth?.height != color.height {
            let descriptor = MTLTextureDescriptor.texture2DDescriptor(pixelFormat: .depth32Float, width: color.width, height: color.height, mipmapped: false)
            descriptor.storageMode = .private
            descriptor.usage = .renderTarget
            linkDepth = device.makeTexture(descriptor: descriptor)
        }
        guard let depth = linkDepth else { inFlight.signal(); return }
        let pass = MTLRenderPassDescriptor()
        pass.colorAttachments[0].texture = color
        pass.colorAttachments[0].storeAction = .store
        pass.depthAttachment.texture = depth
        pass.depthAttachment.storeAction = .dontCare
        submit(drawable: update.drawable, pass: pass)
    }
}

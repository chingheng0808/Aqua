using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aquarium.Fish;
using Aquarium.Plants;
using UnityEngine;
using UnityEngine.Rendering;

namespace Aquarium.Wallpaper
{
    /// <summary>匯出純視覺快照，不更動場景或遊戲存檔；原生背景不載入 Unity。</summary>
    public static class WallpaperSceneExport
    {
        [Serializable] public sealed class MeshData { public float[] vertices; public int[] indices; }
        [Serializable] public sealed class InstanceData
        {
            public int mesh;
            public float[] transform, tint, atlas, animation;
        }
        [Serializable] public sealed class SceneData
        {
            public int version = 1, width = 1920, height = 1080;
            public float[] viewProjection, tankMin, tankMax;
            public List<MeshData> meshes = new List<MeshData>();
            public List<InstanceData> instances = new List<InstanceData>();
        }

        public static bool Capturing { get; private set; }

        /// <summary>上次匯出完成時缸內中央的平均顏色（與 <see cref="MeanTankColor"/> 同一量法），控制器用來判斷畫面是否已明顯改變。</summary>
        public static Color? LastTankColor { get; private set; }

        public static void Export(string directory)
        {
            if (Capturing) throw new InvalidOperationException("匯出進行中");
            var camera = Camera.main;
            if (camera == null) throw new InvalidOperationException("找不到 Main Camera");
            Directory.CreateDirectory(directory);
            var scene = new SceneData();
            var meshIds = new Dictionary<Mesh, int>();
            var textures = new List<Texture2D>();
            var textureIds = new Dictionary<Texture, int>();
            var textureForInstance = new List<int>();
            var hidden = new List<Renderer>();
            var fields = UnityEngine.Object.FindObjectsByType<PlantField>();
            var fieldStates = fields.Select(p => p.enabled).ToArray();
            var steady = SteadyLighting();
            // 校正用：每個實例的分組（每條魚一組、每種水草一組）、網格與姿勢。
            var groupOf = new List<int>();
            var meshOf = new List<Mesh>();
            var poseOf = new List<Matrix4x4>();
            var fishGroup = new List<bool>();
            var plantGroups = new Dictionary<(PlantField, int), int>();
            Capturing = true;
            try
            {
                camera.aspect = (float)scene.width / scene.height;
                scene.viewProjection = Matrix(camera.projectionMatrix * camera.worldToCameraMatrix);
                var tank = Tank.TankDimensions.Active ?? UnityEngine.Object.FindAnyObjectByType<Tank.TankDimensions>();
                var bottom = tank != null ? tank.BottomCenter : Vector3.zero;
                var size = tank != null ? tank.InnerSize : new Vector3(.9f, .45f, .45f);
                scene.tankMin = XYZ(bottom - new Vector3(size.x * .5f, 0, size.z * .5f));
                scene.tankMax = XYZ(bottom + new Vector3(size.x * .5f, size.y * .9f, size.z * .5f));
                foreach (var filter in UnityEngine.Object.FindObjectsByType<MeshFilter>())
                {
                    var renderer = filter.GetComponent<Renderer>();
                    if (renderer == null || !renderer.enabled || filter.sharedMesh == null || filter.GetComponentInParent<Canvas>() != null) continue;
                    var material = renderer.sharedMaterial;
                    if (material == null) continue;
                    var fish = filter.GetComponentInParent<FishAgent>();
                    if (Application.isPlaying && fish != null && !fish.IsRegistered) continue;
                    var shader = material.shader.name;
                    if (fish == null && (material.renderQueue >= 3000 || shader.Contains("Glass") || shader.Contains("WaterSurface") || shader.Contains("Backdrop") || shader.Contains("Shaft"))) continue;
                    var tint = material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : Color.white;
                    var texture = material.HasProperty("_BaseMap") ? material.GetTexture("_BaseMap") : null;
                    if (fish != null && fish.Profile != null && fish.Profile.Appearance != null)
                    {
                        tint *= fish.Profile.Appearance.Tint;
                        texture = fish.Profile.Appearance.BaseMap;
                    }
                    // 只校正魚；造景與房間保留材質顏色，在 ID 畫面中只負責遮擋（-1）。
                    if (fish != null) { groupOf.Add(fishGroup.Count); fishGroup.Add(true); }
                    else groupOf.Add(-1);
                    meshOf.Add(filter.sharedMesh); poseOf.Add(filter.transform.localToWorldMatrix);
                    Add(filter.sharedMesh, filter.transform.localToWorldMatrix, tint, texture,
                        new[] { fish != null ? 1f : 0f, (float)scene.instances.Count * .73f, filter.sharedMesh.bounds.max.z, filter.sharedMesh.bounds.min.z },
                        fish != null, scene, meshIds, textures, textureIds, textureForInstance);
                    if (fish != null) { renderer.enabled = false; hidden.Add(renderer); }
                }
                foreach (var field in fields)
                {
                    for (var i = 0; i < field.Count; i++)
                    {
                        var plant = field[i];
                        if (plant.species < 0 || plant.species >= field.Species.Count) continue;
                        var profile = field.Species[plant.species];
                        if (profile == null || profile.VariantCount == 0) continue;
                        var mesh = profile.Variants[Mathf.Clamp(plant.variant, 0, profile.VariantCount - 1)];
                        if (mesh == null) continue;
                        var up = plant.normal.sqrMagnitude > 1e-6f ? plant.normal.normalized : Vector3.up;
                        var pose = Matrix4x4.TRS(plant.position, Quaternion.FromToRotation(Vector3.up, up) * Quaternion.Euler(0, plant.yaw, 0),
                            Vector3.one * Mathf.Max(.01f, plant.scale) * PlantField.GrowthScale(plant.immaturity));
                        if (!plantGroups.TryGetValue((field, plant.species), out var group))
                        {
                            group = fishGroup.Count;
                            fishGroup.Add(false);
                            plantGroups.Add((field, plant.species), group);
                        }
                        groupOf.Add(group); meshOf.Add(mesh); poseOf.Add(pose);
                        Add(mesh, pose, Color.Lerp(profile.TintA, profile.TintB, plant.tint), null,
                            new[] { 2f, i * .73f, profile.MaxBendDegrees * Mathf.Deg2Rad * (1 - profile.Stiffness), profile.Flutter },
                            true, scene, meshIds, textures, textureIds, textureForInstance);
                    }
                    field.enabled = false;
                }
                // URP 靜態光照／造景／玻璃保留為快取，另匯出不含 UI 的參考畫面。
                Capture(camera, Path.Combine(directory, "background.png"), scene.width, scene.height);
                foreach (var renderer in hidden) renderer.enabled = true;
                for (var i = 0; i < fields.Length; i++) fields[i].enabled = fieldStates[i];
                var reference = Capture(camera, Path.Combine(directory, "reference.png"), scene.width, scene.height);
                var (ids, basis) = RenderGroups(camera, scene.width, scene.height, meshOf, poseOf, groupOf, textures, textureForInstance);
                if (ids != null) Calibrate(scene, reference, ids, basis, groupOf, fishGroup);
                var atlas = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                try
                {
                    if (textures.Count == 0) textures.Add(ReadTexture(Texture2D.whiteTexture));
                    var rects = atlas.PackTextures(textures.ToArray(), 4, 2048, false);
                    for (var i = 0; i < scene.instances.Count; i++)
                    {
                        var r = rects[textureForInstance[i]];
                        scene.instances[i].atlas = new[] { r.x, r.y, r.width, r.height };
                    }
                    File.WriteAllBytes(Path.Combine(directory, "atlas.png"), atlas.EncodeToPNG());
                    File.WriteAllText(Path.Combine(directory, "scene.json"), JsonUtility.ToJson(scene));
                }
                finally { UnityEngine.Object.DestroyImmediate(atlas); }
            }
            finally
            {
                Capturing = false;
                // 還原為跟隨視窗比例；指定回原值會讓攝影機固定在匯出當下的比例，之後縮放視窗畫面會變形。
                camera.ResetAspect();
                foreach (var renderer in hidden) if (renderer != null) renderer.enabled = true;
                for (var i = 0; i < fields.Length; i++) if (fields[i] != null) fields[i].enabled = fieldStates[i];
                foreach (var texture in textures) UnityEngine.Object.DestroyImmediate(texture);
                DestroySteady(steady);
            }
            LastTankColor = MeanTankColor(camera);
        }

        /// <summary>
        /// 水中體積光的漣漪條紋隨時間流動，整體亮度會在數秒內忽明忽暗（缸內平均亮度可差 0.1 以上）；
        /// 快照只拍一瞬間，桌面會隨機停在偏白或偏暗。匯出與量測時暫時以最高優先權的 Volume 把條紋對比設為 0，
        /// 取得條紋平均（倍率約 1）的穩定亮度，結束即銷毀，不影響遊戲畫面。
        /// </summary>
        private static GameObject SteadyLighting()
        {
            var owner = new GameObject("WallpaperSteadyLighting") { hideFlags = HideFlags.HideAndDontSave };
            var volume = owner.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 1000f;
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            profile.hideFlags = HideFlags.HideAndDontSave;
            var water = profile.Add<Water.UnderwaterVolume>();
            water.volumetricRippleContrast.Override(0f);
            volume.sharedProfile = profile;
            return owner;
        }

        private static void DestroySteady(GameObject steady)
        {
            if (steady == null) return;
            var volume = steady.GetComponent<Volume>();
            if (volume != null && volume.sharedProfile != null) UnityEngine.Object.DestroyImmediate(volume.sharedProfile);
            UnityEngine.Object.DestroyImmediate(steady);
        }

        /// <param name="neutral">校正的網格（魚、水草）頂點色與貼圖改為灰階：色相全由校正後的色調決定，只保留明暗細節。</param>
        private static void Add(Mesh mesh, Matrix4x4 transform, Color tint, Texture texture, float[] animation, bool neutral,
            SceneData scene, Dictionary<Mesh, int> meshIds, List<Texture2D> textures, Dictionary<Texture, int> textureIds, List<int> textureForInstance)
        {
            if (!meshIds.TryGetValue(mesh, out var id))
            {
                id = scene.meshes.Count;
                meshIds.Add(mesh, id);
                var positions = mesh.vertices;
                var normals = mesh.normals;
                var uv = mesh.uv;
                var uv2 = mesh.uv2;
                var colors = mesh.colors;
                var packed = new float[positions.Length * 16];
                for (var i = 0; i < positions.Length; i++)
                {
                    var p = positions[i];
                    var n = normals.Length > i ? normals[i] : Vector3.up;
                    var t = uv.Length > i ? uv[i] : Vector2.zero;
                    var c = colors.Length > i ? colors[i] : Color.white;
                    if (neutral) c = Neutral(c);
                    var o = i * 16;
                    packed[o] = p.x; packed[o+1] = p.y; packed[o+2] = p.z;
                    packed[o+3] = animation[0] == 2 && uv2.Length > i ? uv2[i].x : 0;
                    packed[o+4] = n.x; packed[o+5] = n.y; packed[o+6] = n.z;
                    packed[o+8] = t.x; packed[o+9] = t.y;
                    packed[o+10] = uv2.Length > i ? uv2[i].x : 0;
                    packed[o+12] = c.r; packed[o+13] = c.g; packed[o+14] = c.b; packed[o+15] = c.a;
                }
                scene.meshes.Add(new MeshData { vertices = packed, indices = mesh.triangles });
            }
            texture = texture != null ? texture : Texture2D.whiteTexture;
            if (!textureIds.TryGetValue(texture, out var textureId))
            {
                textureId = textures.Count;
                textureIds.Add(texture, textureId);
                var copy = ReadTexture(texture);
                if (neutral)
                {
                    var colors = copy.GetPixels();
                    for (var i = 0; i < colors.Length; i++) colors[i] = Neutral(colors[i]);
                    copy.SetPixels(colors);
                    copy.Apply();
                }
                textures.Add(copy);
            }
            textureForInstance.Add(textureId);
            scene.instances.Add(new InstanceData { mesh = id, transform = Matrix(transform),
                tint = new[] { tint.r, tint.g, tint.b, tint.a }, animation = animation });
        }

        /// <summary>
        /// 原生背景以固定光照（pow(顏色 × 光照, 0.7)）畫魚與水草，沒有 Unity 的燈光、色調映射與水中散射，水草會變成物種原色、
        /// 夜間也不會變暗。這裡以 ID 畫面找出每條魚、每種水草在參考畫面中的像素，取平均顏色當目標，
        /// 再反推原生的色調：pow 可逐通道拆開，tint = (目標 / 原生在白色色調下同一批像素的平均)^(1/0.7)。量不到的組（被遮住或太小）沿用同類已量測組的平均色調。
        /// </summary>
        private static void Calibrate(SceneData scene, Color32[] reference, Color32[] ids, Color32[] basis, List<int> groupOf, List<bool> fishGroup)
        {
            var width = scene.width;
            var groups = fishGroup.Count;
            var target = new Vector3[groups];
            var native = new Vector3[groups];
            var pixels = new int[groups];
            for (var p = width; p < ids.Length - width; p++)
            {
                var id = ids[p].r + ids[p].g * 256 - 1;
                if (id < 0 || id >= groups) continue;
                // 只取四鄰都是同一組的像素，避開參考畫面 MSAA 邊緣混到背景。
                if (!Same(ids[p - 1], ids[p]) || !Same(ids[p + 1], ids[p]) || !Same(ids[p - width], ids[p]) || !Same(ids[p + width], ids[p])) continue;
                var c = reference[p];
                target[id] += new Vector3(c.r, c.g, c.b) / 255f;
                var n = basis[p];
                native[id] += new Vector3(n.r, n.g, n.b) / 255f;
                pixels[id]++;
            }

            var tints = new Vector3?[groups];
            var tintSum = new Vector3[2];
            var tintCount = new int[2];
            for (var g = 0; g < groups; g++)
            {
                if (pixels[g] < 40) continue;
                var goal = target[g] / pixels[g];
                var white = native[g] / pixels[g];
                float Solve(float a, float b) => Mathf.Clamp(Mathf.Pow(a / Mathf.Max(b, 1e-3f), 1f / .7f), 0f, 8f);
                var tint = new Vector3(Solve(goal.x, white.x), Solve(goal.y, white.y), Solve(goal.z, white.z));
                tints[g] = tint;
                var kind = fishGroup[g] ? 1 : 0;
                tintSum[kind] += tint;
                tintCount[kind]++;
            }
            for (var i = 0; i < groupOf.Count; i++)
            {
                var g = groupOf[i];
                if (g < 0) continue;
                var t = scene.instances[i].tint;
                Vector3 tint;
                if (tints[g].HasValue) tint = tints[g].Value;
                else
                {
                    var kind = fishGroup[g] ? 1 : 0;
                    if (tintCount[kind] == 0) continue;
                    tint = tintSum[kind] / tintCount[kind];
                }
                scene.instances[i].tint = new[] { tint.x, tint.y, tint.z, t[3] };
            }
        }

        private static Color Neutral(Color c)
        {
            var luminance = c.r * .2126f + c.g * .7152f + c.b * .0722f;
            return new Color(luminance, luminance, luminance, c.a);
        }

        private static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g;

        private static Vector3 Mean(Texture2D texture)
        {
            var colors = texture.GetPixels32();
            var sum = Vector3.zero;
            var stride = Mathf.Max(1, colors.Length / 4096);
            var count = 0;
            for (var i = 0; i < colors.Length; i += stride, count++) sum += new Vector3(colors[i].r, colors[i].g, colors[i].b) / 255f;
            return count > 0 ? sum / count : Vector3.one;
        }

        /// <summary>
        /// 以校正 shader 畫兩次（無 MSAA、線性 RT、不經光照與後製）：模式 0 為分組 ID，找出參考畫面中各組的像素；
        /// 模式 1 為原生背景在白色色調下的著色。造景以 ID 0 一起畫，只負責遮擋。
        /// </summary>
        private static (Color32[] ids, Color32[] basis) RenderGroups(Camera camera, int width, int height, List<Mesh> meshes, List<Matrix4x4> poses,
            List<int> groupOf, List<Texture2D> textures, List<int> textureForInstance)
        {
            var shader = Resources.Load<Shader>("WallpaperCalibration");
            if (shader == null || !shader.isSupported || groupOf.Count == 0) return (null, null);
            var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { antiAliasing = 1 };
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
            var oldActive = RenderTexture.active;
            var textureMean = new Dictionary<int, Vector3>();
            try
            {
                Color32[] Render(float mode)
                {
                    using var commands = new CommandBuffer { name = "Wallpaper calibration" };
                    commands.SetRenderTarget(rt);
                    commands.ClearRenderTarget(true, true, Color.clear);
                    commands.SetViewProjectionMatrices(camera.worldToCameraMatrix, camera.projectionMatrix);
                    for (var i = 0; i < groupOf.Count; i++)
                    {
                        var id = groupOf[i] + 1;
                        var textureId = textureForInstance[i];
                        if (!textureMean.TryGetValue(textureId, out var mean)) textureMean[textureId] = mean = Mean(textures[textureId]);
                        var block = new MaterialPropertyBlock();
                        // SetVector 寫入原始數值，線性色彩空間下不做 sRGB 轉換，ID 才能逐位元組還原。
                        block.SetVector("_Id", new Vector4((id & 255) / 255f, (id >> 8) / 255f, 0f, 1f));
                        block.SetVector("_TextureMean", new Vector4(mean.x, mean.y, mean.z, 1f));
                        block.SetFloat("_VertexColor", meshes[i].colors.Length > 0 ? 1f : 0f);
                        block.SetFloat("_Mode", mode);
                        for (var sub = 0; sub < meshes[i].subMeshCount; sub++) commands.DrawMesh(meshes[i], poses[i], material, sub, 0, block);
                    }
                    Graphics.ExecuteCommandBuffer(commands);
                    RenderTexture.active = rt;
                    texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                    texture.Apply();
                    return texture.GetPixels32();
                }
                return (Render(0f), Render(1f));
            }
            finally
            {
                RenderTexture.active = oldActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(texture);
                UnityEngine.Object.DestroyImmediate(material);
            }
        }

        /// <summary>低解析度、固定 16:9 渲染，取缸內中央（水體）區域的平均 sRGB 顏色；與視窗大小無關，前後量測可直接比較。</summary>
        internal static Color MeanTankColor(Camera camera)
        {
            const int width = 192, height = 108;
            var steady = SteadyLighting();
            camera.aspect = (float)width / height;
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var oldTarget = camera.targetTexture;
            var oldActive = RenderTexture.active;
            try
            {
                camera.targetTexture = rt;
                camera.Render();
                RenderTexture.active = rt;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                var pixels = texture.GetPixels(width * 3 / 10, height * 4 / 10, width * 4 / 10, height * 2 / 10);
                var sum = Color.clear;
                foreach (var pixel in pixels) sum += pixel;
                return sum / Mathf.Max(1, pixels.Length);
            }
            finally
            {
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                RenderTexture.ReleaseTemporary(rt);
                UnityEngine.Object.DestroyImmediate(texture);
                DestroySteady(steady);
                camera.ResetAspect();
            }
        }

        private static float[] XYZ(Vector3 v) => new[] { v.x, v.y, v.z };
        private static float[] Matrix(Matrix4x4 m)
        {
            var result = new float[16];
            for (var i = 0; i < 16; i++) result[i] = m[i];
            return result;
        }

        private static Texture2D ReadTexture(Texture source)
        {
            var rt = RenderTexture.GetTemporary(Mathf.Min(source.width, 512), Mathf.Min(source.height, 512), 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source, rt);
                RenderTexture.active = rt;
                var copy = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
                copy.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                copy.Apply();
                return copy;
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(rt); }
        }

        private static Color32[] Capture(Camera camera, string path, int width, int height)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
            var oldTarget = camera.targetTexture;
            var oldActive = RenderTexture.active;
            try
            {
                camera.targetTexture = rt;
                camera.Render();
                RenderTexture.active = rt;
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                texture.Apply();
                File.WriteAllBytes(path, texture.EncodeToPNG());
                return texture.GetPixels32();
            }
            finally
            {
                camera.targetTexture = oldTarget;
                RenderTexture.active = oldActive;
                rt.Release();
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }
    }
}

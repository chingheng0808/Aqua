using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aquarium.Fish;
using Aquarium.Plants;
using UnityEngine;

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
            var oldAspect = camera.aspect;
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
                    Add(filter.sharedMesh, filter.transform.localToWorldMatrix, tint, texture,
                        new[] { fish != null ? 1f : 0f, (float)scene.instances.Count * .73f, filter.sharedMesh.bounds.max.z, filter.sharedMesh.bounds.min.z },
                        scene, meshIds, textures, textureIds, textureForInstance);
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
                        Add(mesh, pose, Color.Lerp(profile.TintA, profile.TintB, plant.tint), null,
                            new[] { 2f, i * .73f, profile.MaxBendDegrees * Mathf.Deg2Rad * (1 - profile.Stiffness), profile.Flutter },
                            scene, meshIds, textures, textureIds, textureForInstance);
                    }
                    field.enabled = false;
                }
                // URP 靜態光照／造景／玻璃保留為快取，另匯出不含 UI 的參考畫面。
                Capture(camera, Path.Combine(directory, "background.png"), scene.width, scene.height);
                foreach (var renderer in hidden) renderer.enabled = true;
                for (var i = 0; i < fields.Length; i++) fields[i].enabled = fieldStates[i];
                Capture(camera, Path.Combine(directory, "reference.png"), scene.width, scene.height);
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
                camera.aspect = oldAspect;
                foreach (var renderer in hidden) if (renderer != null) renderer.enabled = true;
                for (var i = 0; i < fields.Length; i++) if (fields[i] != null) fields[i].enabled = fieldStates[i];
                foreach (var texture in textures) UnityEngine.Object.DestroyImmediate(texture);
            }
        }

        private static void Add(Mesh mesh, Matrix4x4 transform, Color tint, Texture texture, float[] animation,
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
                textures.Add(ReadTexture(texture));
            }
            textureForInstance.Add(textureId);
            scene.instances.Add(new InstanceData { mesh = id, transform = Matrix(transform),
                tint = new[] { tint.r, tint.g, tint.b, tint.a }, animation = animation });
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

        private static void Capture(Camera camera, string path, int width, int height)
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

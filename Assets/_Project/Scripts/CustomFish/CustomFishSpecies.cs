using System;
using Aquarium.Fish;
using Aquarium.Shop;
using UnityEngine;

namespace Aquarium.CustomFish
{
    /// <summary>
    /// 由模型包建立的執行期物種：Mesh、貼圖、材質、外觀、FishProfile 與商品。全部是執行期物件，不寫回任何資產；Dispose 時銷毀。
    /// FishProfile 以內建範本（小魚用霓虹燈、大魚用珍珠馬甲）的副本為基礎，游泳參數依體長縮放。
    /// </summary>
    public sealed class CustomFishSpecies : IDisposable
    {
        public CustomFishManifest Manifest { get; }
        public string Directory { get; }
        public FishProfile Profile { get; private set; }
        public ProductDefinition Product { get; private set; }

        private Mesh mesh;
        private Texture2D albedo;
        private Material material;
        private FishAppearance appearance;

        private CustomFishSpecies(CustomFishManifest manifest, string directory)
        {
            Manifest = manifest;
            Directory = directory;
        }

        public static CustomFishSpecies Load(string directory, FishProfile smallTemplate, FishProfile largeTemplate)
        {
            var (manifest, motionJson, albedoBytes) = CustomFishLibrary.Read(directory);
            var motion = FishMotionData.Parse(motionJson);
            var template = manifest.LengthM >= 0.07f && largeTemplate != null ? largeTemplate : smallTemplate;
            if (template == null || template.Material == null) throw new InvalidOperationException("缺少自訂魚的範本物種。");
            var species = new CustomFishSpecies(manifest, directory);
            try
            {
                species.Build(motion, albedoBytes, template);
            }
            catch
            {
                species.Dispose();
                throw;
            }
            return species;
        }

        private void Build(FishMotionData.MotionMesh motion, byte[] albedoBytes, FishProfile template)
        {
            var id = Manifest.Id;
            albedo = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { name = id + "_Albedo", wrapMode = TextureWrapMode.Clamp };
            if (!albedo.LoadImage(albedoBytes, false)) throw new InvalidOperationException("無法讀取模型貼圖。");
            albedo.Apply(true, true);
            material = new Material(template.Material) { name = "Fish_" + id, enableInstancing = true };
            material.SetTexture("_BaseMap", albedo);
            material.SetColor("_BaseColor", Color.white);
            material.SetFloat("_BaseAlphaCutoff", .06f);
            material.SetFloat("_TailStart", .78f);
            mesh = new Mesh { name = id };
            FishMotionData.Apply(motion, mesh, material);
            var length = mesh.bounds.size.z;
            if (Mathf.Abs(length - Manifest.LengthM) > Manifest.LengthM * 0.05f)
                throw new InvalidOperationException($"模型全長 {length * 100:F1} cm 與 manifest {Manifest.LengthM * 100:F1} cm 不符。");
            appearance = FishAppearance.CreateCustom(albedo, .35f);
            appearance.name = "FishAppearance_" + id;
            appearance.ApplyTo(material);
            Profile = UnityEngine.Object.Instantiate(template);
            Profile.name = Manifest.ProfileName;
            Profile.ConfigureCustom(Manifest.LengthM, mesh, material, appearance, template.Animation, Manifest.MinGroupSize, Zone(Manifest.Zone),
                Manifest.MinTankLiters, Temperament(Manifest.Temperament));
            var description = string.IsNullOrEmpty(Manifest.ScientificName) ? "Fish Studio 生成的自訂魚。" : $"{Manifest.ScientificName}（Fish Studio 生成）";
            Product = ProductDefinition.CreateCustomFish(Manifest.ProductId, Manifest.NameZh, description, PriceFor(Manifest.LengthM), 12, Profile);
        }

        /// <summary>依體長定價：每公分 15 元，30–600 元。</summary>
        public static int PriceFor(float lengthM) => Mathf.Clamp(Mathf.RoundToInt(lengthM * 100f * 15f), 30, 600);

        public static FishZone Zone(string value) => value switch { "top" => FishZone.Top, "bottom" => FishZone.Bottom, _ => FishZone.Middle };

        public static FishTemperament Temperament(string value) =>
            value == "semi_aggressive" || value == "aggressive" ? FishTemperament.FinNipper : FishTemperament.Peaceful;

        public void Dispose()
        {
            Destroy(Product); Destroy(Profile); Destroy(appearance); Destroy(material); Destroy(mesh); Destroy(albedo);
            Product = null; Profile = null; appearance = null; material = null; mesh = null; albedo = null;
        }

        private static void Destroy(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(o);
            else UnityEngine.Object.DestroyImmediate(o);
        }
    }
}

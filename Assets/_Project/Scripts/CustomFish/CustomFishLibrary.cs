using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Aquarium.CustomFish
{
    /// <summary>
    /// 已匯入的自訂魚模型包：persistentDataPath/CustomFish/&lt;id&gt;/（manifest.json、motion.json、Albedo、預覽）。
    /// 安裝先寫到暫存資料夾並逐一核對 SHA-256，完成後才替換正式資料夾，失敗不留下半套檔案。
    /// </summary>
    public sealed class CustomFishLibrary
    {
        public const string ManifestFile = "manifest.json";
        public string Root { get; }

        public CustomFishLibrary(string root = null)
        {
            Root = root ?? Path.Combine(Application.persistentDataPath, "CustomFish");
        }

        public string DirectoryFor(string id) => Path.Combine(Root, id);

        /// <summary>已安裝的模型包資料夾（含 manifest.json）。</summary>
        public List<string> InstalledDirectories()
        {
            var result = new List<string>();
            if (!Directory.Exists(Root)) return result;
            foreach (var dir in Directory.GetDirectories(Root))
            {
                var name = Path.GetFileName(dir);
                if (name.StartsWith(".", StringComparison.Ordinal)) continue;
                if (File.Exists(Path.Combine(dir, ManifestFile))) result.Add(dir);
            }
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        /// <summary>安裝模型包；files 必須包含 manifest 的動作資料與貼圖，所有檔案都要符合雜湊。回傳安裝後的資料夾。</summary>
        public string Install(string manifestJson, IReadOnlyDictionary<string, byte[]> files)
        {
            var manifest = CustomFishManifest.Parse(manifestJson);
            foreach (var required in new[] { manifest.MotionFile, manifest.AlbedoFile })
                if (!files.ContainsKey(required)) throw new InvalidOperationException("缺少檔案：" + required);
            foreach (var pair in files)
            {
                if (!CustomFishManifest.SafeFile(pair.Key) || pair.Key == ManifestFile) throw new InvalidOperationException("不允許的檔名：" + pair.Key);
                if (!manifest.Matches(pair.Key, pair.Value)) throw new InvalidOperationException(pair.Key + " 與 manifest 的雜湊不符。");
            }
            Directory.CreateDirectory(Root);
            var staging = Path.Combine(Root, ".staging-" + Guid.NewGuid().ToString("N"));
            var target = DirectoryFor(manifest.Id);
            string previous = null;
            try
            {
                Directory.CreateDirectory(staging);
                foreach (var pair in files) File.WriteAllBytes(Path.Combine(staging, pair.Key), pair.Value);
                File.WriteAllText(Path.Combine(staging, ManifestFile), manifestJson);
                if (Directory.Exists(target))
                {
                    previous = Path.Combine(Root, ".previous-" + manifest.Id + "-" + Guid.NewGuid().ToString("N"));
                    Directory.Move(target, previous);
                }
                Directory.Move(staging, target);
                staging = null;
            }
            catch
            {
                if (previous != null && !Directory.Exists(target)) Directory.Move(previous, target); // 還原舊版
                previous = null;
                throw;
            }
            finally
            {
                if (staging != null && Directory.Exists(staging)) Directory.Delete(staging, true);
                if (previous != null && Directory.Exists(previous)) Directory.Delete(previous, true);
            }
            return target;
        }

        /// <summary>讀取並核對資料夾內的模型包；回傳 manifest 與動作資料、貼圖的位元組。</summary>
        public static (CustomFishManifest manifest, string motionJson, byte[] albedo) Read(string directory)
        {
            var manifest = CustomFishManifest.Parse(File.ReadAllText(Path.Combine(directory, ManifestFile)));
            if (Path.GetFileName(directory) != manifest.Id) throw new InvalidOperationException("資料夾名稱與模型包 id 不符。");
            var motion = File.ReadAllBytes(Path.Combine(directory, manifest.MotionFile));
            var albedo = File.ReadAllBytes(Path.Combine(directory, manifest.AlbedoFile));
            if (!manifest.Matches(manifest.MotionFile, motion) || !manifest.Matches(manifest.AlbedoFile, albedo))
                throw new InvalidOperationException("模型包檔案已被修改（雜湊不符）。");
            return (manifest, System.Text.Encoding.UTF8.GetString(motion), albedo);
        }
    }
}

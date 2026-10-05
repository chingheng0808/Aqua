using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aquarium.Reconstruction;
using Aquarium.Recognition;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Recognition
{
    /// <summary>
    /// 評估集的驗證（AQ-155）：先以暫存資料夾的合成照片自我檢查（標註寫出與讀回一致、透視校正、各種缺漏都被找出），
    /// 再掃描 Services/recognition/eval/photos/：每張照片都有標註與使用許可、catalogId 都在目錄中且種類相符、
    /// 邊界框與缸角合法、附生指向造景物，並統計涵蓋的情境與物種。
    /// </summary>
    public static class ValidateEvaluationSet
    {
        public sealed class Report
        {
            public int Photos;
            public int Usable;
            public readonly List<string> Problems = new List<string>();
            public readonly SortedDictionary<string, int> Tags = new SortedDictionary<string, int>();
            public readonly SortedDictionary<string, int> Species = new SortedDictionary<string, int>();
            public int Unknown;
        }

        [MenuItem("Aquarium/Validation/Validate Evaluation Set")]
        public static void Run()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RecognitionCatalog>(BuildRecognitionCatalog.CatalogPath);
            if (catalog == null)
            {
                Debug.LogError("[AQ-155] 找不到辨識目錄，請先執行 Build Content");
                return;
            }
            try
            {
                var selfTest = SelfTest(catalog);
                var folder = LabelEvaluationPhotoWindow.PhotosFolder;
                var report = Directory.Exists(folder) ? Scan(folder, catalog) : new Report();
                var summary = $"評估集 {folder}：照片 {report.Photos} 張，可用 {report.Usable} 張（目標 20–30）；" +
                              $"情境 {(report.Tags.Count == 0 ? "無" : string.Join("、", report.Tags.Select(t => $"{t.Key} {t.Value}")))}；" +
                              $"物種 {report.Species.Count} 種、unknown {report.Unknown} 項";
                if (report.Problems.Count > 0)
                    Debug.LogWarning($"[AQ-155] {selfTest}\n{summary}\n需要處理（{report.Problems.Count}）：\n" + string.Join("\n", report.Problems));
                else
                    Debug.Log($"[AQ-155] 評估集驗證通過：{selfTest}；{summary}");
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message + "\n" + exception.StackTrace);
            }
        }

        /// <summary>掃描資料夾中的 JPEG 與標註。</summary>
        public static Report Scan(string folder, RecognitionCatalog catalog)
        {
            var report = new Report();
            var photos = Directory.GetFiles(folder).Where(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.Ordinal).ToList();
            foreach (var path in photos)
            {
                report.Photos++;
                var name = Path.GetFileName(path);
                var labelPath = EvaluationLabel.LabelPathFor(path);
                if (!File.Exists(labelPath))
                {
                    report.Problems.Add($"{name}：缺少標註");
                    continue;
                }
                EvaluationLabel label;
                try
                {
                    label = EvaluationLabel.FromJson(File.ReadAllText(labelPath));
                }
                catch (Exception exception)
                {
                    report.Problems.Add($"{name}：標註無法讀取（{exception.Message}）");
                    continue;
                }
                if (!label.evaluationUse || string.IsNullOrWhiteSpace(label.licenseProvider))
                {
                    report.Problems.Add($"{name}：缺少使用許可（提供者與「同意用於評估」）");
                    continue;
                }
                var before = report.Problems.Count;
                var size = PhotoSize(path);
                if (!Homography.IsConvexQuad(label.cornersPx) || label.cornersPx.Any(c => c.x < 0 || c.y < 0 || c.x > size.x || c.y > size.y))
                    report.Problems.Add($"{name}：缸角不在照片內或不是凸四邊形");
                if (string.IsNullOrEmpty(label.substrateId) || !catalog.TryGet(label.substrateId, out var substrate) || substrate.kind != RecognitionKind.Substrate)
                    report.Problems.Add($"{name}：底床「{label.substrateId}」不在目錄中");
                var ids = new HashSet<string>();
                foreach (var item in label.items)
                {
                    var where = $"{name} {item.labelId}";
                    if (!ids.Add(item.labelId)) report.Problems.Add($"{where}：labelId 重複");
                    var b = item.box01;
                    if (b.xMin < 0 || b.yMin < 0 || b.xMax > 1 || b.yMax > 1 || b.width <= 0 || b.height <= 0)
                        report.Problems.Add($"{where}：邊界框超出 0..1 或面積為零");
                    if (string.IsNullOrEmpty(item.catalogId)) report.Unknown++;
                    else if (!catalog.TryGet(item.catalogId, out var entry)) report.Problems.Add($"{where}：catalogId「{item.catalogId}」不在目錄中");
                    else if (entry.kind.ToString().ToLowerInvariant() != item.kind) report.Problems.Add($"{where}：catalogId「{item.catalogId}」是 {entry.kind}，項目是 {item.kind}");
                    else
                    {
                        report.Species.TryGetValue(item.catalogId, out var n);
                        report.Species[item.catalogId] = n + 1;
                    }
                    if (item.kind == "fish" && item.count < 1) report.Problems.Add($"{where}：魚的數量必須 ≥ 1");
                    if (Array.IndexOf(EvaluationLabel.Layers, item.layer) < 0) report.Problems.Add($"{where}：圖層「{item.layer}」不合法");
                    if (!string.IsNullOrEmpty(item.attachedTo) && label.items.All(o => o.labelId != item.attachedTo || o.kind != "hardscape"))
                        report.Problems.Add($"{where}：附生指向的 {item.attachedTo} 不是造景物");
                    if (item.layer == "host" && string.IsNullOrEmpty(item.attachedTo)) report.Problems.Add($"{where}：圖層是 host 但沒有指定宿主");
                }
                if (report.Problems.Count == before) report.Usable++;
                foreach (var tag in label.tags)
                {
                    report.Tags.TryGetValue(tag, out var n);
                    report.Tags[tag] = n + 1;
                }
            }
            return report;
        }

        private static Vector2Int PhotoSize(string path)
        {
            var texture = new Texture2D(2, 2);
            try
            {
                texture.LoadImage(File.ReadAllBytes(path));
                return new Vector2Int(texture.width, texture.height);
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
        }

        /// <summary>以暫存資料夾的合成照片檢查：標註往返、透視校正、各種缺漏。</summary>
        private static string SelfTest(RecognitionCatalog catalog)
        {
            var folder = Path.Combine(Application.temporaryCachePath, "aq155");
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            try
            {
                var corners = new[] { new Vector2(120, 80), new Vector2(900, 110), new Vector2(880, 560), new Vector2(100, 590) };
                var bytes = SyntheticPhoto(1000, 650, corners);
                foreach (var name in new[] { "a", "b", "c", "d" }) File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), bytes);

                // a：完整的標註（魚、石頭、附生在石頭上的莫絲、unknown）。
                var label = new EvaluationLabel { photo = "a.jpg", licenseProvider = "測試", evaluationUse = true, cornersPx = corners, waterLevel01 = 0.9f };
                label.tags.Add("glare");
                label.tags.Add("schooling");
                label.items.Add(new EvaluationLabel.Item { labelId = "l1", kind = "fish", catalogId = "fish.neon_tetra", count = 18, box01 = Rect.MinMaxRect(0.18f, 0.42f, 0.86f, 0.8f), layer = "mid" });
                label.items.Add(new EvaluationLabel.Item { labelId = "l2", kind = "hardscape", catalogId = "hardscape.seiryu_stone", box01 = Rect.MinMaxRect(0.3f, 0.08f, 0.6f, 0.5f), layer = "mid" });
                label.items.Add(new EvaluationLabel.Item { labelId = "l3", kind = "plant", catalogId = "plant.java_moss", box01 = Rect.MinMaxRect(0.4f, 0.3f, 0.5f, 0.4f), layer = "host", attachedTo = "l2" });
                label.items.Add(new EvaluationLabel.Item { labelId = "l4", kind = "fish", catalogId = string.Empty, count = 1, box01 = Rect.MinMaxRect(0.6f, 0.6f, 0.7f, 0.7f), layer = "mid" });
                var json = label.ToJson();
                File.WriteAllText(EvaluationLabel.LabelPathFor(Path.Combine(folder, "a.jpg")), json);
                var reloaded = EvaluationLabel.FromJson(json);
                Require(reloaded.ToJson() == json, "標註寫出後讀回再寫出的內容不同");
                Require(reloaded.cornersPx.SequenceEqual(corners) && reloaded.items.Count == 4 && reloaded.items[0].box01 == label.items[0].box01 &&
                        reloaded.items[2].attachedTo == "l2" && reloaded.items[3].catalogId == string.Empty && reloaded.evaluationUse, "讀回的標註內容不正確");
                Require(label.NextLabelId() == "l5", "下一個 labelId 不正確");

                // c：沒有使用許可；d：未知 ID、超出範圍的框、host 沒有宿主。b：沒有標註。
                var noLicense = EvaluationLabel.FromJson(json);
                noLicense.evaluationUse = false;
                File.WriteAllText(EvaluationLabel.LabelPathFor(Path.Combine(folder, "c.jpg")), noLicense.ToJson());
                var bad = EvaluationLabel.FromJson(json);
                bad.items[0].catalogId = "fish.cardinal_tetra";
                bad.items[1].box01 = Rect.MinMaxRect(0.3f, 0.08f, 1.2f, 0.5f);
                bad.items[2].attachedTo = string.Empty;
                File.WriteAllText(EvaluationLabel.LabelPathFor(Path.Combine(folder, "d.jpg")), bad.ToJson());

                var report = Scan(folder, catalog);
                Require(report.Photos == 4 && report.Usable == 1, $"可用照片應為 1 張（實際 {report.Usable}）：\n{string.Join("\n", report.Problems)}");
                foreach (var expected in new[] { "b.jpg：缺少標註", "c.jpg：缺少使用許可", "d.jpg l1：catalogId「fish.cardinal_tetra」", "d.jpg l2：邊界框", "d.jpg l3：圖層是 host" })
                    Require(report.Problems.Any(p => p.StartsWith(expected)), $"沒有找出「{expected}」：\n{string.Join("\n", report.Problems)}");
                Require(report.Unknown == 2 && report.Tags["glare"] == 2, "unknown 或情境的統計不正確");

                // 透視校正：四角對到矩形，校正後幾乎整張都是前玻璃（綠色）。
                var photo = new Texture2D(2, 2);
                photo.LoadImage(bytes);
                var h = Homography.FromQuad(corners, new[] { new Vector2(0, 0), new Vector2(511, 0), new Vector2(511, 255), new Vector2(0, 255) });
                Require((h.Map(corners[2]) - new Vector2(511, 255)).magnitude < 1e-2f, "透視轉換沒有把右下角對到矩形");
                var rectified = Homography.Rectify(photo, corners, 512, 256);
                var pixels = rectified.GetPixels32();
                var green = pixels.Count(p => p.g > 100 && p.r < 120);
                Object.DestroyImmediate(photo);
                Object.DestroyImmediate(rectified);
                Require(green > pixels.Length * 0.95f, $"校正後的前玻璃只佔 {green * 100f / pixels.Length:F0}%");
                return "自我檢查：標註寫出與讀回一致、四種缺漏（沒有標註、沒有許可、錯誤 ID、超出範圍的框與缺宿主）都被找出、透視校正後前玻璃佔滿預覽";
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        /// <summary>深色背景上的綠色前玻璃四邊形（照片像素 y 向下）。</summary>
        private static byte[] SyntheticPhoto(int width, int height, Vector2[] corners)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            var pixels = new Color32[width * height];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                pixels[(height - 1 - y) * width + x] = Inside(new Vector2(x, y), corners) ? new Color32(70, 160, 90, 255) : new Color32(20, 20, 24, 255);
            texture.SetPixels32(pixels);
            texture.Apply();
            var bytes = texture.EncodeToJPG(90);
            Object.DestroyImmediate(texture);
            return bytes;
        }

        private static bool Inside(Vector2 p, Vector2[] quad)
        {
            for (var i = 0; i < 4; i++)
            {
                var a = quad[i];
                var b = quad[(i + 1) % 4];
                if ((b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x) < 0) return false;
            }
            return true;
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-155] " + message);
        }
    }
}

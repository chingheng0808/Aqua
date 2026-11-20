using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Aquarium.Reconstruction;

namespace Aquarium.CustomFish
{
    /// <summary>
    /// Fish Studio 模型包的 manifest.json（packageVersion 1，規格見 fish-kit/making/myFish/README.md）。
    /// 只讀遊戲需要的欄位並驗證：id、商品 id、體長範圍、檔名與 SHA-256。
    /// </summary>
    public sealed class CustomFishManifest
    {
        public const int SupportedPackageVersion = 1;
        public const string ProductPrefix = "custom.fish.";
        public const string ProfilePrefix = "Custom_";
        private static readonly Regex IdPattern = new Regex("^[a-z][a-z0-9_]{1,39}$", RegexOptions.CultureInvariant);
        private static readonly Regex FilePattern = new Regex(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]{0,80}$", RegexOptions.CultureInvariant);

        public string Id { get; private set; }
        public string ProductId { get; private set; }
        public string NameZh { get; private set; }
        public string ScientificName { get; private set; }
        public string Appearance { get; private set; }
        public float LengthM { get; private set; }
        public string BodyShape { get; private set; }
        public string Temperament { get; private set; }
        public string Zone { get; private set; }
        public int MinGroupSize { get; private set; }
        public float MinTankLiters { get; private set; }
        public string MotionFile { get; private set; }
        public string AlbedoFile { get; private set; }
        public float CostTwd { get; private set; }
        public string CreatedAt { get; private set; }
        public IReadOnlyList<string> Previews => previews;
        public IReadOnlyList<string> Warnings => warnings;
        public IReadOnlyDictionary<string, string> Sha256 => sha256;
        public string ProfileName => ProfilePrefix + Id;

        private readonly List<string> previews = new List<string>();
        private readonly List<string> warnings = new List<string>();
        private readonly Dictionary<string, string> sha256 = new Dictionary<string, string>();

        public static CustomFishManifest Parse(string json)
        {
            JsonNode root;
            try { root = JsonNode.Parse(json); }
            catch (JsonParseException e) { throw new InvalidOperationException("manifest.json 不是合法的 JSON：" + e.Message); }
            if (root == null || root.Kind != JsonKind.Object) throw new InvalidOperationException("manifest.json 必須是物件。");
            if ((int)Number(root, "packageVersion") != SupportedPackageVersion) throw new InvalidOperationException("不支援的模型包版本。");
            if (Text(root, "status") != "ready") throw new InvalidOperationException("模型包尚未完成（status 不是 ready）。");
            var m = new CustomFishManifest
            {
                Id = Text(root, "id"), ProductId = Text(root, "productId"), NameZh = Text(root, "nameZh"),
                ScientificName = Text(root, "scientificName"), Appearance = Optional(root, "appearance"),
                LengthM = (float)Number(root, "lengthM"), BodyShape = Optional(root, "bodyShape"), Temperament = Optional(root, "temperament"),
                Zone = Optional(root, "zone"), MinGroupSize = (int)OptionalNumber(root, "minGroupSize", 1),
                MinTankLiters = (float)OptionalNumber(root, "minTankLiters", 20), MotionFile = Text(root, "motion"),
                AlbedoFile = Text(root, "albedo"), CostTwd = (float)OptionalNumber(root, "costTwd", 0), CreatedAt = Optional(root, "createdAt"),
            };
            if (!IdPattern.IsMatch(m.Id)) throw new InvalidOperationException("模型包 id 格式不正確。");
            if (m.ProductId != ProductPrefix + m.Id) throw new InvalidOperationException("商品 id 必須是 " + ProductPrefix + m.Id + "。");
            if (string.IsNullOrWhiteSpace(m.NameZh) || m.NameZh.Length > 40) throw new InvalidOperationException("魚名不正確。");
            if (!(m.LengthM >= 0.008f && m.LengthM <= 0.6f)) throw new InvalidOperationException("體長超出 0.8–60 公分。");
            var hashes = root["sha256"];
            if (hashes == null || hashes.Kind != JsonKind.Object) throw new InvalidOperationException("缺少 sha256。");
            foreach (var pair in hashes.Members)
            {
                if (!SafeFile(pair.Key) || pair.Value.Kind != JsonKind.String || !Regex.IsMatch(pair.Value.String, "^[0-9a-f]{64}$"))
                    throw new InvalidOperationException("sha256 項目不正確：" + pair.Key);
                m.sha256[pair.Key] = pair.Value.String;
            }
            foreach (var file in new[] { m.MotionFile, m.AlbedoFile })
                if (!SafeFile(file) || !m.sha256.ContainsKey(file)) throw new InvalidOperationException("模型包缺少檔案雜湊：" + file);
            var list = root["previews"];
            if (list != null && list.Kind == JsonKind.Array)
                foreach (var item in list.Items)
                    if (item.Kind == JsonKind.String && SafeFile(item.String) && m.sha256.ContainsKey(item.String)) m.previews.Add(item.String);
            var notes = root["warnings"];
            if (notes != null && notes.Kind == JsonKind.Array)
                foreach (var item in notes.Items)
                    if (item.Kind == JsonKind.String) m.warnings.Add(item.String);
            return m;
        }

        public static bool SafeFile(string name) => !string.IsNullOrEmpty(name) && FilePattern.IsMatch(name) && !name.Contains("..");

        public static string Hash(byte[] data)
        {
            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(data);
            var chars = new char[bytes.Length * 2];
            for (var i = 0; i < bytes.Length; i++)
            {
                var s = bytes[i].ToString("x2", CultureInfo.InvariantCulture);
                chars[2 * i] = s[0]; chars[2 * i + 1] = s[1];
            }
            return new string(chars);
        }

        /// <summary>檔案內容是否與 manifest 記錄的雜湊相同。</summary>
        public bool Matches(string file, byte[] data) => sha256.TryGetValue(file, out var expected) && expected == Hash(data);

        private static string Text(JsonNode root, string key)
        {
            var node = root[key];
            if (node == null || node.Kind != JsonKind.String || string.IsNullOrEmpty(node.String)) throw new InvalidOperationException("manifest 缺少 " + key + "。");
            return node.String;
        }

        private static string Optional(JsonNode root, string key)
        {
            var node = root[key];
            return node != null && node.Kind == JsonKind.String ? node.String : string.Empty;
        }

        private static double Number(JsonNode root, string key)
        {
            var node = root[key];
            if (node == null || node.Kind != JsonKind.Number || double.IsNaN(node.Number) || double.IsInfinity(node.Number)) throw new InvalidOperationException("manifest 缺少數值 " + key + "。");
            return node.Number;
        }

        private static double OptionalNumber(JsonNode root, string key, double fallback)
        {
            var node = root[key];
            return node != null && node.Kind == JsonKind.Number && !double.IsNaN(node.Number) && !double.IsInfinity(node.Number) ? node.Number : fallback;
        }
    }
}

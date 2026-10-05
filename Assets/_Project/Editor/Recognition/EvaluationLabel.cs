using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Aquarium.Reconstruction;
using UnityEngine;

namespace Aquarium.Editor.Recognition
{
    /// <summary>
    /// 評估照片的人工標註（AQ-155，Services/recognition/eval/README.md 的 labelVersion 1）：存成照片旁的 &lt;名稱&gt;.label.json。
    /// 座標規則與 SceneDraft 相同：缸角是原照片的像素（y 向下），box01 是校正後的缸內正規化座標（左下原點、y 向上）。
    /// </summary>
    public sealed class EvaluationLabel
    {
        public const int CurrentVersion = 1;
        public static readonly string[] Layers = { "front", "mid", "back", "host" };
        public static readonly string[] Tags = { "glare", "schooling", "lowLight", "blur", "occlusion", "nano", "large" };

        public sealed class Item
        {
            public string labelId = "l1";
            public string kind = "fish";
            /// <summary>空字串 = unknown（目錄中沒有、也沒有類群可以近似）。</summary>
            public string catalogId = string.Empty;
            public int count = 1;
            public Rect box01 = new Rect(0.4f, 0.4f, 0.2f, 0.2f);
            public string layer = "mid";
            public string attachedTo = string.Empty;
        }

        public string photo = string.Empty;
        public string licenseProvider = string.Empty;
        public string licenseDate = DateTime.Now.ToString("yyyy-MM-dd");
        public bool evaluationUse;
        public List<string> tags = new List<string>();
        public Vector3 innerSizeM = new Vector3(0.884f, 0.437f, 0.434f);
        /// <summary>左上、右上、右下、左下（像素，y 向下）。</summary>
        public Vector2[] cornersPx = new Vector2[4];
        public float waterLevel01 = 0.92f;
        public List<Item> items = new List<Item>();
        public string substrateId = "substrate.aquasoil.dark";
        public float frontDepthM = 0.03f;
        public float backDepthM = 0.08f;
        public float colorTempK = 7000f;
        public float intensity01 = 0.75f;
        public float tannin01;
        public float turbidity01;

        public static string LabelPathFor(string photoPath) =>
            Path.Combine(Path.GetDirectoryName(photoPath) ?? string.Empty, Path.GetFileNameWithoutExtension(photoPath) + ".label.json");

        /// <summary>照片內縮 10% 的四角（新標註的初始值）。</summary>
        public void DefaultCorners(int width, int height)
        {
            cornersPx = new[]
            {
                new Vector2(width * 0.1f, height * 0.1f), new Vector2(width * 0.9f, height * 0.1f),
                new Vector2(width * 0.9f, height * 0.9f), new Vector2(width * 0.1f, height * 0.9f),
            };
        }

        public string ToJson()
        {
            var root = JsonNode.NewObject();
            root.Set("labelVersion", JsonNode.From(CurrentVersion));
            root.Set("photo", JsonNode.From(photo));
            var license = JsonNode.NewObject();
            license.Set("provider", JsonNode.From(licenseProvider));
            license.Set("date", JsonNode.From(licenseDate));
            license.Set("evaluationUse", JsonNode.From(evaluationUse));
            root.Set("license", license);
            var tagArray = JsonNode.NewArray();
            foreach (var tag in tags) tagArray.Add(JsonNode.From(tag));
            root.Set("tags", tagArray);
            var tank = JsonNode.NewObject();
            tank.Set("innerSizeM", Vec(innerSizeM));
            var corners = JsonNode.NewArray();
            foreach (var c in cornersPx) corners.Add(JsonNode.NewArray().Add(JsonNode.From(c.x)).Add(JsonNode.From(c.y)));
            tank.Set("frontCornersPx", corners);
            tank.Set("waterLevel01", JsonNode.From(waterLevel01));
            root.Set("tank", tank);
            var itemArray = JsonNode.NewArray();
            foreach (var item in items)
            {
                var node = JsonNode.NewObject();
                node.Set("labelId", JsonNode.From(item.labelId));
                node.Set("kind", JsonNode.From(item.kind));
                node.Set("catalogId", JsonNode.From(item.catalogId ?? string.Empty));
                node.Set("count", JsonNode.From(item.count));
                node.Set("box01", Box(item.box01));
                node.Set("layer", JsonNode.From(item.layer));
                node.Set("attachedTo", JsonNode.From(item.attachedTo ?? string.Empty));
                itemArray.Add(node);
            }
            root.Set("items", itemArray);
            var substrate = JsonNode.NewObject();
            substrate.Set("catalogId", JsonNode.From(substrateId));
            substrate.Set("frontDepthM", JsonNode.From(frontDepthM));
            substrate.Set("backDepthM", JsonNode.From(backDepthM));
            root.Set("substrate", substrate);
            var look = JsonNode.NewObject();
            look.Set("colorTempK", JsonNode.From(colorTempK));
            look.Set("intensity01", JsonNode.From(intensity01));
            look.Set("tannin01", JsonNode.From(tannin01));
            look.Set("turbidity01", JsonNode.From(turbidity01));
            root.Set("look", look);
            return root.ToJson();
        }

        /// <summary>讀取標註；格式錯誤時丟出例外（訊息含行號）。</summary>
        public static EvaluationLabel FromJson(string json)
        {
            var root = JsonNode.Parse(json);
            var label = new EvaluationLabel { photo = Str(root["photo"]) };
            var license = root["license"];
            if (license != null)
            {
                label.licenseProvider = Str(license["provider"]);
                label.licenseDate = Str(license["date"]);
                label.evaluationUse = license["evaluationUse"]?.Bool ?? false;
            }
            label.tags.Clear();
            if (root["tags"]?.Items != null)
                foreach (var tag in root["tags"].Items) label.tags.Add(Str(tag));
            var tank = root["tank"];
            if (tank != null)
            {
                label.innerSizeM = ReadVec(tank["innerSizeM"], label.innerSizeM);
                var corners = tank["frontCornersPx"]?.Items;
                if (corners != null && corners.Count == 4)
                    for (var i = 0; i < 4; i++) label.cornersPx[i] = new Vector2((float)corners[i].Items[0].Number, (float)corners[i].Items[1].Number);
                label.waterLevel01 = (float)(tank["waterLevel01"]?.Number ?? label.waterLevel01);
            }
            if (root["items"]?.Items != null)
                foreach (var node in root["items"].Items)
                {
                    var box = node["box01"];
                    var xMin = (float)box["xMin"].Number;
                    var yMin = (float)box["yMin"].Number;
                    label.items.Add(new Item
                    {
                        labelId = Str(node["labelId"]),
                        kind = Str(node["kind"]),
                        catalogId = Str(node["catalogId"]),
                        count = (int)(node["count"]?.Number ?? 1),
                        box01 = new Rect(xMin, yMin, (float)box["xMax"].Number - xMin, (float)box["yMax"].Number - yMin),
                        layer = Str(node["layer"]),
                        attachedTo = Str(node["attachedTo"]),
                    });
                }
            var substrate = root["substrate"];
            if (substrate != null)
            {
                label.substrateId = Str(substrate["catalogId"]);
                label.frontDepthM = (float)(substrate["frontDepthM"]?.Number ?? label.frontDepthM);
                label.backDepthM = (float)(substrate["backDepthM"]?.Number ?? label.backDepthM);
            }
            var look = root["look"];
            if (look != null)
            {
                label.colorTempK = (float)(look["colorTempK"]?.Number ?? label.colorTempK);
                label.intensity01 = (float)(look["intensity01"]?.Number ?? label.intensity01);
                label.tannin01 = (float)(look["tannin01"]?.Number ?? 0);
                label.turbidity01 = (float)(look["turbidity01"]?.Number ?? 0);
            }
            return label;
        }

        public string NextLabelId()
        {
            var max = 0;
            foreach (var item in items)
                if (item.labelId != null && item.labelId.StartsWith("l") && int.TryParse(item.labelId.Substring(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                    max = Mathf.Max(max, n);
            return "l" + (max + 1);
        }

        private static string Str(JsonNode node) => node?.Kind == JsonKind.String ? node.String : string.Empty;

        private static JsonNode Vec(Vector3 v)
        {
            var node = JsonNode.NewObject();
            node.Set("x", JsonNode.From(v.x));
            node.Set("y", JsonNode.From(v.y));
            node.Set("z", JsonNode.From(v.z));
            return node;
        }

        private static Vector3 ReadVec(JsonNode node, Vector3 fallback) =>
            node == null ? fallback : new Vector3((float)node["x"].Number, (float)node["y"].Number, (float)node["z"].Number);

        private static JsonNode Box(Rect r)
        {
            var node = JsonNode.NewObject();
            node.Set("xMin", JsonNode.From(r.xMin));
            node.Set("yMin", JsonNode.From(r.yMin));
            node.Set("xMax", JsonNode.From(r.xMax));
            node.Set("yMax", JsonNode.From(r.yMax));
            return node;
        }
    }
}

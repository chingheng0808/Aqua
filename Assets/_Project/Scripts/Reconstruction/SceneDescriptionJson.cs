using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 場景描述的 JSON 讀寫（AQ-156）。
    ///
    /// 讀取時逐欄位轉換並回報：缺少必填欄位、型別錯誤（錯誤）、未知欄位（資訊），路徑例如 plants[2].hostId；
    /// 舊版的 schemaVersion 先經 <see cref="SceneDescriptionUpgrader"/> 升級。讀取只檢查格式，內容的合理性由
    /// <see cref="SceneDescriptionValidator"/> 檢查。
    /// 寫出時欄位順序與數字格式固定（不受系統語系影響），讀寫往返的結果逐位元相同。
    /// </summary>
    public static class SceneDescriptionJson
    {
        /// <summary>解析並轉換；格式錯誤時回傳 null（原因在 report）。</summary>
        public static AquariumSceneDescription Read(string json, SceneValidationReport report, IReadOnlyList<ISceneUpgradeStep> upgradeSteps = null)
        {
            JsonNode root;
            try
            {
                root = JsonNode.Parse(json);
            }
            catch (JsonParseException exception)
            {
                report.Error(SceneValidationReport.ParseError, string.Empty, exception.Message);
                return null;
            }
            if (root.Kind != JsonKind.Object)
            {
                report.Error(SceneValidationReport.WrongType, string.Empty, $"最外層應為物件，實際是{root.KindName}");
                return null;
            }

            var reader = new Reader(report);
            var version = 0;
            if (!reader.Int(root, "schemaVersion", "", true, ref version)) return null;
            if (version > AquariumSceneDescription.CurrentSchemaVersion)
            {
                report.Error(SceneValidationReport.UnsupportedVersion, "schemaVersion",
                    $"v{version} 比遊戲支援的 v{AquariumSceneDescription.CurrentSchemaVersion} 新，請更新遊戲");
                return null;
            }
            if (version < AquariumSceneDescription.CurrentSchemaVersion &&
                !SceneDescriptionUpgrader.Upgrade(root, version, upgradeSteps, report))
                return null;

            var errorsBefore = report.ErrorCount;
            var scene = new AquariumSceneDescription { schemaVersion = AquariumSceneDescription.CurrentSchemaVersion };
            reader.String(root, "sceneId", "", false, ref scene.sceneId);
            reader.Int(root, "seed", "", true, ref scene.seed);
            reader.String(root, "coordinateSystem", "", true, ref scene.coordinateSystem);
            reader.Unknown(root, "", "schemaVersion", "sceneId", "seed", "coordinateSystem", "tank", "substrate", "lighting", "water", "simulation", "fish", "hardscape", "plants");

            var tank = reader.Object(root, "tank", "", true);
            if (tank != null)
            {
                reader.Vector(tank, "innerSizeM", "tank", true, ref scene.tank.innerSizeM);
                reader.Float(tank, "waterLevel01", "tank", true, ref scene.tank.waterLevel01);
                reader.Unknown(tank, "tank", "innerSizeM", "waterLevel01");
            }
            var substrate = reader.Object(root, "substrate", "", true);
            if (substrate != null)
            {
                reader.String(substrate, "catalogId", "substrate", true, ref scene.substrate.catalogId);
                reader.Float(substrate, "frontDepthM", "substrate", true, ref scene.substrate.frontDepthM);
                reader.Float(substrate, "backDepthM", "substrate", true, ref scene.substrate.backDepthM);
                reader.Unknown(substrate, "substrate", "catalogId", "frontDepthM", "backDepthM");
            }
            var lighting = reader.Object(root, "lighting", "", true);
            if (lighting != null)
            {
                reader.Float(lighting, "colorTempK", "lighting", true, ref scene.lighting.colorTempK);
                reader.Float(lighting, "intensity01", "lighting", true, ref scene.lighting.intensity01);
                reader.Unknown(lighting, "lighting", "colorTempK", "intensity01");
            }
            var water = reader.Object(root, "water", "", true);
            if (water != null)
            {
                reader.Float(water, "tannin01", "water", true, ref scene.water.tannin01);
                reader.Float(water, "turbidity01", "water", true, ref scene.water.turbidity01);
                reader.Unknown(water, "water", "tannin01", "turbidity01");
            }
            var simulation = reader.Object(root, "simulation", "", true);
            if (simulation != null)
            {
                reader.String(simulation, "initialState", "simulation", true, ref scene.simulation.initialState);
                reader.Unknown(simulation, "simulation", "initialState");
            }

            reader.Array(root, "fish", "", (item, path) =>
            {
                var group = new AquariumSceneDescription.FishGroup();
                reader.String(item, "catalogId", path, true, ref group.catalogId);
                reader.Int(item, "count", path, true, ref group.count);
                var region = reader.Object(item, "spawnRegion01", path, true);
                if (region != null)
                {
                    reader.Vector(region, "center", path + ".spawnRegion01", true, ref group.spawnCenter01);
                    reader.Vector(region, "size", path + ".spawnRegion01", true, ref group.spawnSize01);
                    reader.Unknown(region, path + ".spawnRegion01", "center", "size");
                }
                reader.Unknown(item, path, "catalogId", "count", "spawnRegion01");
                scene.fish.Add(group);
            });
            reader.Array(root, "hardscape", "", (item, path) =>
            {
                var hardscape = new AquariumSceneDescription.HardscapeItem();
                reader.Int(item, "id", path, true, ref hardscape.id);
                reader.String(item, "catalogId", path, true, ref hardscape.catalogId);
                reader.NullableString(item, "generatedAssetId", path, ref hardscape.generatedAssetId);
                reader.Vector(item, "position01", path, true, ref hardscape.position01);
                reader.Vector(item, "rotationDeg", path, false, ref hardscape.rotationDeg);
                reader.Float(item, "sizeScale", path, false, ref hardscape.sizeScale);
                reader.Unknown(item, path, "id", "catalogId", "generatedAssetId", "position01", "rotationDeg", "sizeScale");
                scene.hardscape.Add(hardscape);
            });
            reader.Array(root, "plants", "", (item, path) =>
            {
                var plant = new AquariumSceneDescription.PlantItem();
                reader.String(item, "catalogId", path, true, ref plant.catalogId);
                reader.Int(item, "variant", path, false, ref plant.variant);
                reader.Vector(item, "position01", path, true, ref plant.position01);
                reader.Float(item, "yawDeg", path, false, ref plant.yawDeg);
                reader.Float(item, "scale", path, false, ref plant.scale);
                reader.NullableInt(item, "hostId", path, ref plant.hostId);
                reader.Unknown(item, path, "catalogId", "variant", "position01", "yawDeg", "scale", "hostId");
                scene.plants.Add(plant);
            });
            return report.ErrorCount == errorsBefore ? scene : null;
        }

        // ------------------------------------------------------------------
        // 寫出
        // ------------------------------------------------------------------

        /// <summary>以固定的欄位順序與數字格式寫出（2 空白縮排、LF 換行、結尾換行）。</summary>
        public static string Write(AquariumSceneDescription scene)
        {
            var w = new Writer();
            w.Begin('{');
            w.Field("schemaVersion").Int(scene.schemaVersion).Next();
            w.Field("sceneId").Str(scene.sceneId ?? string.Empty).Next();
            w.Field("seed").Int(scene.seed).Next();
            w.Field("coordinateSystem").Str(scene.coordinateSystem ?? string.Empty).Next();
            w.Field("tank").Begin('{');
            w.Field("innerSizeM").Vec(scene.tank.innerSizeM).Next();
            w.Field("waterLevel01").Num(scene.tank.waterLevel01).End('}').Next();
            w.Field("substrate").Begin('{');
            w.Field("catalogId").Str(scene.substrate.catalogId).Next();
            w.Field("frontDepthM").Num(scene.substrate.frontDepthM).Next();
            w.Field("backDepthM").Num(scene.substrate.backDepthM).End('}').Next();
            w.Field("lighting").Begin('{');
            w.Field("colorTempK").Num(scene.lighting.colorTempK).Next();
            w.Field("intensity01").Num(scene.lighting.intensity01).End('}').Next();
            w.Field("water").Begin('{');
            w.Field("tannin01").Num(scene.water.tannin01).Next();
            w.Field("turbidity01").Num(scene.water.turbidity01).End('}').Next();
            w.Field("simulation").Begin('{');
            w.Field("initialState").Str(scene.simulation.initialState).End('}').Next();

            w.Field("fish").Begin('[');
            for (var i = 0; i < scene.fish.Count; i++)
            {
                var g = scene.fish[i];
                w.Begin('{');
                w.Field("catalogId").Str(g.catalogId).Next();
                w.Field("count").Int(g.count).Next();
                w.Field("spawnRegion01").Begin('{');
                w.Field("center").Vec(g.spawnCenter01).Next();
                w.Field("size").Vec(g.spawnSize01).End('}').End('}');
                if (i < scene.fish.Count - 1) w.Next();
            }
            w.End(']').Next();

            w.Field("hardscape").Begin('[');
            for (var i = 0; i < scene.hardscape.Count; i++)
            {
                var h = scene.hardscape[i];
                w.Begin('{');
                w.Field("id").Int(h.id).Next();
                w.Field("catalogId").Str(h.catalogId).Next();
                w.Field("generatedAssetId");
                if (string.IsNullOrEmpty(h.generatedAssetId)) w.Raw("null"); else w.Str(h.generatedAssetId);
                w.Next();
                w.Field("position01").Vec(h.position01).Next();
                w.Field("rotationDeg").Vec(h.rotationDeg).Next();
                w.Field("sizeScale").Num(h.sizeScale).End('}');
                if (i < scene.hardscape.Count - 1) w.Next();
            }
            w.End(']').Next();

            w.Field("plants").Begin('[');
            for (var i = 0; i < scene.plants.Count; i++)
            {
                var p = scene.plants[i];
                w.Begin('{');
                w.Field("catalogId").Str(p.catalogId).Next();
                w.Field("variant").Int(p.variant).Next();
                w.Field("position01").Vec(p.position01).Next();
                w.Field("yawDeg").Num(p.yawDeg).Next();
                w.Field("scale").Num(p.scale);
                if (p.hostId.HasValue) w.Next().Field("hostId").Int(p.hostId.Value);
                w.End('}');
                if (i < scene.plants.Count - 1) w.Next();
            }
            w.End(']');
            w.End('}');
            return w.ToString() + "\n";
        }

        /// <summary>數字的固定格式：整數值不帶小數點，其餘以 float 的最短往返表示（InvariantCulture）。</summary>
        public static string FormatNumber(float value)
        {
            if (value == 0f) return "0";
            return value.ToString("R", CultureInfo.InvariantCulture);
        }

        private sealed class Writer
        {
            private readonly StringBuilder text = new StringBuilder();
            private int depth;
            private bool lineOpen;

            public Writer Begin(char bracket)
            {
                text.Append(bracket);
                depth++;
                NewLine();
                return this;
            }

            public Writer End(char bracket)
            {
                depth--;
                // 空的陣列寫成 []，不換行。
                var trimmed = text.ToString().TrimEnd(' ');
                if (trimmed.EndsWith("[\n") || trimmed.EndsWith("{\n"))
                {
                    text.Length = trimmed.Length - 1;
                    text.Append(bracket);
                    return this;
                }
                NewLine();
                text.Append(bracket);
                return this;
            }

            public Writer Field(string name)
            {
                text.Append('"').Append(name).Append("\": ");
                return this;
            }

            public Writer Next()
            {
                text.Append(',');
                NewLine();
                return this;
            }

            public Writer Int(int value)
            {
                text.Append(value.ToString(CultureInfo.InvariantCulture));
                return this;
            }

            public Writer Num(float value)
            {
                text.Append(FormatNumber(value));
                return this;
            }

            public Writer Vec(Vector3 v)
            {
                text.Append("{ \"x\": ").Append(FormatNumber(v.x)).Append(", \"y\": ").Append(FormatNumber(v.y))
                    .Append(", \"z\": ").Append(FormatNumber(v.z)).Append(" }");
                return this;
            }

            public Writer Str(string value)
            {
                text.Append('"');
                foreach (var c in value ?? string.Empty)
                {
                    switch (c)
                    {
                        case '"': text.Append("\\\""); break;
                        case '\\': text.Append("\\\\"); break;
                        case '\n': text.Append("\\n"); break;
                        case '\r': text.Append("\\r"); break;
                        case '\t': text.Append("\\t"); break;
                        default:
                            if (c < 0x20) text.Append("\\u").Append(((int)c).ToString("x4"));
                            else text.Append(c);
                            break;
                    }
                }
                text.Append('"');
                return this;
            }

            public Writer Raw(string value)
            {
                text.Append(value);
                return this;
            }

            private void NewLine()
            {
                text.Append('\n');
                text.Append(' ', depth * 2);
            }

            public override string ToString() => text.ToString();
        }

        // ------------------------------------------------------------------
        // 讀取的欄位轉換
        // ------------------------------------------------------------------

        private sealed class Reader
        {
            private readonly SceneValidationReport report;

            public Reader(SceneValidationReport report) => this.report = report;

            private static string Join(string path, string key) => string.IsNullOrEmpty(path) ? key : path + "." + key;

            private JsonNode Get(JsonNode obj, string key, string path, bool required)
            {
                var node = obj[key];
                if (node == null && required)
                    report.Error(SceneValidationReport.MissingField, Join(path, key), "缺少必填欄位");
                return node;
            }

            private bool TypeError(JsonNode node, string path, string expected)
            {
                report.Error(SceneValidationReport.WrongType, path, $"應為{expected}，實際是{node.KindName}（第 {node.Line} 行）");
                return false;
            }

            public bool Int(JsonNode obj, string key, string path, bool required, ref int value)
            {
                var node = Get(obj, key, path, required);
                if (node == null) return !required;
                if (node.Kind != JsonKind.Number) return TypeError(node, Join(path, key), "整數");
                if (node.Number != System.Math.Floor(node.Number) || node.Number < int.MinValue || node.Number > int.MaxValue)
                    return TypeError(node, Join(path, key), "整數");
                value = (int)node.Number;
                return true;
            }

            public bool NullableInt(JsonNode obj, string key, string path, ref int? value)
            {
                var node = obj[key];
                if (node == null || node.Kind == JsonKind.Null)
                {
                    value = null;
                    return true;
                }
                var parsed = 0;
                if (!Int(obj, key, path, false, ref parsed)) return false;
                value = parsed;
                return true;
            }

            public bool Float(JsonNode obj, string key, string path, bool required, ref float value)
            {
                var node = Get(obj, key, path, required);
                if (node == null) return !required;
                if (node.Kind != JsonKind.Number) return TypeError(node, Join(path, key), "數字");
                value = (float)node.Number;
                return true;
            }

            public bool String(JsonNode obj, string key, string path, bool required, ref string value)
            {
                var node = Get(obj, key, path, required);
                if (node == null) return !required;
                if (node.Kind != JsonKind.String) return TypeError(node, Join(path, key), "字串");
                value = node.String;
                return true;
            }

            public bool NullableString(JsonNode obj, string key, string path, ref string value)
            {
                var node = obj[key];
                if (node == null || node.Kind == JsonKind.Null)
                {
                    value = null;
                    return true;
                }
                if (node.Kind != JsonKind.String) return TypeError(node, Join(path, key), "字串或 null");
                value = node.String;
                return true;
            }

            public bool Vector(JsonNode obj, string key, string path, bool required, ref Vector3 value)
            {
                var node = Object(obj, key, path, required);
                if (node == null) return !required;
                var full = Join(path, key);
                var result = value;
                var ok = Float(node, "x", full, true, ref result.x);
                ok &= Float(node, "y", full, true, ref result.y);
                ok &= Float(node, "z", full, true, ref result.z);
                Unknown(node, full, "x", "y", "z");
                if (ok) value = result;
                return ok;
            }

            public JsonNode Object(JsonNode obj, string key, string path, bool required)
            {
                var node = Get(obj, key, path, required);
                if (node == null) return null;
                if (node.Kind != JsonKind.Object)
                {
                    TypeError(node, Join(path, key), "物件");
                    return null;
                }
                return node;
            }

            /// <summary>陣列欄位可省略（視為空）。</summary>
            public void Array(JsonNode obj, string key, string path, System.Action<JsonNode, string> readItem)
            {
                var node = obj[key];
                if (node == null) return;
                if (node.Kind != JsonKind.Array)
                {
                    TypeError(node, Join(path, key), "陣列");
                    return;
                }
                for (var i = 0; i < node.Items.Count; i++)
                {
                    var itemPath = $"{Join(path, key)}[{i}]";
                    var item = node.Items[i];
                    if (item.Kind != JsonKind.Object)
                    {
                        TypeError(item, itemPath, "物件");
                        continue;
                    }
                    readItem(item, itemPath);
                }
            }

            public void Unknown(JsonNode obj, string path, params string[] known)
            {
                foreach (var member in obj.Members)
                    if (System.Array.IndexOf(known, member.Key) < 0)
                        report.Info(SceneValidationReport.UnknownField, Join(path, member.Key), "未知的欄位，已忽略");
            }
        }
    }
}

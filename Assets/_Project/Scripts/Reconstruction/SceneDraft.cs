using System;
using System.Collections.Generic;
using UnityEngine;

namespace Aquarium.Reconstruction
{
    /// <summary>
    /// 辨識服務產生的草稿（AQ-166，Services/recognition/schema/scene-draft.schema.json）與玩家的修訂。
    /// 原始推論不覆寫：玩家的修改寫在每個項目的 review，以新的 revision 存在本機（AQ-165）。
    /// 座標：box01 是校正後的缸內正規化座標（左下原點、y 向上）。
    /// </summary>
    public sealed class SceneDraft
    {
        public int draftVersion = 1;
        public int revision;
        public string serviceVersion = string.Empty, visionModel = string.Empty, promptVersion = string.Empty, catalogVersion = string.Empty;
        public string photoId = string.Empty;
        public Vector3 tankInnerSizeM = new Vector3(0.884f, 0.437f, 0.434f);
        public Vector2[] frontCornersPx = new Vector2[4];
        public float waterLevel01 = 0.92f;
        public List<Item> items = new List<Item>();
        public List<Candidate> substrateCandidates = new List<Candidate>();
        public float frontDepthM = 0.03f, backDepthM = 0.08f;
        public Look look = new Look();
        public List<Warning> warnings = new List<Warning>();
        /// <summary>玩家選的底床（空字串 = 第一個候選）。</summary>
        public string substrateReview = string.Empty;
        /// <summary>玩家調整的燈光水色（null = 用 AI 的估計）。</summary>
        public Look lookReview;

        public struct Candidate
        {
            public string catalogId;
            public float confidence;
        }

        public sealed class Look
        {
            public float colorTempK = 7000f, intensity01 = 0.75f, tannin01, turbidity01;
            public Look Clone() => (Look)MemberwiseClone();
        }

        public struct Warning
        {
            public string code;
            public Rect? box01;
        }

        public enum ReviewStatus
        {
            Pending,
            Accepted,
            Edited,
            Ignored,
        }

        /// <summary>玩家對一個項目的確認（AQ-165 清單、AQ-167 位置）。未設定的欄位沿用 AI 的推論。</summary>
        public sealed class Review
        {
            public ReviewStatus status = ReviewStatus.Pending;
            public string catalogId;
            public int? count;
            /// <summary>front／mid／back（玩家手動選擇的圖層）。</summary>
            public string layer;
            /// <summary>位置覆寫（正規化座標；y 由建構貼合底床）。</summary>
            public float? x01, z01;
            public float? sizeScale, yawDeg;
        }

        public sealed class Item
        {
            public string draftId = string.Empty;
            public string kind = "fish";
            /// <summary>identified／approximate／unknown。</summary>
            public string match = "identified";
            public List<Candidate> candidates = new List<Candidate>();
            public int? countMin, countMax, countSuggested;
            public Rect box01;
            public string layerHint;
            public string attachedTo;
            public Review review = new Review();

            public bool Ignored => review.status == ReviewStatus.Ignored;

            /// <summary>確認後的 catalogId：玩家選的、否則第一個候選；unknown 而且玩家沒有選時為 null。</summary>
            public string EffectiveCatalogId =>
                !string.IsNullOrEmpty(review.catalogId) ? review.catalogId : match != "unknown" && candidates.Count > 0 ? candidates[0].catalogId : null;

            public int EffectiveCount => Mathf.Max(1, review.count ?? countSuggested ?? 1);
        }

        public string EffectiveSubstrate => !string.IsNullOrEmpty(substrateReview) ? substrateReview : substrateCandidates.Count > 0 ? substrateCandidates[0].catalogId : string.Empty;
        public Look EffectiveLook => lookReview ?? look;

        // ------------------------------------------------------------------
        // JSON
        // ------------------------------------------------------------------

        public static SceneDraft FromJson(string json)
        {
            var root = JsonNode.Parse(json);
            var draft = new SceneDraft
            {
                draftVersion = Int(root["draftVersion"], 1),
                revision = Int(root["revision"], 0),
            };
            var pipeline = root["pipeline"];
            if (pipeline != null)
            {
                draft.serviceVersion = Str(pipeline["serviceVersion"]);
                draft.visionModel = Str(pipeline["visionModel"]);
                draft.promptVersion = Str(pipeline["promptVersion"]);
                draft.catalogVersion = Str(pipeline["catalogVersion"]);
            }
            var input = root["input"];
            if (input != null)
            {
                draft.photoId = Str(input["photoId"]);
                var size = input["tankInnerSizeM"];
                if (size != null) draft.tankInnerSizeM = new Vector3(F(size["x"]), F(size["y"]), F(size["z"]));
                var corners = input["frontCornersPx"]?.Items;
                if (corners != null && corners.Count == 4)
                    for (var i = 0; i < 4; i++) draft.frontCornersPx[i] = new Vector2((float)corners[i].Items[0].Number, (float)corners[i].Items[1].Number);
                draft.waterLevel01 = F(input["waterLevel01"], draft.waterLevel01);
            }
            foreach (var node in root["items"]?.Items ?? new List<JsonNode>())
            {
                var item = new Item
                {
                    draftId = Str(node["draftId"]),
                    kind = Str(node["kind"]),
                    match = Str(node["match"]),
                    candidates = Candidates(node["candidates"]),
                    box01 = Box(node["box01"]),
                    layerHint = node["layerHint"]?.Kind == JsonKind.String ? node["layerHint"].String : null,
                    attachedTo = node["attachedTo"]?.Kind == JsonKind.String ? node["attachedTo"].String : null,
                };
                var count = node["countEstimate"];
                if (count != null)
                {
                    item.countMin = Int(count["min"], 1);
                    item.countMax = Int(count["max"], 1);
                    item.countSuggested = Int(count["suggested"], 1);
                }
                var review = node["review"];
                if (review != null)
                {
                    Enum.TryParse(Str(review["status"]), true, out item.review.status);
                    item.review.catalogId = review["catalogId"]?.Kind == JsonKind.String ? review["catalogId"].String : null;
                    item.review.count = review["count"] != null ? Int(review["count"], 1) : (int?)null;
                    item.review.layer = review["layer"]?.Kind == JsonKind.String ? review["layer"].String : null;
                    item.review.x01 = Opt(review["x01"]);
                    item.review.z01 = Opt(review["z01"]);
                    item.review.sizeScale = Opt(review["sizeScale"]);
                    item.review.yawDeg = Opt(review["yawDeg"]);
                }
                draft.items.Add(item);
            }
            var substrate = root["substrate"];
            if (substrate != null)
            {
                draft.substrateCandidates = Candidates(substrate["candidates"]);
                draft.frontDepthM = F(substrate["frontDepthM"], draft.frontDepthM);
                draft.backDepthM = F(substrate["backDepthM"], draft.backDepthM);
                draft.substrateReview = Str(substrate["review"]);
            }
            draft.look = ReadLook(root["look"]) ?? draft.look;
            draft.lookReview = ReadLook(root["lookReview"]);
            foreach (var node in root["warnings"]?.Items ?? new List<JsonNode>())
                draft.warnings.Add(new Warning { code = Str(node["code"]), box01 = node["box01"] != null ? Box(node["box01"]) : (Rect?)null });
            return draft;
        }

        public string ToJson()
        {
            var root = JsonNode.NewObject();
            root.Set("draftVersion", JsonNode.From(draftVersion));
            root.Set("revision", JsonNode.From(revision));
            var pipeline = JsonNode.NewObject();
            pipeline.Set("serviceVersion", JsonNode.From(serviceVersion));
            pipeline.Set("visionModel", JsonNode.From(visionModel));
            pipeline.Set("promptVersion", JsonNode.From(promptVersion));
            pipeline.Set("catalogVersion", JsonNode.From(catalogVersion));
            root.Set("pipeline", pipeline);
            var input = JsonNode.NewObject();
            input.Set("photoId", JsonNode.From(photoId));
            input.Set("tankInnerSizeM", Vec(tankInnerSizeM));
            var corners = JsonNode.NewArray();
            foreach (var c in frontCornersPx) corners.Add(JsonNode.NewArray().Add(JsonNode.From(c.x)).Add(JsonNode.From(c.y)));
            input.Set("frontCornersPx", corners);
            input.Set("waterLevel01", JsonNode.From(waterLevel01));
            root.Set("input", input);
            var itemArray = JsonNode.NewArray();
            foreach (var item in items)
            {
                var node = JsonNode.NewObject();
                node.Set("draftId", JsonNode.From(item.draftId));
                node.Set("kind", JsonNode.From(item.kind));
                node.Set("match", JsonNode.From(item.match));
                node.Set("candidates", WriteCandidates(item.candidates));
                if (item.countSuggested.HasValue)
                {
                    var count = JsonNode.NewObject();
                    count.Set("min", JsonNode.From(item.countMin ?? 1));
                    count.Set("max", JsonNode.From(item.countMax ?? 1));
                    count.Set("suggested", JsonNode.From(item.countSuggested.Value));
                    node.Set("countEstimate", count);
                }
                node.Set("box01", WriteBox(item.box01));
                if (!string.IsNullOrEmpty(item.layerHint)) node.Set("layerHint", JsonNode.From(item.layerHint));
                if (!string.IsNullOrEmpty(item.attachedTo)) node.Set("attachedTo", JsonNode.From(item.attachedTo));
                if (item.review.status != ReviewStatus.Pending)
                {
                    var review = JsonNode.NewObject();
                    review.Set("status", JsonNode.From(item.review.status.ToString().ToLowerInvariant()));
                    if (!string.IsNullOrEmpty(item.review.catalogId)) review.Set("catalogId", JsonNode.From(item.review.catalogId));
                    if (item.review.count.HasValue) review.Set("count", JsonNode.From(item.review.count.Value));
                    if (!string.IsNullOrEmpty(item.review.layer)) review.Set("layer", JsonNode.From(item.review.layer));
                    if (item.review.x01.HasValue) review.Set("x01", JsonNode.From(item.review.x01.Value));
                    if (item.review.z01.HasValue) review.Set("z01", JsonNode.From(item.review.z01.Value));
                    if (item.review.sizeScale.HasValue) review.Set("sizeScale", JsonNode.From(item.review.sizeScale.Value));
                    if (item.review.yawDeg.HasValue) review.Set("yawDeg", JsonNode.From(item.review.yawDeg.Value));
                    node.Set("review", review);
                }
                itemArray.Add(node);
            }
            root.Set("items", itemArray);
            var substrate = JsonNode.NewObject();
            substrate.Set("candidates", WriteCandidates(substrateCandidates));
            substrate.Set("frontDepthM", JsonNode.From(frontDepthM));
            substrate.Set("backDepthM", JsonNode.From(backDepthM));
            if (!string.IsNullOrEmpty(substrateReview)) substrate.Set("review", JsonNode.From(substrateReview));
            root.Set("substrate", substrate);
            root.Set("look", WriteLook(look));
            if (lookReview != null) root.Set("lookReview", WriteLook(lookReview));
            var warningArray = JsonNode.NewArray();
            foreach (var warning in warnings)
            {
                var node = JsonNode.NewObject();
                node.Set("code", JsonNode.From(warning.code));
                if (warning.box01.HasValue) node.Set("box01", WriteBox(warning.box01.Value));
                warningArray.Add(node);
            }
            root.Set("warnings", warningArray);
            return root.ToJson();
        }

        private static string Str(JsonNode node) => node?.Kind == JsonKind.String ? node.String : string.Empty;
        private static int Int(JsonNode node, int fallback) => node?.Kind == JsonKind.Number ? (int)node.Number : fallback;
        private static float F(JsonNode node, float fallback = 0f) => node?.Kind == JsonKind.Number ? (float)node.Number : fallback;
        private static float? Opt(JsonNode node) => node?.Kind == JsonKind.Number ? (float)node.Number : (float?)null;

        private static Rect Box(JsonNode node) => node == null ? default : Rect.MinMaxRect(F(node["xMin"]), F(node["yMin"]), F(node["xMax"]), F(node["yMax"]));

        private static JsonNode WriteBox(Rect r)
        {
            var node = JsonNode.NewObject();
            node.Set("xMin", JsonNode.From(r.xMin));
            node.Set("yMin", JsonNode.From(r.yMin));
            node.Set("xMax", JsonNode.From(r.xMax));
            node.Set("yMax", JsonNode.From(r.yMax));
            return node;
        }

        private static JsonNode Vec(Vector3 v)
        {
            var node = JsonNode.NewObject();
            node.Set("x", JsonNode.From(v.x));
            node.Set("y", JsonNode.From(v.y));
            node.Set("z", JsonNode.From(v.z));
            return node;
        }

        private static List<Candidate> Candidates(JsonNode node)
        {
            var list = new List<Candidate>();
            foreach (var c in node?.Items ?? new List<JsonNode>()) list.Add(new Candidate { catalogId = Str(c["catalogId"]), confidence = F(c["confidence"]) });
            return list;
        }

        private static JsonNode WriteCandidates(List<Candidate> candidates)
        {
            var array = JsonNode.NewArray();
            foreach (var c in candidates)
            {
                var node = JsonNode.NewObject();
                node.Set("catalogId", JsonNode.From(c.catalogId));
                node.Set("confidence", JsonNode.From(c.confidence));
                array.Add(node);
            }
            return array;
        }

        private static Look ReadLook(JsonNode node) => node == null ? null : new Look
        {
            colorTempK = F(node["colorTempK"], 7000f), intensity01 = F(node["intensity01"], 0.75f), tannin01 = F(node["tannin01"]), turbidity01 = F(node["turbidity01"]),
        };

        private static JsonNode WriteLook(Look look)
        {
            var node = JsonNode.NewObject();
            node.Set("colorTempK", JsonNode.From(look.colorTempK));
            node.Set("intensity01", JsonNode.From(look.intensity01));
            node.Set("tannin01", JsonNode.From(look.tannin01));
            node.Set("turbidity01", JsonNode.From(look.turbidity01));
            return node;
        }
    }
}

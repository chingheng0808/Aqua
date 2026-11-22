using System;
using System.Collections.Generic;
using Aquarium.Lighting;
using Aquarium.Simulation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aquarium.Editor.Setup
{
    /// <summary>
    /// 水質模型（AQ-110）的固定步長驗證：以示範的日夜週期光照模擬數十個遊戲日，檢查各因子的趨勢方向、
    /// 數值範圍、魚的健康，以及元件在 30／60／120 fps 與不同加速倍率下結果一致。不更動場景與資產。
    /// </summary>
    public static class ValidateWaterQuality
    {
        [MenuItem("Aquarium/Validation/Validate Water Quality")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[Aquarium] 請先停止 Play 再執行水質驗證。");
                return;
            }
            var temporary = new List<Object>();
            try
            {
                var profile = ScriptableObject.CreateInstance<WaterQualityProfile>();
                temporary.Add(profile);
                var cycle = AssetDatabase.LoadAssetAtPath<DayCycleProfile>(BuildShowcaseScene.DayCyclePath);
                Require(cycle != null, "找不到日夜週期設定，請先執行 Build Showcase Scene");
                var reports = new List<string>
                {
                    Trends(profile, cycle),
                    Balance(profile, cycle),
                    Bounds(profile, cycle),
                    Health(profile, cycle),
                    FrameInvariance(profile, cycle, temporary),
                    Appearance(temporary),
                    Actions(profile, temporary),
                };
                Debug.Log("[AQ-110] 水質驗證通過：\n  " + string.Join("\n  ", reports));
            }
            catch (Exception exception)
            {
                Debug.LogError(exception.Message);
            }
            finally
            {
                foreach (var o in temporary) if (o != null) Object.DestroyImmediate(o);
            }
        }

        /// <summary>以模型直接模擬 days 天，每天 9 點餵 feedPerDay 份；光照取日夜週期（燈具倍率 lightScale）。</summary>
        /// <param name="maintainEveryDays">每隔幾天的 10 點換水 30% 並刷玻璃（AQ-117）；0 = 不維護。</param>
        private static WaterQualityState Simulate(WaterQualityProfile p, DayCycleProfile cycle, WaterQualityInputs input, float days,
            float feedPerDay = 1f, WaterQualityState? start = null, int maintainEveryDays = 0)
        {
            var s = start ?? WaterQualityState.Fresh;
            var step = p.stepHours;
            var steps = Mathf.RoundToInt(days * 24f / step);
            var hour = 8f;
            for (var i = 0; i < steps; i++)
            {
                var before = hour;
                hour = Mathf.Repeat(hour + step, 24f);
                if (feedPerDay > 0f && before < 9f && hour >= 9f) WaterQualityModel.Feed(ref s, p, feedPerDay);
                var day = Mathf.FloorToInt(i * step / 24f);
                if (maintainEveryDays > 0 && before < 10f && hour >= 10f && day % maintainEveryDays == maintainEveryDays - 1)
                {
                    WaterQualityModel.ChangeWater(ref s, 0.3f);
                    WaterQualityModel.ScrubGlass(ref s);
                }
                WaterQualityModel.Step(ref s, input, p, cycle.Evaluate(Mathf.Repeat(before + step * 0.5f, 24f)).Intensity, step);
            }
            return s;
        }

        private static WaterQualityInputs Tank(float load, float plants, float filtration, float wood = 0f, float light = 1f) =>
            new WaterQualityInputs { FishLoad = load, PlantCover = plants, Filtration = filtration, Wood = wood, Aeration = 1f, LightScale = light };

        private static string Trends(WaterQualityProfile p, DayCycleProfile cycle)
        {
            // 有過濾器、水草茂密、每天餵一次：一個月保持清澈，玻璃慢慢長出薄膜。
            var clean = Simulate(p, cycle, Tank(0.4f, 1f, 0.6f), 30f);
            Require(clean.turbidity < 0.15f && clean.algae < 0.25f && clean.nutrients < 0.3f,
                $"照顧良好的缸一個月後不夠清澈（濁度 {clean.turbidity:F2}、藻類 {clean.algae:F2}、養分 {clean.nutrients:F2}）");
            Require(clean.glassDirt > 0.03f && clean.glassDirt < 0.5f, $"照顧良好的缸玻璃髒污應慢慢累積（{clean.glassDirt:F2}）");

            // 沒過濾器、沒水草、強光：兩週內明顯變綠，玻璃也更髒。
            var neglected = Simulate(p, cycle, Tank(0.5f, 0f, 0f, light: 1.5f), 14f);
            Require(neglected.algae > 0.5f, $"疏於照顧的缸兩週後沒有變綠（藻類 {neglected.algae:F2}）");
            Require(neglected.glassDirt > clean.glassDirt * 1.5f, $"疏於照顧的缸玻璃應明顯比照顧良好的缸髒（{neglected.glassDirt:F2} vs {clean.glassDirt:F2}）");
            var week = Simulate(p, cycle, Tank(0.5f, 0f, 0f, light: 1.5f), 7f);
            Require(week.algae > 0.2f, $"疏於照顧的缸一週後應開始變綠（藻類 {week.algae:F2}）");

            // 餵太多：一週內混濁。
            var overfed = Simulate(p, cycle, Tank(0.4f, 0.5f, 0f), 7f, feedPerDay: 3f);
            Require(overfed.turbidity > 0.35f && overfed.nutrients > clean.nutrients, $"餵太多時應混濁（濁度 {overfed.turbidity:F2}）");

            // 單因子的方向：過濾越強越清、光越強藻越多、水草越多藻越少、沉木越多越茶。
            var noFilter = Simulate(p, cycle, Tank(0.4f, 0.5f, 0f), 20f);
            var filtered = Simulate(p, cycle, Tank(0.4f, 0.5f, 1f), 20f);
            Require(filtered.turbidity < noFilter.turbidity, "過濾越強應越清");
            var dim = Simulate(p, cycle, Tank(0.4f, 0.3f, 0.6f, light: 0.5f), 20f);
            var bright = Simulate(p, cycle, Tank(0.4f, 0.3f, 0.6f, light: 1.5f), 20f);
            Require(bright.algae > dim.algae, "光越強藻類應越多");
            var bare = Simulate(p, cycle, Tank(0.4f, 0f, 0.6f), 20f);
            var planted = Simulate(p, cycle, Tank(0.4f, 1f, 0.6f), 20f);
            Require(planted.algae < bare.algae, "水草越多藻類應越少");

            // 沉木：單寧上升；活性碳作用中快速下降。
            var tea = Simulate(p, cycle, Tank(0.4f, 1f, 0.6f, wood: 2f), 20f);
            Require(tea.tannin > 0.3f, $"兩件沉木 20 天後單寧應明顯（{tea.tannin:F2}）");
            var carbon = tea;
            carbon.carbonHours = 72f;
            carbon = Simulate(p, cycle, Tank(0.4f, 1f, 0.6f, wood: 2f), 3f, start: carbon);
            Require(carbon.tannin < tea.tannin * 0.4f, $"活性碳作用 3 天後單寧應大幅下降（{tea.tannin:F2} → {carbon.tannin:F2}）");

            return $"照顧良好 30 天：濁度 {clean.turbidity:F2}、藻類 {clean.algae:F2}、玻璃 {clean.glassDirt:F2}；" +
                   $"疏於照顧：7 天藻類 {week.algae:F2}、14 天 {neglected.algae:F2}（玻璃 {neglected.glassDirt:F2}）；餵太多 7 天濁度 {overfed.turbidity:F2}；" +
                   $"兩件沉木 20 天單寧 {tea.tannin:F2}、活性碳 3 天後 {carbon.tannin:F2}；過濾、光照、水草的方向正確";
        }

        /// <summary>
        /// 平衡（AQ-117），以示範缸（19 條魚、水草茂密、兩件沉木）為準：不維護（沒有過濾器、不換水、不刷玻璃，每天餵）
        /// 三天開始偏綠、一週明顯變綠、兩週玻璃長滿藻斑；有圓桶過濾器並每週換水刷玻璃的缸一個月都保持清澈。
        /// </summary>
        private static string Balance(WaterQualityProfile p, DayCycleProfile cycle)
        {
            var neglect = Tank(0.49f, 1f, 0f, wood: 1.9f);
            neglect.Aeration = 0f;
            var kept = Tank(0.49f, 1f, 1f, wood: 1.9f);
            var n3 = Simulate(p, cycle, neglect, 3f);
            var n7 = Simulate(p, cycle, neglect, 7f);
            var n14 = Simulate(p, cycle, neglect, 14f);
            var n30 = Simulate(p, cycle, neglect, 30f);
            Require(n3.algae > 0.15f && n7.algae > 0.35f, $"不維護的示範缸應在幾天內變綠（3 天 {n3.algae:F2}、7 天 {n7.algae:F2}）");
            Require(n14.glassDirt > 0.5f && n30.glassDirt > 0.8f, $"不維護的示範缸玻璃應長滿藻斑（14 天 {n14.glassDirt:F2}、30 天 {n30.glassDirt:F2}）");
            var worst = 0f;
            var worstGlass = 0f;
            for (var d = 1; d <= 30; d++)
            {
                var k = Simulate(p, cycle, kept, d, maintainEveryDays: 7);
                worst = Mathf.Max(worst, k.algae);
                worstGlass = Mathf.Max(worstGlass, k.glassDirt);
            }
            Require(worst < 0.15f && worstGlass < 0.1f, $"有維護的示範缸應一直保持清澈（藻類最高 {worst:F2}、玻璃最高 {worstGlass:F2}）");
            return $"示範缸不維護：藻類 3 天 {n3.algae:F2}、7 天 {n7.algae:F2}、14 天 {n14.algae:F2}、30 天 {n30.algae:F2}，玻璃 14 天 {n14.glassDirt:F2}、30 天 {n30.glassDirt:F2}，單寧 30 天 {n30.tannin:F2}；" +
                   $"圓桶過濾＋每週換水刷玻璃：30 天內藻類最高 {worst:F2}、玻璃最高 {worstGlass:F2}";
        }

        private static string Bounds(WaterQualityProfile p, DayCycleProfile cycle)
        {
            var extreme = Simulate(p, cycle, Tank(10f, 0f, 0f, wood: 50f, light: 2f), 60f, feedPerDay: 10f);
            foreach (var (name, value) in new[]
                     {
                         ("濁度", extreme.turbidity), ("藻類", extreme.algae), ("單寧", extreme.tannin),
                         ("玻璃", extreme.glassDirt), ("養分", extreme.nutrients),
                     })
                Require(!float.IsNaN(value) && value >= 0f && value <= 1f, $"極端條件下{name}超出範圍（{value}）");
            return $"極端條件 60 天（負荷 10、沉木 50、光照 2 倍、每天餵 10 份）：所有數值都在 0～1";
        }

        private static string Health(WaterQualityProfile p, DayCycleProfile cycle)
        {
            var good = Tank(0.4f, 1f, 0.6f);
            var clean = Simulate(p, cycle, good, 5f);
            var healthyTarget = WaterQualityModel.HealthTarget(clean, good, p);
            Require(healthyTarget > 0.9f, $"水質良好時健康目標應接近 1（{healthyTarget:F2}）");

            // 五天沒餵：健康目標下降，魚漸漸變差；恢復餵食後慢慢回來。
            var hungry = Simulate(p, cycle, good, 5f, feedPerDay: 0f);
            var hungryTarget = WaterQualityModel.HealthTarget(hungry, good, p);
            Require(hungryTarget < 0.6f, $"五天沒餵健康目標應明顯下降（{hungryTarget:F2}）");

            var bad = Simulate(p, cycle, Tank(0.8f, 0f, 0f, light: 1.5f), 20f, feedPerDay: 2f);
            var badTarget = WaterQualityModel.HealthTarget(bad, Tank(0.8f, 0f, 0f), p);
            Require(badTarget < 0.6f, $"水質惡化時健康目標應下降（{badTarget:F2}）");

            var health = 1f;
            for (var h = 0; h < 72; h++) health = WaterQualityModel.StepHealth(health, badTarget, 0.5f, p, 1f);
            var declined = health;
            for (var h = 0; h < 72; h++) health = WaterQualityModel.StepHealth(health, healthyTarget, 0.5f, p, 1f);
            Require(declined < 0.75f && health > declined + 0.2f, $"健康應在惡化時下降、改善後恢復（{declined:F2} → {health:F2}）");
            // 恢復比下降慢；個體差異讓同樣的水質下健康略有不同。
            var fast = 1f - WaterQualityModel.StepHealth(1f, 0f, 0.5f, p, 10f);
            var slow = WaterQualityModel.StepHealth(0f, 1f, 0.5f, p, 10f);
            Require(fast > slow, "健康下降應比恢復快");
            var hardy = WaterQualityModel.StepHealth(0.5f, 0.5f, 1f, p, 200f);
            var frail = WaterQualityModel.StepHealth(0.5f, 0.5f, 0f, p, 200f);
            Require(hardy > frail, "個體差異沒有作用");
            // 大步長不會越過目標值。
            Require(Mathf.Abs(WaterQualityModel.StepHealth(1f, 0.3f, 0.5f, p, 1e6f) - 0.3f) < 1e-4f, "大步長時健康越過了目標值");
            return $"健康目標：水質良好 {healthyTarget:F2}、五天沒餵 {hungryTarget:F2}、水質惡化 {badTarget:F2}；三天內 1 → {declined:F2}，改善後三天回到 {health:F2}；下降比恢復快、個體差異有效";
        }

        /// <summary>元件：同樣的遊戲時間以 30／60／120 fps、不同加速倍率與一次前進推進，結果一致。</summary>
        private static string FrameInvariance(WaterQualityProfile p, DayCycleProfile cycle, List<Object> temporary)
        {
            WaterQualityState Run(float fps, float timeScale, float gameHours, bool single)
            {
                var go = new GameObject("__AQ110Quality") { hideFlags = HideFlags.HideAndDontSave };
                temporary.Add(go);
                var quality = go.AddComponent<WaterQuality>();
                quality.Configure(p, null, cycle, null, null, null);
                var serialized = new SerializedObject(quality);
                serialized.FindProperty("fallbackTimeScale").floatValue = timeScale;
                serialized.FindProperty("fallbackHour").floatValue = 8f;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                quality.OverrideInputs(Tank(0.5f, 0.2f, 0.3f, wood: 1f));
                if (single) quality.AdvanceHours(gameHours);
                else
                {
                    var realSeconds = gameHours * 3600f / timeScale;
                    var frames = Mathf.RoundToInt(realSeconds * fps);
                    for (var i = 0; i < frames; i++) quality.Advance(1f / fps);
                }
                Require(Math.Abs(quality.ElapsedHours - gameHours) <= p.stepHours + 1e-3, $"累計時間不對（{quality.ElapsedHours:F2} 小時）");
                return quality.State;
            }

            const float hours = 48f;
            var reference = Run(0f, 60f, hours, true);
            var worst = 0f;
            foreach (var (fps, scale) in new[] { (30f, 60f), (60f, 60f), (120f, 60f), (60f, 600f), (30f, 3600f) })
            {
                var s = Run(fps, scale, hours, false);
                worst = Mathf.Max(worst, Mathf.Max(Mathf.Abs(s.algae - reference.algae), Mathf.Max(Mathf.Abs(s.turbidity - reference.turbidity),
                    Mathf.Max(Mathf.Abs(s.tannin - reference.tannin), Mathf.Abs(s.glassDirt - reference.glassDirt)))));
            }
            Require(worst < 1e-4f, $"不同幀率或加速倍率的結果不一致（最大差 {worst:E1}）");
            // 模型本身也要與同樣光照時程的直接積分一致（元件的時刻對齊正確）。
            var direct = Simulate(p, cycle, Tank(0.5f, 0.2f, 0.3f, wood: 1f), hours / 24f, feedPerDay: 0f,
                start: WaterQualityState.Fresh);
            Require(Mathf.Abs(direct.algae - reference.algae) < 1e-3f, $"元件的光照時刻與直接積分不一致（藻類 {reference.algae:F4} vs {direct.algae:F4}）");
            return $"元件：遊戲 48 小時以一次前進、30／60／120 fps（60 倍）、60 fps（600 倍）、30 fps（3600 倍）推進，最大差 {worst:E1}；與直接積分一致";
        }

        /// <summary>
        /// 水色（AQ-111）：水質乾淨時吸收、濃度與散射色調和場景原本的完全相同；綠水時綠光穿透最多、
        /// 茶水時紅光比藍光多很多且能見度大致維持、混濁時濃度與散射亮度明顯上升。以 45 cm 的視線計算穿透率。
        /// </summary>
        private static string Appearance(List<Object> temporary)
        {
            var go = new GameObject("__AQ111Appearance") { hideFlags = HideFlags.HideAndDontSave };
            temporary.Add(go);
            go.AddComponent<UnityEngine.Rendering.Volume>();
            var appearance = go.AddComponent<WaterAppearance>();
            var baseAbsorption = new Vector3(0.75f, 0.36f, 0.55f);
            appearance.Configure(null, null, null, baseAbsorption, 1f);
            const float path = 0.45f;
            Vector3 Transmit(Vector3 k, float d) => new Vector3(Mathf.Exp(-k.x * d * path), Mathf.Exp(-k.y * d * path), Mathf.Exp(-k.z * d * path));

            appearance.Evaluate(WaterQualityState.Fresh, out var cleanK, out var cleanD, out var cleanTint);
            Require(cleanK == baseAbsorption && Mathf.Approximately(cleanD, 1f) && cleanTint == Color.white, "水質乾淨時水色與原本不同");
            var clean = Transmit(cleanK, cleanD);

            appearance.Evaluate(new WaterQualityState { algae = 0.8f }, out var k, out var d, out var tint);
            var green = Transmit(k, d);
            Require(green.y > green.x * 2f && green.y > green.z * 2f && tint.g > tint.r && tint.g > tint.b,
                $"綠水時綠光應穿透最多（{green}）");
            Require(green.y < clean.y, "綠水的能見度應下降");

            appearance.Evaluate(new WaterQualityState { tannin = 0.8f }, out k, out d, out tint);
            var tea = Transmit(k, d);
            Require(tea.x > tea.z * 4f && tint.r > tint.b, $"茶水時紅光應遠多於藍光（{tea}）");
            Require(tea.x > clean.x * 0.6f, $"茶水的能見度應大致維持（紅光 {clean.x:F2} → {tea.x:F2}）");

            appearance.Evaluate(new WaterQualityState { turbidity = 0.8f }, out k, out d, out tint);
            Require(d > 2.5f && tint.r > 3f && tint.g > 2f && tint.b > 2f, $"混濁時濃度與散射亮度應明顯上升（濃度 {d:F2}）");
            var murky = Transmit(k, d);

            // 玻璃藻斑（AQ-112）：TankGlass 編譯無誤；停止 Play 後全域髒污為 0，其他場景的玻璃保持乾淨。
            var glass = Shader.Find("Aquarium/TankGlass");
            Require(glass != null && !ShaderUtil.ShaderHasError(glass), "TankGlass shader 有編譯錯誤");
            Require(Shader.GetGlobalFloat("_AquaGlassDirt") == 0f, "停止 Play 後玻璃髒污的全域值沒有歸零");
            return $"水色：乾淨時與原本相同；45 cm 穿透率 乾淨 ({clean.x:F2}, {clean.y:F2}, {clean.z:F2})、綠水 ({green.x:F2}, {green.y:F2}, {green.z:F2})、" +
                   $"茶水 ({tea.x:F2}, {tea.y:F2}, {tea.z:F2})、混濁 ({murky.x:F2}, {murky.y:F2}, {murky.z:F2})，濃度 {d:F2}；玻璃藻斑 shader 正常、Play 外不殘留";
        }

        /// <summary>
        /// 耗材與維護（AQ-115）：換水依比例降低水中的東西、玻璃不變；除藻劑讓藻類大幅下降；活性碳之後持續降低單寧；
        /// 刷玻璃讓髒污歸零；餵食重設飢餓；耗材使用時扣庫存、沒有時不做事；飼料在水面撒下並在沉下後淡出。
        /// </summary>
        private static string Actions(WaterQualityProfile p, List<Object> temporary)
        {
            var dirty = new WaterQualityState { turbidity = 0.6f, algae = 0.7f, tannin = 0.5f, nutrients = 0.6f, glassDirt = 0.8f, hoursSinceFed = 60f };
            var s = dirty;
            WaterQualityModel.ChangeWater(ref s, 0.3f);
            Require(Mathf.Abs(s.turbidity - 0.42f) < 1e-4f && Mathf.Abs(s.algae - 0.49f) < 1e-4f && Mathf.Abs(s.tannin - 0.35f) < 1e-4f &&
                    Mathf.Approximately(s.glassDirt, 0.8f), "換水 30% 的結果不對");
            s = dirty;
            WaterQualityModel.RemoveAlgae(ref s, 0.5f);
            Require(s.algae < dirty.algae * 0.7f && s.turbidity > dirty.turbidity, $"除藻劑應讓藻類大幅下降、水短暫變混濁（藻類 {s.algae:F2}）");
            s = dirty;
            WaterQualityModel.ScrubGlass(ref s);
            Require(s.glassDirt == 0f && s.turbidity > dirty.turbidity, "刷玻璃應讓髒污歸零、刮下的藻屑讓水稍微混濁");
            s = dirty;
            WaterQualityModel.AddCarbon(ref s, 0.6f);
            Require(Mathf.Approximately(s.carbonHours, 57.6f), $"活性碳的作用時間不對（{s.carbonHours:F1} 小時）");
            var before = s.tannin;
            var input = new WaterQualityInputs { Wood = 2f, LightScale = 1f };
            for (var h = 0; h < 48; h++) WaterQualityModel.Step(ref s, input, p, 0.5f, 1f);
            var without = dirty;
            for (var h = 0; h < 48; h++) WaterQualityModel.Step(ref without, input, p, 0.5f, 1f);
            var carbonTannin = s.tannin;
            Require(carbonTannin < before * 0.3f && carbonTannin < without.tannin * 0.3f, $"活性碳作用中單寧應快速下降（{before:F2} → {carbonTannin:F2}，沒放 {without.tannin:F2}）");
            s = dirty;
            WaterQualityModel.Feed(ref s, p, 1f);
            Require(s.hoursSinceFed == 0f, "餵食應重設飢餓時間");

            // 耗材扣庫存：用一次少一次，用完後不再有效果。
            var catalog = AssetDatabase.LoadAssetAtPath<Aquarium.Shop.ShopCatalog>(BuildShopCatalog.CatalogPath);
            var economy = AssetDatabase.LoadAssetAtPath<Aquarium.Shop.EconomySettings>(BuildShopCatalog.EconomyPath);
            Require(catalog != null && economy != null, "請先執行 Build Shop Catalog");
            catalog.TryGet("consumable.algae_remover", out var remover);
            catalog.TryGet("consumable.fish_food", out var food);
            var go = new GameObject("__AQ115Maintenance") { hideFlags = HideFlags.HideAndDontSave };
            temporary.Add(go);
            var quality = go.AddComponent<WaterQuality>();
            quality.Configure(p, null, null, null, null, null);
            var game = go.AddComponent<Aquarium.Shop.AquariumGame>();
            game.Configure(catalog, economy);
            var flakesObject = new GameObject("Flakes") { hideFlags = HideFlags.HideAndDontSave };
            temporary.Add(flakesObject);
            var flakes = flakesObject.AddComponent<Aquarium.Water.FoodFlakes>();
            flakes.Configure(AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/Atmosphere_Particles.mat"));
            // 餵食動作依水體求撒食中心；驗證不能依賴目前開啟的場景是否有魚缸。
            var waterObject = new GameObject("__AQ115Water") { hideFlags = HideFlags.HideAndDontSave };
            temporary.Add(waterObject);
            waterObject.AddComponent<Aquarium.Water.WaterBody>().Configure(Vector3.zero, new Vector3(0.9f, 0.45f, 0.45f));
            var maintenance = go.AddComponent<Aquarium.Shop.MaintenanceActions>();
            maintenance.Configure(game, quality, flakes);
            quality.State = dirty;
            game.Inventory.Add(remover.Id, 1);
            maintenance.Use(remover);
            Require(quality.State.algae < dirty.algae && game.Inventory.Count(remover.Id) == 0, "使用除藻劑應扣一次並降低藻類");
            var afterFirst = quality.State.algae;
            maintenance.Use(remover);
            Require(Mathf.Approximately(quality.State.algae, afterFirst), "除藻劑用完後不應再有效果");
            game.Inventory.Add(food.Id, 2);
            maintenance.Use(food);
            Require(quality.State.hoursSinceFed == 0f && game.Inventory.Count(food.Id) == 1, "餵食應扣一次並重設飢餓時間");
            Require(flakes.EmittedCount > 0 && flakes.AliveCount == flakes.EmittedCount, "餵食時水面應撒下飼料");
            waterObject.SetActive(false);
            // 沒有水體與底砂時沉不到底，最長 70 秒後開始淡出（AQ-121：沉到底砂的飼料留給鼠魚吃）。
            for (var i = 0; i < 80 * 30; i++) flakes.Step(1f / 30f);
            Require(flakes.AliveCount == 0, $"飼料沉下後應淡出（剩 {flakes.AliveCount} 片）");
            var changed = maintenance.ChangeWater();
            Require(quality.State.turbidity < dirty.turbidity, "換水按鈕沒有作用：" + changed);
            maintenance.ScrubGlass();
            Require(quality.State.glassDirt == 0f, "刷玻璃按鈕沒有作用");
            // 編輯模式不會呼叫 OnDisable：手動釋放飼料的網格。
            var flakesMesh = flakesObject.GetComponent<MeshFilter>().sharedMesh;
            if (flakesMesh != null) Object.DestroyImmediate(flakesMesh);
            return $"動作：換水 30% 依比例下降且玻璃不變、除藻劑藻類 {dirty.algae:F2} → {afterFirst:F2}、活性碳兩天內單寧 {before:F2} → {carbonTannin:F2}（沒放 {without.tannin:F2}）、刷玻璃歸零、餵食重設飢餓；" +
                   $"耗材用一次扣一次、用完無效；飼料撒下 {flakes.EmittedCount} 片、80 秒內全部淡出";
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException("[AQ-110] " + message);
        }
    }
}

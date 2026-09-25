using Aquarium.Fish;
using Aquarium.Tank;
using UnityEditor;
using UnityEngine;

namespace Aquarium.Editor.Setup
{
    public static class ValidateFishResponses
    {
        [MenuItem("Aquarium/Validation/Validate Fish Responses")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new System.InvalidOperationException("請先停止 Play。");
            var random = Random.state;
            try
            {
                using (var f = new ValidateFishFlock.Fixture(10, SwimObstacleShape.Sphere))
                {
                    var school = f.School;
                    var first = f.Motors[0];
                    var source = first.transform.position;
                    school.EmitStartle(source, .001f);
                    school.Simulate(1f / 60f);
                    Require(school.GetStartleLevel(0) > .99f, "近處受驚未觸發");
                    for (var i = 1; i < 10; i++) Require(school.GetStartleLevel(i) == 0f, "遠處也受驚");
                    var level = school.GetStartleLevel(0);
                    for (var frame = 0; frame < 60; frame++) school.Simulate(1f / 60f);
                    Require(Mathf.Abs(school.GetStartleLevel(0) - level * Mathf.Exp(-f.Profile.StartleDecayRate)) < .0001f, "衰減不是物種指定的指數曲線");
                    // 受驚約 3 秒後要交回衝刺滑行節奏：3.5～6 秒之間必須出現滑行幀，不能一直被強制衝刺。
                    var coasted = false;
                    for (var frame = 60; frame < 360; frame++)
                    {
                        school.Simulate(1f / 60f);
                        if (frame >= 210 && !first.IsBursting) coasted = true;
                    }
                    Require(coasted, "受驚 6 秒後仍持續強制衝刺，沒有恢復巡航節奏");
                    // 連續超過環形緩衝容量，不得配置或丟失最後一個事件。
                    var before = System.GC.GetAllocatedBytesForCurrentThread();
                    for (var i = 0; i < 40; i++) school.EmitStartle(f.Motors[i % 10].transform.position, .001f);
                    var allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;
                    school.Simulate(1f / 60f);
                    Require(allocated == 0 && school.GetStartleLevel(9) > .99f, "連點事件配置或遺失");
                    var normal = new FishSteeringParams(f.Profile, FishNavigationSettings.Default, 1f, 0);
                    var startled = new FishSteeringParams(f.Profile, FishNavigationSettings.Default, 1f, 0, 1f);
                    Require(startled.SchoolingTightness > normal.SchoolingTightness && startled.SeparationRadius < normal.SeparationRadius && startled.MaxTurnRate > normal.MaxTurnRate, "受驚未聚緊或提高轉速");
                    var agent = f.Motors[3].GetComponent<FishAgent>();
                    school.Unregister(agent);
                    Require(school.Count == 9 && f.Motors[9].GetComponent<FishAgent>().Index == 3, "註銷未填補槽位");
                    Require(school.Register(agent) == 9 && school.Count == 10, "重新註冊失敗");
                }
                using (var f = new ValidateFishFlock.Fixture(30, SwimObstacleShape.Sphere))
                {
                    f.School.UnregisterObstacle(f.Obstacle);
                    ValidateFishSchooling.Set(f.Profile, "preferredDepthMin", .7f);
                    ValidateFishSchooling.Set(f.Profile, "preferredDepthMax", .95f);
                    ValidateFishSchooling.Set(f.Profile, "schoolingTightness", 0f);
                    var before = AverageDepth(f);
                    for (var i = 0; i < 2400; i++) f.School.Simulate(1f / 60f);
                    var after = AverageDepth(f);
                    // 對應 AQ-20 驗收 #4「集中在缸子上半部，且是游上去的」。
                    // 不要求全部擠進 0.7～0.95：扣掉魚體留白後只剩約 5 公分，
                    // 30 條魚保持分離放不進去，只有互相重疊才做得到。
                    var lowest = 1f;
                    foreach (var motor in f.Motors)
                        lowest = Mathf.Min(lowest, (motor.transform.position.y - f.Bounds.WorldBounds.min.y) / f.Bounds.WorldBounds.size.y);
                    Require(lowest > .5f && after > before + .15f, $"泳層沒有逐步上移（平均 {before:F3} → {after:F3}，最低 {lowest:F3}）");
                    Debug.Log($"[AQ-20/22] 局部受驚、距離隔離、指數衰減、40次連點零配置、受驚聚緊／轉速、註銷重註冊通過；上層泳深 {before:F3} → {after:F3}。");
                }
                var loose = Alignment(0f);
                var tight = Alignment(1f);
                Debug.Log($"[AQ-20] 30魚同種鄰居航向點積：獨游 {loose:F3}、群游 {tight:F3}");
                Require(tight > loose + .05f, "緊密群游沒有提高航向一致性");
                Dispersion();
                GlassTap();
            }
            finally { Random.state = random; }
        }
        /// <summary>
        /// 緊密度 0.9 → 0 時魚群要散開：每條魚身邊的同伴要明顯變少，而不只是航向變亂。
        /// 曾經 0.9 時就鬆散地鋪滿泳層，切到 0 看不出差別。
        ///
        /// 量的是局部密度（3 體長內的同伴數），不是離質心的距離：
        /// 獨居魚在隨機目標點之間游動，路徑會集中經過缸中央，整體分布本來就拉不開，
        /// 肉眼看到的「成群／散開」是身邊有沒有同伴。
        /// </summary>
        private static void Dispersion()
        {
            using (var f = new ValidateFishFlock.Fixture(30, SwimObstacleShape.Sphere))
            {
                f.School.UnregisterObstacle(f.Obstacle);
                // 群游是混沌系統，單一時間點的量測會跳動，取 10 秒內每 0.5 秒一次的平均。
                ValidateFishSchooling.Set(f.Profile, "schoolingTightness", .9f);
                for (var i = 0; i < 1200; i++) f.School.Simulate(1f / 60f);
                var schooled = AverageCrowding(f, 600);
                ValidateFishSchooling.Set(f.Profile, "schoolingTightness", 0f);
                for (var i = 0; i < 600; i++) f.School.Simulate(1f / 60f);
                var scattered = AverageCrowding(f, 600);
                Debug.Log($"[AQ-20] 30 魚平均每條 3 體長內的同伴數（10 秒平均）：緊密度 0.9 為 {schooled:F1}，切到 0 後 10～20 秒為 {scattered:F1}");
                Require(scattered < schooled * .6f, "緊密度切到 0 後魚群沒有明顯散開");
            }
        }

        /// <summary>
        /// 敲魚群正前方的玻璃：大部分的魚要明顯受驚，1 秒後速度要是平常的兩倍以上，約 3 秒後回落。
        /// 曾經半徑太小又線性衰減，30 條只有 2 條強烈受驚、速度只提高 1.6 倍。
        /// </summary>
        private static void GlassTap()
        {
            using (var f = new ValidateFishFlock.Fixture(30, SwimObstacleShape.Sphere))
            {
                f.School.UnregisterObstacle(f.Obstacle);
                for (var i = 0; i < 1200; i++) f.School.Simulate(1f / 60f);
                var water = f.Bounds.WorldBounds;
                // 敲擊效果取決於當下魚群在哪裡（靠近後玻璃時最容易被卡住），
                // 所以在三個時間點各敲一次，每次都要達標。
                for (var tap = 0; tap < 3; tap++)
                {
                    for (var i = 0; i < 900; i++) f.School.Simulate(1f / 60f);
                    var baseline = AverageSpeed(f);
                    var center = Vector3.zero;
                    foreach (var motor in f.Motors) center += motor.transform.position;
                    center /= f.Motors.Length;
                    // 模擬玩家敲魚群正前方的玻璃：命中點在前玻璃（攝影機側，-z）內表面、對準魚群中心。
                    // 半徑與 TankTapInput 的預設值一致。
                    f.School.EmitStartle(new Vector3(center.x, center.y, water.min.z), TapRadius);
                    f.School.Simulate(1f / 60f);
                    var strong = 0;
                    for (var i = 0; i < 30; i++) if (f.School.GetStartleLevel(i) > .5f) strong++;
                    for (var i = 0; i < 59; i++) f.School.Simulate(1f / 60f);
                    var fleeing = AverageSpeed(f);
                    for (var i = 0; i < 180; i++) f.School.Simulate(1f / 60f);
                    var recovered = AverageSpeed(f);
                    Debug.Log($"[AQ-22] 敲魚群正前方的玻璃 #{tap + 1}（魚群中心距前玻璃 {center.z - water.min.z:F2} m）：強烈受驚 {strong}/30；平均速度 平常 {baseline:F3} → 1 秒後 {fleeing:F3}（{fleeing / baseline:F2} 倍）→ 4 秒後 {recovered:F3} m/s");
                    Require(strong >= 15, "敲擊後強烈受驚的魚太少");
                    Require(fleeing > baseline * 2f, "受驚後速度提升不明顯");
                    Require(recovered < fleeing * .6f, "受驚 4 秒後沒有回落");
                }
            }
        }

        private const float TapRadius = .45f;

        private static float AverageCrowding(ValidateFishFlock.Fixture f, int frames)
        {
            var radius = f.Profile.BodyLength * 3f;
            var total = 0f;
            var samples = 0;
            for (var frame = 0; frame < frames; frame++)
            {
                f.School.Simulate(1f / 60f);
                if (frame % 30 != 0) continue;
                var pairs = 0;
                for (var i = 0; i < f.Motors.Length; i++)
                    for (var j = 0; j < i; j++)
                        if (Vector3.Distance(f.Motors[i].transform.position, f.Motors[j].transform.position) < radius) pairs++;
                total += pairs * 2f / f.Motors.Length;
                samples++;
            }
            return total / samples;
        }

        private static float AverageSpeed(ValidateFishFlock.Fixture f)
        {
            var total = 0f;
            foreach (var motor in f.Motors) total += motor.Speed;
            return total / f.Motors.Length;
        }

        private static float AverageDepth(ValidateFishFlock.Fixture f)
        {
            var total = 0f;
            foreach (var motor in f.Motors) total += (motor.transform.position.y - f.Bounds.WorldBounds.min.y) / f.Bounds.WorldBounds.size.y;
            return total / f.Motors.Length;
        }
        private static float Alignment(float tightness)
        {
            using (var f = new ValidateFishFlock.Fixture(30, SwimObstacleShape.Sphere))
            {
                f.School.UnregisterObstacle(f.Obstacle);
                ValidateFishSchooling.Set(f.Profile, "schoolingTightness", tightness);
                double dot = 0;
                var pairs = 0;
                for (var frame = 0; frame < 2400; frame++)
                {
                    f.School.Simulate(1f / 60f);
                    if (frame < 600 || frame % 10 != 0) continue;
                    for (var i = 0; i < 30; i++) for (var j = 0; j < i; j++)
                    {
                        if (Vector3.Distance(f.Motors[i].transform.position, f.Motors[j].transform.position) > f.Profile.NeighborRadius) continue;
                        dot += Vector3.Dot(f.Motors[i].transform.forward, f.Motors[j].transform.forward);
                        pairs++;
                    }
                }
                return (float)(dot / System.Math.Max(1, pairs));
            }
        }
        private static void Require(bool condition, string message) => ValidateFishSchooling.Require(condition, message);
    }
}

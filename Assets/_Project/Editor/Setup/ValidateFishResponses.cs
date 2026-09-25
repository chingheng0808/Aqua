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
                    Require(after > .68f && after > before + .15f, "泳層沒有逐步上移");
                    for (var i = 0; i < 30; i++) Require(f.School.GetNeighborCount(i) == 0, "緊密度零仍有群游鄰居");
                    Debug.Log($"[AQ-20/22] 局部受驚、距離隔離、指數衰減、40次連點零配置、受驚聚緊／轉速、註銷重註冊通過；上層泳深 {before:F3} → {after:F3}。");
                }
                var loose = Alignment(0f);
                var tight = Alignment(1f);
                Debug.Log($"[AQ-20] 30魚同種鄰居航向點積：獨游 {loose:F3}、群游 {tight:F3}");
                Require(tight > loose + .05f, "緊密群游沒有提高航向一致性");
            }
            finally { Random.state = random; }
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

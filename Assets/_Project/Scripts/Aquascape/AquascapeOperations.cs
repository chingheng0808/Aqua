using System;
using System.Collections.Generic;
using Aquarium.Fish;
using Aquarium.Plants;
using UnityEngine;

namespace Aquarium.Aquascape
{
    public enum AquascapeOperationKind
    {
        PlaceHardscape,
        /// <summary>移動、旋轉、傾斜、縮放（姿態改變）。</summary>
        ReposeHardscape,
        DeleteHardscape,
        /// <summary>筆刷一筆：新增的水草（AQ-69）。</summary>
        PaintPlants,
        /// <summary>橡皮擦一筆：移除的水草（AQ-69）。</summary>
        ErasePlants,
        /// <summary>修剪一筆（AQ-133）：水草變矮，可能得到插枝或分株。</summary>
        TrimPlants,
    }

    /// <summary>一筆修剪的內容（AQ-133）：每株修剪前後的生長進度，以及得到的插枝或分株（復原時收回）。</summary>
    public sealed class PlantTrim
    {
        public readonly List<PlantInstance> Plants = new List<PlantInstance>();
        public readonly List<float> Before = new List<float>();
        public readonly List<float> After = new List<float>();
        public readonly List<PlantProfile> GrantProfiles = new List<PlantProfile>();
        public readonly List<int> GrantAmounts = new List<int>();

        public int Yield
        {
            get
            {
                var total = 0;
                foreach (var amount in GrantAmounts) total += amount;
                return total;
            }
        }

        public void AddGrant(PlantProfile profile, int amount)
        {
            if (amount <= 0) return;
            var index = GrantProfiles.IndexOf(profile);
            if (index >= 0) GrantAmounts[index] += amount;
            else
            {
                GrantProfiles.Add(profile);
                GrantAmounts.Add(amount);
            }
        }
    }

    /// <summary>一筆完成的造景操作：前後姿態足以復原或重做（AQ-70），也供存檔（AQ-71）。</summary>
    public readonly struct AquascapeOperation
    {
        public readonly AquascapeOperationKind Kind;
        public readonly HardscapeObject Target;
        /// <summary>造景物的識別碼（AQ-75）；重建時沿用，附生水草才找得到附著對象。</summary>
        public readonly int TargetId;
        public readonly HardscapeProfile Profile;
        public readonly HardscapePose Before;
        public readonly HardscapePose After;
        /// <summary>這筆操作新增的水草（筆刷）。</summary>
        public readonly PlantInstance[] AddedPlants;
        /// <summary>這筆操作移除的水草（橡皮擦，或放置造景物時被蓋住的水草）。</summary>
        public readonly PlantInstance[] RemovedPlants;
        /// <summary>水草資料所屬 PlantField 的物種清單快照（PlantInstance.species 的索引對象）。</summary>
        public readonly PlantField Field;
        /// <summary>修剪的內容（AQ-133）；其他操作為 null。</summary>
        public readonly PlantTrim Trim;

        public AquascapeOperation(AquascapeOperationKind kind, HardscapeObject target, HardscapeProfile profile,
            HardscapePose before, HardscapePose after, PlantField field = null,
            PlantInstance[] addedPlants = null, PlantInstance[] removedPlants = null, int targetId = 0, PlantTrim trim = null)
        {
            Trim = trim;
            Kind = kind;
            Target = target;
            TargetId = targetId != 0 ? targetId : target != null ? target.Id : 0;
            Profile = profile;
            Before = before;
            After = after;
            Field = field;
            AddedPlants = addedPlants ?? Array.Empty<PlantInstance>();
            RemovedPlants = removedPlants ?? Array.Empty<PlantInstance>();
        }

        /// <summary>同一筆紀錄改指向另一個物件（復原或重做重新建立造景物後使用）。</summary>
        public AquascapeOperation WithTarget(HardscapeObject target) =>
            new AquascapeOperation(Kind, target, Profile, Before, After, Field, AddedPlants, RemovedPlants, TargetId, Trim);
    }

    /// <summary>
    /// 集中的造景操作 API（AQ-68）：放置、改變姿態、刪除造景物。互動工具只透過這裡改動缸內的造景，
    /// 每個完成的操作發出 <see cref="Performed"/>，復原與存檔在後續 issue 掛上。
    /// 拖曳、連續旋轉這類持續的操作用 <see cref="BeginGesture"/>／<see cref="EndGesture"/> 包起來，只發出一筆紀錄。
    /// 水草筆刷與橡皮擦（AQ-69）以 <see cref="BeginStroke"/>／<see cref="EndStroke"/> 包起來；
    /// 放置或移動造景物時，被它蓋住的水草一併刪除，記在同一筆操作裡。
    /// 附生水草（AQ-75）跟著造景物移動；刪除造景物時附生在上面的水草一併刪除，記在同一筆操作裡。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquascapeOperations : MonoBehaviour
    {
        [SerializeField] private FishSchool school;
        [Tooltip("新放置的造景物放在這個物件底下")]
        [SerializeField] private Transform hardscapeRoot;
        [Tooltip("水草清單；放置造景物時刪除被蓋住的水草，筆刷也寫到這裡")]
        [SerializeField] private PlantField plants;
        [Tooltip("造景物佔地半徑的放大倍數，用來判斷蓋住哪些水草")]
        [Min(0.5f)] [SerializeField] private float coverScale = 1.05f;

        private readonly List<int> query = new List<int>();
        private readonly List<PlantInstance> strokeAdded = new List<PlantInstance>();
        private readonly List<PlantInstance> strokeRemoved = new List<PlantInstance>();
        private PlantTrim strokeTrim;
        private bool inStroke;

        private HardscapeObject gestureTarget;
        private HardscapePose gestureBefore;

        public event Action<AquascapeOperation> Performed;
        public Transform HardscapeRoot => hardscapeRoot;
        /// <summary>造景物註冊障礙物的魚群（未指定時用場景中啟用的魚群）。</summary>
        public FishSchool School => school != null ? school : FishSchool.Active;
        public bool InGesture => gestureTarget != null;
        public bool InStroke => inStroke;

        public PlantField Plants => plants;

        /// <summary>造景庫存（AQ-109）；null 時不限制。</summary>
        public IAquascapeStock Stock { get; set; }

        /// <summary>因為庫存用完而拒絕放置或種植時觸發（每筆操作最多一次）。</summary>
        public event Action<ScriptableObject> StockDepleted;

        private ScriptableObject lastDepleted;

        /// <summary>這個造景物或水草還能不能再放一件或種一株。</summary>
        public bool HasStock(ScriptableObject profile)
        {
            if (Stock == null || profile == null) return true;
            if (Stock.Available(profile) > 0) return true;
            if (lastDepleted != profile)
            {
                lastDepleted = profile;
                StockDepleted?.Invoke(profile);
            }
            return false;
        }

        public void Configure(FishSchool fishSchool, Transform root, PlantField plantField = null)
        {
            school = fishSchool;
            hardscapeRoot = root;
            if (plantField != null) plants = plantField;
        }

        public HardscapeObject PlaceHardscape(HardscapeProfile profile, Vector3 contact, bool onSubstrate, float yaw, Vector2 tilt, float scale)
        {
            if (profile == null || !HasStock(profile)) return null;
            lastDepleted = null;
            var item = HardscapeObject.Create(profile, School, hardscapeRoot);
            item.Place(contact, onSubstrate, yaw, tilt, scale);
            var covered = RemoveCovered(item);
            Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.PlaceHardscape, item, profile, item.Pose, item.Pose,
                plants, null, covered));
            return item;
        }

        /// <summary>改變姿態；在手勢中只更新位置，手勢結束時才記錄。</summary>
        public void Repose(HardscapeObject item, HardscapePose pose)
        {
            if (item == null) return;
            var before = item.Pose;
            item.Apply(pose);
            if (gestureTarget == item) return;
            var covered = RemoveCovered(item);
            Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.ReposeHardscape, item, item.Profile, before, item.Pose,
                plants, null, covered));
        }

        public void Delete(HardscapeObject item)
        {
            if (item == null) return;
            if (gestureTarget == item) gestureTarget = null;
            var pose = item.Pose;
            var profile = item.Profile;
            var attached = RemoveAttached(item);
            Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.DeleteHardscape, item, profile, pose, pose,
                plants, null, attached));
            // 先停用：立刻從 Active、魚的障礙物與流場衰減體中移除，Play 中 Destroy 延到幀尾也不影響。
            item.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(item.gameObject); else DestroyImmediate(item.gameObject);
        }

        /// <summary>開始一段持續操作（拖曳移動、Shift 拖曳傾斜）；期間的 Repose 不各自記錄。</summary>
        public void BeginGesture(HardscapeObject item)
        {
            if (item == null) return;
            if (gestureTarget != null) EndGesture();
            gestureTarget = item;
            gestureBefore = item.Pose;
        }

        /// <summary>結束持續操作；姿態真的改變時發出一筆紀錄。</summary>
        public void EndGesture()
        {
            var item = gestureTarget;
            gestureTarget = null;
            if (item == null) return;
            var after = item.Pose;
            if (Same(gestureBefore, after)) return;
            var covered = RemoveCovered(item);
            Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.ReposeHardscape, item, item.Profile, gestureBefore, after,
                plants, null, covered));
        }

        /// <summary>刪除根部落在造景物佔地範圍內的底砂水草（附生水草不受影響），回傳被刪除的資料。</summary>
        public PlantInstance[] RemoveCovered(HardscapeObject item)
        {
            if (plants == null || item == null) return Array.Empty<PlantInstance>();
            plants.QueryRadius(item.transform.position, item.FootprintRadius * coverScale, query, null, substrateOnly: true);
            return RemoveQueried();
        }

        /// <summary>刪除附生在造景物上的水草（AQ-75），回傳被刪除的資料。</summary>
        public PlantInstance[] RemoveAttached(HardscapeObject item)
        {
            if (plants == null || item == null) return Array.Empty<PlantInstance>();
            plants.QueryHosted(item.Id, query);
            return RemoveQueried();
        }

        private PlantInstance[] RemoveQueried()
        {
            if (query.Count == 0) return Array.Empty<PlantInstance>();
            var removed = new PlantInstance[query.Count];
            for (var i = 0; i < query.Count; i++) removed[i] = plants[query[i]];
            plants.RemoveAll(query);
            return removed;
        }

        /// <summary>開始一筆筆刷或橡皮擦；期間的新增與移除在 <see cref="EndStroke"/> 時合成一筆紀錄。</summary>
        public void BeginStroke()
        {
            if (inStroke) EndStroke();
            inStroke = true;
            lastDepleted = null;
            strokeAdded.Clear();
            strokeRemoved.Clear();
            strokeTrim = null;
        }

        /// <summary>
        /// 修剪指定索引的水草（AQ-133）：能修剪的（接近成株）回到物種設定的生長進度，依繁殖方式得到插枝或分株、加進庫存。
        /// 回傳修剪的株數；yield 為這次得到的可種植數量。筆刷中合成一筆紀錄，否則立即記錄。
        /// </summary>
        public int TrimPlants(List<int> indices, out int yield)
        {
            yield = 0;
            if (plants == null || indices.Count == 0) return 0;
            var trim = inStroke ? strokeTrim ??= new PlantTrim() : new PlantTrim();
            var trimmed = 0;
            foreach (var index in indices)
            {
                var instance = plants[index];
                var profile = instance.species >= 0 && instance.species < plants.Species.Count ? plants.Species[instance.species] : null;
                if (profile == null || !profile.CanTrim(instance.immaturity)) continue;
                trim.Plants.Add(instance);
                trim.Before.Add(instance.immaturity);
                trim.After.Add(profile.TrimmedImmaturity);
                plants.SetImmaturity(index, profile.TrimmedImmaturity);
                var amount = profile.YieldPerTrim;
                if (amount > 0)
                {
                    trim.AddGrant(profile, amount);
                    Stock?.Grant(profile, amount);
                    yield += amount;
                }
                trimmed++;
            }
            if (!inStroke && trimmed > 0)
                Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.TrimPlants, null, null, default, default, plants, trim: trim));
            return trimmed;
        }

        public int AddPlant(PlantProfile profile, int variant, Vector3 position, float yaw, float scale, float tint)
        {
            if (plants == null || profile == null || !HasStock(profile)) return -1;
            return Record(plants.Add(profile, variant, position, yaw, scale, tint));
        }

        /// <summary>在造景物表面種一株附生水草（AQ-75）：position、normal 為世界座標，轉成造景物的本地座標記錄。</summary>
        public int AddAttachedPlant(PlantProfile profile, int variant, HardscapeObject host, Vector3 position, Vector3 normal,
            float yaw, float scale, float tint)
        {
            if (plants == null || profile == null || host == null || !HasStock(profile)) return -1;
            var hostTransform = host.transform;
            return Record(plants.AddAttached(profile, variant, host.Id, hostTransform.localToWorldMatrix,
                hostTransform.InverseTransformPoint(position), hostTransform.InverseTransformDirection(normal), yaw, scale, tint));
        }

        private int Record(int index)
        {
            var instance = plants[index];
            if (inStroke) strokeAdded.Add(instance);
            else Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.PaintPlants, null, null, default, default,
                plants, new[] { instance }));
            return index;
        }

        /// <summary>移除指定索引的水草（索引在呼叫後失效）。</summary>
        public void RemovePlants(List<int> indices)
        {
            if (plants == null || indices.Count == 0) return;
            var removed = new PlantInstance[indices.Count];
            for (var i = 0; i < indices.Count; i++) removed[i] = plants[indices[i]];
            plants.RemoveAll(indices);
            if (inStroke) strokeRemoved.AddRange(removed);
            else Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.ErasePlants, null, null, default, default,
                plants, null, removed));
        }

        public void EndStroke()
        {
            if (!inStroke) return;
            inStroke = false;
            if (strokeAdded.Count > 0)
                Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.PaintPlants, null, null, default, default,
                    plants, strokeAdded.ToArray()));
            if (strokeRemoved.Count > 0)
                Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.ErasePlants, null, null, default, default,
                    plants, null, strokeRemoved.ToArray()));
            if (strokeTrim != null && strokeTrim.Plants.Count > 0)
                Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.TrimPlants, null, null, default, default,
                    plants, trim: strokeTrim));
            strokeAdded.Clear();
            strokeRemoved.Clear();
            strokeTrim = null;
        }

        private static bool Same(HardscapePose a, HardscapePose b) =>
            (a.Contact - b.Contact).sqrMagnitude < 1e-10f && a.OnSubstrate == b.OnSubstrate &&
            Mathf.Abs(a.Yaw - b.Yaw) < 1e-4f && (a.Tilt - b.Tilt).sqrMagnitude < 1e-8f && Mathf.Abs(a.Scale - b.Scale) < 1e-5f;
    }
}

using System;
using Aquarium.Fish;
using UnityEngine;

namespace Aquarium.Aquascape
{
    public enum AquascapeOperationKind
    {
        PlaceHardscape,
        /// <summary>移動、旋轉、傾斜、縮放（姿態改變）。</summary>
        ReposeHardscape,
        DeleteHardscape,
    }

    /// <summary>一筆完成的造景操作：前後姿態足以復原或重做（AQ-70），也供存檔（AQ-71）。</summary>
    public readonly struct AquascapeOperation
    {
        public readonly AquascapeOperationKind Kind;
        public readonly HardscapeObject Target;
        public readonly HardscapeProfile Profile;
        public readonly HardscapePose Before;
        public readonly HardscapePose After;

        public AquascapeOperation(AquascapeOperationKind kind, HardscapeObject target, HardscapeProfile profile,
            HardscapePose before, HardscapePose after)
        {
            Kind = kind;
            Target = target;
            Profile = profile;
            Before = before;
            After = after;
        }
    }

    /// <summary>
    /// 集中的造景操作 API（AQ-68）：放置、改變姿態、刪除造景物。互動工具只透過這裡改動缸內的造景，
    /// 每個完成的操作發出 <see cref="Performed"/>，復原與存檔在後續 issue 掛上。
    /// 拖曳、連續旋轉這類持續的操作用 <see cref="BeginGesture"/>／<see cref="EndGesture"/> 包起來，只發出一筆紀錄。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquascapeOperations : MonoBehaviour
    {
        [SerializeField] private FishSchool school;
        [Tooltip("新放置的造景物放在這個物件底下")]
        [SerializeField] private Transform hardscapeRoot;

        private HardscapeObject gestureTarget;
        private HardscapePose gestureBefore;

        public event Action<AquascapeOperation> Performed;
        public Transform HardscapeRoot => hardscapeRoot;
        public bool InGesture => gestureTarget != null;

        public void Configure(FishSchool fishSchool, Transform root)
        {
            school = fishSchool;
            hardscapeRoot = root;
        }

        public HardscapeObject PlaceHardscape(HardscapeProfile profile, Vector3 contact, bool onSubstrate, float yaw, Vector2 tilt, float scale)
        {
            if (profile == null) return null;
            var item = HardscapeObject.Create(profile, school != null ? school : FishSchool.Active, hardscapeRoot);
            item.Place(contact, onSubstrate, yaw, tilt, scale);
            Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.PlaceHardscape, item, profile, item.Pose, item.Pose));
            return item;
        }

        /// <summary>改變姿態；在手勢中只更新位置，手勢結束時才記錄。</summary>
        public void Repose(HardscapeObject item, HardscapePose pose)
        {
            if (item == null) return;
            var before = item.Pose;
            item.Apply(pose);
            if (gestureTarget == item) return;
            Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.ReposeHardscape, item, item.Profile, before, item.Pose));
        }

        public void Delete(HardscapeObject item)
        {
            if (item == null) return;
            if (gestureTarget == item) gestureTarget = null;
            var pose = item.Pose;
            var profile = item.Profile;
            Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.DeleteHardscape, item, profile, pose, pose));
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
            Performed?.Invoke(new AquascapeOperation(AquascapeOperationKind.ReposeHardscape, item, item.Profile, gestureBefore, after));
        }

        private static bool Same(HardscapePose a, HardscapePose b) =>
            (a.Contact - b.Contact).sqrMagnitude < 1e-10f && a.OnSubstrate == b.OnSubstrate &&
            Mathf.Abs(a.Yaw - b.Yaw) < 1e-4f && (a.Tilt - b.Tilt).sqrMagnitude < 1e-8f && Mathf.Abs(a.Scale - b.Scale) < 1e-5f;
    }
}

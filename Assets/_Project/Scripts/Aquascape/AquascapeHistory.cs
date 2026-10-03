using System;
using System.Collections.Generic;
using Aquarium.Plants;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Aquarium.Aquascape
{
    /// <summary>
    /// 造景的復原與重做（AQ-70）：記錄 <see cref="AquascapeOperations.Performed"/> 的每一筆操作，上限 50 步。
    ///
    /// Cmd／Ctrl＋Z 復原，再按住 Shift 為重做（Input Actions 的 Aquascape/Undo）。新的操作會清除重做堆疊；
    /// 離開造景模式不清除，重新載入存檔時由呼叫端 <see cref="Clear"/>。
    /// 復原與重做直接改動造景物與水草清單，不經過操作 API，所以不會再產生新的紀錄。
    /// 造景物被刪除後重建會是新的物件，兩個堆疊中指向舊物件的紀錄一併改指向新物件。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class AquascapeHistory : MonoBehaviour
    {
        public const int DefaultCapacity = 50;

        [SerializeField] private AquascapeMode mode;
        [SerializeField] private AquascapeOperations operations;
        [Min(1)] [SerializeField] private int capacity = DefaultCapacity;

        private readonly List<AquascapeOperation> undo = new List<AquascapeOperation>();
        private readonly List<AquascapeOperation> redo = new List<AquascapeOperation>();
        private InputAction undoAction, shiftAction;
        private bool subscribed;

        public int UndoCount => undo.Count;
        public int RedoCount => redo.Count;
        public event Action<string> Applied;

        public void Configure(AquascapeMode aquascapeMode, AquascapeOperations aquascapeOperations, int maxSteps = DefaultCapacity)
        {
            mode = aquascapeMode;
            operations = aquascapeOperations;
            capacity = Mathf.Max(1, maxSteps);
        }

        /// <summary>訂閱造景操作；OnEnable 會呼叫，驗證也可直接呼叫。</summary>
        public void Bind()
        {
            if (subscribed || operations == null) return;
            operations.Performed += Record;
            subscribed = true;
        }

        private void OnEnable()
        {
            if (mode == null) mode = AquascapeMode.Current;
            if (operations == null) operations = GetComponent<AquascapeOperations>();
            Bind();
        }

        private void OnDisable()
        {
            if (subscribed && operations != null) operations.Performed -= Record;
            subscribed = false;
            if (undoAction != null) undoAction.performed -= OnUndoAction;
            undoAction = null;
        }

        private void Update()
        {
            if (undoAction != null || mode == null || mode.AquascapeMap == null) return;
            undoAction = mode.AquascapeMap.FindAction("Undo");
            shiftAction = mode.AquascapeMap.FindAction("Shift");
            if (undoAction != null) undoAction.performed += OnUndoAction;
        }

        private void OnUndoAction(InputAction.CallbackContext context)
        {
            if (shiftAction != null && shiftAction.IsPressed()) Redo();
            else Undo();
        }

        private void Record(AquascapeOperation operation)
        {
            undo.Add(operation);
            if (undo.Count > capacity) undo.RemoveAt(0);
            redo.Clear();
        }

        public void Clear()
        {
            undo.Clear();
            redo.Clear();
        }

        /// <summary>復原最近一步；拖曳或筆刷進行中時不動作。回傳是否有復原。</summary>
        public bool Undo()
        {
            if (undo.Count == 0 || operations == null || operations.InGesture || operations.InStroke) return false;
            ReleaseSelection();
            var operation = undo[undo.Count - 1];
            undo.RemoveAt(undo.Count - 1);
            operation = Revert(operation);
            redo.Add(operation);
            Applied?.Invoke($"復原：{Describe(operation)}");
            return true;
        }

        public bool Redo()
        {
            if (redo.Count == 0 || operations == null || operations.InGesture || operations.InStroke) return false;
            ReleaseSelection();
            var operation = redo[redo.Count - 1];
            redo.RemoveAt(redo.Count - 1);
            operation = Reapply(operation);
            undo.Add(operation);
            Applied?.Invoke($"重做：{Describe(operation)}");
            return true;
        }

        /// <summary>讓操作回到之前的狀態，回傳（可能改指向新物件的）紀錄。</summary>
        private AquascapeOperation Revert(AquascapeOperation operation)
        {
            switch (operation.Kind)
            {
                case AquascapeOperationKind.PlaceHardscape:
                    DestroyTarget(operation.Target);
                    RestorePlants(operation.Field, operation.RemovedPlants);
                    return operation;
                case AquascapeOperationKind.ReposeHardscape:
                    if (operation.Target != null) operation.Target.Apply(operation.Before);
                    RestorePlants(operation.Field, operation.RemovedPlants);
                    return operation;
                case AquascapeOperationKind.DeleteHardscape:
                    // 重建造景物（沿用識別碼）後放回附生在上面的水草（AQ-75）。
                    var recreated = Recreate(operation, operation.Before);
                    RestorePlants(operation.Field, operation.RemovedPlants);
                    return recreated;
                case AquascapeOperationKind.PaintPlants:
                    RemovePlants(operation.Field, operation.AddedPlants);
                    return operation;
                case AquascapeOperationKind.ErasePlants:
                    RestorePlants(operation.Field, operation.RemovedPlants);
                    return operation;
                case AquascapeOperationKind.TrimPlants:
                    // 水草長回修剪前的高度，並收回得到的插枝或分株（AQ-133）。
                    ApplyTrim(operation, revert: true);
                    return operation;
            }
            return operation;
        }

        private AquascapeOperation Reapply(AquascapeOperation operation)
        {
            switch (operation.Kind)
            {
                case AquascapeOperationKind.PlaceHardscape:
                    RemovePlants(operation.Field, operation.RemovedPlants);
                    return Recreate(operation, operation.After);
                case AquascapeOperationKind.ReposeHardscape:
                    if (operation.Target != null) operation.Target.Apply(operation.After);
                    RemovePlants(operation.Field, operation.RemovedPlants);
                    return operation;
                case AquascapeOperationKind.DeleteHardscape:
                    RemovePlants(operation.Field, operation.RemovedPlants);
                    DestroyTarget(operation.Target);
                    return operation;
                case AquascapeOperationKind.PaintPlants:
                    RestorePlants(operation.Field, operation.AddedPlants);
                    return operation;
                case AquascapeOperationKind.ErasePlants:
                    RemovePlants(operation.Field, operation.RemovedPlants);
                    return operation;
                case AquascapeOperationKind.TrimPlants:
                    ApplyTrim(operation, revert: false);
                    return operation;
            }
            return operation;
        }

        /// <summary>修剪的復原或重做（AQ-133）：每株設回前或後的生長進度，庫存收回或再給一次同樣的數量。</summary>
        private void ApplyTrim(AquascapeOperation operation, bool revert)
        {
            var trim = operation.Trim;
            var field = operation.Field;
            if (trim == null || field == null) return;
            for (var i = 0; i < trim.Plants.Count; i++)
            {
                var index = field.FindIndex(trim.Plants[i]);
                if (index >= 0) field.SetImmaturity(index, revert ? trim.Before[i] : trim.After[i]);
            }
            var stock = operations != null ? operations.Stock : null;
            if (stock == null) return;
            for (var i = 0; i < trim.GrantProfiles.Count; i++)
                stock.Grant(trim.GrantProfiles[i], revert ? -trim.GrantAmounts[i] : trim.GrantAmounts[i]);
        }

        /// <summary>依 Profile 與姿態重建造景物，並把兩個堆疊中指向舊物件的紀錄改指向新物件。</summary>
        private AquascapeOperation Recreate(AquascapeOperation operation, HardscapePose pose)
        {
            var old = operation.Target;
            var item = HardscapeObject.Create(operation.Profile, operations.School, operations.HardscapeRoot, operation.TargetId);
            item.Apply(pose);
            Physics.SyncTransforms();
            Remap(undo, old, item);
            Remap(redo, old, item);
            return operation.WithTarget(item);
        }

        private static void Remap(List<AquascapeOperation> stack, HardscapeObject from, HardscapeObject to)
        {
            for (var i = 0; i < stack.Count; i++)
                if (ReferenceEquals(stack[i].Target, from)) stack[i] = stack[i].WithTarget(to);
        }

        private static void DestroyTarget(HardscapeObject target)
        {
            if (target == null) return;
            // 先停用：同一幀內重建時識別碼不會與待刪除的物件重複。
            target.gameObject.SetActive(false);
            if (Application.isPlaying) Destroy(target.gameObject); else DestroyImmediate(target.gameObject);
            Physics.SyncTransforms();
        }

        private static void RestorePlants(PlantField field, PlantInstance[] plants)
        {
            if (field == null) return;
            var attached = false;
            foreach (var plant in plants)
            {
                field.Restore(plant);
                attached |= plant.IsAttached;
            }
            // 附生水草依附著對象目前的姿態重算世界座標。
            if (attached) HardscapeObject.SyncAllAttachedPlants();
        }

        private static readonly List<int> indices = new List<int>();

        private static void RemovePlants(PlantField field, PlantInstance[] plants)
        {
            if (field == null || plants.Length == 0) return;
            indices.Clear();
            foreach (var plant in plants)
            {
                var index = field.FindIndex(plant);
                if (index >= 0 && !indices.Contains(index)) indices.Add(index);
            }
            field.RemoveAll(indices);
        }

        private void ReleaseSelection()
        {
            var tool = GetComponent<AquascapePlacementTool>();
            if (tool != null) tool.Deselect();
        }

        private static string Describe(AquascapeOperation operation)
        {
            var name = operation.Profile != null ? operation.Profile.DisplayName : string.Empty;
            switch (operation.Kind)
            {
                case AquascapeOperationKind.PlaceHardscape: return $"放置{name}";
                case AquascapeOperationKind.ReposeHardscape: return $"調整{name}";
                case AquascapeOperationKind.DeleteHardscape: return $"刪除{name}";
                case AquascapeOperationKind.PaintPlants: return $"種植 {operation.AddedPlants.Length} 株水草";
                case AquascapeOperationKind.TrimPlants:
                    var yield = operation.Trim != null ? operation.Trim.Yield : 0;
                    return $"修剪 {operation.Trim?.Plants.Count ?? 0} 株水草{(yield > 0 ? $"（插枝或分株 {yield}）" : string.Empty)}";
                default: return $"擦除 {operation.RemovedPlants.Length} 株水草";
            }
        }
    }
}

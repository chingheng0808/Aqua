using UnityEngine;
namespace Aquarium.Fish
{
    /// <summary>沿用同一Renderer/MPB，避免低LOD遺失逐魚動畫；近拍立即回原網格。</summary>
    [DisallowMultipleComponent]
    public sealed class FishMeshLod : MonoBehaviour
    {
        private FishMotor motor;
        private MeshFilter filter;
        private Camera view;
        private int level;
        private FishLodProfile applied;
        private void Awake() { motor = GetComponent<FishMotor>(); filter = GetComponent<MeshFilter>(); }
        private void LateUpdate()
        {
            if (motor == null || filter == null) return;
            var next = motor.Profile != null ? motor.Profile.MeshLod : null;
            if (next != applied)
            {
                if (applied != null && filter.sharedMesh == applied.MeshAt(level)) filter.sharedMesh = applied.original;
                applied = next; level = 0;
            }
            if (applied == null || applied.original == null) return;
            if (view == null || !view.isActiveAndEnabled) view = Camera.main;
            if (view == null) return;
            var profile = applied;
            var height = profile.original.bounds.size.y * Mathf.Abs(transform.lossyScale.y) * motor.Individual.Size * motor.Profile.MeshScale;
            var depth = Vector3.Dot(transform.position - view.transform.position, view.transform.forward);
            var screen = view.orthographic ? height / (2 * view.orthographicSize) : depth <= view.nearClipPlane ? 1 : height / (2 * depth * Mathf.Tan(view.fieldOfView * Mathf.Deg2Rad * .5f));
            level = profile.Choose(screen, level);
            var mesh = profile.MeshAt(level);
            if (mesh != null && filter.sharedMesh != mesh) filter.sharedMesh = mesh;
        }
        private void OnDisable()
        {
            if (filter != null && applied != null && filter.sharedMesh == applied.MeshAt(level))
                filter.sharedMesh = applied.original;
            applied = null;
            level = 0;
        }
    }
}

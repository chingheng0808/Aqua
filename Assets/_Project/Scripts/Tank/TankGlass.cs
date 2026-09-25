using UnityEngine;

namespace Aquarium.Tank
{
    /// <summary>只接受玻璃命中，排除房間、缸架與水面。</summary>
    [DisallowMultipleComponent]
    public sealed class TankGlass : MonoBehaviour { }
}

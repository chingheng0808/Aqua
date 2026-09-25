using UnityEngine;

namespace Aquarium.Fish
{
    /// <summary>敲擊的短暫空間事件；魚的反應壽命由物種決定，事件本身只持續 0.15 秒。</summary>
    public readonly struct StartleEvent
    {
        public readonly Vector3 Origin;
        public readonly float Radius;
        public readonly float Strength;
        public readonly float StartTime;
        internal readonly uint Sequence;

        internal StartleEvent(Vector3 origin, float radius, float strength, float startTime, uint sequence)
        {
            Origin = origin;
            Radius = radius;
            Strength = strength;
            StartTime = startTime;
            Sequence = sequence;
        }
    }
}

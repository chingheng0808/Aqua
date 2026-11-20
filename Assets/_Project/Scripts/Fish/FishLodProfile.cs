using UnityEngine;
namespace Aquarium.Fish
{
    [CreateAssetMenu(fileName = "FishLodProfile", menuName = "Aquarium/Fish LOD Profile")]
    public sealed class FishLodProfile : ScriptableObject
    {
        public Mesh original, medium, distant;
        [Range(.01f, 1)] public float originalScreenHeight = .12f;
        [Range(.001f, .5f)] public float mediumScreenHeight = .045f;
        [Range(0, .4f)] public float hysteresis = .15f;
        public int Choose(float height, int current)
        {
            if (current == 0 && height >= originalScreenHeight * (1 - hysteresis)) return 0;
            if (height > originalScreenHeight * (1 + hysteresis)) return 0;
            if (current == 2 && height <= mediumScreenHeight * (1 + hysteresis)) return 2;
            return height < mediumScreenHeight * (1 - hysteresis) ? 2 : 1;
        }
        public Mesh MeshAt(int level) => level == 0 ? original : level == 1 ? medium : distant;
    }
}

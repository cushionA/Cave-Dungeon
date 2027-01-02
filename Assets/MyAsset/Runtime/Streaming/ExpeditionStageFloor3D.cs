using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class ExpeditionStageFloor3D : MonoBehaviour
    {
        // 水路の両岸が別の床でも、同一区画の曲線を共有する。共有マテリアルには書き込まない。
        internal sealed class Wind
        {
            private readonly ExpeditionWindPath[] _paths;
            private readonly bool _introduceWind;
            public readonly MaterialPropertyBlock Marks = new();

            public Wind(int index)
            {
                _paths = ExpeditionWindPath.ForReach(index);
                _introduceWind = (index - 1) % LongExpeditionRoute.ChapterLength == 0;
                Vector4[] lines = new Vector4[_paths.Length];
                Vector4[] curves = new Vector4[_paths.Length];
                for (int i = 0; i < _paths.Length; i++)
                {
                    ExpeditionWindPath path = _paths[i];
                    lines[i] = new Vector4(path.Start.x, path.Start.y, path.Direction.x, path.Direction.y);
                    curves[i] = new Vector4(path.Length, path.Bend, path.RadiansPerMetre, 0f);
                }
                Marks.SetVectorArray("_WindLines", lines);
                Marks.SetVectorArray("_WindCurves", curves);
                Marks.SetVector("_WindBand", new Vector4(ExpeditionWindPath.HalfWidth, ExpeditionWindPath.CoreWidth,
                    ExpeditionWindPath.FadeLength, 0f));
            }

            // 各章の最初の分岐だけ、内周・外周のどちらでも風に入る手前から読める。
            public bool NearIntroduction(Vector3 feet)
            {
                if (!_introduceWind) { return false; }
                Vector2 position = new(feet.x, feet.z);
                return (position - _paths[1].Start).sqrMagnitude < 12f * 12f
                    || (position - _paths[2].Start).sqrMagnitude < 12f * 12f;
            }

            public float Strength(Vector3 feet, Vector3 input)
            {
                Vector2 position = new(feet.x, feet.z);
                Vector2 heading = new Vector2(input.x, input.z).normalized;
                float strength = 0f;
                foreach (ExpeditionWindPath path in _paths)
                {
                    strength = Mathf.Max(strength, path.Strength(position, heading));
                }
                return strength;
            }
        }

        internal Wind Current { get; private set; }

        public void Apply(Material material) => Apply(material, null);

        internal void Apply(Material material, Wind wind)
        {
            Current = wind;
            MeshRenderer floor = GetComponent<MeshRenderer>();
            floor.sharedMaterial = material;
            floor.SetPropertyBlock(wind?.Marks);
        }

        internal void Retire()
        {
            GetComponent<MeshRenderer>().enabled = false;
            Apply(null);
        }
    }
}

using UnityEngine;
using System;

namespace PdgWorld
{
    [CreateAssetMenu(menuName = "PDG/Extensions/Terrace Height")]
    public sealed class TerraceHeight : HeightExtension
    {
        [Min(.01f)]
        public float step = 1;
        public override string CacheKey => "terrace/1:" + step.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        public override Func<float, float, float, float> Compile()
        {
            float s = Math.Max(.01f, step);
            return (x, z, h) => (float)Math.Floor(h / s) * s;
        }
    }
}

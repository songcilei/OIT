using System;
using UnityEngine;

namespace PdgWorld
{
    // SDK example: a binary operator with a declared footprint. Outside the footprint the compiler
    // bypasses the kernel and fingerprints only the height input. No scheduler/renderer registration.
    [CreateAssetMenu(menuName = "PDG/Extensions/Spline Shoulder (Height + Curve)")]
    public sealed class SplineShoulderOperator : GeometryOperator
    {
        [Min(.01f)]
        public float width = 3;
        [Range(0, 1)]
        public float strength = 1;
        public GeometryInfluence footprint;
        public override Port[] Inputs => new[]
        {
            Port.Height,
            Port.Curve
        };
        public override Port Output => Port.Height;
        public override string VersionKey => "shoulder/1";
        public override string[] Reads => new[]
        {
            "height",
            "curve.P"
        };
        public override string[] Writes => new[]
        {
            "height"
        };
        public override GeometryInfluence Influence => footprint;

        public override GeoKernel Compile()
        {
            float w = width, k = strength;
            var region = footprint;
            if (!(w > 0 && w <= 512 && k >= 0 && k <= 1))
                throw new ArgumentException("Invalid shoulder width or strength");
            return (c, inputs) =>
            {
                var h = (float[])inputs[0].height.Clone();
                var query = inputs[1].CurveSampler();
                int s = c.n + 3;
                for (int z = 0; z < s; z++)
                {
                    c.token.ThrowIfCancellationRequested();
                    for (int x = 0; x < s; x++)
                    {
                        float wx = (c.x + (x - 1f) / c.n) * c.size, wz = (c.z + (z - 1f) / c.n) * c.size;
                        if (region.bounded && !region.worldXZ.Contains(new Vector2(wx, wz)))
                            continue;
                        var sample = query(wx, wz);
                        int i = z * s + x;
                        h[i] = Mathf.Lerp(h[i], sample.y, k * (1 - Mathf.SmoothStep(0, 1, sample.x / w)));
                    }
                }

                return new GeoValue
                {
                    type = Port.Height,
                    height = h
                };
            };
        }
    }
}

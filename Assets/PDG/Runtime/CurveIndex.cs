using System;
using UnityEngine;

namespace PdgWorld
{
    // Immutable XZ BVH over curve segments. Bounds are conservative; exact nearest segment supplies elevation.
    internal sealed class CurveIndex
    {
        struct Box
        {
            public int start, end, left, right;
            public float x0, z0, x1, z1;
            public float Lower(float x, float z)
            {
                float dx = Math.Max(0, Math.Max(x0 - x, x - x1)), dz = Math.Max(0, Math.Max(z0 - z, z - z1));
                return dx * dx + dz * dz;
            }
        }

        readonly Vector3[] p;
        readonly Box[] boxes;
        int used;
        internal CurveIndex(Vector3[] points)
        {
            p = points;
            if (p == null || p.Length < 2 || p.Length > 32768)
                throw new ArgumentException("Invalid sampled curve");
            boxes = new Box[2 * p.Length];
            Build(0, p.Length - 1);
        }

        int Build(int start, int end)
        {
            int id = used++;
            var b = new Box
            {
                start = start,
                end = end,
                left = -1,
                x0 = float.PositiveInfinity,
                z0 = float.PositiveInfinity,
                x1 = float.NegativeInfinity,
                z1 = float.NegativeInfinity
            };
            if (end - start > 8)
            {
                int mid = (start + end) / 2;
                b.left = Build(start, mid);
                b.right = Build(mid, end);
                var a = boxes[b.left];
                var c = boxes[b.right];
                b.x0 = Math.Min(a.x0, c.x0);
                b.z0 = Math.Min(a.z0, c.z0);
                b.x1 = Math.Max(a.x1, c.x1);
                b.z1 = Math.Max(a.z1, c.z1);
            }
            else
                for (int i = start; i <= end; i++)
                {
                    b.x0 = Math.Min(b.x0, p[i].x);
                    b.x1 = Math.Max(b.x1, p[i].x);
                    b.z0 = Math.Min(b.z0, p[i].z);
                    b.z1 = Math.Max(b.z1, p[i].z);
                }

            boxes[id] = b;
            return id;
        }

        internal Vector2 Query(float x, float z)
        {
            float best = float.PositiveInfinity, h = 0;
            int segment = int.MaxValue;
            Visit(0, x, z, ref best, ref h, ref segment);
            return new Vector2(Mathf.Sqrt(best), h);
        }

        void Visit(int id, float x, float z, ref float best, ref float h, ref int seg)
        {
            var b = boxes[id];
            if (b.Lower(x, z) > best)
                return;
            if (b.left >= 0)
            {
                int a = b.left, c = b.right;
                if (boxes[a].Lower(x, z) > boxes[c].Lower(x, z))
                {
                    int t = a;
                    a = c;
                    c = t;
                }

                Visit(a, x, z, ref best, ref h, ref seg);
                Visit(c, x, z, ref best, ref h, ref seg);
                return;
            }

            for (int i = b.start; i < b.end; i++)
            {
                var a = p[i];
                var d = p[i + 1] - a;
                float dx = x - a.x, dz = z - a.z, t = Mathf.Clamp01((dx * d.x + dz * d.z) / Math.Max(1e-12f, d.x * d.x + d.z * d.z));
                dx -= d.x * t;
                dz -= d.z * t;
                float dist = dx * dx + dz * dz;
                if (dist < best || dist == best && i < seg)
                {
                    best = dist;
                    seg = i;
                    h = a.y + d.y * t;
                }
            }
        }
    }
}

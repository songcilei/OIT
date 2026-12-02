using System;
using UnityEngine;

namespace PdgWorld
{
    public static class TerrainLod
    {
        public static Page Coarse(Page p)
        {
            int n = Math.Max(2, p.n / 4), s = n + 3;
            var c = new TileContext(p.x, p.z, p.n, p.size, p.height, null, default);
            var h = new float[s * s];
            for (int z = 0; z < s; z++)
                for (int x = 0; x < s; x++)
                    h[z * s + x] = c.Sample(p.height, (x - 1f) * p.size / n, (z - 1f) * p.size / n);
            int m = p.n + 1;
            var rim = new float[4 * m];
            for (int j = 0; j < m; j++)
            {
                int a = 1, b = p.n + 1, k = j + 1, t = p.n + 3;
                rim[j] = p.height[a * t + k];
                rim[m + j] = p.height[k * t + b];
                rim[2 * m + j] = p.height[b * t + k];
                rim[3 * m + j] = p.height[k * t + a];
            }

            return new Page
            {
                x = p.x,
                z = p.z,
                n = n,
                size = p.size,
                key = p.key,
                layer = Layer.Terrain,
                height = h,
                uv = Array.Empty<Vector2>(),
                rim = rim
            };
        }

        // Vertical transition strips bridge the coarse silhouette to the original fine edge.
        internal static void Stitch(Prepared r)
        {
            var p = r.page;
            if (p.rim == null)
                return;
            int fine = p.rim.Length / 4 - 1, m = fine + 1;
            float[] fractions = null;
            // Non-divisible resolutions (e.g. 23/5) need both edge polylines' breakpoints.
            if (fine % p.n != 0)
            {
                var t = new System.Collections.Generic.List<float>(fine + p.n + 1);
                int a = 0, b = 0;
                while (a <= fine || b <= p.n)
                {
                    int u = a <= fine ? a * p.n : int.MaxValue, v = b <= p.n ? b * fine : int.MaxValue;
                    t.Add((float)Math.Min(u, v) / (fine * p.n));
                    if (u <= v)
                        a++;
                    if (v <= u)
                        b++;
                }

                fractions = t.ToArray();
                m = fractions.Length;
            }

            var c = new TileContext(p.x, p.z, p.n, p.size, p.height, null, default);
            int vi = r.vertices.Length, ti = r.indices.Length;
            Array.Resize(ref r.vertices, vi + 8 * m);
            Array.Resize(ref r.normals, vi + 8 * m);
            Array.Resize(ref r.uv, vi + 8 * m);
            Array.Resize(ref r.indices, ti + 48 * (m - 1));
            for (int edge = 0; edge < 4; edge++)
            {
                for (int j = 0; j < m; j++)
                {
                    float fraction = fractions == null ? (float)j / fine : fractions[j];
                    float t = fraction * p.size, x = edge == 1 ? p.size : edge == 3 ? 0 : t, z = edge == 0 ? 0 : edge == 2 ? p.size : t;
                    int k = vi + 2 * (edge * m + j);
                    r.vertices[k] = new Vector3(x, c.Sample(p.height, x, z), z);
                    int offset = edge * (fine + 1);
                    float index = fraction * fine;
                    int q = Math.Min(fine - 1, (int)index);
                    float rim = fractions == null ? p.rim[offset + j] : Mathf.Lerp(p.rim[offset + q], p.rim[offset + q + 1], index - q);
                    r.vertices[k + 1] = new Vector3(x, rim, z);
                    r.normals[k] = r.normals[k + 1] = Vector3.up;
                    r.uv[k] = r.uv[k + 1] = new Vector2(x, z) / p.size;
                    if (j + 1 < m)
                    {
                        r.indices[ti++] = k;
                        r.indices[ti++] = k + 1;
                        r.indices[ti++] = k + 2;
                        r.indices[ti++] = k + 2;
                        r.indices[ti++] = k + 1;
                        r.indices[ti++] = k + 3;
                        r.indices[ti++] = k + 2;
                        r.indices[ti++] = k + 1;
                        r.indices[ti++] = k;
                        r.indices[ti++] = k + 3;
                        r.indices[ti++] = k + 1;
                        r.indices[ti++] = k + 2;
                    }
                }
            }
        }
    }
}

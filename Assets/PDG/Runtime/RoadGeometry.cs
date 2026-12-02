using System;
using System.Collections.Generic;
using UnityEngine;

namespace PdgWorld
{
    internal static class RoadGeometry
    {
        internal static Vector3[] Spline(Vector3[] k)
        {
            if (k == null || k.Length < 2 || k.Length > 128)
                throw new ArgumentException("Spline requires 2–128 world-space knots");
            var points = new List<Vector3>
            {
                k[0]
            };
            for (int j = 0; j < k.Length - 1; j++)
            {
                var a = k[Math.Max(0, j - 1)];
                var b = k[j];
                var c = k[j + 1];
                var d = k[Math.Min(k.Length - 1, j + 2)];
                int steps = Mathf.Clamp(Mathf.CeilToInt((c - b).magnitude / 2), 2, 128);
                for (int i = 1; i <= steps; i++)
                {
                    float t = (float)i / steps;
                    points.Add(.5f * (2 * b + (-a + c) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (-a + 3 * b - 3 * c + d) * t * t * t));
                }
            }

            return points.ToArray();
        }

        // Clip each ribbon quad to this page; shared-edge intersections use world coordinates.
        internal static Surface Strip(TileContext c, Vector3[] p, float[] heights, float width)
        {
            float ox = c.x * c.size, oz = c.z * c.size;
            var verts = new List<Vector3>();
            var indices = new List<int>();
            var uv = new List<Vector2>();
            var normals = new List<Vector3>();
            var colors = new List<Vector3>();
            Vector3 Side(int i)
            {
                var d = p[Math.Min(i + 1, p.Length - 1)] - p[Math.Max(i - 1, 0)];
                return new Vector3(-d.z, 0, d.x).normalized * width;
            }

            var side = Side(0);
            for (int i = 1; i < p.Length; i++)
            {
                var next = Side(i);
                var a = p[i - 1];
                var b = p[i];
                if (Math.Min(a.x, b.x) - width <= ox + c.size && Math.Max(a.x, b.x) + width >= ox && Math.Min(a.z, b.z) - width <= oz + c.size && Math.Max(a.z, b.z) + width >= oz)
                {
                    var poly = new List<Vector3>
                    {
                        a + side,
                        b + next,
                        b - next,
                        a - side
                    };
                    for (int edge = 0; edge < 4 && poly.Count > 0; edge++)
                    {
                        int axis = edge < 2 ? 0 : 2;
                        float cut = (axis == 0 ? ox : oz) + (edge % 2) * c.size;
                        var dest = new List<Vector3>();
                        var prev = poly[poly.Count - 1];
                        foreach (var v in poly)
                        {
                            bool Inside(Vector3 q) => edge % 2 == 0 ? q[axis] >= cut : q[axis] <= cut;
                            bool vin = Inside(v);
                            if (vin != Inside(prev))
                            {
                                var intersection = Vector3.LerpUnclamped(prev, v, (cut - prev[axis]) / (v[axis] - prev[axis]));
                                intersection[axis] = cut;
                                dest.Add(intersection);
                            }

                            if (vin)
                                dest.Add(v);
                            prev = v;
                        }

                        poly = dest;
                    }

                    int start = verts.Count;
                    foreach (var v in poly)
                    {
                        float x = v.x - ox, z = v.z - oz;
                        verts.Add(new Vector3(x, c.Sample(heights, x, z) + .08f, z));
                        uv.Add(new Vector2(v.x, v.z) * .1f);
                        normals.Add(Vector3.up);
                        colors.Add(Vector3.one * .32f);
                    }

                    for (int k = 2; k < poly.Count; k++)
                    {
                        indices.Add(start);
                        indices.Add(start + k - 1);
                        indices.Add(start + k);
                    }
                }

                side = next;
            }

            return new Surface
            {
                P = verts.ToArray(),
                N = normals.ToArray(),
                Cd = colors.ToArray(),
                uv = uv.ToArray(),
                triangles = indices.ToArray()
            };
        }
    }
}

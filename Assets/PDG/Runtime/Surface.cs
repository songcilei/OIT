using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace PdgWorld
{
    // Attribute columns belong to the vertex domain. Split UV vertices remain split.
    public sealed class Surface
    {
        public Vector3[] P = Array.Empty<Vector3>(), N = Array.Empty<Vector3>(), Cd = Array.Empty<Vector3>();
        public Vector2[] uv = Array.Empty<Vector2>();
        public int[] triangles = Array.Empty<int>();
        public Dictionary<string, Vector3[]> attributes = new Dictionary<string, Vector3[]>(StringComparer.Ordinal);
        public Surface Copy()
        {
            var s = (Surface)MemberwiseClone();
            s.P = (Vector3[])P.Clone();
            s.N = (Vector3[])N.Clone();
            s.Cd = (Vector3[])Cd.Clone();
            s.uv = (Vector2[])uv.Clone();
            s.triangles = (int[])triangles.Clone();
            s.attributes = new Dictionary<string, Vector3[]>();
            foreach (var a in attributes)
                s.attributes.Add(a.Key, (Vector3[])a.Value.Clone());
            return s;
        }

        public void Validate()
        {
            int n = P.Length;
            if (n > 65535 || N.Length != n || Cd.Length != n || uv.Length != n || triangles.Length > 196608 || triangles.Length % 3 != 0 || attributes.Count > 16)
                throw new InvalidDataException("Surface column limits");
            for (int j = 0; j < n; j++)
                if (!Finite(P[j]) || !Finite(N[j]) || !Finite(Cd[j]) || !Finite(uv[j]))
                    throw new InvalidDataException("Non-finite mesh attribute at vertex " + j);
            foreach (int i in triangles)
                if ((uint)i >= n)
                    throw new InvalidDataException("Triangle index");
            foreach (var a in attributes)
                if (a.Value.Length != n || a.Key.Length > 64)
                    throw new InvalidDataException("Attribute column");
        }

        static bool Finite(Vector3 v) => !float.IsNaN(v.x) && !float.IsInfinity(v.x) && !float.IsNaN(v.y) && !float.IsInfinity(v.y) && !float.IsNaN(v.z) && !float.IsInfinity(v.z);
        static void V(BinaryWriter w, Vector3 v)
        {
            w.Write(v.x);
            w.Write(v.y);
            w.Write(v.z);
        }

        static Vector3 V(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
        internal void Write(BinaryWriter w)
        {
            Validate();
            w.Write(P.Length);
            w.Write(triangles.Length);
            w.Write(attributes.Count);
            for (int i = 0; i < P.Length; i++)
            {
                V(w, P[i]);
                V(w, N[i]);
                V(w, Cd[i]);
                w.Write(uv[i].x);
                w.Write(uv[i].y);
            }

            foreach (int i in triangles)
                w.Write(i);
            foreach (var a in attributes)
            {
                w.Write(a.Key);
                foreach (var v in a.Value)
                    V(w, v);
            }
        }

        internal static Surface Read(BinaryReader r)
        {
            int n = r.ReadInt32(), m = r.ReadInt32(), k = r.ReadInt32();
            if ((uint)n > 65535 || (uint)m > 196608 || (uint)k > 16 || 44L * n + 4L * m + 12L * n * k > r.BaseStream.Length - r.BaseStream.Position)
                throw new InvalidDataException("Surface size");
            var s = new Surface
            {
                P = new Vector3[n],
                N = new Vector3[n],
                Cd = new Vector3[n],
                uv = new Vector2[n],
                triangles = new int[m]
            };
            for (int i = 0; i < n; i++)
            {
                s.P[i] = V(r);
                s.N[i] = V(r);
                s.Cd[i] = V(r);
                s.uv[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            }

            for (int i = 0; i < m; i++)
                s.triangles[i] = r.ReadInt32();
            for (int j = 0; j < k; j++)
            {
                var name = r.ReadString();
                var col = new Vector3[n];
                for (int i = 0; i < n; i++)
                    col[i] = V(r);
                s.attributes.Add(name, col);
            }

            s.Validate();
            return s;
        }

        internal static Surface Import(Mesh mesh)
        {
            if (!mesh || !mesh.isReadable)
                throw new ArgumentException("Import requires a Read/Write enabled mesh");
            var s = new Surface
            {
                P = mesh.vertices,
                N = mesh.normals,
                uv = mesh.uv,
                triangles = mesh.triangles
            };
            int n = s.P.Length;
            if (s.N.Length != n)
            {
                s.N = new Vector3[n];
                for (int j = 0; j < s.triangles.Length; j += 3)
                {
                    int a = s.triangles[j], b = s.triangles[j + 1], c = s.triangles[j + 2];
                    var v = Vector3.Cross(s.P[b] - s.P[a], s.P[c] - s.P[a]);
                    s.N[a] += v;
                    s.N[b] += v;
                    s.N[c] += v;
                }

                for (int j = 0; j < n; j++)
                    s.N[j].Normalize();
            }

            if (s.uv.Length != n)
                s.uv = new Vector2[n];
            var colors = mesh.colors;
            s.Cd = new Vector3[n];
            for (int i = 0; i < n; i++)
                s.Cd[i] = colors.Length == n ? new Vector3(colors[i].r, colors[i].g, colors[i].b) : Vector3.one;
            s.Validate();
            return s;
        }
    }
}

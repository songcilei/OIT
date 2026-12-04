using System;
using System.Collections.Generic;
using System.Linq;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace PdgWorld.Sop
{
    public struct Sample
    {
        public Vector3 p, n;
        public Vector2 uv;
        public Color cd;
        public float cluster;
        public Sample(Vector3 p, Color c)
        {
            this.p = p;
            cd = c;
            n = Vector3.zero;
            uv = Vector2.zero;
            cluster = 0;
        }

        public static Sample Mix(Sample a, Sample b, float t) => new Sample(Vector3.LerpUnclamped(a.p, b.p, t), Color.LerpUnclamped(a.cd, b.cd, t))
        {
            n = Vector3.LerpUnclamped(a.n, b.n, t),
            uv = Vector2.LerpUnclamped(a.uv, b.uv, t),
            cluster = Mathf.LerpUnclamped(a.cluster, b.cluster, t)
        };
    }

    public struct Site
    {
        public Sample v;
        public int id;
        // Euler degrees in graph space and per-axis scale, not the prototype's own transform.
        public Vector3 rotation, scaleXYZ;
        public float yaw { get => rotation.y; set => rotation.y = value; }
        // Legacy uniform-scale accessor: writing sets all axes; reading returns X.
        public float scale { get => scaleXYZ.x; set => scaleXYZ = Vector3.one * value; }
        public string piece;
        public Site(Sample v, int id)
        {
            this.v = v;
            this.id = id;
            rotation = Vector3.zero;
            scaleXYZ = Vector3.one;
            piece = null;
        }
    }

    public sealed class Part
    {
        public Sample[] v;
        public int[] tri;
        public Material mat;
        public int[] faceIds; // Optional authored polygon id per triangle.
        public Part(Sample[] v, int[] tri, Material mat = null)
        {
            this.v = v;
            this.tri = tri;
            this.mat = mat;
        }
    }

    public sealed class Piece
    {
        public string name;
        public Part[] parts;
        public int? classId; // Independent of prototype identity.
        public Matrix4x4 frame = Matrix4x4.identity, source = Matrix4x4.identity;
        public Color tint = Color.white;
        public Piece Place(Matrix4x4 m, Color c, bool asPrototype = false) => new Piece
        {
            name = name,
            parts = parts,
            classId = classId,
            frame = m * (asPrototype ? Matrix4x4.identity : source) * frame,
            tint = tint * c
        };
        public IEnumerable<Part> Realize()
        {
            var m = source * frame;
            var normal = m.inverse.transpose;
            bool flip = m.determinant < 0;
            foreach (var part in parts)
            {
                var a = new Sample[part.v.Length];
                for (int i = 0; i < a.Length; i++)
                {
                    var v = part.v[i];
                    v.p = m.MultiplyPoint3x4(v.p);
                    v.n = normal.MultiplyVector(v.n).normalized;
                    v.cd *= tint;
                    a[i] = v;
                }

                var indices = part.tri;
                if (flip)
                {
                    indices = (int[])indices.Clone();
                    for (int i = 0; i < indices.Length; i += 3)
                        (indices[i], indices[i + 2]) = (indices[i + 2], indices[i]);
                }

                yield return new Part(a, indices, part.mat) { faceIds = part.faceIds };
            }
        }
    }

    public sealed class Value
    {
        public readonly List<Site> points = new List<Site>();
        public readonly List<Piece> pieces = new List<Piece>();
        public readonly List<Vector3[]> curves = new List<Vector3[]>();
        public IEnumerable<Part> Parts() => pieces.SelectMany(p => p.Realize());
        public void Add(string name, Part p)
        {
            pieces.Add(new Piece { name = name, parts = new[] { p } });
        }

        internal PrototypePool prototypePool;
        internal SopNode layerSource;
        internal Value layerGeometry; // Upstream SOP geometry, not a raster or a second mesh.
        public WorldGrayTex grayTex;
        public WorldBoardMask mask;
        public string notice;
        public string Summary => (notice == null ? "" : notice + " ¡¤ ") + $"points {points.Count}, curves {curves.Count} ({curves.Sum(x => x.Length)} samples), pieces {pieces.Count}, triangles {pieces.Sum(p => p.parts.Sum(m => m.tri.Length / 3))}";
    }

    internal static class Shapes
    {
        public static Part Make(SopNode n)
        {
            var v = new List<Sample>();
            var t = new List<int>();
            var faces = new List<int>();
            int nextFace = 0;
            int Add(Vector3 p)
            {
                v.Add(new Sample(p, n.color));
                return v.Count - 1;
            }

            void Tri(int a, int b, int c)
            {
                if (Vector3.Cross(v[b].p - v[a].p, v[c].p - v[a].p).sqrMagnitude > 1e-18f)
                    { faces.Add(nextFace); t.AddRange(new[] { a, b, c }); }
            }

            void Quad(int a, int b, int c, int d)
            {
                Tri(a, b, c);
                Tri(a, c, d);
                nextFace++;
            }

            int sides = Mathf.Clamp(n.segments, 3, 128);
            if (n.shape == Shape.Grid)
            {
                int w = Mathf.Clamp(n.columns, 2, 512), h = Mathf.Clamp(n.rows, 2, 512);
                for (int z = 0; z < h; z++)
                    for (int x = 0; x < w; x++)
                    {
                        int i = Add(new Vector3(x / (float)(w - 1) - .5f, 0, z / (float)(h - 1) - .5f));
                        if (x > 0 && z > 0)
                            Quad(i - w - 1, i - 1, i, i - w);
                    }
            }
            else if (n.shape == Shape.Box)
            {
                foreach (var y in new[]
                {
                    -.5f,
                    .5f
                }

                )
                    foreach (var z in new[]
                    {
                        -.5f,
                        .5f
                    }

                    )
                        foreach (var x in new[]
                        {
                            -.5f,
                            .5f
                        }

                        )
                            Add(new Vector3(x, y, z));
                Quad(0, 1, 3, 2);
                Quad(4, 6, 7, 5);
                Quad(0, 4, 5, 1);
                Quad(2, 3, 7, 6);
                Quad(0, 2, 6, 4);
                Quad(1, 5, 7, 3);
            }
            else
            {
                int rings = n.shape == Shape.Tube ? 1 : Mathf.Clamp(n.rows, 3, 128);
                for (int j = 0; j <= rings; j++)
                {
                    float f = j / (float)rings;
                    float y = n.shape == Shape.Tube ? f - .5f : -.5f * Mathf.Cos(Mathf.PI * f);
                    float r = n.shape == Shape.Tube ? Mathf.Lerp(n.radius, n.topRadius, f) : .5f * Mathf.Sin(Mathf.PI * f);
                    for (int i = 0; i < sides; i++)
                    {
                        float a = i * Mathf.PI * 2 / sides;
                        Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
                    }
                }

                for (int j = 0; j < rings; j++)
                    for (int i = 0; i < sides; i++)
                    {
                        int a = j * sides + i, b = j * sides + (i + 1) % sides;
                        Quad(a, a + sides, b + sides, b);
                    }

                if (n.shape == Shape.Tube)
                {
                    for (int i = 1; i < sides - 1; i++)
                    {
                        Tri(0, i, i + 1); nextFace++;
                        Tri(sides, sides + i + 1, sides + i); nextFace++;
                    }
                }
            }

            if (n.shape == Shape.Box)
            {
                // HIP face order: +Z, -Z, +Y, -Y, +X, -X. Keep legacy triangle order.
                int[] faceOrder = { 3, 2, 1, 0, 5, 4 };
                for (int i = 0; i < faces.Count; i++) faces[i] = faceOrder[faces[i]];
            }
            return new Part(v.ToArray(), t.ToArray()) { faceIds = faces.ToArray() };
        }

        public static Part[] Read(Mesh m, Material[] mats, Matrix4x4 matrix)
        {
            if (!m) throw new ArgumentException("Missing Mesh reference");
#if UNITY_EDITOR
            using (var snapshot=UnityEditor.MeshUtility.AcquireReadOnlyMeshData(m))
#else
            if (!m.isReadable) throw new ArgumentException($"Mesh '{m.name}' cannot be read in a Player. Enable Read/Write on its source model and rebuild.");
            using (var snapshot=Mesh.AcquireReadOnlyMeshData(m))
#endif
            {
                var data=snapshot[0];int count=data.vertexCount;
                bool hasColor=data.HasVertexAttribute(VertexAttribute.Color),hasNormal=data.HasVertexAttribute(VertexAttribute.Normal),hasUv=data.HasVertexAttribute(VertexAttribute.TexCoord0);
                var vertices=new Sample[count];var normalMatrix=matrix.inverse.transpose;
                using(var pos=new NativeArray<Vector3>(count,Allocator.TempJob))
                using(var colors=new NativeArray<Color>(hasColor?count:0,Allocator.TempJob))
                using(var normals=new NativeArray<Vector3>(hasNormal?count:0,Allocator.TempJob))
                using(var uvs=new NativeArray<Vector2>(hasUv?count:0,Allocator.TempJob)){
                    if(count>0)data.GetVertices(pos);
                    if(hasColor)data.GetColors(colors);if(hasNormal)data.GetNormals(normals);if(hasUv)data.GetUVs(0,uvs);
                    for(int i=0;i<count;i++)vertices[i]=new Sample(matrix.MultiplyPoint3x4(pos[i]),hasColor?colors[i]:Color.white){
                        n=hasNormal?normalMatrix.MultiplyVector(normals[i]).normalized:Vector3.zero,uv=hasUv?uvs[i]:Vector2.zero};
                }
                var parts=new Part[data.subMeshCount];bool mirrored=matrix.determinant<0;
                for(int s=0;s<parts.Length;s++){
                    var sub=data.GetSubMesh(s);
                    if(sub.topology!=MeshTopology.Triangles)throw new ArgumentException($"Triangle topology required: {m.name} (submesh {s})");
                    int[] ix;
                    using(var indices=new NativeArray<int>(sub.indexCount,Allocator.TempJob)){
                        data.GetIndices(indices,s,true);ix=indices.ToArray();
                    }
                    if(mirrored)for(int i=0;i<ix.Length;i+=3)(ix[i],ix[i+2])=(ix[i+2],ix[i]);
                    parts[s]=new Part(vertices,ix,s<mats.Length?mats[s]:null);
                }
                return parts;
            }
        }
    }
}

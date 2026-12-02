using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace PdgWorld
{
    // No graph references. Prepare is pure CPU work, Submit is main-thread only.
    internal sealed class Prepared
    {
        internal Page page;
        internal long readTicks;
        internal Vector3[] vertices, normals;
        internal int[] indices;
        internal Vector2[] uv;
        internal Color[] surfaceColors;
        internal Vector4[] packed;
        internal Bounds bounds;
        internal int[] counts;
        internal static Prepared From(Page p, Bounds[] prototypes = null, bool fullPrefab = false)
        {
            var r = new Prepared
            {
                page = p
            };
            float ox = p.x * p.size, oz = p.z * p.size;
            if (p.layer == Layer.Forest)
            {
                if (fullPrefab) return r;
                int count = p.trees.Length;
                r.packed = new Vector4[4 + count * 6];
                r.counts = new int[3];
                for (int i = 0; i < count; i++)
                    r.counts[p.species?[i] ?? 0]++;
                int[] next =
                {
                    0,
                    r.counts[0],
                    r.counts[0] + r.counts[1]
                };
                for (int j = 0; j < count; j++)
                {
                    int i = next[p.species?[j] ?? 0]++;
                    var t = p.trees[j];
                    var pos = new Vector3(ox + t.x, t.y, oz + t.z);
                    float s = t.w;
                    Pack(r.packed, 4 + 3 * i, s, pos);
                    Pack(r.packed, 4 + count * 3 + 3 * i, 1 / s, -pos / s);
                    var local = prototypes == null ? new Bounds(Vector3.up * 1.5f, new Vector3(2.8f, 3, 2.8f)) : prototypes[p.species?[j] ?? 0];
                    var b = new Bounds(pos + local.center * s, local.size * s);
                    if (j == 0)
                        r.bounds = b;
                    else
                        r.bounds.Encapsulate(b);
                }

                return r;
            }

            int n = p.n, stride = n + 3;
            float step = (float)p.size / n;
            bool split = p.uv.Length != 0;
            int countV = split ? 6 * n * n : (n + 1) * (n + 1);
            r.vertices = new Vector3[countV];
            r.normals = new Vector3[countV];
            r.uv = split ? p.uv : new Vector2[countV];
            r.indices = new int[6 * n * n];
            for (int i = 0; i < countV; i++)
            {
                int id = split ? WorldPlan.CornerPoint(i, n) : i, x = id % (n + 1), z = id / (n + 1), k = (z + 1) * stride + x + 1;
                r.vertices[i] = new Vector3(x * step, p.height[k], z * step);
                r.normals[i] = new Vector3(p.height[k - 1] - p.height[k + 1], 2 * step, p.height[k - stride] - p.height[k + stride]).normalized;
                if (!split)
                    r.uv[i] = new Vector2((float)x / n, (float)z / n);
            }

            for (int i = 0; i < r.indices.Length; i++)
                r.indices[i] = split ? i : WorldPlan.CornerPoint(i, n);
            TerrainLod.Stitch(r);
            if (p.surface != null)
            {
                var a = p.surface.Cd;
                r.surfaceColors = new Color[a.Length];
                for (int i = 0; i < a.Length; i++)
                    r.surfaceColors[i] = new Color(a[i].x, a[i].y, a[i].z);
            }

            return r;
        }

        static void Pack(Vector4[] v, int i, float s, Vector3 p)
        {
            v[i] = new Vector4(s, 0, 0, 0);
            v[i + 1] = new Vector4(s, 0, 0, 0);
            v[i + 2] = new Vector4(s, p.x, p.y, p.z);
        }
    }

    internal sealed class PageRenderer : IDisposable
    {
        class Slot
        {
            public GameObject go;
            public Mesh mesh, extra;
            public int[] counts;
            public GraphicsBuffer buffer;
            public BatchID batch;
            public int count;
            public Bounds bounds;
        }

        readonly Dictionary<int, Slot> slots = new Dictionary<int, Slot>();
        readonly List<Slot> visible = new List<Slot>();
        readonly BatchRendererGroup group;
        readonly BatchMeshID[] kinds = new BatchMeshID[3];
        readonly Mesh broad, rock;
        readonly Material surfaceMaterial;
        readonly BatchMaterialID[] materialIds = new BatchMaterialID[3];
        readonly Material[] speciesMats = new Material[3];
        internal readonly Bounds[] prototypeBounds = new Bounds[3];
        readonly Mesh tree;
        readonly Material leaf, ground;
        public static int Id(int x, int z, Layer l) => (z * 128 + x) * 2 + (int)l;
        static void Drop(UnityEngine.Object o)
        {
            if (!o)
                return;
            if (Application.isPlaying)
                UnityEngine.Object.Destroy(o);
            else
                UnityEngine.Object.DestroyImmediate(o);
        }

        readonly CopyInstancePages copies;
        internal bool FullPrefab => copies != null;
        internal void PumpCopies(float milliseconds) => copies?.Pump(milliseconds);

        public PageRenderer(Material template, GameObject prefab, bool meshOnly)
        {
            if ((!prefab || meshOnly) && BatchRendererGroup.BufferTarget != BatchBufferTarget.RawBuffer)
                throw new NotSupportedException("PDG preview requires a raw-buffer BRG backend (e.g. Windows D3D11/12)");
            Mesh nodeMesh = null;
            Material nodeMaterial = null;
            if (prefab && meshOnly)
                CopyPrefabBinding.MeshPrototype(prefab, out nodeMesh, out nodeMaterial);
            else if (prefab) copies = new CopyInstancePages(prefab);
            var shader = template ? template.shader : Shader.Find("Universal Render Pipeline/Lit");
            if (!shader)
                throw new InvalidOperationException("Assign a DOTS-instancing compatible URP material");
            leaf = template ? new Material(template) : new Material(shader);
            leaf.hideFlags = HideFlags.HideAndDontSave;
            ground = new Material(leaf)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            ground.SetColor("_BaseColor", new Color(.47f, .39f, .22f));
            surfaceMaterial = new Material(Resources.Load<Shader>("PDGVertexColor"))
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            // Full prefab pages use native scene renderers. Do not allocate an unused BRG, prototypes or GPU materials.
            if (copies != null) return;
            tree = Cone();
            group = new BatchRendererGroup(Cull, IntPtr.Zero);
            broad = Crown();
            rock = new Mesh
            {
                name = "PDG stone",
                hideFlags = HideFlags.HideAndDontSave
            };
            rock.vertices = new[]
            {
                new Vector3(0, .85f, 0),
                new Vector3(-.8f, .25f, 0),
                new Vector3(0, .2f, .7f),
                new Vector3(.8f, .3f, 0),
                new Vector3(0, .2f, -.6f),
                Vector3.zero
            };
            rock.triangles = new[]
            {
                0,
                1,
                2,
                0,
                2,
                3,
                0,
                3,
                4,
                0,
                4,
                1,
                5,
                2,
                1,
                5,
                3,
                2,
                5,
                4,
                3,
                5,
                1,
                4
            };
            rock.RecalculateNormals();
            var defaults = new[]
            {
                tree,
                broad,
                rock
            };
            usesNodeMaterial = nodeMaterial != null;
            for (int i = 0; i < 3; i++)
            {
                var m = nodeMesh ? nodeMesh : defaults[i];
                prototypeBounds[i] = m.bounds;
                kinds[i] = group.RegisterMesh(m);
                speciesMats[i] = new Material(nodeMaterial ? nodeMaterial : leaf);
                speciesMats[i].hideFlags = HideFlags.HideAndDontSave;
                if (i == 2 && !nodeMaterial)
                    speciesMats[i].SetColor("_BaseColor", new Color(.35f, .34f, .3f));
                materialIds[i] = group.RegisterMaterial(speciesMats[i]);
            }


            group.SetGlobalBounds(new Bounds(Vector3.zero, Vector3.one * 1000000));
        }

        readonly bool usesNodeMaterial;
        public void Tint(Color c)
        {
            if (copies != null || usesNodeMaterial) return;
            speciesMats[0].SetColor("_BaseColor", c);
            speciesMats[1].SetColor("_BaseColor", Color.Lerp(c, new Color(.37f, .54f, .18f), .42f));
        }

        static Mesh Crown()
        {
            var v = new List<Vector3>();
            var tri = new List<int>();
            int sides = 7;
            float[] ys =
            {
                0,
                .85f,
                .9f,
                1.45f,
                2.15f,
                2.55f
            };
            float[] rs =
            {
                .15f,
                .15f,
                .8f,
                1.15f,
                .84f,
                .05f
            };
            for (int j = 0; j < ys.Length; j++)
                for (int i = 0; i < sides; i++)
                {
                    float a = i * (2 * Mathf.PI / sides);
                    v.Add(new Vector3(rs[j] * Mathf.Cos(a), ys[j], rs[j] * Mathf.Sin(a)));
                    if (j == 0)
                        continue;
                    int lo = (j - 1) * sides + i, hi = j * sides + i, next = (i + 1) % sides;
                    tri.Add(lo);
                    tri.Add(hi);
                    tri.Add((j - 1) * sides + next);
                    tri.Add((j - 1) * sides + next);
                    tri.Add(hi);
                    tri.Add(j * sides + next);
                }

            var mesh = new Mesh
            {
                name = "PDG broadleaf",
                hideFlags = HideFlags.HideAndDontSave
            };
            mesh.SetVertices(v);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        static Mesh Cone()
        {
            var m = new Mesh
            {
                name = "PDG pine",
                hideFlags = HideFlags.HideAndDontSave
            };
            var pts = new List<Vector3>();
            var idx = new List<int>();
            for (int ring = 0; ring < 2; ring++)
            {
                float y = ring == 0 ? 0 : 1, r = ring == 0 ? 1 : .72f;
                for (int i = 0; i < 8; i++)
                {
                    float a = i * Mathf.PI / 4, b = (i + 1) * Mathf.PI / 4;
                    int k = pts.Count;
                    pts.Add(new Vector3(r * Mathf.Cos(b), y, r * Mathf.Sin(b)));
                    pts.Add(new Vector3(r * Mathf.Cos(a), y, r * Mathf.Sin(a)));
                    pts.Add(Vector3.up * (y + 2));
                    idx.Add(k);
                    idx.Add(k + 1);
                    idx.Add(k + 2);
                }
            }

            m.SetVertices(pts);
            m.SetTriangles(idx, 0);
            m.RecalculateNormals();
            return m;
        }

        internal long meshCreate, meshUpload, sceneCreate;
        internal void ResetTimings()
        {
            meshCreate = meshUpload = sceneCreate = 0;
        }

        static long Now() => System.Diagnostics.Stopwatch.GetTimestamp();
        public void Submit(Prepared r, bool measure = false, bool collision = false)
        {
            var p = r.page;
            int id = Id(p.x, p.z, p.layer);
            if (copies != null && p.layer == Layer.Forest) { copies.Submit(id,p); return; }
            var s = new Slot();
            try
            {
                if (p.layer == Layer.Terrain)
                {
                    long t = measure ? Now() : 0;
                    s.mesh = new Mesh
                    {
                        name = "PDG tile",
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    if (p.surface != null && p.surface.triangles.Length > 0)
                        s.extra = new Mesh
                        {
                            name = "PDG surface",
                            hideFlags = HideFlags.HideAndDontSave
                        };
                    if (measure)
                    {
                        long e = Now();
                        meshCreate += e - t;
                        t = e;
                    }

                    s.mesh.vertices = r.vertices;
                    s.mesh.normals = r.normals;
                    s.mesh.uv = r.uv;
                    s.mesh.triangles = r.indices;
                    s.mesh.UploadMeshData(!collision);
                    if (s.extra)
                    {
                        var a = p.surface;
                        s.extra.vertices = a.P;
                        s.extra.normals = a.N;
                        s.extra.uv = a.uv;
                        s.extra.colors = r.surfaceColors;
                        s.extra.triangles = a.triangles;
                        s.extra.UploadMeshData(true);
                    }

                    if (measure)
                    {
                        long e = Now();
                        meshUpload += e - t;
                        t = e;
                    }

                    s.go = new GameObject($"PDG terrain {p.x},{p.z}")
                    {
                        hideFlags = HideFlags.HideAndDontSave
                    };
                    s.go.transform.position = new Vector3(p.x * p.size, 0, p.z * p.size);
                    s.go.AddComponent<MeshFilter>().sharedMesh = s.mesh;
                    s.go.AddComponent<MeshRenderer>().sharedMaterial = ground;
                    if (collision)
                        s.go.AddComponent<MeshCollider>().sharedMesh = s.mesh;
                    if (s.extra)
                    {
                        var child = new GameObject("PDG geometry")
                        {
                            hideFlags = HideFlags.HideAndDontSave
                        };
                        child.transform.SetParent(s.go.transform, false);
                        child.AddComponent<MeshFilter>().sharedMesh = s.extra;
                        child.AddComponent<MeshRenderer>().sharedMaterial = surfaceMaterial;
                    }

                    if (measure)
                        sceneCreate += Now() - t;
                }
                else if (p.trees.Length > 0)
                {
                    int count = p.trees.Length;
                    s.buffer = new GraphicsBuffer(GraphicsBuffer.Target.Raw, r.packed.Length * 4, 4);
                    s.buffer.SetData(r.packed);
                    var meta = new NativeArray<MetadataValue>(2, Allocator.Temp);
                    try
                    {
                        meta[0] = new MetadataValue
                        {
                            NameID = Shader.PropertyToID("unity_ObjectToWorld"),
                            Value = 0x80000040u
                        };
                        meta[1] = new MetadataValue
                        {
                            NameID = Shader.PropertyToID("unity_WorldToObject"),
                            Value = 0x80000000u + (uint)(64 + 48 * count)
                        };
                        s.batch = group.AddBatch(meta, s.buffer.bufferHandle);
                    }
                    finally
                    {
                        meta.Dispose();
                    }

                    s.count = count;
                    s.counts = r.counts;
                    s.bounds = r.bounds;
                }

                Remove(id);
                slots.Add(id, s);
            }
            catch
            {
                Free(s);
                throw;
            }
        }

        void Free(Slot s)
        {
            if (s.go)
                s.go.SetActive(false);
            if (s.count > 0)
                group.RemoveBatch(s.batch);
            s.buffer?.Dispose();
            Drop(s.go);
            Drop(s.mesh);
            Drop(s.extra);
        }

        internal bool TerrainInView(Camera camera)
        {
            var planes = GeometryUtility.CalculateFrustumPlanes(camera);
            foreach (var slot in slots.Values)
                if (slot.go && slot.go.activeInHierarchy)
                {
                    var r = slot.go.GetComponent<MeshRenderer>();
                    if (r && r.enabled && GeometryUtility.TestPlanesAABB(planes, r.bounds))
                        return true;
                }

            return false;
        }

        public void Remove(int id)
        {
            copies?.Remove(id);
            if (slots.TryGetValue(id, out var s))
            {
                Free(s);
                slots.Remove(id);
            }
        }

        unsafe JobHandle Cull(BatchRendererGroup _, BatchCullingContext ctx, BatchCullingOutput output, IntPtr user)
        {
            var o = (BatchCullingOutputDrawCommands*)output.drawCommands.GetUnsafePtr();
            *o = default;
            visible.Clear();
            int max = 0;
            foreach (var s in slots.Values)
            {
                if (s.count == 0)
                    continue;
                bool show = true;
                var b = s.bounds;
                var e = b.extents;
                foreach (var plane in ctx.cullingPlanes)
                {
                    var v = plane.normal;
                    if (plane.GetDistanceToPoint(b.center) + Math.Abs(v.x) * e.x + Math.Abs(v.y) * e.y + Math.Abs(v.z) * e.z < 0)
                    {
                        show = false;
                        break;
                    }
                }

                if (show)
                {
                    visible.Add(s);
                    max = Math.Max(max, s.count);
                }
            }

            if (max == 0)
                return default;
            int commands = 0;
            foreach (var s in visible)
                foreach (int n in s.counts)
                    if (n > 0)
                        commands++;
            o->drawCommandCount = commands;
            o->drawRangeCount = 1;
            o->visibleInstanceCount = max;
            o->drawCommands = (BatchDrawCommand*)UnsafeUtility.Malloc((long)sizeof(BatchDrawCommand) * commands, 16, Allocator.TempJob);
            o->drawRanges = (BatchDrawRange*)UnsafeUtility.Malloc(sizeof(BatchDrawRange), 16, Allocator.TempJob);
            o->visibleInstances = (int*)UnsafeUtility.Malloc(4L * max, 16, Allocator.TempJob);
            for (int i = 0; i < max; i++)
                o->visibleInstances[i] = i;
            int cmd = 0;
            for (int i = 0; i < visible.Count; i++)
            {
                var s = visible[i];
                int offset = 0;
                for (int k = 0; k < 3; k++)
                {
                    if (s.counts[k] == 0)
                        continue;
                    o->drawCommands[cmd++] = new BatchDrawCommand
                    {
                        batchID = s.batch,
                        meshID = kinds[k],
                        visibleOffset = (uint)offset,
                        materialID = materialIds[k],
                        visibleCount = (uint)s.counts[k],
                        splitVisibilityMask = 255
                    };
                    offset += s.counts[k];
                }
            }

            o->drawRanges[0] = new BatchDrawRange
            {
                drawCommandsCount = (uint)commands,
                filterSettings = new BatchFilterSettings
                {
                    renderingLayerMask = uint.MaxValue
                }
            };
            return default;
        }

        public void Dispose()
        {
            copies?.Clear();
            foreach (var s in slots.Values)
                Free(s);
            slots.Clear();
            group?.Dispose();
            Drop(leaf);
            Drop(ground);
            Drop(surfaceMaterial);
            Drop(broad);
            Drop(rock);
            foreach (var m in speciesMats)
                Drop(m);
            Drop(tree);
        }
    }
}

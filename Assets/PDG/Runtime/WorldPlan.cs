using System;
using System.Linq;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using System.Globalization;
using System.Collections.Generic;
using System.Threading;
using UnityEngine;
using Unity.Mathematics;
using Unity.Burst;

namespace PdgWorld
{
    public enum Layer : byte
    {
        Terrain,
        Forest
    }

    public sealed class Page
    {
        public string key;
        public Layer layer;
        public int x, z, size, n;
        // One-cell halo height column, optional triangle-corner UV column; forest = local x,height,z,scale.
        public float[] height;
        public Vector2[] uv;
        public Vector4[] trees;
        public Surface surface;
        public byte[] species;
        public float[] rim;
        public int UploadEstimate => layer == Layer.Forest ? 96 * trees.Length + 64 : (surface == null ? 0 : surface.P.Length * 64 + surface.triangles.Length * 4) + (rim?.Length ?? 0) * 96 + (uv.Length != 0 ? 6 * n * n : (n + 1) * (n + 1)) * 32 + 24 * n * n;
    }

    [BurstCompile]
    public static unsafe class FieldKernel
    {
        [BurstCompile]
        public static void Fill(float* output, int stride, int x, int z, int n, int size, int seed, float amplitude)
        {
            float step = (float)size / n;
            for (int j = 0; j < stride; j++)
                for (int i = 0; i < stride; i++)
                {
                    float2 w = new float2(x * n + i - 1, z * n + j - 1) * step;
                    output[j * stride + i] = amplitude * noise.snoise(w * .03125f + new float2(seed % 997, seed % 389));
                }
        }
    }

    public sealed class WorldPlan
    {
        sealed class Step
        {
            public Op op;
            public float value;
            public ScalarCode code;
            public Func<float, float, float, float> custom;
            public string key;
        }

        readonly Step[][] paths = new Step[2][];
        readonly string[] baseKeys = new string[2];
        public readonly int tiles, size, n, seed;
        readonly GeoPlan geometry;
        // Presentation binding: read Unity objects only on the main thread; page keys depend on points, not appearance.
        public readonly bool hasCopies, meshInstancesOnly;
        public readonly GameObject prefab;
        public readonly string prefabGuid;
        readonly Vector2 a, b;
        readonly float roadReach;
        static string F(float x) => x.ToString("R", CultureInfo.InvariantCulture);
        public static string Hash(string s)
        {
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(s))).Replace("-", "").ToLowerInvariant();
        }

        public WorldPlan(WorldGraph g)
        {
            if (g.schema < 1 || g.schema > PdgVersion.Graph)
                throw new InvalidDataException("Unsupported graph schema: " + g.schema);
            geometry = g.geometry ? new GeoPlan(g.geometry) : null;
            tiles = g.tiles;
            size = g.tileSize;
            n = g.resolution;
            seed = g.seed;
            a = g.roadA;
            b = g.roadB;
            if (tiles < 1 || tiles > 128 || size < 4 || size > 512 || n < 2 || n > 64)
                throw new ArgumentException("Invalid world dimensions");
            var map = g.nodes.ToDictionary(t => t.id);
            var compiled = new Dictionary<string, Step>();
            for (int l = 0; l < 2; l++)
            {
                var ends = g.nodes.Where(t => t.op == (l == 0 ? Op.TerrainOutput : Op.ForestOutput)).ToArray();
                if (ends.Length != 1)
                    throw new ArgumentException("Expected exactly one " + (l == 0 ? "TerrainOutput" : "ForestOutput"));
                var chain = new List<WorldNode>();
                var seen = new HashSet<string>();
                WorldNode cur = ends[0];
                while (true)
                {
                    if (!seen.Add(cur.id))
                        throw new ArgumentException("Cycle at " + cur.op);
                    chain.Add(cur);
                    if (cur.op == Op.HeightField)
                        break;
                    if (cur.input == null || !map.TryGetValue(cur.input, out cur))
                        throw new ArgumentException("Missing input: " + chain.Last().op);
                }

                chain.Reverse();
                int domain = 0;
                var steps = new List<Step>();
                foreach (var t in chain)
                {
                    bool ok = t.op == Op.HeightField || ((t.op == Op.PointWrangle || t.op == Op.CustomHeight || t.op == Op.Scatter) && domain == 0) || ((t.op == Op.VertexWrangle || t.op == Op.TerrainOutput) && domain <= 1) || ((t.op == Op.RoadMask || t.op == Op.DensityWrangle || t.op == Op.ForestOutput || t.op == Op.CopyToPoints) && domain == 2);
                    if (!ok)
                        throw new ArgumentException("Incompatible input to " + t.op);
                    if (t.op == Op.CopyToPoints)
                    {
                        if (hasCopies) throw new ArgumentException("Only one CopyToPoints is supported on the active forest branch");
                        if (!t.prefab) throw new ArgumentException("CopyToPoints: select a Prefab asset");
                        if (t.prefab.scene.IsValid()) throw new ArgumentException("CopyToPoints requires a project asset, not a scene instance");
                        if (!t.meshInstancesOnly && t.prefab.GetComponentInChildren<WorldHost>(true))
                            throw new ArgumentException("CopyToPoints: a prefab containing a WorldHost would create nested world generators");
                        if (t.meshInstancesOnly) CopyPrefabBinding.MeshPrototype(t.prefab, out _, out _);
                        hasCopies = true; prefab = t.prefab; prefabGuid = t.prefabGuid; meshInstancesOnly = t.meshInstancesOnly;
                        continue;
                    }
                    if (t.op == Op.Scatter)
                    {
                        domain = 2;
                        scatterAxis = (int)t.value;
                    }

                    if (t.op == Op.VertexWrangle)
                        domain = 1;
                    if (!compiled.TryGetValue(t.id, out var s))
                    {
                        s = new Step
                        {
                            op = t.op,
                            value = t.value,
                            key = t.op.ToString()
                        };
                        switch (t.op)
                        {
                            case Op.PointWrangle:
                            case Op.VertexWrangle:
                            case Op.DensityWrangle:
                                s.code = ScalarCode.Compile(t.expression, t.op);
                                s.key += ":" + t.expression;
                                break;
                            case Op.CustomHeight:
                                if (!t.extension)
                                    throw new ArgumentException("Assign a HeightExtension");
                                s.custom = t.extension.Compile() ?? throw new ArgumentException("Empty extension");
                                s.key += ":" + t.extension.GetType().FullName + ":" + t.extension.CacheKey;
                                break;
                            case Op.Scatter:
                                if (t.value < 1 || t.value > 128 || t.value != (int)t.value)
                                    throw new ArgumentException("Scatter axis count must be integer 1..128");
                                goto case Op.HeightField;
                            case Op.RoadMask:
                                if (t.value <= 0 || t.value > 512)
                                    throw new ArgumentException("Road radius must be (0,512]");
                                goto case Op.HeightField;
                            case Op.HeightField:
                                s.key += ":" + F(t.value);
                                break;
                        }

                        compiled[t.id] = s;
                    }

                    steps.Add(s);
                    if (t.op == Op.RoadMask)
                        roadReach = Math.Max(roadReach, t.value);
                }

                paths[l] = steps.ToArray();
                baseKeys[l] = Hash(string.Join("|", new[] { "geometry:" + (geometry != null && geometry.HasScope ? "spatial" : ((l == 0 ? geometry?.TerrainKey : geometry?.ForestKey) ?? "-")), "kernel:" + PdgVersion.Kernel, "format:" + PdgVersion.Page, seed.ToString(), size.ToString(), n.ToString() }.Concat(steps.Select(s => s.key))));
            }

            if (TerrainReadsForest)
                baseKeys[0] = Hash(baseKeys[0] + "/base-scatter/" + string.Join("|", paths[1].Select(s => s.key)));
        }

        bool TerrainReadsForest => geometry != null && geometry.TerrainNeedsPoints;

        public int Reservation(Layer layer) => Reserve(layer, n, scatterAxis) + (geometry != null ? 16 * 1048576 : 0);
        readonly int scatterAxis;
        public static int MaxReservation(Layer layer) => Reserve(layer, 64, 128);
        static int Reserve(Layer layer, int n, int axis) => 131072 + (layer == Layer.Forest ? axis * axis * 240 + (n + 3) * (n + 3) * 8 : n * n * 6 * 96);
        public string Key(int x, int z, Layer l)
        {
            string road = "";
            if ((l == Layer.Forest || TerrainReadsForest) && roadReach > 0 && Touches(x, z))
                road = F(a.x) + "," + F(a.y) + "," + F(b.x) + "," + F(b.y);
            return Hash(baseKeys[(int)l] + (geometry != null && geometry.HasScope ? geometry.SpatialKey(x, z, size, n, l) : "") + "/" + x + "/" + z + "/" + road);
        }

        // Called only for the SAME coordinate on the previous desired window. Mirrors all inputs of Key().
        public bool CanReuseKey(WorldPlan previous, int x, int z, Layer layer)
        {
            if (previous == this)
                return true;
            if (previous == null || baseKeys[(int)layer] != previous.baseKeys[(int)layer])
                return false;
            if (geometry != null && geometry.HasScope && geometry.SpatialKey(x, z, size, n, layer) != previous.geometry.SpatialKey(x, z, size, n, layer))
                return false;
            if (layer != Layer.Forest && !TerrainReadsForest || roadReach <= 0)
                return true;
            // Vector2.operator== is approximate; string keys use round-trip floats, so compare exactly.
            if (a.Equals(previous.a) && b.Equals(previous.b))
                return true;
            return !Touches(x, z) && !previous.Touches(x, z);
        }

        // Segment vs expanded tile (slab test), not the whole diagonal's bounding rectangle.
        bool Touches(int x, int z)
        {
            float lo = 0, hi = 1;
            bool Axis(float p, float d, float min, float max)
            {
                if (d == 0)
                    return p >= min && p <= max;
                float t = (min - p) / d, u = (max - p) / d;
                if (t > u)
                {
                    var sw = t;
                    t = u;
                    u = sw;
                }

                lo = Math.Max(lo, t);
                hi = Math.Min(hi, u);
                return lo <= hi;
            }

            return Axis(a.x, b.x - a.x, x * size - roadReach, (x + 1) * size + roadReach) && Axis(a.y, b.y - a.y, z * size - roadReach, (z + 1) * size + roadReach);
        }

        static uint Mix(uint x)
        {
            unchecked
            {
                x ^= x >> 16;
                x *= 0x7feb352d;
                x ^= x >> 15;
                x *= 0x846ca68b;
                return x ^ (x >> 16);
            }
        }

        static float Unit(uint x) => (Mix(x) >> 8) * (1f / 16777216);
        public static int CornerPoint(int k, int n)
        {
            int cell = k / 6, i = cell % n, j = cell / n;
            int c = k % 6;
            return (j + (c == 1 || c == 4 || c == 5 ? 1 : 0)) * (n + 1) + i + (c == 2 || c == 3 || c == 5 ? 1 : 0);
        }

        public Page Generate(int x, int z, Layer l, CancellationToken token = default, bool coarse = false) => GenerateCore(x, z, l, token, coarse, false);
        unsafe Page GenerateCore(int x, int z, Layer l, CancellationToken token, bool coarse, bool legacyOnly)
        {
            var geometry = legacyOnly ? null : this.geometry;
            if (coarse && l != Layer.Terrain)
                throw new ArgumentException("Only terrain supports LOD");
            token.ThrowIfCancellationRequested();
            var p = new Page
            {
                x = x,
                z = z,
                n = n,
                size = size,
                key = Key(x, z, l),
                layer = l
            };
            int stride = n + 3;
            var path = paths[(int)l];
            float[] h = new float[stride * stride], stack = new float[64];
            fixed (float* ptr = h)
                FieldKernel.Fill(ptr, stride, x, z, n, size, seed, path[0].value);
            var row = new ScalarCode.Row();
            float step = (float)size / n;
            foreach (var s in path)
            {
                if (s.op != Op.PointWrangle && s.op != Op.CustomHeight)
                    continue;
                for (int j = 0; j < stride; j++)
                {
                    token.ThrowIfCancellationRequested();
                    for (int i = 0; i < stride; i++)
                    {
                        int k = j * stride + i;
                        row.x = (x * n + i - 1) * step;
                        row.z = (z * n + j - 1) * step;
                        row.y = h[k];
                        if (s.custom != null)
                            row.y = s.custom(row.x, row.z, row.y);
                        else
                            s.code.Run(ref row, stack);
                        h[k] = row.y;
                    }
                }
            }

            bool needSource = geometry != null && (l == Layer.Terrain && !coarse ? geometry.TerrainNeedsPoints : geometry.HeightNeedsPoints);
            var basePoints = needSource ? GenerateCore(x, z, Layer.Forest, token, false, true).trees : null;
            var context = new TileContext(x, z, n, size, h, basePoints, token);
            if (geometry != null)
            {
                if (l == Layer.Terrain && !coarse)
                {
                    var result = geometry.Terrain(context);
                    h = result.heights;
                    p.surface = result.mesh;
                }
                else
                    h = geometry.Heights(context);
                if (h == null || h.Length != stride * stride)
                    throw new InvalidDataException("Height output length");
            }

            if (l == Layer.Terrain)
            {
                if (coarse)
                {
                    p.height = h;
                    return TerrainLod.Coarse(p);
                }

                p.surface?.Validate();
                p.height = h;
                var vertex = path.Where(s => s.op == Op.VertexWrangle).ToArray();
                p.uv = Array.Empty<Vector2>();
                if (vertex.Length != 0)
                {
                    var uv = new Vector2[6 * n * n];
                    bool distinct = false;
                    for (int k = 0; k < uv.Length; k++)
                    {
                        int id = CornerPoint(k, n), i = id % (n + 1), j = id / (n + 1);
                        row.x = (x * n + i) * step;
                        row.z = (z * n + j) * step;
                        row.y = h[(j + 1) * stride + i + 1];
                        row.u = (float)i / n;
                        row.v = (float)j / n;
                        row.corner = k % 3;
                        foreach (var s in vertex)
                            s.code.Run(ref row, stack);
                        uv[k] = new Vector2(row.u, row.v);
                        distinct |= row.u != (float)i / n || row.v != (float)j / n;
                    }

                    if (distinct)
                        p.uv = uv;
                }

                return p;
            }

            int axis = (int)path.First(s => s.op == Op.Scatter).value;
            var trees = new List<Vector4>();
            Vector2 d = b - a;
            float len = d.sqrMagnitude;
            bool near = Touches(x, z);
            for (int j = 0; j < axis; j++)
            {
                token.ThrowIfCancellationRequested();
                for (int i = 0; i < axis; i++)
                {
                    uint id = Mix((uint)seed ^ Mix((uint)(x * axis + i)) ^ Mix((uint)(z * axis + j) + 0x9e3779b9));
                    float lx = (i + Unit(id)) / axis * size, lz = (j + Unit(id + 1)) / axis * size;
                    float gx = lx / step, gz = lz / step;
                    int ix = Math.Min(n - 1, (int)gx), iz = Math.Min(n - 1, (int)gz);
                    float u = gx - ix, v = gz - iz;
                    int k = (iz + 1) * stride + ix + 1;
                    row.x = x * size + lx;
                    row.z = z * size + lz;
                    row.y = u + v <= 1 ? h[k] + u * (h[k + 1] - h[k]) + v * (h[k + stride] - h[k]) : h[k + stride + 1] + (1 - u) * (h[k + stride] - h[k + stride + 1]) + (1 - v) * (h[k + 1] - h[k + stride + 1]);
                    row.density = 1;
                    row.road = 0;
                    foreach (var s in path)
                    {
                        if (s.op == Op.RoadMask)
                        {
                            float dist = s.value;
                            if (near)
                            {
                                var rel = new Vector2(row.x, row.z) - a;
                                float t = len == 0 ? 0 : Math.Max(0, Math.Min(1, Vector2.Dot(rel, d) / len));
                                dist = Math.Min(s.value, (rel - d * t).magnitude);
                            }

                            row.road = dist;
                            row.density *= dist < s.value ? 0 : 1;
                        }
                        else if (s.op == Op.DensityWrangle)
                            s.code.Run(ref row, stack);
                    }

                    if (Unit(id + 2) < row.density)
                        trees.Add(new Vector4(lx, row.y, lz, .7f + Unit(id + 3) * .8f));
                }
            }

            p.trees = trees.ToArray();
            if (geometry != null)
            {
                var set = geometry.Points(new TileContext(x, z, n, size, context.height, p.trees, token));
                p.trees = set.rows;
                p.species = set.kind;
                if (p.trees == null || p.trees.Length > 16384 || p.species != null && (p.species.Length != p.trees.Length || Array.Exists(p.species, v => v > 2)))
                    throw new InvalidDataException("Point output columns");
            }

            return p;
        }
    }
}

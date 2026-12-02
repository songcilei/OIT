using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using UnityEngine;

namespace PdgWorld
{
    public enum Port
    {
        Height,
        Points,
        Curve,
        Distance,
        Mesh
    }

    public enum GeoOp
    {
        Height,
        Points,
        Spline,
        Distance,
        Flatten,
        ClearAndClassify,
        Road,
        ImportMesh,
        Wrangle,
        DeleteFaces,
        Custom,
        Subgraph,
        Argument
    }

    [Serializable]
    public sealed class GeoNode
    {
        public Vector2 position;
        public bool placed;
        public GeoOp op;
        public int[] inputs = Array.Empty<int>();
        public float width = 3;
        public Vector3[] knots = Array.Empty<Vector3>();
        public Vector2Int tile;
        public Mesh mesh;
        [TextArea(3, 8)]
        public string code = "@P=@P+@N*0.1; @Cd=select(@P.y>0,vec(1,0,0),vec(0,1,0));";
        public GeometryOperator extension;
        public GeometryGraph subgraph;
        public int subOutput, argumentIndex;
        public Port argumentType;
    }

    public sealed class TileContext
    {
        public readonly int x, z, n, size;
        public readonly float[] height;
        public readonly Vector4[] points;
        internal readonly GeoValue[] args;
        public readonly CancellationToken token;
        public TileContext(int x, int z, int n, int size, float[] h, Vector4[] p, CancellationToken t, GeoValue[] args = null)
        {
            this.x = x;
            this.z = z;
            this.n = n;
            this.size = size;
            height = h;
            points = p;
            token = t;
            this.args = args;
        }

        public float Sample(float[] h, float px, float pz)
        {
            float u = Mathf.Clamp(px * n / size, 0, n), v = Mathf.Clamp(pz * n / size, 0, n);
            int i = Math.Min(n - 1, (int)u), j = Math.Min(n - 1, (int)v), s = n + 3, k = (j + 1) * s + i + 1;
            u -= i;
            v -= j;
            return u + v <= 1 ? h[k] + u * (h[k + 1] - h[k]) + v * (h[k + s] - h[k]) : h[k + s + 1] + (1 - u) * (h[k + s] - h[k + s + 1]) + (1 - v) * (h[k + 1] - h[k + s + 1]);
        }
    }

    public sealed class PointSet
    {
        public Vector4[] rows;
        public byte[] kind;
    }

    public sealed class GeoValue
    {
        public Port type;
        public float[] height;
        public PointSet points;
        public Vector3[] curve;
        internal CurveIndex index;
        public Func<float, float, Vector2> distance;
        public Func<float, float, Vector2> CurveSampler()
        {
            if (type != Port.Curve)
                throw new ArgumentException("Curve port required");
            return (index ?? new CurveIndex(curve)).Query;
        }

        public Surface mesh;
    }

    public delegate GeoValue GeoKernel(TileContext context, GeoValue[] inputs);
    [CreateAssetMenu(menuName = "PDG/Geometry Graph")]
    public sealed class GeometryGraph : ScriptableObject
    {
        public List<GeoNode> nodes = new List<GeoNode>();
        public int heightOutput = -1, pointsOutput = -1, meshOutput = -1;
        public void RoadExample()
        {
            nodes = new List<GeoNode>
            {
                new GeoNode
                {
                    op = GeoOp.Height
                },
                new GeoNode
                {
                    op = GeoOp.Points
                },
                new GeoNode
                {
                    op = GeoOp.Spline,
                    knots = new[]
                    {
                        new Vector3(0, 1, 14),
                        new Vector3(40, 2, 28),
                        new Vector3(68, 2, 20),
                        new Vector3(120, 1, 50)
                    }
                },
                new GeoNode
                {
                    op = GeoOp.Distance,
                    inputs = new[]
                    {
                        2
                    }
                },
                new GeoNode
                {
                    op = GeoOp.Flatten,
                    inputs = new[]
                    {
                        0,
                        3
                    },
                    width = 4
                },
                new GeoNode
                {
                    op = GeoOp.ClearAndClassify,
                    inputs = new[]
                    {
                        1,
                        3
                    },
                    width = 4
                },
                new GeoNode
                {
                    op = GeoOp.Road,
                    inputs = new[]
                    {
                        2,
                        4
                    },
                    width = 2.6f
                }
            };
            heightOutput = 4;
            pointsOutput = 5;
            meshOutput = 6;
        }
    }

    public sealed class GeoPlan
    {
        sealed class Step
        {
            public int[] sources;
            public Port port;
            public GeoKernel run;
            public string key;
            public bool needsPoints, scoped;
            public GeometryInfluence influence;
            public string intrinsic;
            public GeoPlan nested;
            public int nestedRoot;
        }

        readonly List<Step> steps = new List<Step>();
        readonly int hi, pi, mi;
        public string Key { get; private set; }
        internal bool HeightNeedsPoints => hi >= 0 && steps[hi].needsPoints;
        internal bool TerrainNeedsPoints => HeightNeedsPoints || mi >= 0 && steps[mi].needsPoints;
        public string TerrainKey { get; private set; }
        public string ForestKey { get; private set; }
        internal bool HasScope { get; private set; }

        public GeoPlan(GeometryGraph graph) : this(graph, new HashSet<GeometryGraph>(), -1)
        {
        }

        GeoPlan(GeometryGraph g, HashSet<GeometryGraph> stack, int root)
        {
            if (!g || !stack.Add(g))
                throw new ArgumentException("Missing or recursive geometry graph");
            int n = g.nodes.Count;
            if (n > 256)
                throw new ArgumentException("Geometry graph limit");
            for (int i = 0; i < n; i++)
                steps.Add(null);
            var active = new HashSet<int>();
            Step Build(int i)
            {
                if (i < 0 || i >= n)
                    throw new ArgumentException("Missing geometry input " + i);
                if (steps[i] != null)
                    return steps[i];
                if (!active.Add(i))
                    throw new ArgumentException("Geometry cycle at " + i);
                var node = g.nodes[i];
                var s = new Step
                {
                    sources = (int[])node.inputs.Clone()
                };
                Port[] ports = Array.Empty<Port>();
                string key = node.op.ToString();
                float w = node.width;
                switch (node.op)
                {
                    case GeoOp.Height:
                        s.port = Port.Height;
                        s.run = (c, a) => new GeoValue
                        {
                            type = Port.Height,
                            height = c.height
                        };
                        break;
                    case GeoOp.Points:
                        s.needsPoints = true;
                        s.port = Port.Points;
                        s.run = (c, a) => new GeoValue
                        {
                            type = Port.Points,
                            points = new PointSet
                            {
                                rows = c.points ?? throw new ArgumentException("Points are unavailable on the terrain branch")
                            }
                        };
                        break;
                    case GeoOp.Spline:
                        var curve = RoadGeometry.Spline(node.knots);
                        key += JsonUtility.ToJson(new CurveKey { v = node.knots });
                        var tree = new CurveIndex(curve);
                        s.port = Port.Curve;
                        s.run = (c, a) => new GeoValue
                        {
                            type = Port.Curve,
                            curve = curve,
                            index = tree
                        };
                        break;
                    case GeoOp.Distance:
                        ports = new[]
                        {
                            Port.Curve
                        };
                        s.port = Port.Distance;
                        s.run = (c, a) => new GeoValue
                        {
                            type = Port.Distance,
                            distance = a[0].CurveSampler()
                        };
                        break;
                    case GeoOp.Flatten:
                        ports = new[]
                        {
                            Port.Height,
                            Port.Distance
                        };
                        s.port = Port.Height;
                        s.run = (c, a) =>
                        {
                            var h = (float[])a[0].height.Clone();
                            int st = c.n + 3;
                            for (int j = 0; j < st; j++)
                            {
                                c.token.ThrowIfCancellationRequested();
                                for (int k = 0; k < st; k++)
                                {
                                    var d = a[1].distance((c.x + (k - 1f) / c.n) * c.size, (c.z + (j - 1f) / c.n) * c.size);
                                    int q = j * st + k;
                                    h[q] = Mathf.Lerp(d.y, h[q], Mathf.SmoothStep(0, 1, (d.x - w) / w));
                                }
                            }

                            return new GeoValue
                            {
                                type = Port.Height,
                                height = h
                            };
                        };
                        break;
                    case GeoOp.ClearAndClassify:
                        ports = new[]
                        {
                            Port.Points,
                            Port.Distance
                        };
                        s.port = Port.Points;
                        s.run = (c, a) =>
                        {
                            var rows = new List<Vector4>();
                            var kinds = new List<byte>();
                            foreach (var p in a[0].points.rows)
                            {
                                if (a[1].distance(c.x * c.size + p.x, c.z * c.size + p.z).x < w)
                                    continue;
                                rows.Add(p);
                                kinds.Add((byte)((int)(p.w * 1391) % 3));
                            }

                            return new GeoValue
                            {
                                type = Port.Points,
                                points = new PointSet
                                {
                                    rows = rows.ToArray(),
                                    kind = kinds.ToArray()
                                }
                            };
                        };
                        break;
                    case GeoOp.Road:
                        ports = new[]
                        {
                            Port.Curve,
                            Port.Height
                        };
                        s.port = Port.Mesh;
                        s.run = (c, a) => new GeoValue
                        {
                            type = Port.Mesh,
                            mesh = RoadGeometry.Strip(c, a[0].curve, a[1].height, w)
                        };
                        break;
                    case GeoOp.ImportMesh:
                        var surface = Surface.Import(node.mesh);
                        var tile = node.tile;
                        using (var mem = new MemoryStream())
                        using (var wr = new BinaryWriter(mem))
                        {
                            surface.Write(wr);
                            mem.Position = 0;
                            using (var digest = System.Security.Cryptography.SHA256.Create())
                                key += BitConverter.ToString(digest.ComputeHash(mem)) + "/" + tile.x + "/" + tile.y;
                        }

                        s.port = Port.Mesh;
                        s.run = (c, a) => new GeoValue
                        {
                            type = Port.Mesh,
                            mesh = c.x == tile.x && c.z == tile.y ? surface.Copy() : new Surface()
                        };
                        break;
                    case GeoOp.Wrangle:
                        ports = new[]
                        {
                            Port.Mesh
                        };
                        s.port = Port.Mesh;
                        var prog = new VertexProgram(node.code);
                        key += node.code;
                        s.run = (c, a) => new GeoValue
                        {
                            type = Port.Mesh,
                            mesh = prog.Run(a[0].mesh)
                        };
                        break;
                    case GeoOp.DeleteFaces:
                        ports = new[]
                        {
                            Port.Mesh
                        };
                        s.port = Port.Mesh;
                        s.run = (c, a) =>
                        {
                            var m = a[0].mesh.Copy();
                            if (!m.attributes.TryGetValue("keep", out var keep))
                                throw new ArgumentException("DeleteFaces needs @keep");
                            var t = new List<int>();
                            for (int j = 0; j < m.triangles.Length; j += 3)
                            {
                                int k = m.triangles[j], b = m.triangles[j + 1], d = m.triangles[j + 2];
                                if (keep[k].x > 0 && keep[b].x > 0 && keep[d].x > 0)
                                {
                                    t.Add(k);
                                    t.Add(b);
                                    t.Add(d);
                                }
                            }

                            m.triangles = t.ToArray();
                            return new GeoValue
                            {
                                type = Port.Mesh,
                                mesh = m
                            };
                        };
                        break;
                    case GeoOp.Custom:
                        var ext = node.extension;
                        if (!ext || string.IsNullOrWhiteSpace(ext.VersionKey) || ext.Reads == null || ext.Writes == null)
                            throw new ArgumentException("Custom operator requires contract and version key");
                        ports = ext.Inputs ?? throw new ArgumentException("Missing custom input declarations");
                        s.port = ext.Output;
                        s.run = ext.Compile() ?? throw new ArgumentException("Empty kernel");
                        s.influence = ext.Influence;
                        if (s.influence.bounded)
                        {
                            var scope = s.influence;
                            if (scope.passthroughInput < 0 || scope.passthroughInput >= ports.Length || ports[scope.passthroughInput] != s.port || !(scope.worldXZ.width >= 0 && scope.worldXZ.height >= 0))
                                throw new ArgumentException("Bounded kernel needs a finite region and same-type passthrough");
                            s.scoped = true;
                            key += JsonUtility.ToJson(scope);
                        }

                        key += ext.GetType().AssemblyQualifiedName + ":" + ext.VersionKey + ":" + ext.ParameterKey + ":" + string.Join(",", ext.Reads) + ":" + string.Join(",", ext.Writes);
                        break;
                    case GeoOp.Argument:
                        int arg = node.argumentIndex;
                        if (arg < 0 || arg >= 8)
                            throw new ArgumentException("Subgraph argument index must be 0..7");
                        s.port = node.argumentType;
                        key += ":" + arg + ":" + s.port;
                        s.run = (c, a) => c.args != null && arg < c.args.Length ? c.args[arg] : throw new ArgumentException("Unbound subgraph argument #" + arg);
                        break;
                    case GeoOp.Subgraph:
                        if (node.subOutput < 0)
                            throw new ArgumentException("Choose a subgraph output node");
                        var sub = new GeoPlan(node.subgraph, stack, node.subOutput);
                        int idx = node.subOutput;
                        s.port = sub.steps[idx].port;
                        ports = Signature(node.subgraph, idx);
                        s.needsPoints = sub.steps[idx].needsPoints;
                        s.run = (c, a) => sub.Evaluate(a.Length == 0 ? c : new TileContext(c.x, c.z, c.n, c.size, c.height, c.points, c.token, a), idx);
                        s.nested = sub;
                        s.nestedRoot = idx;
                        s.scoped = sub.HasScope;
                        key += sub.Key;
                        break;
                    default:
                        throw new ArgumentException("Unknown geometry operator");
                }

                if (node.op == GeoOp.Road || node.op == GeoOp.Flatten || node.op == GeoOp.ClearAndClassify)
                {
                    if (!(w > 0 && w <= 512))
                        throw new ArgumentException("Width outside (0,512]");
                    key += w.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                }

                if (ports.Length != s.sources.Length)
                    throw new ArgumentException("Input count at " + i + " " + node.op);
                s.intrinsic = key;
                foreach (var ix in s.sources.Select((id, k) => new { id, k }))
                {
                    var child = Build(ix.id);
                    if (child.port != ports[ix.k])
                        throw new ArgumentException("Wrong port at " + i + " input " + ix.k);
                    s.needsPoints |= child.needsPoints;
                    s.scoped |= child.scoped;
                    key += "/" + child.key;
                }

                HasScope |= s.scoped;
                s.key = WorldPlan.Hash(key);
                active.Remove(i);
                return steps[i] = s;
            }

            hi = g.heightOutput;
            pi = g.pointsOutput;
            mi = g.meshOutput;
            if (root >= 0)
            {
                Key = Build(root).key;
            }
            else
            {
                string Out(int i, Port p)
                {
                    if (i == -1)
                        return "-";
                    var s = Build(i);
                    if (s.port != p)
                        throw new ArgumentException("Output requires " + p);
                    return s.key;
                }

                var heightKey = Out(hi, Port.Height);
                TerrainKey = WorldPlan.Hash(heightKey + Out(mi, Port.Mesh));
                ForestKey = WorldPlan.Hash(heightKey + Out(pi, Port.Points));
                if (steps.Where((s, i) => s != null && g.nodes[i].op == GeoOp.Argument).Any())
                    throw new ArgumentException("World outputs cannot contain unbound subgraph arguments");
                Key = WorldPlan.Hash(TerrainKey + ForestKey);
            }

            stack.Remove(g);
        }

        string Spatial(int i, int x, int z, int size, int n, string[] memo)
        {
            if (i < 0)
                return "-";
            var s = steps[i];
            if (!s.scoped)
                return s.key;
            if (memo[i] != null)
                return memo[i];
            if (!s.influence.Touches(x, z, size, n))
                return memo[i] = Spatial(s.sources[s.influence.passthroughInput], x, z, size, n, memo);
            string key = s.nested != null && s.nested.HasScope ? "Subgraph" + s.nested.Spatial(s.nestedRoot, x, z, size, n, new string[s.nested.steps.Count]) : s.intrinsic;
            foreach (int id in s.sources)
                key += "/" + Spatial(id, x, z, size, n, memo);
            return memo[i] = WorldPlan.Hash(key);
        }

        internal string SpatialKey(int x, int z, int size, int n, Layer layer)
        {
            var memo = new string[steps.Count];
            return WorldPlan.Hash(Spatial(hi, x, z, size, n, memo) + Spatial(layer == Layer.Terrain ? mi : pi, x, z, size, n, memo));
        }

        public static Port[] Signature(GeometryGraph graph, int root)
        {
            var slots = new SortedDictionary<int, Port>();
            var seen = new HashSet<int>();
            void Inspect(int i)
            {
                if (!graph || i < 0 || i >= graph.nodes.Count || !seen.Add(i))
                    return;
                var n = graph.nodes[i];
                if (n.op == GeoOp.Argument)
                {
                    if (n.argumentIndex < 0 || n.argumentIndex > 7 || slots.TryGetValue(n.argumentIndex, out var t) && t != n.argumentType)
                        throw new ArgumentException("Invalid subgraph argument declaration");
                    slots[n.argumentIndex] = n.argumentType;
                }

                foreach (int id in n.inputs)
                    Inspect(id);
            }

            Inspect(root);
            if (slots.Keys.Where((k, j) => k != j).Any())
                throw new ArgumentException("Argument indices must be contiguous from zero");
            return slots.Values.ToArray();
        }

        [Serializable]
        class CurveKey
        {
            public Vector3[] v;
        }

        public static GeoValue Preview(GeometryGraph g, int node, TileContext c) => new GeoPlan(g, new HashSet<GeometryGraph>(), node).Evaluate(c, node);
        GeoValue Evaluate(TileContext c, int node, GeoValue[] memo = null)
        {
            if (memo == null)
                memo = new GeoValue[steps.Count];
            GeoValue Eval(int i)
            {
                if (memo[i] != null)
                    return memo[i];
                c.token.ThrowIfCancellationRequested();
                var s = steps[i];
                if (!s.influence.Touches(c.x, c.z, c.size, c.n))
                    return memo[i] = Eval(s.sources[s.influence.passthroughInput]);
                var v = s.run(c, s.sources.Select(Eval).ToArray());
                if (v == null || v.type != s.port)
                    throw new ArgumentException("Invalid result at " + i);
                return memo[i] = v;
            }

            return Eval(node);
        }

        public (float[] heights, Surface mesh) Terrain(TileContext c)
        {
            var memo = new GeoValue[steps.Count];
            return (hi < 0 ? c.height : Evaluate(c, hi, memo).height, mi < 0 ? null : Evaluate(c, mi, memo).mesh);
        }

        public float[] Heights(TileContext c) => hi < 0 ? c.height : Evaluate(c, hi).height;
        public Surface Mesh(TileContext c) => mi < 0 ? null : Evaluate(c, mi).mesh;
        public PointSet Points(TileContext c) => pi < 0 ? new PointSet
        {
            rows = c.points
        }

        : Evaluate(c, pi).points;
    }
}


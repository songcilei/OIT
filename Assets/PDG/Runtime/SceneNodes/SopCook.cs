using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random = System.Random;

namespace PdgWorld.Sop
{
    public sealed partial class SopCook
    {
        readonly SceneSopGraph graph;
        readonly SceneSopHost host;
        readonly Dictionary<string, SopNode> byId;
        readonly HashSet<string> visiting = new HashSet<string>();
        public readonly Dictionary<string, Value> results = new Dictionary<string, Value>();
        public SopCook(SceneSopGraph graph, SceneSopHost host = null)
        {
            this.graph = graph;
            this.host = host;
            byId = graph.nodes.ToDictionary(n => n.id);
        }

        readonly Dictionary<(string,string,Value),WorldBoardLayer> layerCache = new Dictionary<(string,string,Value),WorldBoardLayer>();
        internal bool TryNode(string id, out SopNode node) => byId.TryGetValue(id, out node);

        // GetBlackboard has an implicit edge only to its selected Live layer sources.
        // A published snapshot must not acquire live watches or inherit loop variables.
        internal IEnumerable<SopNode> LiveLayerInputs(SopNode reader)
        {
            var read=reader.read;
            if(reader.op!=SopOp.GetBlackboard || string.IsNullOrEmpty(read?.boardId) || !byId.TryGetValue(read.boardId,out var owner)
                || owner.ignored || owner.board?.updateMode!=BoardUpdateMode.Live)yield break;
            SopNode Find(string layer) {
                int slot=owner.board.layers.FindIndex(l=>l.id==layer);
                string id=slot>=0 && slot<owner.inputs.Length?owner.inputs[slot]:null;
                return !string.IsNullOrEmpty(id) && byId.TryGetValue(id,out var node)?node:null;
            }
            var first=Find(read.layerId);if(first!=null)yield return first;
            if(read.additionalLayers!=null)foreach(var rule in read.additionalLayers){var node=Find(rule?.layerId);if(node!=null)yield return node;}
        }
        internal SopNode BypassSource(SopNode n)
        {
            if(n.op==SopOp.SceneOutput)return null; // Muted sink publishes nothing.
            if(n.op==SopOp.ForEachEnd && !string.IsNullOrEmpty(n.beginId) && byId.TryGetValue(n.beginId,out var begin)) n=begin;
            for(int i=0;i<n.inputs.Length && (i==0 || n.op==SopOp.Merge);i++){var id=n.inputs[i];
                if(string.IsNullOrEmpty(id)||!byId.TryGetValue(id,out var s))continue;
                if(n.op==SopOp.CopyToPoints && s.Output==Kind.Points)return s; // Same marker-only path as an empty prototype port.
                if(s.Output==n.Output || (n.Output==Kind.Scene || n.Output==Kind.Geometry || n.Output==Kind.Prototypes) &&
                    (s.Output==Kind.Scene || s.Output==Kind.Geometry || s.Output==Kind.Prototypes))return s;
                if(n.op!=SopOp.Merge)break;
            }
            return null;
        }
        public Value Run(string id = null)
        {
            id = id ?? graph.output;
            if (string.IsNullOrEmpty(id) || !byId.TryGetValue(id, out var n))
                throw new ArgumentException("Choose a valid output node");

            if (!visiting.Add(id))
                throw SopFault.At(new ArgumentException("Cycle at " + n.label),n);
            try
            {
                var cache = Cache(n);
                if(cache.TryGetValue(id,out var done)) return done;
                if(n.ignored){var src=BypassSource(n);var value=src==null?new Value():Run(src.id);
                    if(n.Output==Kind.WorldMask)value.mask=WorldBoardMask.Empty;
                    return cache[id]=value;}
                if (n.op == SopOp.ForEachEnd) {
                    var end=RunLoop(n,n.debugMode?(int?)n.debugIteration:null);
                    if(host)host.issues.Verified(graph,id);
                    return cache[id]=end;
                }
                if (n.op == SopOp.ForEachBegin) throw new ArgumentException("Preview the paired End; Begin is only valid inside its loop");
                var args = new List<Value>();
                int ports=n.op==SopOp.GlobalBlackboard && n.board.updateMode==BoardUpdateMode.ManualBake ? 0 : n.Ports;
                for (int i = 0; i < ports; i++)
                {
                    var src = i < n.inputs.Length ? n.inputs[i] : null;
                    if (string.IsNullOrEmpty(src))
                    {
                        if (n.op == SopOp.GlobalBlackboard || n.HasGrayInput && n.OptionalInput(i)) { args.Add(null); continue; }
                        if (n.OptionalInput(i))
                            continue;
                        throw new ArgumentException("Connect " + n.PortName(i));
                    }

                    if (!byId.TryGetValue(src, out var input) || !n.Accepts(i, input.Output))
                        throw new ArgumentException("Invalid input " + (i + 1));
                    args.Add(Run(src));
                }

                if (n.op == SopOp.Merge && args.Count == 0)
                    throw new ArgumentException("Connect at least one merge input");
                var v = Evaluate(WithCounters(n), args);
                cache.Add(id, v);
                if(host && n.Output!=Kind.LayerSource) host.issues.Verified(graph,id);
                return v;
            }
            catch (Exception e)
            {
                throw new InvalidOperationException(n.label + ": " + e.Message, SopFault.At(e,n));
            }
            finally
            {
                visiting.Remove(id);
            }
        }

        static Matrix4x4 Trs(SopNode n) => Matrix4x4.TRS(n.translate, Quaternion.Euler(n.rotation), n.scale);
        static float Rand(Random r) => (float)r.NextDouble();
        static float Pick(Random r, Vector2 range) => Mathf.Lerp(range.x, range.y, Rand(r));
        static int Select(SopNode n, int id, int count, Random r)
        {
            if (count == 0)
                throw new ArgumentException("Empty prototype pool");
            if (n.choice != PieceMode.Weighted)
                return n.choice == PieceMode.First ? 0 : id % count;
            float Weight(int i) => i < n.weights.Length ? Mathf.Max(0, n.weights[i]) : 1;
            var total = Enumerable.Range(0, count).Sum(Weight);
            if (!(total > 0))
                throw new ArgumentException("Prototype weights sum to zero");
            float k = Rand(r) * total;
            for (int i = 0; i < count; i++)
            {
                k -= Weight(i);
                if (k < 0)
                    return i;
            }

            return count - 1;
        }

        Piece ReadSource(SopNode n,UnityEngine.Object obj,bool scene,string name)
        {
            if (!obj)
                throw new ArgumentException(scene ? "Bind a Hierarchy object on this host" : "Assign a Mesh, FBX or Prefab asset");
            var piece = new Piece
            {
                name = name
            };
            if (obj is Mesh mesh)
                piece.parts = Shapes.Read(mesh, Array.Empty<Material>(), Matrix4x4.identity);
            else if (obj is GameObject go)
            {
                bool world = scene && n.liveWorldMesh;
                var fs = n.includeChildren ? go.GetComponentsInChildren<MeshFilter>(true) : go.GetComponents<MeshFilter>();
                var parts = new List<Part>();
                foreach (var f in fs)
                    if (f.sharedMesh && !(world && LiveGeoWatch.IsSopOutput(f)))
                    {
                        var mr = f.GetComponent<MeshRenderer>();
                        parts.AddRange(Shapes.Read(f.sharedMesh, mr ? mr.sharedMaterials : Array.Empty<Material>(), world ? f.transform.localToWorldMatrix : go.transform.worldToLocalMatrix * f.transform.localToWorldMatrix));
                    }

                piece.parts = parts.ToArray();
                if (world)
                    // Parts contain world vertices. The graph and the renderer use host-local coordinates.
                    // Keep compensation in frame, not source: CopyToPoints must not discard the baked offset.
                    piece.frame = host.transform.worldToLocalMatrix;
                else if (scene)
                    piece.source = host.transform.worldToLocalMatrix * go.transform.localToWorldMatrix;
                if (!scene)
                    piece.frame = Matrix4x4.TRS(Vector3.zero, go.transform.localRotation, go.transform.localScale);
            }
            else
                throw new ArgumentException("Unsupported geometry source");
            if (piece.parts.Length == 0)
                throw new ArgumentException("No MeshFilter geometry");
            return piece;
        }

        Value Evaluate(SopNode n, List<Value> inputs)
        {
            var o = new Value();
            var a = inputs.FirstOrDefault();
            var b = inputs.Count > 1 ? inputs[1] : null;
            var rand = new Random(n.seed);
            switch (n.op)
            {
                case SopOp.SetLayerFromGeometryBlackboard: o.layerSource=n; o.layerGeometry=a; break;
                case SopOp.SetLayerFromMeshBlackBoard:
                case SopOp.SetLayerBlackboard:
                case SopOp.TextureBlackboard: o.layerSource=n; break;
                case SopOp.GlobalBlackboard:
                    // Registration is implicit in this graph's node index. No output wire required.
                    break;
                case SopOp.GetBlackboard:
                {
                    var read=n.read;
                    if (string.IsNullOrEmpty(read.boardId) || !byId.TryGetValue(read.boardId,out var owner) || owner.op!=SopOp.GlobalBlackboard)
                        throw new ArgumentException("Select an existing GlobalBlackboard");
                    if(owner.ignored){o.mask=WorldBoardMask.Empty;break;}
                    var grid=owner.board;
                    bool baked=grid.updateMode==BoardUpdateMode.ManualBake;
                    if(baked && grid.snapshot==null)throw new ArgumentException("GlobalBlackboard has not been baked. Click Bake on " + owner.label);
                    int count=1+(read.additionalLayers?.Count??0);
                    var layers=new WorldBoardLayer[count];var rules=new BoardLayerRule[count];
                    for(int i=0;i<count;i++){
                        var rule=rules[i]=i==0?read:read.additionalLayers[i-1];
                        if(string.IsNullOrEmpty(rule?.layerId))throw new ArgumentException($"Select an existing blackboard layer for row {i+1}");
                        if(baked){layers[i]=grid.snapshot.Read(rule.layerId);continue;}
                        int slot=grid.layers.FindIndex(l=>l.id==rule.layerId);
                        if (slot<0) throw new ArgumentException("Select an existing blackboard layer");
                        string src=slot<owner.inputs.Length ? owner.inputs[slot] : null;
                        var value=string.IsNullOrEmpty(src)?null:Run(src);
                        var key=(owner.id,rule.layerId,value);
                        if (!layerCache.TryGetValue(key,out var layer))
                        {
                            var source=value?.layerSource;
                            if (source==null && !string.IsNullOrEmpty(src) && !byId[src].ignored) throw new ArgumentException("Invalid layer source");
                            try {layer=new WorldBoardLayer(grid,grid.layers[slot].type,source,host,source?.meshLayer!=null?grid.MapStep(graph,owner,host):1,value?.layerGeometry);}
                            catch(Exception e){SopFault.At(e,source??owner);throw;}
                            if(host && source!=null)host.issues.Verified(graph,source.id);
                            layerCache.Add(key,layer);
                        }
                        layers[i]=layer;
                    }
                    var published=baked ? grid.snapshot : null;
                    o.mask=new WorldBoardMask(layers,rules,read,()=>published?.MapStep ?? grid.MapStep(graph,owner,host)); break;
                }
                case SopOp.FilterPointsByBlackboard:
                {
                    var matrix=host ? host.transform.localToWorldMatrix : Matrix4x4.identity;
                    foreach (var point in a.points) if (b.mask.Contains(matrix.MultiplyPoint3x4(point.v.p))) o.points.Add(point);
                    break;
                }
                case SopOp.GetGeo:
                case SopOp.GetAsset:
                case SopOp.GetAssets:
                {
                    bool scene = n.op == SopOp.GetGeo;
                    var obj = scene ? (host ? host.Binding(n.id) : null) : n.asset;
                    if(n.op==SopOp.GetAssets && !n.prefabSet.pickOncePerCook){
                        var weights=new List<double>();double sum=0;
                        var loaded=new Dictionary<GameObject,Piece>();
                        for(int i=0;i<n.prefabSet.entries.Count;i++){
                            var e=n.prefabSet.entries[i];if(e==null || !e.Eligible)continue;
                            if(!loaded.TryGetValue(e.prefab,out var piece)){
                                try{piece=ReadSource(n,e.prefab,false,n.id+"/"+i+"/"+e.prefab.name);}
                                catch(Exception ex){throw new ArgumentException($"Prefab {i+1} ({e.prefab.name}): {ex.Message}",ex);}
                                loaded.Add(e.prefab,piece);
                            }
                            o.pieces.Add(piece);sum+=e.weight;weights.Add(sum);
                        }
                        if(weights.Count==0)throw new ArgumentException("Add a prefab with a positive finite weight");
                        o.prototypePool=new PrototypePool(weights.ToArray(),n.seed);
                        o.notice=$"Weighted pool: {weights.Count} prototypes (per point)";
                    }else{
                        if(n.op==SopOp.GetAssets){obj=n.prefabSet.Pick(rand);o.notice="Selected prefab: "+obj.name;}
                        o.pieces.Add(ReadSource(n,obj,scene,n.id));
                    }
                    break;
                }

                case SopOp.Primitive:
                    o.Add(n.id, Shapes.Make(n));
                    o.pieces[0].frame = Trs(n);
                    break;
                case SopOp.SplitFaces: return LoopGeometry.Split(a, false, n);
                case SopOp.Connectivity: return LoopGeometry.Split(a, true, n);
                case SopOp.ExplodedView: return LoopGeometry.Explode(a, n.strength);
                case SopOp.Transform:
                    var offset = n.translate;
                    if (n.translateBinding != LoopParameter.None)
                    {
                        if (pass == null) throw new ArgumentException("Loop translation binding requires a ForEach body");
                        int k = n.translateBinding == LoopParameter.Iteration ? pass.index : n.translateBinding == LoopParameter.Count ? pass.count : pass.value;
                        offset += n.bindingMultiplier * k;
                    }
                    var transform = Matrix4x4.TRS(offset, Quaternion.Euler(n.rotation), n.scale);
                    foreach(var site in a.points){var pt=site;pt.v.p=transform.MultiplyPoint3x4(pt.v.p);o.points.Add(pt);}
                    foreach (var p in a.pieces)
                    {
                        var q = p.Place(transform, Color.white, true);
                        q.source = p.source;
                        q.name = n.id + "/" + p.name; // Transformed variants of the same asset remain distinct pool entries.
                        o.pieces.Add(q);
                    }

                    break;
                case SopOp.Merge:
                    foreach (var input in inputs)
                    {
                        if (n.merge == MergeMode.Points)
                        {
                            o.points.AddRange(input.points);
                            foreach (var curve in input.curves)
                                foreach (var v in curve)
                                    o.points.Add(new Site(new Sample(v, Color.white), o.points.Count));
                        }
                        else {o.pieces.AddRange(input.pieces);if(n.merge==MergeMode.Scene)o.points.AddRange(input.points);}
                    }

                    break;
                case SopOp.AssignPiece:
                case SopOp.CopyToPoints:
                {
                    if(n.op==SopOp.CopyToPoints && (b==null || b.pieces.Count==0 && byId[n.inputs[1]].ignored))return a; // Scene handles only, no prototype realization.
                    var pool = b.pieces;
                    var sourcePool=n.overridePoolChoice?null:b.prototypePool;
                    for (int i = 0; i < a.points.Count; i++)
                    {
                        var pt = a.points[i];
                        var r = new Random(unchecked(n.seed * 397 ^ pt.id * 7919 ^ (sourcePool?.Seed ?? 0)));
                        int k = pt.piece == null ? -1 : pool.FindIndex(x => x.name == pt.piece);
                        if (k < 0)
                            k = sourcePool!=null?sourcePool.Pick(r):Select(n,i,pool.Count,r);
                        if (n.op == SopOp.AssignPiece)
                        {
                            pt.piece = pool[k].name;
                            o.points.Add(pt);
                        }
                        else
                        {
                            var angles = pt.rotation;
                            if (n.randomYaw) angles.y += Pick(r, n.yawRange);
                            var scale = pt.scaleXYZ * (n.randomScale ? Pick(r, n.scaleRange) : 1);
                            o.pieces.Add(pool[k].Place(Matrix4x4.TRS(pt.v.p, Quaternion.Euler(angles), scale), pt.v.cd, true));
                        }
                    }

                    break;
                }

                case SopOp.GeometryView:
                    foreach (var p in a.pieces)
                        o.pieces.Add(new Piece { name = p.name, classId = p.classId, parts = p.Realize().ToArray() });
                    break;
                case SopOp.SceneOutput:
                    return a;
                case SopOp.ClusterPoints:
                    Cluster(n, a, o, rand);
                    break;
                case SopOp.Voronoi:
                    o.grayTex=WorldGrayTex.Voronoi(n,a.points,host?host.transform.localToWorldMatrix:Matrix4x4.identity);
                    o.notice=$"GrayTex {o.grayTex.Size} × {o.grayTex.Size} · world XZ {o.grayTex.Bounds}";break;
                case SopOp.ScatterBlackboard:
                    ScatterBoard(n,a.mask,b?.mask,inputs[2]?.grayTex,o,rand); break;
                case SopOp.ScatterSurface:
                    Scatter(n, a, o, rand, b?.mask, inputs[2]?.grayTex, host ? host.transform.localToWorldMatrix : Matrix4x4.identity);
                    break;
                case SopOp.PointAttributes:
                    foreach (var old in a.points)
                    {
                        var pt = old;
                        var r = new Random(unchecked(n.seed * 397 ^ pt.id * 7919));
                        if (n.projectY)
                            pt.v.p.y = n.translate.y;
                        if (n.writeColor)
                            pt.v.cd = n.color;
                        if (n.writeRotation) pt.rotation = n.rotation;
                        if (n.writeScale) pt.scaleXYZ = n.scale;
                        if (n.randomYaw)
                            pt.yaw = (n.writeRotation ? n.rotation.y : 0) + Pick(r, n.yawRange);
                        if (n.randomScale)
                            pt.scaleXYZ = (n.writeScale ? n.scale : Vector3.one) * Pick(r, n.scaleRange);
                        o.points.Add(pt);
                    }

                    break;
                case SopOp.FilterByAttribute:
                    foreach (var point in a.points)
                        if (PointFilter.Matches(n, point)) o.points.Add(point);
                    break;
                case SopOp.FilterByDistance:
                {
                    var near = new Neighbors(b.points, n.radius);
                    o.points.AddRange(a.points.Where(p => !near.Has(p.v.p)));
                    break;
                }

                case SopOp.ExtractCentroid:
                {
                    var pts = a.Parts().SelectMany(x => x.v).ToArray();
                    if (pts.Length == 0)
                        break;
                    var bounds = new Bounds(pts[0].p, Vector3.zero);
                    foreach (var p in pts)
                        bounds.Encapsulate(p.p);
                    o.points.Add(new Site(new Sample(bounds.center, Color.white), 0));
                    break;
                }

                case SopOp.PointReplicate:
                {
                    int count = Mathf.Clamp(n.count, 0, 10000);
                    if ((long)count * a.points.Count > 1000000)
                        throw new ArgumentException("Too many derived points");
                    var mask = b?.mask;
                    var world = mask != null && host ? host.transform.localToWorldMatrix : Matrix4x4.identity;
                    bool Pass(Vector3 local) => mask == null || mask.Contains(world.MultiplyPoint3x4(local));
                    int w = Mathf.CeilToInt(Mathf.Sqrt(count));
                    int candidateIndex = 0; // IDs follow the unmasked stream, even across rejected points.
                    foreach (var p in a.points)
                    {
                        if (n.retainParents) {
                            if (Pass(p.v.p)) o.points.Add(p);
                            candidateIndex++;
                        }
                        for (int j = 0; j < count; j++)
                        {
                            var q = p;
                            float angle = Rand(rand) * Mathf.PI * 2, rad = Mathf.Sqrt(Rand(rand)) * .5f;
                            Vector3 d = n.distribution == ReplicateShape.Circle ? new Vector3(Mathf.Cos(angle) * rad, 0, Mathf.Sin(angle) * rad) : new Vector3(w > 1 ? (j % w) / (float)(w - 1) - .5f : 0, 0, w > 1 ? (j / w) / (float)(w - 1) - .5f : 0);
                            q.v.p += Vector3.Scale(n.scale, d);
                            q.id = candidateIndex++;
                            if (Pass(q.v.p)) o.points.Add(q);
                        }
                    }

                    break;
                }

                case SopOp.ConnectNearest:
                {
                    var targets = Enumerable.Repeat(-1, a.points.Count).ToArray();
                    for (int i = 0; i < targets.Length; i++)
                    {
                        var from = a.points[i].v.p;
                        int first = -1, second = -1;
                        float best = float.MaxValue, next = best;
                        for (int j = 0; j < targets.Length; j++)
                        {
                            float d = (a.points[j].v.p - from).sqrMagnitude;
                            if (i == j || d > n.radius * n.radius || d < 1e-14f)
                                continue;
                            if (d < best)
                            {
                                second = first;
                                next = best;
                                first = j;
                                best = d;
                            }
                            else if (d < next)
                            {
                                second = j;
                                next = d;
                            }
                        }

                        int k = first;
                        if (k >= 0 && n.avoidMutual && targets[k] == i && second >= 0)
                            k = second;
                        if (k >= 0)
                        {
                            targets[i] = k;
                            o.curves.Add(new[] { from, a.points[k].v.p });
                        }
                    }

                    break;
                }

                case SopOp.ResampleCurve:
                case SopOp.SmoothCurve:
                case SopOp.NoiseOffset:
                case SopOp.SweepRibbon:
                case SopOp.CurvePoints:
                    foreach (var curve in a.curves)
                        Curve(n, curve, o);
                    break;
                case SopOp.DeleteNearVertices:
                case SopOp.ClipPlane:
                {
                    var near = b != null ? new Neighbors(b.points, n.radius) : null;
                    var normal = n.normal.normalized * (n.invert ? -1 : 1);
                    if (near == null && normal == Vector3.zero)
                        throw new ArgumentException("Plane normal must be nonzero");
                    float d = n.planeOffset * (n.invert ? -1 : 1);
                    foreach (var p in a.pieces)
                    {
                        var parts = new List<Part>();
                        foreach (var part in p.Realize())
                        {
                            var cut = Cut(part, near, normal, d);
                            if (cut.tri.Length > 0)
                                parts.Add(cut);
                        }

                        if (parts.Count > 0)
                            o.pieces.Add(new Piece { name = p.name, classId = p.classId, parts = parts.ToArray() });
                    }

                    break;
                }

                default:
                    throw new NotSupportedException(n.op.ToString());
            }

            return o;
        }

        sealed class Neighbors
        {
            readonly float r;
            readonly Dictionary<Vector3Int, List<Vector3>> cells = new Dictionary<Vector3Int, List<Vector3>>();
            Vector3Int Key(Vector3 p) => Vector3Int.FloorToInt(p / Mathf.Max(.00001f, r));
            public Neighbors(IEnumerable<Site> sites, float r)
            {
                this.r = Mathf.Max(0, r);
                foreach (var s in sites)
                    Add(s.v.p);
            }

            public void Add(Vector3 p)
            {
                var k = Key(p);
                if (!cells.TryGetValue(k, out var list))
                    cells[k] = list = new List<Vector3>();
                list.Add(p);
            }

            public float Distance(Vector3 p)
            {
                var k = Key(p);
                float d = r * r;
                for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                        for (int z = -1; z <= 1; z++)
                            if (cells.TryGetValue(k + new Vector3Int(x, y, z), out var list))
                                foreach (var v in list)
                                    d = Mathf.Min(d, (p - v).sqrMagnitude);
                return d;
            }

            public bool Has(Vector3 p)
            {
                var k = Key(p);
                float limit = r * r;
                for (int x = -1; x <= 1; x++)
                    for (int y = -1; y <= 1; y++)
                        for (int z = -1; z <= 1; z++)
                            if (cells.TryGetValue(k + new Vector3Int(x, y, z), out var list))
                                foreach (var v in list)
                                    if ((p - v).sqrMagnitude < limit)
                                        return true;
                return false;
            }
        }

        static void Cluster(SopNode n, Value a, Value o, Random r)
        {
            var parts = a.Parts().ToArray();
            var v = parts.SelectMany(p => p.v).ToArray();
            if (v.Length == 0)
                return;
            int k = Mathf.Clamp(n.count, 1, Math.Min(256, v.Length));
            var centers = v.OrderBy(_ => r.Next()).Take(k).Select(x => x.p).ToArray();
            int Class(Vector3 p)
            {
                int best = 0;
                float d = float.MaxValue;
                for (int j = 0; j < k; j++)
                {
                    float x = (centers[j] - p).sqrMagnitude;
                    if (x < d)
                    {
                        best = j;
                        d = x;
                    }
                }

                return best;
            }

            for (int it = 0; it < Mathf.Clamp(n.iterations, 0, 128); it++)
            {
                var sums = new Vector3[k];
                var counts = new int[k];
                foreach (var x in v)
                {
                    int j = Class(x.p);
                    sums[j] += x.p;
                    counts[j]++;
                }

                for (int j = 0; j < k; j++)
                    if (counts[j] > 0)
                        centers[j] = sums[j] / counts[j];
            }

            foreach (var part in parts)
            {
                for (int i = 0; i < part.v.Length; i++)
                {
                    int j = Class(part.v[i].p);
                    part.v[i].cluster = j;
                    part.v[i].cd = Color.HSVToRGB(Mathf.Repeat(j * .618f, 1), .45f, .85f);
                }

                o.Add(n.id, part);
            }
        }

        struct Face
        {
            public Sample a, b, c;
            public double sum;
        }

        static void Scatter(SopNode n, Value input, Value o, Random r, WorldBoardMask mask, WorldGrayTex gray, Matrix4x4 world)
        {
            if(gray!=null && gray.Black){o.notice="GrayTex is black: no scatter points";return;}
            var faces = new List<Face>();
            double sum = 0, area = 0;
            foreach (var p in input.Parts())
                for (int i = 0; i < p.tri.Length; i += 3)
                {
                    var a = p.v[p.tri[i]];
                    var b = p.v[p.tri[i + 1]];
                    var c = p.v[p.tri[i + 2]];
                    if (mask!=null && !n.densityMode && !mask.MayOverlap(world.MultiplyPoint3x4(a.p),world.MultiplyPoint3x4(b.p),world.MultiplyPoint3x4(c.p))) continue;
                    double ar = Vector3.Cross(b.p - a.p, c.p - a.p).magnitude * .5;
                    area += ar;
                    double w = ar * (n.useCluster ? Math.Max(0, (a.cluster + b.cluster + c.cluster) / 3) : 1);
                    if (w <= 1e-14)
                        continue;
                    sum += w;
                    faces.Add(new Face { a = a, b = b, c = c, sum = sum });
                }

            int count = n.densityMode ? Mathf.RoundToInt((float)(sum * n.density)) : n.count;
            if (count < 0 || count > 100000)
                throw new ArgumentException("Scatter count must be 0..100000");
            if (count == 0 || faces.Count == 0)
            {
                if (count>0 && mask!=null && !n.densityMode) o.notice="No surface overlaps the mask";
                return;
            }
            var spaced = new Neighbors(Array.Empty<Site>(), Mathf.Sqrt((float)(area / count)) * .8f);
            // Fixed count: retry masked candidates within a bounded budget. Density: each
            // rejected base candidate represents area intentionally left empty, not a retry.
            int attempts = (mask != null || gray != null) && !n.densityMode ? Math.Max(256, count * 32) : count;
            for (int j = 0; j < attempts && o.points.Count < count; j++)
            {
                Sample winner = default;
                float best = -1;
                for (int it = 0; it <= Mathf.Clamp(n.relax, 0, 24); it++)
                {
                    double u = r.NextDouble() * sum;
                    int lo = 0, hi = faces.Count - 1;
                    while (lo < hi)
                    {
                        int m = (lo + hi) / 2;
                        if (faces[m].sum > u)
                            hi = m;
                        else
                            lo = m + 1;
                    }

                    var face = faces[lo];
                    float f = Mathf.Sqrt(Rand(r));
                    var sample = Sample.Mix(face.a, Sample.Mix(face.b, face.c, Rand(r)), f);
                    var w=(mask!=null || gray!=null)?world.MultiplyPoint3x4(sample.p):default;
                    if ((mask != null && !mask.Contains(w)) || (gray!=null && !gray.Accept(w,r)))
                    {
                        if (it == 0) break;
                        continue;
                    }
                    float dist = spaced.Distance(sample.p);
                    if (dist > best)
                    {
                        best = dist;
                        winner = sample;
                    }
                }

                if (best < 0) continue;
                spaced.Add(winner.p);
                o.points.Add(new Site(winner, j));
            }
            if ((mask!=null || gray!=null) && !n.densityMode && o.points.Count<count) o.notice=$"Mask accepted {o.points.Count}/{count} within {attempts} attempts";
        }

        internal static void Curve(SopNode n, Vector3[] pts, Value o)
        {
            if (pts.Length < 2)
                return;
            if (n.op == SopOp.CurvePoints)
            {
                foreach (var p in pts)
                    o.points.Add(new Site(new Sample(p, Color.white), o.points.Count));
                return;
            }

            if (n.op == SopOp.ResampleCurve)
            {
                if (n.length <= .00001f)
                    throw new ArgumentException("Max segment length must be positive");
                var arc = new double[pts.Length];
                for (int i = 1; i < pts.Length; i++)
                    arc[i] = arc[i - 1] + Vector3.Distance(pts[i - 1], pts[i]);
                double total = arc[arc.Length - 1];
                if (total <= 1e-10)
                    return;
                double needed = Math.Ceiling(total / n.length);
                if (needed > 999999)
                    throw new ArgumentException("Resample limit");
                int segments = Math.Max(1, (int)needed);
                var res = new Vector3[segments + 1];
                res[0] = pts[0];
                res[segments] = pts[pts.Length - 1];
                int end = 1;
                for (int j = 1; j < segments; j++)
                {
                    double at = total * j / segments;
                    while (end < arc.Length - 1 && arc[end] <= at)
                        end++;
                    res[j] = Vector3.Lerp(pts[end - 1], pts[end], (float)((at - arc[end - 1]) / (arc[end] - arc[end - 1])));
                }

                o.curves.Add(res);
                return;
            }

            var q = (Vector3[])pts.Clone();
            if (n.op == SopOp.SmoothCurve)
            {
                for (int it = 0; it < Mathf.Clamp(n.iterations, 0, 128); it++)
                {
                    var before = (Vector3[])q.Clone();
                    for (int i = 1; i < q.Length - 1; i++)
                        q[i] = Vector3.Lerp(before[i], (before[i - 1] + before[i + 1]) * .5f, n.strength);
                }

                o.curves.Add(q);
            }
            else if (n.op == SopOp.NoiseOffset)
            {
                for (int i = 0; i < q.Length; i++)
                {
                    float k = (Mathf.PerlinNoise(q[i].x * n.frequency + n.seed + .37f, q[i].z * n.frequency + .73f) - .5f) * 2 * n.strength;
                    q[i] += new Vector3(k, 0, k);
                }

                o.curves.Add(q);
            }
            else
            {
                var v = new Sample[q.Length * 2];
                var tri = new int[(q.Length - 1) * 6];
                for (int i = 0; i < q.Length; i++)
                {
                    var dir = q[Math.Min(i + 1, q.Length - 1)] - q[Math.Max(0, i - 1)];
                    var side = Vector3.Cross(Vector3.up, dir).normalized * (n.length * .5f);
                    v[i * 2] = new Sample(q[i] - side, n.color);
                    v[i * 2 + 1] = new Sample(q[i] + side, n.color);
                    if (i > 0)
                    {
                        int k = (i - 1) * 6, j = (i - 1) * 2;
                        tri[k] = j;
                        tri[k + 1] = j + 2;
                        tri[k + 2] = j + 1;
                        tri[k + 3] = j + 1;
                        tri[k + 4] = j + 2;
                        tri[k + 5] = j + 3;
                    }
                }

                o.Add(n.id, new Part(v, tri));
            }
        }

        static Part Cut(Part src, Neighbors near, Vector3 n, float d)
        {
            var verts = new List<Sample>();
            var tri = new List<int>();
            var poly = new Sample[4];
            for (int i = 0; i < src.tri.Length; i += 3)
            {
                int k = 0;
                for (int j = 0; j < 3; j++)
                {
                    var a = src.v[src.tri[i + j]];
                    var b = src.v[src.tri[i + (j + 1) % 3]];
                    if (near != null)
                    {
                        if (near.Has(a.p))
                        {
                            k = 0;
                            break;
                        }

                        poly[k++] = a;
                        continue;
                    }

                    float x = Vector3.Dot(n, a.p) - d, y = Vector3.Dot(n, b.p) - d;
                    if (x >= 0)
                        poly[k++] = a;
                    if ((x > 0 && y < 0) || (x < 0 && y > 0))
                        poly[k++] = Sample.Mix(a, b, x / (x - y));
                }

                for (int j = 1; j < k - 1; j++)
                {
                    if (Vector3.Cross(poly[j].p - poly[0].p, poly[j + 1].p - poly[0].p).sqrMagnitude < 1e-18f)
                        continue;
                    int v = verts.Count;
                    verts.Add(poly[0]);
                    verts.Add(poly[j]);
                    verts.Add(poly[j + 1]);
                    tri.Add(v);
                    tri.Add(v + 1);
                    tri.Add(v + 2);
                }
            }

            return new Part(verts.ToArray(), tri.ToArray(), src.mat);
        }
    }
}

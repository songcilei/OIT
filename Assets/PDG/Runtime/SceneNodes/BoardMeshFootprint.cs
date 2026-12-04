using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace PdgWorld.Sop
{
    [Serializable] public sealed class BoardMeshSettings
    {
        public bool includeInactive = true;
        public string dictionaryKey = "occupied";
    }

    // Sorted, inclusive runs in grid coordinates. Neither the reader nor the snapshot owns scene objects.
    [Serializable] public sealed class BoardMeshFootprint
    {
        [Serializable] struct Run
        {
            public int z, lo, hi;
            public Run(int z, int lo, int hi) { this.z=z; this.lo=lo; this.hi=hi; }
        }
        [SerializeField] List<Run> runs;
        [SerializeField] Vector2Int min, max;
        [SerializeField] long cells;
        [SerializeField] string key;
        [SerializeField] int tileStep; // 0 in legacy assets: stored runs are individual base cells.
        internal int Step=>Math.Max(1,tileStep);
        public long CellCount => cells;
        public Vector2Int Min => min;
        public Vector2Int Max => max;
        internal string Key => key;
        internal int RunCount => runs.Count;
        internal void GetRun(int i,out int z,out int lo,out int hi)
        { var r=runs[i]; z=r.z;lo=r.lo;hi=r.hi; }
        public IEnumerable<Vector2Int> SampleCells(int limit)
        {
            foreach(var r in runs)for(long z=BoardMapBounds.Edge(r.z,Step);z<BoardMapBounds.Edge((long)r.z+1,Step);z++)
                for(long x=BoardMapBounds.Edge(r.lo,Step);x<BoardMapBounds.Edge((long)r.hi+1,Step);x++){
                    if(limit--<=0)yield break;yield return new Vector2Int((int)x,(int)z);}
        }
        internal bool Contains(Vector2Int c)
        {
            c=new Vector2Int(BoardMapBounds.Tile(c.x,Step),BoardMapBounds.Tile(c.y,Step));
            int lo=0, hi=runs.Count-1;
            while (lo<=hi) {
                int m=lo+(hi-lo)/2; var r=runs[m];
                if (r.z<c.y || (r.z==c.y && r.hi<c.x)) lo=m+1;
                else if (r.z>c.y || r.lo>c.x) hi=m-1;
                else return true;
            }
            return false;
        }

        struct Point { public double x,z; }
        sealed class Builder
        {
            readonly BoardGrid grid;
            readonly List<Run> spans=new List<Run>();
            const int MaxSpans=4*1024*1024;
            readonly int tileStep;
            public Builder(BoardGrid grid,int step) { this.grid=grid;tileStep=step; }
            // Extreme x values in a horizontal strip occur at contained vertices or at edge/strip intersections.
            static void Edge(Point a, Point b, long row, ref double left, ref double right)
            {
                if (a.z>b.z) { var tmp=a; a=b; b=tmp; }
                double low=Math.Max(a.z,row), high=Math.Min(b.z,row+1);
                if (low>high) return;
                double x=a.x, y=b.x;
                if (a.z!=b.z) {
                    if (low!=a.z) x=a.x+(b.x-a.x)*((low-a.z)/(b.z-a.z));
                    if (high!=b.z) y=a.x+(b.x-a.x)*((high-a.z)/(b.z-a.z));
                }
                left=Math.Min(left,Math.Min(x,y)); right=Math.Max(right,Math.Max(x,y));
            }
            void Triangle(Point a, Point b, Point c)
            {
                if ((b.x-a.x)*(c.z-a.z)==(c.x-a.x)*(b.z-a.z)) return;
                long start=(long)Math.Floor(Math.Min(a.z,Math.Min(b.z,c.z)));
                long end=(long)Math.Ceiling(Math.Max(a.z,Math.Max(b.z,c.z)));
                if (end-start+spans.Count>MaxSpans) throw new InvalidOperationException("Projection exceeds 4M triangle-row spans. Increase Cell Size or split the source.");
                for (long z=start;z<end;z++) {
                    double lo=double.PositiveInfinity, hi=double.NegativeInfinity;
                    Edge(a,b,z,ref lo,ref hi); Edge(b,c,z,ref lo,ref hi); Edge(c,a,z,ref lo,ref hi);
                    if (hi>lo) spans.Add(new Run((int)z,(int)Math.Floor(lo),(int)(Math.Ceiling(hi)-1)));
                }
            }
            Point Project(Vector3 world,string source)
            {
                var lattice=grid.Lattice; double x=lattice.X(world.x),z=lattice.Z(world.z);
                if (!(x>=int.MinValue && x<=(double)int.MaxValue+1 && z>=int.MinValue && z<=(double)int.MaxValue+1))
                    throw new ArgumentException($"{source}: vertex outside finite 32-bit grid range");
                return new Point{x=x/tileStep,z=z/tileStep};
            }
            Point[] scratch=Array.Empty<Point>();
            public void Append(Value geometry,Matrix4x4 world,string source)
            {
                foreach(var piece in geometry.pieces) {
                    var matrix=world*(piece.source*piece.frame);
                    foreach(var part in piece.parts) {
                        if(part.tri.Length==0) continue;
                        if(scratch.Length<part.v.Length)scratch=new Point[part.v.Length];
                        for(int i=0;i<part.v.Length;i++)scratch[i]=Project(matrix.MultiplyPoint3x4(part.v[i].p),source);
                        for(int i=0;i<part.tri.Length;i+=3)Triangle(scratch[part.tri[i]],scratch[part.tri[i+1]],scratch[part.tri[i+2]]);
                    }
                }
            }
            public void Append(Mesh mesh, Transform t)
            {
#if UNITY_EDITOR
                using (var handle=UnityEditor.MeshUtility.AcquireReadOnlyMeshData(mesh))
#else
                if (!mesh.isReadable) throw new ArgumentException($"{mesh.name} needs Read/Write for live projection in a player; alternatively bake in the editor.");
                using (var handle=Mesh.AcquireReadOnlyMeshData(mesh))
#endif
                {
                    var data=handle[0]; var pts=new Point[data.vertexCount]; var matrix=t.localToWorldMatrix;var name=t.name;
                    using (var verts=new NativeArray<Vector3>(pts.Length,Allocator.TempJob)) {
                        data.GetVertices(verts);
                        for (int i=0;i<pts.Length;i++) {
                            pts[i]=Project(matrix.MultiplyPoint3x4(verts[i]),name);
                        }
                    }
                    for(int s=0;s<data.subMeshCount;s++) {
                        var sub=data.GetSubMesh(s);
                        int step=sub.topology==MeshTopology.Triangles?3:sub.topology==MeshTopology.Quads?4:0;
                        if(step==0 || sub.indexCount==0) continue;
                        using (var indices=new NativeArray<int>(sub.indexCount,Allocator.TempJob)) {
                            data.GetIndices(indices,s,true);
                            for(int i=0;i<indices.Length;i+=step) {
                                var a=pts[indices[i]]; var c=pts[indices[i+2]];
                                Triangle(a,pts[indices[i+1]],c);
                                if(step==4) Triangle(a,c,pts[indices[i+3]]);
                            }
                        }
                    }
                }
            }
            public BoardMeshFootprint Finish(string key)
            {
                spans.Sort((a,b)=>a.z!=b.z?a.z.CompareTo(b.z):a.lo.CompareTo(b.lo));
                var f=new BoardMeshFootprint{key=key,tileStep=tileStep,runs=new List<Run>()};
                for (int i=0;i<spans.Count;) {
                    var r=spans[i++];
                    while(i<spans.Count && spans[i].z==r.z && spans[i].lo<=(long)r.hi+1) r.hi=Math.Max(r.hi,spans[i++].hi);
                    var low=new Vector2Int((int)BoardMapBounds.Edge(r.lo,tileStep),(int)BoardMapBounds.Edge(r.z,tileStep));
                    var high=new Vector2Int((int)(BoardMapBounds.Edge((long)r.hi+1,tileStep)-1),(int)(BoardMapBounds.Edge((long)r.z+1,tileStep)-1));
                    f.min=f.cells==0?low:Vector2Int.Min(f.min,low); f.max=f.cells==0?high:Vector2Int.Max(f.max,high);
                    f.cells=checked(f.cells+((long)high.x-low.x+1)*((long)high.y-low.y+1)); f.runs.Add(r);
                }
                return f;
            }
        }
        internal static BoardMeshFootprint CaptureGeometry(BoardGrid grid,BoardLayerType type,SopNode node,Value geometry,SceneSopHost host,int step)
        {
            if(geometry==null)throw new ArgumentException("Connect a Geometry input to "+node.label);
            var key=node.meshLayer.dictionaryKey;
            if(type==BoardLayerType.Dictionary && string.IsNullOrWhiteSpace(key))throw new ArgumentException("Dictionary Key cannot be empty");
            var builder=new Builder(grid,step);
            builder.Append(geometry,host?host.transform.localToWorldMatrix:Matrix4x4.identity,node.label);
            return builder.Finish(key);
        }
        internal static BoardMeshFootprint Capture(BoardGrid grid, BoardLayerType type, SopNode node, SceneSopHost host,int mapStep)
        {
            var root=host?host.Binding(node.id):null;
            if (!root) throw new ArgumentException($"{node.label}: bind a Hierarchy Parent on the Scene SOP Host first");
            var settings=node.meshLayer;
            if(type==BoardLayerType.Dictionary && string.IsNullOrWhiteSpace(settings.dictionaryKey)) throw new ArgumentException("Dictionary Key cannot be empty");
            var builder=new Builder(grid,mapStep);
            foreach(var f in root.GetComponentsInChildren<MeshFilter>(settings.includeInactive))
                if (f.sharedMesh && (settings.includeInactive || f.gameObject.activeInHierarchy) && !LiveGeoWatch.IsSopOutput(f)) builder.Append(f.sharedMesh,f.transform);
            Mesh temp=null;
            try {
                foreach(var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(settings.includeInactive)) {
                    if (!r.sharedMesh || (!settings.includeInactive && !r.gameObject.activeInHierarchy) || r.GetComponentInParent<SceneSopOutputMarker>(true)) continue;
                    if (!temp) temp=new Mesh(); else temp.Clear();
                    r.BakeMesh(temp,false); builder.Append(temp,r.transform);
                }
            } finally { if(temp) { if(Application.isPlaying) UnityEngine.Object.Destroy(temp); else UnityEngine.Object.DestroyImmediate(temp); } }
            return builder.Finish(settings.dictionaryKey);
        }
    }
}

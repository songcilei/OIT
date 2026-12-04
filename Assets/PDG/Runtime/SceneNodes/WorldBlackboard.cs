using System;
using System.Collections.Generic;
using UnityEngine;

namespace PdgWorld.Sop
{
    public enum BoardLayerType { Bool, Dictionary }
    public enum BoardValueType { Number, Bool, Text }
    public enum BoardQuery { HasKey, CompareNumber, BoolIsTrue, TextEquals }
    public enum BoardChannel { R, G, B, A }

    [Serializable] public struct BoardValue
    {
        public BoardValueType type;
        public float number;
        public bool flag;
        public string text;
    }
    [Serializable] public struct BoardEntry { public string key; public BoardValue value; }
    [Serializable] public sealed class BoardMark
    {
        public Vector2Int cell;
        public bool flag = true;
        public List<BoardEntry> entries = new List<BoardEntry>();
    }
    [Serializable] public sealed class BoardLayer
    {
        [HideInInspector] public string id = Guid.NewGuid().ToString("N");
        public string name = "Layer";
        public BoardLayerType type;
    }
    // One XZ lattice for authoring, projection and sampling. Only the GlobalBlackboard owns its settings.
    internal readonly struct BoardLattice
    {
        internal readonly Vector2 Origin;
        internal readonly float Size;
        internal BoardLattice(Vector2 origin,float size){Origin=origin;Size=size;}
        internal bool Valid=>Size>0 && !float.IsInfinity(Size) && Finite(Origin.x) && Finite(Origin.y);
        static bool Finite(float v)=>!float.IsNaN(v) && !float.IsInfinity(v);
        internal double X(float world)=>((double)world-Origin.x)/Size;
        internal double Z(float world)=>((double)world-Origin.y)/Size;
        internal double WorldX(long index)=>Origin.x+index*(double)Size;
        internal double WorldZ(long index)=>Origin.y+index*(double)Size;
        internal Vector3 Corner(long x,long z)=>new Vector3((float)WorldX(x),0,(float)WorldZ(z));
        internal bool TryCell(Vector3 world,out Vector2Int cell)
        {
            double x=X(world.x),z=Z(world.z);cell=default;
            if(!(x>=int.MinValue && x<(double)int.MaxValue+1 && z>=int.MinValue && z<(double)int.MaxValue+1))return false;
            cell=new Vector2Int((int)Math.Floor(x),(int)Math.Floor(z));return true;
        }
        internal Vector2Int Cell(Vector3 world)=>TryCell(world,out var c)?c:throw new ArgumentOutOfRangeException(nameof(world),"World position outside the blackboard grid");
    }
    // A map tile is anchored at the board origin, never at the first occupied mesh cell.
    internal struct BoardMapBounds
    {
        long x0,z0,x1,z1;bool valid;
        internal void Add(long x,long z,long u,long v){if(u<=x || v<=z)return;
            if(!valid){x0=x;z0=z;x1=u;z1=v;valid=true;}else{x0=Math.Min(x0,x);z0=Math.Min(z0,z);x1=Math.Max(x1,u);z1=Math.Max(z1,v);}}
        internal int Step=>(int)Math.Max(1,(Math.Max(x1-x0,z1-z0)+63)/64);
        internal static int Tile(int cell,int step)=>(int)(((long)cell-(((long)cell%step+step)%step))/step);
        internal static long Edge(long index,int step)=>Math.Min((long)int.MaxValue+1,Math.Max(int.MinValue,index*step));
    }
    [Serializable] public sealed class BoardGrid
    {
        public BoardUpdateMode updateMode; // Missing in legacy assets => Live.
        [SerializeReference, HideInInspector] public BoardBake snapshot;
        public Vector2 originXZ;
        [Min(.0001f)] public float cellSize = 1;
        [Min(0),Tooltip("Base cells per map tile. 0: use the published tile size, or estimate once from source extents at first bake.")]
        public int mapTileCells;
        internal int MapStep(SceneSopGraph graph,SopNode owner,SceneSopHost host)
        {
            if(mapTileCells>0)return mapTileCells;if(snapshot!=null)return snapshot.MapStep;
            var b=new BoardMapBounds();var l=Lattice;
            void BoundsOf(Bounds local,Transform t){var m=t.localToWorldMatrix;var a=local.min;var h=local.max;
                double x0=double.PositiveInfinity,z0=x0,x1=double.NegativeInfinity,z1=x1;
                for(int i=0;i<8;i++){var w=m.MultiplyPoint3x4(new Vector3((i&1)==0?a.x:h.x,(i&2)==0?a.y:h.y,(i&4)==0?a.z:h.z));
                    var x=l.X(w.x);var z=l.Z(w.z);x0=Math.Min(x0,x);z0=Math.Min(z0,z);x1=Math.Max(x1,x);z1=Math.Max(z1,z);}
                long Clamp(double x)=>(long)Math.Min((double)int.MaxValue+1,Math.Max(int.MinValue,x));
                b.Add(Clamp(Math.Floor(x0)),Clamp(Math.Floor(z0)),Clamp(Math.Ceiling(x1)),Clamp(Math.Ceiling(z1)));}
            for(int i=0;i<owner.inputs.Length && i<layers.Count;i++){
                var id=owner.inputs[i];if(string.IsNullOrEmpty(id))continue;var n=graph.nodes.Find(v=>v.id==id);if(n==null || n.ignored)continue;
                if(n.paint!=null){foreach(var m in n.paint.marks)b.Add(m.cell.x,m.cell.y,(long)m.cell.x+1,(long)m.cell.y+1);}
                else if(n.image!=null){var a=n.image.firstCell;var c=n.image.cellCount;b.Add(a.x,a.y,(long)a.x+c.x,(long)a.y+c.y);}
                else if(n.op==SopOp.SetLayerFromMeshBlackBoard && host && l.Valid){var root=host.Binding(id);if(!root)continue;bool inactive=n.meshLayer.includeInactive;
                    foreach(var f in root.GetComponentsInChildren<MeshFilter>(inactive))if(f.sharedMesh && (inactive || f.gameObject.activeInHierarchy) && !LiveGeoWatch.IsSopOutput(f))BoundsOf(f.sharedMesh.bounds,f.transform);
                    foreach(var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(inactive))if(r.sharedMesh && (inactive || r.gameObject.activeInHierarchy) && !r.GetComponentInParent<SceneSopOutputMarker>(true))BoundsOf(r.localBounds,r.transform);}
            }return b.Step;
        }
        public List<BoardLayer> layers = new List<BoardLayer> { new BoardLayer() };
        public IReadOnlyList<BoardLayer> ReadLayers => updateMode==BoardUpdateMode.ManualBake && snapshot!=null ? snapshot.Definitions : layers;
        internal BoardLattice Lattice=>new BoardLattice(originXZ,cellSize);
        public Vector2Int Cell(Vector3 world)=>Lattice.Cell(world);
    }
    [Serializable] public sealed class BoardTexture
    {
        public Texture2D texture;
        public Vector2Int firstCell, cellCount = new Vector2Int(16,16);
        public BoardChannel channel;
        public float threshold = .5f;
        public string keyR = "r", keyG = "g", keyB = "b", keyA = "a";
    }
    [Serializable] public sealed class BoardPaint
    {
        public bool brushBool = true;
        public List<BoardEntry> brushEntries = new List<BoardEntry>();
        public List<BoardMark> marks = new List<BoardMark>();
        public void Set(Vector2Int cell, bool erase)
        {
            SetRect(cell.x,cell.y,(long)cell.x+1,(long)cell.y+1,erase);
        }
        internal void SetRect(long x0,long z0,long x1,long z1,bool erase)
        {
            marks.RemoveAll(m=>m.cell.x>=x0 && m.cell.x<x1 && m.cell.y>=z0 && m.cell.y<z1);
            if(erase)return;
            for(long z=z0;z<z1;z++)for(long x=x0;x<x1;x++)
                marks.Add(new BoardMark{cell=new Vector2Int((int)x,(int)z),flag=brushBool,entries=new List<BoardEntry>(brushEntries)});
        }
    }
    public enum BoardMatch { Any, All }
    [Serializable] public class BoardLayerRule
    {
        public string layerId, key = "r", text;
        public BoardQuery query;
        public PointComparison comparison = PointComparison.Greater;
        public float threshold;
        public bool negateLayer;
    }
    // The first rule keeps the original serialized field names and stable layer ID.
    [Serializable] public sealed class BoardRead : BoardLayerRule
    {
        public string boardId;
        public bool invert;
        public BoardMatch match;
        public List<BoardLayerRule> additionalLayers=new List<BoardLayerRule>();
    }

    // Per-cook layer index; no global static state and no dense allocation for untouched world cells.
    public sealed partial class WorldBoardLayer
    {
        readonly BoardGrid grid;
        public readonly BoardLayerType Type;
        readonly BoardTexture image;
        readonly FrozenBoardImage bakedImage;
        readonly BoardMeshFootprint footprint;
        void UseBounds(BoardMeshFootprint f)
        {
            if(f.CellCount==0) return;
            x0=f.Min.x;z0=f.Min.y;x1=f.Max.x;z1=f.Max.y;
        }
        readonly Dictionary<Vector2Int,BoardMark> marks;
        // Inclusive occupied-cell bounds, used to skip distant triangles before fixed-count sampling.
        long x0=long.MaxValue,z0=long.MaxValue,x1=long.MinValue,z1=long.MinValue;
        internal bool MayOverlap(Vector3 a,Vector3 b,Vector3 c)
        {
            var l=grid.Lattice;var low=Vector3.Min(a,Vector3.Min(b,c));var high=Vector3.Max(a,Vector3.Max(b,c));
            return l.X(low.x)<(double)x1+1 && l.Z(low.z)<(double)z1+1 && l.X(high.x)>=x0 && l.Z(high.z)>=z0;
        }
        internal WorldBoardLayer(BoardGrid grid, BoardLayerType type, SopNode source, SceneSopHost host=null,int mapStep=1,Value geometry=null)
        {
            this.grid=grid; Type=type;
            if (!grid.Lattice.Valid) throw new ArgumentException("Invalid blackboard origin or cell size");
            if (source == null) return;
            if(source.op==SopOp.SetLayerFromGeometryBlackboard) {
                footprint=BoardMeshFootprint.CaptureGeometry(grid,type,source,geometry,host,mapStep);UseBounds(footprint);
            }
            else if (source.op == SopOp.SetLayerFromMeshBlackBoard)
            {
                footprint=BoardMeshFootprint.Capture(grid,type,source,host,mapStep); UseBounds(footprint);
            }
            else if (source.op == SopOp.SetLayerBlackboard)
            {
                marks=Index(source.paint.marks);
            }
            else
            {
                image=source.image;
                if (!image.texture || !image.texture.isReadable) throw new ArgumentException("Assign a readable Texture2D (Texture Import Settings > Read/Write)");
                if (image.cellCount.x<=0 || image.cellCount.y<=0) throw new ArgumentException("Texture Cell Count must be positive");
                x0=image.firstCell.x;z0=image.firstCell.y;x1=x0+image.cellCount.x-1;z1=z0+image.cellCount.y-1;
                if (type==BoardLayerType.Dictionary)
                {
                    var keys=new HashSet<string>();
                    foreach (var k in new[]{image.keyR,image.keyG,image.keyB,image.keyA})
                        if (!string.IsNullOrEmpty(k) && !keys.Add(k)) throw new ArgumentException("Texture channel keys must be unique");
                }
            }
        }
        internal WorldBoardLayer(BoardGrid grid, BoardLayerType type,FrozenBoardLayer baked)
        {
            this.grid=grid; Type=type; bakedImage=baked.image; footprint=baked.footprint;
            if(footprint!=null) { UseBounds(footprint); return; }
            if(bakedImage!=null)
            {
                x0=bakedImage.first.x;z0=bakedImage.first.y;x1=x0+bakedImage.count.x-1;z1=z0+bakedImage.count.y-1;
            }
            else if(baked.marks!=null) marks=Index(baked.marks);
        }
        Dictionary<Vector2Int,BoardMark> Index(List<BoardMark> source)
        {
            var index=new Dictionary<Vector2Int,BoardMark>(source.Count);
            foreach(var m in source)
            {
                index[m.cell]=m;
                if (Type==BoardLayerType.Bool ? !m.flag : m.entries.Count==0) continue;
                x0=Math.Min(x0,m.cell.x);z0=Math.Min(z0,m.cell.y);x1=Math.Max(x1,m.cell.x);z1=Math.Max(z1,m.cell.y);
            }
            return index;
        }
        bool Pixel(Vector2Int cell, out Color pixel)
        {
            pixel=default;
            if (image==null) return false;
            long x=(long)cell.x-image.firstCell.x, z=(long)cell.y-image.firstCell.y;
            if (x<0 || z<0 || x>=image.cellCount.x || z>=image.cellCount.y) return false;
            int u=(int)((x+.5)*image.texture.width/image.cellCount.x), v=(int)((z+.5)*image.texture.height/image.cellCount.y);
            pixel=image.texture.GetPixel(u,v); return true;
        }
        public bool ReadBool(Vector3 world)
        {
            return grid.Lattice.TryCell(world,out var c) && ReadBool(c);
        }
        internal bool ReadBool(Vector2Int c)
        {
            if (Type!=BoardLayerType.Bool) return false;
            if(footprint!=null) return footprint.Contains(c);
            if(bakedImage!=null) return bakedImage.Flag(c);
            if (marks!=null) return marks.TryGetValue(c,out var m) && m.flag;
            return Pixel(c,out var p) && p[(int)image.channel]>=image.threshold;
        }
        public bool TryRead(Vector3 world, string key, out BoardValue value)
        {
            value=default;return grid.Lattice.TryCell(world,out var c) && TryRead(c,key,out value);
        }
        internal bool TryRead(Vector2Int c,string key,out BoardValue value)
        {
            value=default;
            if (Type!=BoardLayerType.Dictionary || string.IsNullOrEmpty(key)) return false;
            if(footprint!=null)
            {
                if(key!=footprint.Key || !footprint.Contains(c)) return false;
                value=new BoardValue{type=BoardValueType.Bool,flag=true};return true;
            }
            if(bakedImage!=null) return bakedImage.TryNumber(c,key,out value);
            if (marks!=null)
            {
                if (marks.TryGetValue(c,out var m))
                    for (int i=m.entries.Count-1;i>=0;i--) if (m.entries[i].key==key) {value=m.entries[i].value; return true;}
                return false;
            }
            if (!Pixel(c,out var p)) return false;
            int ch = key==image.keyR?0:key==image.keyG?1:key==image.keyB?2:key==image.keyA?3:-1;
            if (ch<0) return false;
            value.number=p[ch]; return true;
        }
    }
    public sealed partial class WorldBoardMask
    {
        internal static readonly WorldBoardMask Empty=new WorldBoardMask();
        WorldBoardMask(){layers=Array.Empty<WorldBoardLayer>();rules=Array.Empty<BoardLayerRule>();}
        readonly WorldBoardLayer[] layers;
        readonly BoardLayerRule[] rules;
        readonly bool all, invert;
        // Layer remains the original (first) raw reader for existing scripts.
        public readonly WorldBoardLayer Layer;
        public int LayerCount=>layers.Length;
        public WorldBoardLayer GetLayer(int index)=>layers[index];
        readonly Func<int> mapStep;
        internal WorldBoardMask(WorldBoardLayer[] layers,BoardLayerRule[] rules,BoardRead read,Func<int> mapStep)
        {this.mapStep=mapStep;this.layers=layers;this.rules=rules;Layer=layers[0];all=read.match==BoardMatch.All;invert=read.invert;}
        internal bool MayOverlap(Vector3 a,Vector3 b,Vector3 c)
        {
            // Bounds can reject a positive term, but cannot prove a triangle misses a complement.
            if(invert)return true;
            for(int i=0;i<layers.Length;i++){
                bool possible=rules[i].negateLayer || layers[i].MayOverlap(a,b,c);
                if(possible!=all)return possible;
            }
            return all;
        }
        public bool Contains(Vector3 world)
        {
            if(Layer!=null && Layer.Lattice.TryCell(world,out var cell))return ContainsCell(cell);
            return OutsideMatches();
        }
        internal bool OutsideMatches()
        {
            foreach(var r in rules)if(r.negateLayer!=all)return r.negateLayer!=invert;
            return all!=invert;
        }
        internal bool ContainsCell(Vector2Int cell)
        {
            for(int i=0;i<layers.Length;i++){
                bool hit=Matches(layers[i],rules[i],cell)!=rules[i].negateLayer;
                if(hit!=all)return hit!=invert;
            }
            return all!=invert;
        }
        static bool Matches(WorldBoardLayer layer,BoardLayerRule read,Vector2Int world)
        {
            if(layer.Type==BoardLayerType.Bool)return layer.ReadBool(world);
            if(!layer.TryRead(world,read.key,out var v))return false;
            switch(read.query){
                case BoardQuery.HasKey:return true;
                case BoardQuery.CompareNumber:return v.type==BoardValueType.Number && PointFilter.Compare(v.number,read.threshold,read.comparison);
                case BoardQuery.BoolIsTrue:return v.type==BoardValueType.Bool && v.flag;
                case BoardQuery.TextEquals:return v.type==BoardValueType.Text && v.text==read.text;
                default:return false;
            }
        }
    }
}

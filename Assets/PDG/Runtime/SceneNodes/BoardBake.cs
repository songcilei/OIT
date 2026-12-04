using System;
using System.Collections.Generic;
using UnityEngine;

namespace PdgWorld.Sop
{
    public enum BoardUpdateMode { Live, ManualBake }

    // A bake stores samples, never Texture2D / paint-node references. No file lookup during a cook.
    [Serializable] internal sealed class FrozenBoardImage
    {
        public Vector2Int first, count;
        public int width,height;
        public string[] keys;
        public byte[] data;
        internal static FrozenBoardImage Capture(BoardTexture image, BoardLayerType type)
        {
            var tex=image.texture;
            var b=new FrozenBoardImage {first=image.firstCell,count=image.cellCount,
                width=Math.Min(tex.width,image.cellCount.x), height=Math.Min(tex.height,image.cellCount.y)};
            var names=new List<string>();var channels=new List<int>();
            if(type==BoardLayerType.Dictionary)
            {
                var fields=new[]{image.keyR,image.keyG,image.keyB,image.keyA};
                for(int i=0;i<4;i++) if(!string.IsNullOrEmpty(fields[i])) {names.Add(fields[i]);channels.Add(i);}
            }
            b.keys=names.ToArray();long pixels=(long)b.width*b.height;
            long bytes=type==BoardLayerType.Bool?(pixels+7)/8:pixels*names.Count*sizeof(float);
            if(bytes>256L*1024*1024) throw new ArgumentException("Texture bake exceeds 256 MiB per layer; reduce cell count, texture size or channel count");
            b.data=new byte[(int)bytes];if(bytes==0)return b;
            // Sample at cell centres when reducing resolution; retain native texels on expanded axes.
            var row=type==BoardLayerType.Dictionary?new float[b.width*names.Count]:null;
            for(int y=0;y<b.height;y++)
            {
                int v=(int)((y+.5)*tex.height/b.height);
                for(int x=0;x<b.width;x++)
                {
                    var color=tex.GetPixel((int)((x+.5)*tex.width/b.width),v);
                    if(type==BoardLayerType.Bool)
                    {
                        int bit=y*b.width+x;
                        if(color[(int)image.channel]>=image.threshold) b.data[bit>>3]|=(byte)(1<<(bit&7));
                    }
                    else for(int k=0;k<channels.Count;k++) row[x*channels.Count+k]=color[channels[k]];
                }
                if(row!=null) Buffer.BlockCopy(row,0,b.data,y*row.Length*sizeof(float),row.Length*sizeof(float));
            }
            return b;
        }
        int Index(Vector2Int cell)
        {
            long x=(long)cell.x-first.x,y=(long)cell.y-first.y;
            if(x<0 || y<0 || x>=count.x || y>=count.y) return -1;
            return (int)((y+.5)*height/count.y)*width+(int)((x+.5)*width/count.x);
        }
        internal bool Flag(Vector2Int c) {int i=Index(c);return i>=0 && (data[i>>3]&(1<<(i&7)))!=0;}
        internal bool TryNumber(Vector2Int c,string key,out BoardValue value)
        {
            value=default;int k=Array.IndexOf(keys,key);if(k<0)return false;
            int i=Index(c);if(i<0)return false;
            value.number=BitConverter.ToSingle(data,(i*keys.Length+k)*sizeof(float));return true;
        }
    }

    [Serializable] internal sealed class FrozenBoardLayer
    {
        [SerializeReference] public FrozenBoardImage image;
        [SerializeReference] public BoardMeshFootprint footprint;
        public List<BoardMark> marks;
    }

    [Serializable] public sealed class BoardBake : ISerializationCallbackReceiver
    {
        [SerializeField] Vector2 origin;
        [SerializeField] float size;
        [SerializeField] List<BoardLayer> definitions=new List<BoardLayer>();
        [SerializeField] List<FrozenBoardLayer> layers=new List<FrozenBoardLayer>();
        public IReadOnlyList<BoardLayer> Definitions=>definitions;
        [SerializeField] int mapStep;
        [NonSerialized] int legacyStep;
        internal int MapStep {get{
            if(mapStep>0)return mapStep;if(legacyStep>0)return legacyStep;
            var b=new BoardMapBounds();for(int i=0;i<layers.Count;i++){var l=layers[i];var f=l.footprint;
                if(f!=null && f.CellCount>0)b.Add(f.Min.x,f.Min.y,(long)f.Max.x+1,(long)f.Max.y+1);
                else if(l.image!=null){var a=l.image.first;var c=l.image.count;b.Add(a.x,a.y,(long)a.x+c.x,(long)a.y+c.y);}
                else if(l.marks!=null)foreach(var m in l.marks)if(definitions[i].type==BoardLayerType.Bool?m.flag:m.entries.Count>0)b.Add(m.cell.x,m.cell.y,(long)m.cell.x+1,(long)m.cell.y+1);
            }return legacyStep=b.Step;}}
        internal Vector2 Origin => origin;
        internal float CellSize => size;
        internal FrozenBoardLayer LayerAt(int index) => layers[index];
        [NonSerialized] Dictionary<string,WorldBoardLayer> readers;
        public void OnBeforeSerialize() { }
        public void OnAfterDeserialize(){readers=null;legacyStep=0;}

        public BoardMeshFootprint MeshFootprint(string id)
        {
            int i=definitions.FindIndex(l=>l.id==id);
            return i<0?null:layers[i].footprint;
        }
        internal WorldBoardLayer Read(string id)
        {
            if(string.IsNullOrEmpty(id)) throw new ArgumentException("Select a baked blackboard layer");
            if(readers==null) readers=new Dictionary<string,WorldBoardLayer>();
            if(readers.TryGetValue(id,out var reader)) return reader;
            int i=definitions.FindIndex(l=>l.id==id);
            if(i<0) throw new ArgumentException("Layer not in this snapshot. Bake the GlobalBlackboard or select a baked layer");
            reader=new WorldBoardLayer(new BoardGrid{originXZ=origin,cellSize=size},definitions[i].type,layers[i]);
            readers.Add(id,reader);return reader;
        }
        // All layers of one snapshot must use exactly the same world-to-cell transform.
        public bool MatchesGrid(BoardGrid grid)=>origin.Equals(grid.originXZ) && size==grid.cellSize && (grid.mapTileCells<=0 || grid.mapTileCells==MapStep);

        static BoardGrid Validate(SceneSopGraph graph,SopNode owner)
        {
            if(!graph || owner?.op!=SopOp.GlobalBlackboard || !graph.nodes.Contains(owner)) throw new ArgumentException("Choose a GlobalBlackboard in this graph");
            if(owner.ignored)throw new InvalidOperationException("Restore the ignored GlobalBlackboard before baking");
            var grid=owner.board;
            if(!grid.Lattice.Valid) throw new ArgumentException("Invalid blackboard origin or cell size");
            return grid;
        }
        static FrozenBoardLayer Capture(SceneSopGraph graph,SopNode owner,int i,SceneSopHost host,int step,ref SopCook cook)
        {
            var grid=owner.board;var def=grid.layers[i];var f=new FrozenBoardLayer();SopNode src=null;
            try
            {
                string id=i<owner.inputs.Length?owner.inputs[i]:null;
                if(!string.IsNullOrEmpty(id))
                {
                    src=graph.nodes.Find(n=>n.id==id);
                    if(src!=null && src.ignored)return f;
                    if(src?.op==SopOp.TextureBlackboard)
                    {
                        // Same texture/readability/channel validation as Live mode.
                        new WorldBoardLayer(grid,def.type,src);
                        f.image=FrozenBoardImage.Capture(src.image,def.type);
                    }
                    else if(src?.op==SopOp.SetLayerFromGeometryBlackboard) {
                        if(cook==null)cook=new SopCook(graph,host);
                        f.footprint=BoardMeshFootprint.CaptureGeometry(grid,def.type,src,cook.Run(src.id).layerGeometry,host,step);
                    }
                    else if(src?.op==SopOp.SetLayerFromMeshBlackBoard) f.footprint=BoardMeshFootprint.Capture(grid,def.type,src,host,step);
                    else if(src?.op==SopOp.SetLayerBlackboard)
                    {
                        f.marks=new List<BoardMark>(src.paint.marks.Count);
                        foreach(var mark in src.paint.marks) f.marks.Add(new BoardMark{cell=mark.cell,flag=mark.flag,
                            entries=def.type==BoardLayerType.Dictionary?new List<BoardEntry>(mark.entries):new List<BoardEntry>()});
                    }
                    else throw new ArgumentException("Missing or invalid layer input");
                }
                return f;
            }
            catch(Exception e){var failure=new InvalidOperationException($"Bake · {def.name}: {e.Message}",e);failure.Data[SopFault.LayerKey]=def.id;throw SopFault.At(failure,src??owner);}
        }
        static BoardLayer Definition(BoardLayer def)=>new BoardLayer{id=def.id,name=def.name,type=def.type};
        static void Publish(BoardGrid grid,BoardBake next){grid.snapshot=next;grid.updateMode=BoardUpdateMode.ManualBake;}
        public static void Bake(SceneSopGraph graph,SopNode owner,SceneSopHost host=null)
        {
            var grid=Validate(graph,owner);var next=new BoardBake{origin=grid.originXZ,size=grid.cellSize,mapStep=grid.MapStep(graph,owner,host)};
            SopCook cook=null;var ids=new HashSet<string>();
            for(int i=0;i<grid.layers.Count;i++)
            {
                var def=grid.layers[i];
                if(string.IsNullOrEmpty(def.id) || !ids.Add(def.id)) throw new ArgumentException("Missing or duplicate layer ID");
                next.layers.Add(Capture(graph,owner,i,host,next.mapStep,ref cook));next.definitions.Add(Definition(def));
            }
            Publish(grid,next);
        }
        public static void BakeLayer(SceneSopGraph graph,SopNode owner,string layerId,SceneSopHost host=null)
        {
            var grid=Validate(graph,owner);var prior=grid.snapshot;
            if(prior!=null && !prior.MatchesGrid(grid)) throw new InvalidOperationException("Grid origin, cell size or map tile size changed. Use Bake All Layers first.");
            int i=grid.layers.FindIndex(l=>l.id==layerId);
            if(string.IsNullOrEmpty(layerId) || i<0 || grid.layers.FindIndex(i+1,l=>l.id==layerId)>=0) throw new ArgumentException("Unknown or duplicate layer ID");
            // Capture before publishing. Unrelated layers are never evaluated or deep-copied.
            SopCook cook=null;int step=grid.MapStep(graph,owner,host);var frozen=Capture(graph,owner,i,host,step,ref cook);var def=Definition(grid.layers[i]);
            var next=new BoardBake{origin=grid.originXZ,size=grid.cellSize,mapStep=step};
            if(prior!=null)
            {
                next.layers.AddRange(prior.layers);next.definitions.AddRange(prior.definitions);
                if(prior.readers!=null){next.readers=new Dictionary<string,WorldBoardLayer>(prior.readers);next.readers.Remove(layerId);}
            }
            int index=next.definitions.FindIndex(l=>l.id==layerId);
            if(index<0){next.layers.Add(frozen);next.definitions.Add(def);}
            else {next.layers[index]=frozen;next.definitions[index]=def;}
            Publish(grid,next);
        }
    }
}

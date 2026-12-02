using System;
using System.Collections.Generic;
using System.Text;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PdgWorld.Editor
{
    // Integer extents are half-open, as in BoardGrid.Cell. Use long for firstCell + cellCount.
    internal struct BoardExtent
    {
        internal long x0,z0,x1,z1;
        internal bool valid;
        internal void Include(long x,long z,long endX,long endZ)
        {
            if (endX<=x || endZ<=z) return;
            if (!valid) { x0=x;z0=z;x1=endX;z1=endZ;valid=true;return; }
            x0=Math.Min(x0,x);z0=Math.Min(z0,z);x1=Math.Max(x1,endX);z1=Math.Max(z1,endZ);
        }
        internal long LineStride(int limit)=>Math.Max(1,(Math.Max(x1-x0,z1-z0)+limit-1)/limit);
        internal long Stride=>LineStride(64);
    }

    internal sealed class BoardDebugView
    {
        internal BoardExtent data, display;
        internal readonly List<BoardExtent> layers=new List<BoardExtent>();
        // Resolve duplicates like the runtime (last mark wins), then batch contiguous lit cells by row.
        void AddPaint(List<BoardMark> source, BoardLayerType type,int layer,ref BoardExtent area,bool includeOff)
        {
            var lit=new HashSet<Vector2Int>();
            foreach(var m in source){var c=m.cell;bool on=type==BoardLayerType.Bool?m.flag:m.entries.Count>0;
                if(includeOff || on)area.Include(c.x,c.y,(long)c.x+1,(long)c.y+1);
                if(on)lit.Add(c);else lit.Remove(c);
            }
            var cells=new List<Vector2Int>(lit);cells.Sort((a,b)=>a.y!=b.y?a.y.CompareTo(b.y):a.x.CompareTo(b.x));
            for(int i=0;i<cells.Count;){var a=cells[i++];long end=(long)a.x+1;
                while(i<cells.Count && cells[i].y==a.y && cells[i].x==end){i++;end++;}
                var rect=new BoardExtent();rect.Include(a.x,a.y,end,(long)a.y+1);fills.Add((rect,layer));
            }
        }
        internal readonly string caption;
        internal readonly BoardLattice lattice;
        internal readonly List<(BoardExtent rect,int layer)> fills=new List<(BoardExtent,int)>();
        readonly Vector3[] corners=new Vector3[4];
        readonly Plane[] planes=new Plane[6];
        // Merge only identical X runs on consecutive rows. Gaps and holes remain empty.
        void AddCoverage(BoardMeshFootprint footprint,int layer)
        {
            var prev=new Dictionary<(int,int),int>();var next=new Dictionary<(int,int),int>();
            long E(long v)=>BoardMapBounds.Edge(v,footprint.Step);
            long row=long.MinValue;
            for(int i=0;i<footprint.RunCount;i++) {
                footprint.GetRun(i,out int z,out int lo,out int hi);
                if(z!=row) {
                    var t=prev;prev=next;next=t;next.Clear();
                    if(row+1!=z) prev.Clear();
                    row=z;
                }
                var key=(lo,hi);int index;
                if(prev.TryGetValue(key,out index)) {
                    var rect=fills[index].rect;rect.z1=E((long)z+1);fills[index]=(rect,layer);
                } else {
                    var rect=new BoardExtent();rect.Include(E(lo),E(z),E((long)hi+1),E((long)z+1));
                    index=fills.Count;fills.Add((rect,layer));
                }
                next.Add(key,index);
            }
        }
        internal readonly int mapStep;
        readonly bool usable;
        static readonly Color GridColor=new Color(.12f,.84f,.95f,.65f);
        static Color LayerColor(int index)=>Color.HSVToRGB((.33f+index*.381966f)%1f,.72f,1);
        internal BoardDebugView(SceneSopGraph graph,SopNode owner,bool painting=false,SceneSopHost host=null)
        {
            var grid=owner.board;
            var snapshot=grid.updateMode==BoardUpdateMode.ManualBake?grid.snapshot:null;
            var baked=painting?null:snapshot;
            var definitions=baked?.Definitions??grid.layers;
            mapStep=baked?.MapStep??grid.MapStep(graph,owner,host);
            lattice=baked==null?grid.Lattice:new BoardLattice(baked.Origin,baked.CellSize);
            usable=lattice.Valid;
            var info=new StringBuilder().Append(owner.label).Append("  ·  World XZ  (Y = 0)\n");
            if(painting) info.Append("Painting · GlobalBlackboard authoring grid\n");
            else if(grid.updateMode==BoardUpdateMode.ManualBake) info.Append(baked==null?"Not baked · authoring preview\n":baked.MatchesGrid(grid)?"Published bake · filled mesh cells\n":"Published bake · authored grid changed; Bake All to replace\n");
            info.AppendFormat("Origin ({0:G6}, {1:G6})   |   Cell {2:G6} × {2:G6}   |   {3} layers",lattice.Origin.x,lattice.Origin.y,lattice.Size,definitions.Count);
            if (!usable) {caption=info.Append("\nInvalid origin or cell size").ToString();return;}
            for (int i=0;i<definitions.Count;i++)
            {
                var layer=definitions[i];var area=new BoardExtent();
                string id=i<owner.inputs.Length?owner.inputs[i]:null;
                var src=string.IsNullOrEmpty(id)?null:graph.nodes.Find(n=>n.id==id);
                if(src!=null && src.ignored)src=null;
                string status="unconnected";
                var meshContext=painting && src?.op==SopOp.SetLayerFromMeshBlackBoard && snapshot?.MatchesGrid(grid)==true?snapshot.MeshFootprint(layer.id):null;
                if(meshContext!=null) {
                    status=$"mesh · baked {meshContext.CellCount} cells";
                    if(meshContext.CellCount>0){area.Include(meshContext.Min.x,meshContext.Min.y,(long)meshContext.Max.x+1,(long)meshContext.Max.y+1);AddCoverage(meshContext,i);}
                }
                else if(baked!=null)
                {
                    // Do not use current wires, authoring origin, or source hierarchy to interpret published bits.
                    var frozen=baked.LayerAt(i);var f=frozen.footprint;
                    if(f!=null) {
                        status=$"mesh · baked {f.CellCount} cells";if(f.Step!=mapStep)status+=" · legacy tile size: Bake Layer to align";
                        if(f.CellCount>0) { area.Include(f.Min.x,f.Min.y,(long)f.Max.x+1,(long)f.Max.y+1);AddCoverage(f,i); }
                    } else if(frozen.image!=null) {
                        var img=frozen.image;area.Include(img.first.x,img.first.y,(long)img.first.x+img.count.x,(long)img.first.y+img.count.y);
                        status="baked texture · extent only";
                    } else {
                        status="baked empty";
                        if(frozen.marks!=null){AddPaint(frozen.marks,layer.type,i,ref area,false);status="baked paint";}
                    }
                }
                else if (src?.image!=null)
                {
                    var img=src.image;var c=img.firstCell;
                    area.Include(c.x,c.y,(long)c.x+img.cellCount.x,(long)c.y+img.cellCount.y);
                    status=layer.type==BoardLayerType.Bool?$"texture {img.channel} >= {img.threshold:G4}":"texture RGBA → keys";
                    if (!img.texture || !img.texture.isReadable) status+=" (missing/unreadable)";
                }
                else if(src?.op==SopOp.SetLayerFromMeshBlackBoard)
                {
                    status=grid.updateMode==BoardUpdateMode.Live?"mesh · Live (Bake to display coverage)":"mesh · not baked";
                }
                else if (src?.paint!=null)
                {
                    AddPaint(src.paint.marks,layer.type,i,ref area,true);status=$"paint · {src.paint.marks.Count} marks";
                }
                layers.Add(area);
                if(area.valid) data.Include(area.x0,area.z0,area.x1,area.z1);
                if(i<8) info.AppendFormat("\n{0}. {1} [{2}]: {3}",i+1,layer.name,layer.type,status);
            }
            display=data;
            if(!display.valid) display.Include(-4,-4,4,4);
            if(definitions.Count>8) info.AppendFormat("\n… {0} more layers",definitions.Count-8);
            if (data.valid) info.AppendFormat("\nInput bounds X [{0:G7}, {1:G7})  Z [{2:G7}, {3:G7})",WorldX(data.x0),WorldX(data.x1),WorldZ(data.z0),WorldZ(data.z1));
            else info.Append("\nNo input extent · 8 × 8 reference cells only");
            info.AppendFormat("  |  Map tile {0} × {0} base cells",mapStep);
            caption=info.ToString();
        }
        double WorldX(long x)=>lattice.WorldX(x);
        double WorldZ(long z)=>lattice.WorldZ(z);
        Vector3 P(long x,long z)=>lattice.Corner(x,z);
        void Line(long x,long z,long u,long v)=>Handles.DrawLine(P(x,z),P(u,v));
        void Outline(BoardExtent r)
        { Line(r.x0,r.z0,r.x1,r.z0);Line(r.x1,r.z0,r.x1,r.z1);Line(r.x1,r.z1,r.x0,r.z1);Line(r.x0,r.z1,r.x0,r.z0); }
        // Cover the visible working area even for a new, empty board. Position and phase depend on
        // the camera and board, never on the mouse. The lattice itself is sparse and unbounded.
        internal BoardExtent WorkingArea(SceneView view,long step)
        {
            var box=new BoardExtent();var aim=view.pivot;var ray=view.camera.ViewportPointToRay(new Vector3(.5f,.5f));
            if(new Plane(Vector3.up,0).Raycast(ray,out var t) && t<view.camera.farClipPlane)aim=ray.GetPoint(t);
            if(!usable || !lattice.TryCell(aim,out var c))return display;
            var radius=(long)Math.Min(Math.Min((double)int.MaxValue+1,step*256.0),Math.Ceiling(Math.Max(4,view.size*2.0*Math.Max(1,view.camera.aspect)/lattice.Size)));
            box.Include(Math.Max((long)int.MinValue,c.x-radius),Math.Max((long)int.MinValue,c.y-radius),Math.Min((long)int.MaxValue+1,c.x+radius+1),Math.Min((long)int.MaxValue+1,c.y+radius+1));
            return box;
        }
        static long FirstLine(long start,long step)=>start+((step-start%step)%step);
        internal void Draw(Camera camera,BoardExtent? working=null,long paintStep=1)
        {
            var origin=usable?P(0,0):Vector3.zero;
            if(usable)
            {
                var r=working??display;long step=working.HasValue?paintStep:mapStep;
                using(new Handles.DrawingScope(GridColor,Matrix4x4.identity))
                {
                    if(fills.Count!=0) GeometryUtility.CalculateFrustumPlanes(camera,planes);
                    foreach(var fill in fills) {
                        var rect=fill.rect;
                        var a=P(rect.x0,rect.z0);var b=P(rect.x1,rect.z1);
                        var bounds=new Bounds();bounds.SetMinMax(a,b);
                        if(!GeometryUtility.TestPlanesAABB(planes,bounds)) continue;
                        corners[0]=a;corners[1]=P(rect.x0,rect.z1);corners[2]=b;corners[3]=P(rect.x1,rect.z0);
                        var c=LayerColor(fill.layer);c.a=.52f;
                        Handles.color=Color.white;
                        Handles.DrawSolidRectangleWithOutline(corners,c,Color.clear);
                    }
                    Handles.color=GridColor;
                    if(!working.HasValue)Outline(r);
                    for(long x=FirstLine(r.x0,step);x<r.x1;x+=step) Line(x,r.z0,x,r.z1);
                    for(long z=FirstLine(r.z0,step);z<r.z1;z+=step) Line(r.x0,z,r.x1,z);
                    Handles.color=Color.yellow;
                    float s=HandleUtility.GetHandleSize(origin)*.1f;
                    Handles.DrawLine(origin-Vector3.right*s,origin+Vector3.right*s);
                    Handles.DrawLine(origin-Vector3.forward*s,origin+Vector3.forward*s);
                    for(int i=0;i<layers.Count;i++) if(layers[i].valid){Handles.color=LayerColor(i); Outline(layers[i]);}

                }
            }
            using(new Handles.DrawingScope(Color.white,Matrix4x4.identity))
            {
                // Anchor the legend to the visible data, even if the origin is far from it.
                Handles.Label(data.valid?P(data.x0,data.z1):origin,caption,EditorStyles.helpBox);
            }
        }
    }

    public sealed partial class SceneSopWindow
    {
        readonly HashSet<string> debugIds=new HashSet<string>();
        readonly Dictionary<string,BoardDebugView> boardViews=new Dictionary<string,BoardDebugView>();
        string debugSessionKey;
        int debugRevision;
        void BindDebug()
        {
            debugIds.Clear();boardViews.Clear();debugSessionKey=null;
            if(graph)
            {
                string key=AssetDatabase.TryGetGUIDAndLocalFileIdentifier(graph,out string guid,out long localId)?guid+":"+localId:"temp:"+graph.GetInstanceID();
                debugSessionKey="PDG.BoardDebug:"+key;
                foreach(var id in SessionState.GetString(debugSessionKey,"").Split(new[]{';'},StringSplitOptions.RemoveEmptyEntries)) debugIds.Add(id);
            }
            SceneView.RepaintAll();
        }
        void SetDebug(string id,bool on)
        {
            if(on) debugIds.Add(id); else debugIds.Remove(id);
            boardViews.Remove(id);SessionState.SetString(debugSessionKey,string.Join(";",debugIds));
            Repaint();SceneView.RepaintAll();
        }
        BoardDebugView BoardView(SopNode owner,bool painting)
        {
            var rev=EditorUtility.GetDirtyCount(graph);if(debugRevision!=rev){boardViews.Clear();debugRevision=rev;}
            string key=painting?"paint:"+owner.id:owner.id;
            if(!boardViews.TryGetValue(key,out var data))boardViews[key]=data=new BoardDebugView(graph,owner,painting,host);
            return data;
        }
        void DrawBoardDebug(SceneView view)
        {
            bool solo=SceneSopPreview.IsSoloView(view);
            var brushBoard=!solo?ActivePaintOwner():null;
            if(!graph || (!solo && !brushBoard.HasValue && debugIds.Count==0) || !view.drawGizmos || !view.camera || Event.current.type!=EventType.Repaint) return;
            if(host && (!host.isActiveAndEnabled || SceneVisibilityManager.instance.IsHidden(host.gameObject) ||
                !UnityEditor.SceneManagement.StageUtility.IsGameObjectRenderedByCamera(host.gameObject,view.camera))) return;

            var depth=Handles.zTest;
            try
            {
                Handles.zTest=CompareFunction.Always;
                foreach(var n in graph.nodes) if(!n.ignored && n.op==SopOp.GlobalBlackboard && (solo?SceneSopPreview.IsSoloNode(host,n.id):brushBoard.HasValue?n==brushBoard.Value.owner:debugIds.Contains(n.id)))
                {
                    var data=BoardView(n,brushBoard.HasValue);
                    // For a very wide board with explicitly fine tiles, limit the drawing area, not the tile size.
                    long step=brushBoard.HasValue?paintStep:data.mapStep;
                    bool bounded=brushBoard.HasValue || data.display.LineStride(512)>step;
                    data.Draw(view.camera,bounded?(BoardExtent?)data.WorkingArea(view,step):null,step);
                }
            }
            finally {Handles.zTest=depth;}
        }
    }
}

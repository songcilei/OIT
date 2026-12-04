using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Random=System.Random;

namespace PdgWorld.Sop
{
    public sealed partial class WorldBoardLayer
    {
        internal BoardLattice Lattice => grid.Lattice;
        internal bool UniformTiles(int step) => x1<x0 || (footprint!=null && footprint.Step==step);

        // Enumerate finite support, not the enclosing rectangle between distant islands.
        internal IEnumerable<Vector2Int> Candidates(int unit)
        {
            if(x1<x0)yield break;
            if(marks!=null){foreach(var cell in marks.Keys)yield return cell; yield break;}
            if(footprint!=null) {
                int step=footprint.Step;
                for(int i=0;i<footprint.RunCount;i++) {
                    footprint.GetRun(i,out int z,out int lo,out int hi);
                    if(unit==step) {
                        for(long x=lo;x<=hi;x++) yield return new Vector2Int((int)x,z);
                    } else {
                        for(long row=BoardMapBounds.Edge(z,step);row<BoardMapBounds.Edge((long)z+1,step);row++)
                            for(long col=BoardMapBounds.Edge(lo,step);col<BoardMapBounds.Edge((long)hi+1,step);col++)
                                yield return new Vector2Int((int)col,(int)row);
                    }
                }
                yield break;
            }
            for(long z=z0;z<=Math.Min(z1,int.MaxValue);z++)
                for(long x=x0;x<=Math.Min(x1,int.MaxValue);x++)yield return new Vector2Int((int)x,(int)z);
        }
    }

    public sealed partial class WorldBoardMask
    {
        internal const int CellLimit=2000000;
        internal int ScatterStep()=>mapStep();
        internal HashSet<Vector2Int> ScatterCells(int step,out int unit)
        {
            if(OutsideMatches())throw new ArgumentException("ScatterBlackboard needs a finite mask. Use a positive layer or intersect the inverted query with a bounded layer (All).");
            unit=layers.All(l=>l.UniformTiles(step))?step:1;
            var result=new HashSet<Vector2Int>();int visits=0;
            foreach(var layer in layers)foreach(var p in layer.Candidates(unit)) {
                if(++visits>CellLimit)throw new ArgumentException("ScatterBlackboard source scan exceeds 2 million cells. Reduce the queried extent or split the layers.");
                var cell=unit==1?p:new Vector2Int((int)BoardMapBounds.Edge(p.x,unit),(int)BoardMapBounds.Edge(p.y,unit));
                if(ContainsCell(cell))result.Add(p);
            }
            return result;
        }
    }

    public sealed partial class SopCook
    {
        static readonly Vector2Int[] BoardDirections={Vector2Int.left,Vector2Int.right,Vector2Int.up,Vector2Int.down};
        static bool BoardNeighbour(Vector2Int cell,Vector2Int direction,int lo,int hi,out Vector2Int next)
        {
            long x=(long)cell.x+direction.x,z=(long)cell.y+direction.y;
            next=new Vector2Int((int)x,(int)z);return x>=lo && x<=hi && z>=lo && z<=hi;
        }
        static Vector2Int TileOf(Vector2Int cell,int step)=>new Vector2Int(BoardMapBounds.Tile(cell.x,step),BoardMapBounds.Tile(cell.y,step));
        struct BoardPatch
        {
            public long x,z,width,height;
            public double end;
        }
        void ScatterBoard(SopNode n,WorldBoardMask useLayer,WorldBoardMask exclusion,WorldGrayTex gray,Value output,Random random)
        {
            if(!n.densityMode && (n.count<0 || n.count>100000))throw new ArgumentException("Scatter count must be 0..100000");
            if(n.densityMode && !(n.density>=0 && !float.IsInfinity(n.density)))throw new ArgumentException("Density must be finite and non-negative");
            if(n.boardScatterMode==BoardScatterMode.OuterBand && n.outwardCells<0)throw new ArgumentException("Outward Cells cannot be negative");
            if(gray!=null && gray.Black){output.notice="GrayTex is black: no scatter points";return;}
            if(useLayer.LayerCount==0 || (n.densityMode?n.density==0:n.count==0) || (n.boardScatterMode==BoardScatterMode.OuterBand && n.outwardCells==0))return;
            var lattice=useLayer.Layer.Lattice;int step=useLayer.ScatterStep();
            var cells=useLayer.ScatterCells(step,out int unit);
            if(cells.Count==0){output.notice="No cells match the blackboard layer query";return;}
            IEnumerable<Vector2Int> eligible=cells;
            if(n.boardScatterMode!=BoardScatterMode.Interior) {
                // Topology uses the visible map tiles. Within a partially covered edge tile only sample the matching base cells.
                var tiles=unit==step?cells:new HashSet<Vector2Int>(cells.Select(c=>TileOf(c,step)));
                int lo=BoardMapBounds.Tile(int.MinValue,step),hi=BoardMapBounds.Tile(int.MaxValue,step);
                var edge=new HashSet<Vector2Int>();
                foreach(var t in tiles)foreach(var d in BoardDirections)
                    if(!BoardNeighbour(t,d,lo,hi,out var adj) || !tiles.Contains(adj)){edge.Add(t);break;}
                if(n.boardScatterMode==BoardScatterMode.InnerEdge) eligible=unit==step?edge:cells.Where(c=>edge.Contains(TileOf(c,step)));
                else {
                    var frontier=new List<Vector2Int>(edge);var next=new List<Vector2Int>();var outside=new HashSet<Vector2Int>();
                    for(int i=0;i<n.outwardCells && frontier.Count!=0;i++) {
                        foreach(var t in frontier)foreach(var d in BoardDirections) {
                            if(!BoardNeighbour(t,d,lo,hi,out var adj) || tiles.Contains(adj) || !outside.Add(adj))continue;
                            if(outside.Count>WorldBoardMask.CellLimit)throw new ArgumentException("Outer band exceeds 2 million map cells. Reduce Outward Cells.");
                            next.Add(adj);
                        }
                        frontier.Clear();var tmp=frontier;frontier=next;next=tmp;
                    }
                    eligible=outside;unit=step;
                }
            }
            var patches=new List<BoardPatch>();double total=0;
            foreach(var p in eligible.OrderBy(t=>t.y).ThenBy(t=>t.x)) {
                long x=BoardMapBounds.Edge(p.x,unit),z=BoardMapBounds.Edge(p.y,unit);
                long w=BoardMapBounds.Edge((long)p.x+1,unit)-x,h=BoardMapBounds.Edge((long)p.y+1,unit)-z;
                total+=(double)w*h;patches.Add(new BoardPatch{x=x,z=z,width=w,height=h,end=total});
            }
            double area=total*lattice.Size*lattice.Size;double target=n.densityMode?Math.Round(area*n.density):n.count;
            if(target>100000)throw new ArgumentException("Scatter count exceeds 100000; reduce density or the selected area");
            int count=(int)target;if(count==0 || patches.Count==0)return;
            var inverse=host?host.transform.worldToLocalMatrix:Matrix4x4.identity;
            var up=host?host.transform.localToWorldMatrix.transpose.MultiplyVector(Vector3.up).normalized:Vector3.up;
            int relax=Mathf.Clamp(n.relax,0,24);var spacing=relax>0?new Neighbors(Array.Empty<Site>(),(float)(Math.Sqrt(area/count)*.8)):null;
            // In1 is an exclusion in world space, not another term in the In0 topology.
            // In density mode keep the original number of trials. Relax must not refill a blocked trial.
            int attempts=(exclusion!=null || gray!=null) && !n.densityMode ? Math.Max(256,32*count) : count;
            for(int i=0;i<attempts && output.points.Count<count;i++) {
                float best=-1;Vector3 winner=default;
                for(int j=0;j<=relax;j++) {
                    double u=random.NextDouble()*total;int a=0,b=patches.Count-1;
                    while(a<b){int m=a+(b-a)/2;if(u<patches[m].end)b=m;else a=m+1;}
                    var p=patches[a];var world=new Vector3((float)(lattice.WorldX(p.x)+random.NextDouble()*p.width*lattice.Size),0,
                        (float)(lattice.WorldZ(p.z)+random.NextDouble()*p.height*lattice.Size));
                    if((exclusion!=null && exclusion.Contains(world)) || (gray!=null && !gray.Accept(world,random))){if(j==0)break;continue;}
                    float dist=spacing?.Distance(world)??0;if(dist>best){best=dist;winner=world;}
                }
                if(best<0)continue;
                spacing?.Add(winner);output.points.Add(new Site(new Sample(inverse.MultiplyPoint3x4(winner),Color.white){n=up},i));
            }
            if((exclusion!=null || gray!=null) && !n.densityMode && output.points.Count<count)
                output.notice=$"Scatter filters: placed {output.points.Count}/{count} points after {attempts} attempts";
        }
    }
}

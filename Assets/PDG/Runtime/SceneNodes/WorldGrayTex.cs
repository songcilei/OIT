using System;
using System.Collections.Generic;
using UnityEngine;
using Random=System.Random;

namespace PdgWorld.Sop
{
    public enum VoronoiGrayMode { CellValue, NearestDistance }
    public sealed partial class SopNode
    {
        public VoronoiGrayMode grayMode;
        [Range(16,1024)] public int grayResolution=256;
        public bool grayManualBounds;
        public Vector2 grayOriginXZ, graySizeXZ=new Vector2(32,32);
        [Min(.001f)] public float grayPadding=1,grayDistance=5;
    }

    // Cook-owned linear, single-channel raster. No GPU readback, Unity Texture or per-sample allocations.
    public sealed class WorldGrayTex
    {
        public readonly Rect Bounds;
        public readonly int Size;
        internal readonly byte[] pixels;
        public bool Black {get;private set;}
        WorldGrayTex(Rect bounds,int size){Bounds=bounds;Size=size;pixels=new byte[size*size];}
        public float Sample(Vector3 world)
        {
            double u=((double)world.x-Bounds.x)/Bounds.width,v=((double)world.z-Bounds.y)/Bounds.height;
            if(!(u>=0 && u<1 && v>=0 && v<1))return 0;
            return pixels[(int)(v*Size)*Size+(int)(u*Size)]/255f;
        }
        internal bool Accept(Vector3 world,Random r){float g=Sample(world);return g>=1 || (g>0 && r.NextDouble()<g);}
        struct Seed {public Vector2 p;public int id;}
        sealed class Axis:IComparer<Seed> {
            readonly bool z;internal Axis(bool z){this.z=z;}
            public int Compare(Seed a,Seed b){int k=z?a.p.y.CompareTo(b.p.y):a.p.x.CompareTo(b.p.x);
                if(k==0)k=z?a.p.x.CompareTo(b.p.x):a.p.y.CompareTo(b.p.y);return k==0?a.id.CompareTo(b.id):k;}
        }
        static readonly Axis[] axes={new Axis(false),new Axis(true)};
        // Balanced 2-D kd tree stored in median order; both construction and rasterization are deterministic.
        static void Build(Seed[] s,int lo,int hi,int axis){if(hi-lo<=1)return;Array.Sort(s,lo,hi-lo,axes[axis]);
            int m=lo+(hi-lo)/2;Build(s,lo,m,1-axis);Build(s,m+1,hi,1-axis);}
        static void Nearest(Seed[] s,int lo,int hi,bool z,double x,double y,ref double best,ref int id){
            if(lo>=hi)return;int m=lo+(hi-lo)/2;var a=s[m];double dx=x-a.p.x,dy=y-a.p.y,d=dx*dx+dy*dy;
            if(d<best || d==best && a.id<id){id=a.id;best=d;}
            double delta=z?dy:dx;
            if(delta<0){Nearest(s,lo,m,!z,x,y,ref best,ref id);if(delta*delta<=best)Nearest(s,m+1,hi,!z,x,y,ref best,ref id);}
            else {Nearest(s,m+1,hi,!z,x,y,ref best,ref id);if(delta*delta<=best)Nearest(s,lo,m,!z,x,y,ref best,ref id);}
        }
        static byte Shade(int id,int seed){unchecked{uint h=(uint)id^((uint)seed*0x9e3779b9u);h+=0x9e3779b9u;h^=h>>16;h*=0x85ebca6bu;h^=h>>13;h*=0xc2b2ae35u;return (byte)((h^(h>>16))>>24);}}
        static bool Finite(float x)=>!float.IsNaN(x)&&!float.IsInfinity(x);
        internal static WorldGrayTex Voronoi(SopNode n,List<Site> points,Matrix4x4 world){
            if(n.grayResolution<16 || n.grayResolution>1024)throw new ArgumentException("Gray Resolution must be 16..1024");
            if(n.grayMode==VoronoiGrayMode.NearestDistance && (!(n.grayDistance>0)||!Finite(n.grayDistance)))throw new ArgumentException("Gray Distance must be finite and positive");
            var unique=new Dictionary<Vector2,int>();var low=new Vector2(float.PositiveInfinity,float.PositiveInfinity);var high=-low;
            foreach(var pt in points){var w=world.MultiplyPoint3x4(pt.v.p);var p=new Vector2(w.x,w.z);
                if(!Finite(p.x)||!Finite(p.y))throw new ArgumentException("Voronoi requires finite world XZ coordinates");
                if(!unique.TryGetValue(p,out var old)||pt.id<old)unique[p]=pt.id;low=Vector2.Min(low,p);high=Vector2.Max(high,p);}
            var origin=n.grayOriginXZ;var size=n.graySizeXZ;
            if(!n.grayManualBounds){if(!Finite(n.grayPadding)||n.grayPadding<=0)throw new ArgumentException("Gray Padding must be finite and positive");
                if(unique.Count==0)low=high=Vector2.zero;origin=low-Vector2.one*n.grayPadding;size=high-low+Vector2.one*(2*n.grayPadding);}
            if(!Finite(origin.x)||!Finite(origin.y)||!Finite(size.x)||!Finite(size.y)||size.x<=0||size.y<=0)throw new ArgumentException("Invalid GrayTex world XZ bounds");
            var tex=new WorldGrayTex(new Rect(origin,size),n.grayResolution);if(unique.Count==0){tex.Black=true;return tex;}
            var seeds=new Seed[unique.Count];int k=0;foreach(var kv in unique)seeds[k++]=new Seed{p=kv.Key,id=kv.Value};Build(seeds,0,seeds.Length,0);
            int res=tex.Size;for(int z=0;z<res;z++){double y=origin.y+(z+.5)*size.y/res;
                for(int x=0;x<res;x++){double best=double.PositiveInfinity;int id=int.MaxValue;
                    Nearest(seeds,0,seeds.Length,false,origin.x+(x+.5)*size.x/res,y,ref best,ref id);
                    byte v=n.grayMode==VoronoiGrayMode.CellValue?Shade(id,n.seed):(byte)Math.Round(Math.Min(1,Math.Sqrt(best)/n.grayDistance)*255);
                    tex.pixels[z*res+x]=n.invert?(byte)(255-v):v;}}
            tex.Black=Array.TrueForAll(tex.pixels,p=>p==0);return tex;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PdgWorld.Sop
{
    internal static class LoopGeometry
    {
        // Vertex identity, not position: UV seams remain separate; material submeshes
        // sharing the same vertex buffer can belong to the same connected component.
        sealed class Islands
        {
            readonly int[] parent;
            public Islands(int count) { parent = new int[count]; for (int i=0;i<count;i++) parent[i]=i; }
            public int Root(int i) { while (i != parent[i]) { parent[i]=parent[parent[i]]; i=parent[i]; } return i; }
            public void Join(int a,int b) { a=Root(a); b=Root(b); if(a!=b) parent[Math.Max(a,b)]=Math.Min(a,b); }
        }
        static Part Slice(Part p, List<int> triangles)
        {
            if (triangles.Count * 3 == p.tri.Length) return p;
            var map = new Dictionary<int,int>(); var vertices = new List<Sample>();
            var ix = new int[triangles.Count*3]; var faces = p.faceIds == null ? null : new int[triangles.Count];
            for(int i=0;i<triangles.Count;i++)
            {
                int t=triangles[i]; if(faces!=null) faces[i]=p.faceIds[t];
                for(int k=0;k<3;k++)
                {
                    int v=p.tri[t*3+k];
                    if (!map.TryGetValue(v,out int j)) { map.Add(v,j=vertices.Count); vertices.Add(p.v[v]); }
                    ix[i*3+k]=j;
                }
            }
            return new Part(vertices.ToArray(),ix,p.mat) { faceIds=faces };
        }
        public static Value Split(Value input, bool connectivity, SopNode n)
        {
            var output = new Value();
            foreach (var p in input.pieces)
            {
                void Emit(Part[] parts)
                {
                    var q=p.Place(Matrix4x4.identity,Color.white,true); q.source=p.source; q.parts=parts;
                    if(connectivity) q.classId=checked(n.classStart + output.pieces.Count * n.classStep);
                    output.pieces.Add(q);
                }
                foreach (var buffer in p.parts.GroupBy(part=>part.v))
                {
                    var islands = connectivity ? new Islands(buffer.Key.Length) : null;
                    if(connectivity) foreach(var part in buffer) for(int i=0;i<part.tri.Length;i+=3)
                    { islands.Join(part.tri[i],part.tri[i+1]); islands.Join(part.tri[i],part.tri[i+2]); }
                    var components=new SortedDictionary<int,List<Part>>();
                    foreach(var part in buffer)
                    {
                        var groups=new SortedDictionary<int,List<int>>();
                        for(int t=0;t<part.tri.Length/3;t++)
                        {
                            int key=connectivity ? islands.Root(part.tri[t*3]) : part.faceIds?[t] ?? t;
                            if(!groups.TryGetValue(key,out var list)) groups.Add(key,list=new List<int>());
                            list.Add(t);
                        }
                        foreach(var g in groups)
                        {
                            var sub=Slice(part,g.Value);
                            if(!connectivity) { Emit(new[]{sub}); continue; }
                            if(!components.TryGetValue(g.Key,out var parts)) components.Add(g.Key,parts=new List<Part>());
                            parts.Add(sub);
                        }
                    }
                    foreach(var parts in components.Values) Emit(parts.ToArray());
                }
            }
            return output;
        }
        public static Value Explode(Value input,float amount)
        {
            var bounds=new Bounds[input.pieces.Count]; Bounds? all=null;
            for(int i=0;i<bounds.Length;i++)
            {
                var p=input.pieces[i]; var m=p.source*p.frame; Bounds? b=null;
                foreach(var part in p.parts) foreach(int ix in part.tri)
                { var pos=m.MultiplyPoint3x4(part.v[ix].p); var box=b ?? new Bounds(pos,Vector3.zero); box.Encapsulate(pos); b=box; }
                if(!b.HasValue) continue;
                bounds[i]=b.Value; var total=all ?? b.Value; total.Encapsulate(b.Value); all=total;
            }
            var output=new Value(); if(!all.HasValue) return output;
            for(int i=0;i<bounds.Length;i++) output.pieces.Add(input.pieces[i].Place(Matrix4x4.Translate((bounds[i].center-all.Value.center)*amount),Color.white));
            return output;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEditor;
using PdgWorld.Editor;
using PdgWorld.Sop;
using Object=UnityEngine.Object;

namespace PdgWorld.Tests
{
    public class VoronoiTests
    {
        [Test] public void RasterUsesNearestSeedInWorldXZAndProducesRepeatableCellAndDistanceImages()
        {
            var n=new SopNode{grayManualBounds=true,grayOriginXZ=new Vector2(10,-8),graySizeXZ=new Vector2(4,4),grayResolution=16};
            var m=Matrix4x4.Translate(new Vector3(12,7,-6));
            var seeds=new List<Site>{new Site(new Sample(Vector3.left,Color.white),11),new Site(new Sample(Vector3.right,Color.white),77)};
            var a=WorldGrayTex.Voronoi(n,seeds,m);var left=new Vector3(11,0,-6);var right=new Vector3(13,-100,-6);
            Assert.AreNotEqual(a.Sample(left),a.Sample(right));Assert.AreEqual(a.Sample(left),a.Sample(new Vector3(10.1f,600,-4.1f))); Assert.AreEqual(0,a.Sample(Vector3.zero));
            seeds.Reverse();CollectionAssert.AreEqual(a.pixels,WorldGrayTex.Voronoi(n,seeds,m).pixels);
            n.grayMode=VoronoiGrayMode.NearestDistance;n.grayDistance=2;var d=WorldGrayTex.Voronoi(n,seeds,m);
            for(int z=0;z<16;z++)for(int x=0;x<16;x++){var p=new Vector3(10+(x+.5f)/4,0,-8+(z+.5f)/4);
                float dist=Mathf.Min(Vector2.Distance(new Vector2(p.x,p.z),new Vector2(11,-6)),Vector2.Distance(new Vector2(p.x,p.z),new Vector2(13,-6)));
                Assert.AreEqual(Mathf.Clamp01(dist/2),d.Sample(p),.0021f);}
            n.invert=true;var inv=WorldGrayTex.Voronoi(n,seeds,m);Assert.AreEqual(1-d.Sample(left),inv.Sample(left),.00001f);Assert.AreEqual(0,inv.Sample(Vector3.zero));
            seeds.Clear();Assert.True(WorldGrayTex.Voronoi(n,seeds,m).Black);
        }
        [TestCase(false)][TestCase(true)] public void BothScattersUseWorldGrayDensityWithOptionalMaskOrLegacyPorts(bool board)
        {
            var g=ScriptableObject.CreateInstance<SceneSopGraph>();var go=new GameObject("GrayTex host");var h=go.AddComponent<SceneSopHost>();h.graph=g;h.generateOnEnable=false;
            try {
                go.transform.position=new Vector3(10,3,-8);SopNode N(SopOp op,params SopNode[] inputs)=>g.Add(op,op.ToString(),Vector2.zero,inputs);
                var grid=N(SopOp.Primitive);grid.scale=new Vector3(8,1,8);var points=N(SopOp.ScatterSurface,grid);points.count=12;
                var vor=N(SopOp.Voronoi,points);vor.grayManualBounds=true;vor.grayOriginXZ=new Vector2(6,-12);vor.graySizeXZ=new Vector2(4,8);vor.grayResolution=32;
                var paint=N(SopOp.SetLayerBlackboard);paint.paint.SetRect(6,-12,14,-4,false);var b=N(SopOp.GlobalBlackboard,paint);b.board.mapTileCells=1;
                var b2=new BoardLayer();b.board.layers.Add(b2);var half=N(SopOp.SetLayerBlackboard);half.paint.SetRect(6,-12,14,-8,false);b.inputs=new[]{paint.id,half.id};BoardBake.Bake(g,b,h);
                var use=N(SopOp.GetBlackboard);var mask=N(SopOp.GetBlackboard);mask.read.layerId=b2.id;
                var target=N(board?SopOp.ScatterBlackboard:SopOp.ScatterSurface,board?use:grid);target.densityMode=true;target.density=30;
                var src=target.inputs[0];target.inputs=new[]{src};var full=new SopCook(g,h).Run(target.id).points;Assert.IsNotEmpty(full);
                target.inputs=new[]{src,null,vor.id};var cook=new SopCook(g,h);var selected=cook.Run(target.id).points;Assert.That(selected.Count,Is.InRange(1,full.Count-1));
                var field=cook.Run(vor.id).grayTex;Assert.True(selected.All(p=>field.Sample(go.transform.TransformPoint(p.v.p))>0));
                Assert.True(SopWireChoice.For(vor,-1).Any(c=>c.op==target.op && c.input==2));Assert.False(target.Accepts(1,Kind.GrayTex));Assert.False(target.Accepts(2,Kind.WorldMask));
                target.count=70;target.densityMode=false;target.inputs[1]=mask.id;var c2=new SopCook(g,h);var samples=c2.Run(target.id).points;Assert.AreEqual(70,samples.Count);
                Assert.True(samples.All(p=>{var w=go.transform.TransformPoint(p.v.p);return field.Sample(w)>0 && c2.Run(mask.id).mask.Contains(w)!=board;}));
                CollectionAssert.AreEqual(samples,new SopCook(g,h).Run(target.id).points);
                SceneSopPreview.Show(h,h.Inspect(vor.id));Assert.True(SceneSopPreview.IsSoloNode(h,vor.id));var tex=Resources.FindObjectsOfTypeAll<Texture2D>().Single(t=>t.name=="SOP GrayTex preview");Assert.AreEqual(32,tex.width);
                Assert.False(ShaderUtil.ShaderHasError(Shader.Find("Hidden/PDG/SopPreviewGray")));SceneSopPreview.Stop(h);Assert.False(tex);
                var box=N(SopOp.Primitive);box.shape=Shape.Box;var copies=N(SopOp.CopyToPoints,target,box);N(SopOp.SceneOutput,copies);
                for(int i=0;i<2;i++){h.Generate();Assert.True(h.Generated);Assert.AreEqual(70,h.last.results[copies.id].pieces.Count);
                    CollectionAssert.AreEqual(samples,h.last.results[target.id].points);Assert.NotNull(h.Generated.GetComponentInChildren<MeshFilter>().sharedMesh);}
                h.Clear();Assert.False(h.Generated);
                points.count=0;Assert.IsEmpty(new SopCook(g,h).Run(target.id).points);target.inputs=new[]{src,null,null};target.densityMode=true;CollectionAssert.AreEqual(full,new SopCook(g,h).Run(target.id).points);
            }finally{SceneSopPreview.Stop(h);Object.DestroyImmediate(go);Object.DestroyImmediate(g);}
        }
    }
}

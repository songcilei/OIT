using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using PdgWorld.Editor;
using PdgWorld.Sop;
using UnityEngine;
using Object=UnityEngine.Object;

namespace PdgWorld.Tests
{
    public class SopNodeErrorTests
    {
        SceneSopGraph g;SceneSopHost h;SceneSopWindow w;
        [SetUp] public void Setup(){g=ScriptableObject.CreateInstance<SceneSopGraph>();h=new GameObject("diagnostics host").AddComponent<SceneSopHost>();h.graph=g;
            w=ScriptableObject.CreateInstance<SceneSopWindow>();w.Bind(g,h);}
        [TearDown] public void Cleanup(){Object.DestroyImmediate(w);Object.DestroyImmediate(h.gameObject);Object.DestroyImmediate(g);}
        SopNode N(SopOp op,params SopNode[] input)=>g.Add(op,"Same name",Vector2.zero,input);
        string Error(SopNode n){var list=new List<CanvasNode>();w.Describe(list);return list.Single(x=>x.key==n).error;}
        [Test] public void RequiredWiresButNotOptionalPortsFlagImmediately()
        {
            var plane=N(SopOp.Primitive);var scatter=N(SopOp.ScatterSurface);var merge=N(SopOp.Merge);merge.merge=MergeMode.Points;
            var board=N(SopOp.GlobalBlackboard);Assert.IsNull(Error(board));Assert.NotNull(Error(scatter));Assert.NotNull(Error(merge));
            scatter.inputs[0]=plane.id;merge.inputs[5]=scatter.id;Assert.IsNull(Error(scatter));Assert.IsNull(Error(merge));
            scatter.inputs[1]=plane.id;StringAssert.Contains("Invalid input 2",Error(scatter));Assert.IsNull(Error(plane));
        }
        [Test] public void GenerateAndPreviewMarkOnlyFailedSourceAndClearAfterFix()
        {
            var good=N(SopOp.Primitive);var bad=N(SopOp.GetAsset);var tx=N(SopOp.Transform,bad);var output=N(SopOp.SceneOutput,tx);
            Assert.Throws<InvalidOperationException>(()=>h.Generate());Assert.NotNull(Error(bad));Assert.IsNull(Error(tx));Assert.IsNull(Error(output));
            h.Inspect(good.id);Assert.NotNull(Error(bad));Assert.Throws<InvalidOperationException>(()=>h.Inspect(tx.id));Assert.IsNull(Error(tx));
            var cube=GameObject.CreatePrimitive(PrimitiveType.Cube);try {bad.asset=cube;h.Generate();Assert.IsNull(Error(bad));Assert.True(h.Generated);}finally{Object.DestroyImmediate(cube);}
        }
        [Test] public void IndependentBakeErrorsSurviveAnUnrelatedBake()
        {
            var a=N(SopOp.TextureBlackboard);var b=N(SopOp.TextureBlackboard);var board=N(SopOp.GlobalBlackboard,a);
            board.board.layers.Add(new BoardLayer());board.inputs=new[]{a.id,b.id};var layers=board.board.layers;
            w.PublishBoard(board,null);Assert.NotNull(Error(a));Assert.IsNull(Error(board));
            w.PublishBoard(board,layers[1].id);Assert.NotNull(Error(b));Assert.NotNull(Error(a));
            var t=new Texture2D(1,1);try{a.image.texture=t;w.PublishBoard(board,layers[0].id);Assert.IsNull(Error(a));Assert.NotNull(Error(b));
                b.image.texture=t;w.PublishBoard(board,null);Assert.IsNull(Error(b));}finally{Object.DestroyImmediate(t);}
        }
        [Test] public void ErrorWithoutActiveOutputDoesNotBlameAnArbitraryNode()
        {var plane=N(SopOp.Primitive);Assert.Throws<InvalidOperationException>(()=>h.Generate());Assert.IsNull(Error(plane));}
    }
}

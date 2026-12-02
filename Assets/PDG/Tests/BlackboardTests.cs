using System;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using PdgWorld.Editor;
using PdgWorld.Sop;
using Object=UnityEngine.Object;

namespace PdgWorld.Tests
{
    public sealed class BlackboardTests
    {
        SceneSopGraph graph;
        [SetUp] public void SetUp()=>graph=ScriptableObject.CreateInstance<SceneSopGraph>();
        [TearDown] public void TearDown(){if(graph && !EditorUtility.IsPersistent(graph)) Object.DestroyImmediate(graph);}
        // These fixtures exercise live editing and legacy compatibility. Bake tests use the graph default.
        SopNode N(SopOp op,params SopNode[] src)
        {
            var n=graph.Add(op,op.ToString(),Vector2.zero,src);
            if(op==SopOp.GlobalBlackboard) n.board.updateMode=BoardUpdateMode.Live;
            return n;
        }
        WorldBoardMask Mask(SopNode n)=>new SopCook(graph).Run(n.id).mask;

        [Test] public void DebugSeparatesInputExtentsFromReferenceGridAndLimitsLineDensity()
        {
            var img=N(SopOp.TextureBlackboard);var paint=N(SopOp.SetLayerBlackboard);var board=N(SopOp.GlobalBlackboard);
            board.board.originXZ=new Vector2(20,-10);board.board.cellSize=2;
            var empty=new BoardDebugView(graph,board); Assert.False(empty.data.valid);Assert.AreEqual(8,empty.display.x1-empty.display.x0);
            board.board.layers.Add(new BoardLayer{name="Road",type=BoardLayerType.Dictionary});board.inputs=new[]{img.id,paint.id};
            img.image.firstCell=new Vector2Int(-10,0);img.image.cellCount=new Vector2Int(20,2);paint.paint.Set(new Vector2Int(-13,5),false);
            var d=new BoardDebugView(graph,board);Assert.AreEqual(-13,d.data.x0);Assert.AreEqual(10,d.data.x1);Assert.AreEqual(6,d.data.z1);
            Assert.AreEqual(2,d.layers.Count);StringAssert.Contains("Road [Dictionary]",d.caption); StringAssert.Contains("X [-6, 40)",d.caption);
            img.image.firstCell=img.image.cellCount=new Vector2Int(int.MaxValue,int.MaxValue);
            d=new BoardDebugView(graph,board);Assert.AreEqual(2L*int.MaxValue,d.data.x1); Assert.LessOrEqual((d.data.x1-d.data.x0)/d.data.Stride,64);
        }

        [UnityEngine.TestTools.UnityTest] public System.Collections.IEnumerator DebugToggleDrawsOnlyInSceneWithoutCooking()
        {
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null) Assert.Ignore("Needs editor graphics");
            var board=N(SopOp.GlobalBlackboard);board.board.originXZ=new Vector2(104,-72);
            var window=ScriptableObject.CreateInstance<SceneSopWindow>();var view=ScriptableObject.CreateInstance<SceneView>();
            var pixels=new Texture2D(128,128,TextureFormat.RGB24,false);int cyan=-1;
            void Read(SceneView current)
            {
                if(current!=view || Event.current.type!=EventType.Repaint || !RenderTexture.active) return;
                var rt=RenderTexture.active;pixels.ReadPixels(new Rect((rt.width-128)/2,(rt.height-128)/2,128,128),0,0);pixels.Apply();
                cyan=pixels.GetPixels32().Count(c=>c.g>70 && c.b>70 && c.r*1.35f<Math.Min(c.g,c.b));
            }
            System.Collections.IEnumerator Capture()
            {
                cyan=-1;double end=EditorApplication.timeSinceStartup+5;
                while(cyan<0 && EditorApplication.timeSinceStartup<end){view.Repaint();yield return null;}
                Assert.GreaterOrEqual(cyan,0);
            }
            try {
                window.Bind(graph);var cards=new System.Collections.Generic.List<CanvasNode>();window.Describe(cards);
                Assert.AreEqual("Debug",cards.Single().toggleLabel); Assert.False(cards.Single().toggleValue);
                view.position=new Rect(100,100,600,450);view.ShowUtility();view.drawGizmos=true;view.showGrid=false;
                view.LookAt(new Vector3(104,0,-72),Quaternion.Euler(90,0,0),4,true,true);SceneView.duringSceneGui+=Read;
                yield return Capture();int background=cyan;int revision=EditorUtility.GetDirtyCount(graph);
                window.ToggleNodeOption(0);Assert.AreEqual(revision,EditorUtility.GetDirtyCount(graph));yield return Capture();Assert.Greater(cyan,background+10);
                view.drawGizmos=false;yield return Capture();Assert.LessOrEqual(cyan,background+3);
                view.drawGizmos=true;window.ToggleNodeOption(0);yield return Capture();Assert.LessOrEqual(cyan,background+3);
            } finally {SceneView.duringSceneGui-=Read;view.Close();Object.DestroyImmediate(window);Object.DestroyImmediate(pixels);}
        }

        [Test] public void CreateMenuGroupsOnlyBlackboardNodesAndRetainsCreateActions()
        {
            var ops=new[]{SopOp.GlobalBlackboard,SopOp.TextureBlackboard,SopOp.SetLayerBlackboard,SopOp.SetLayerFromMeshBlackBoard,SopOp.GetBlackboard,SopOp.FilterPointsByBlackboard};
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            try {
                w.Bind(graph);
                var commands=new System.Collections.Generic.Dictionary<string,Action>();
                w.AddNodeCommands(Vector2.one,commands.Add);
                var prefix="Create SOP/Blackboard/";
                CollectionAssert.AreEquivalent(ops.Select(op=>prefix+op),commands.Keys.Where(s=>s.StartsWith(prefix,StringComparison.Ordinal)));
                foreach(var op in ops) { Assert.False(commands.ContainsKey("Create SOP/"+op)); commands[prefix+op](); }
                CollectionAssert.AreEqual(ops,graph.nodes.Select(n=>n.op));
                Assert.True(commands.ContainsKey("Create SOP/ScatterSurface"));
                var items=SopWireChoice.For(new SopNode{op=SopOp.ScatterSurface},-1);
                Assert.True(items.Any(c=>c.op==SopOp.FilterPointsByBlackboard));
                Assert.True(items.SkipWhile(c=>!ops.Contains(c.op)).All(c=>ops.Contains(c.op)));
            } finally {Object.DestroyImmediate(w);}
        }

        [Test] public void PaintedWorldCellsAreSparseHeightIndependentAndLayerReferencesSurviveRemoval()
        {
            var paint=N(SopOp.SetLayerBlackboard);var board=N(SopOp.GlobalBlackboard);var read=N(SopOp.GetBlackboard);
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            try {
                w.Bind(graph); w.ChangeLayer(board,-1); board.board.originXZ=new Vector2(10,20);board.board.cellSize=2;
                board.board.layers[1].name="Road";read.read.layerId=board.board.layers[1].id;
                board.inputs[1]=paint.id; paint.paint.Set(new Vector2Int(-1,0),false);
                var mask=Mask(read); Assert.True(mask.Contains(new Vector3(8,90,21)));Assert.True(mask.Contains(new Vector3(9,-20,20)));
                Assert.False(mask.Contains(new Vector3(10,0,20)));Assert.False(mask.Contains(new Vector3(8,0,22)));
                w.ChangeLayer(board,0);board.board.layers[0].name="Renamed";
                Assert.AreEqual(paint.id,board.inputs.Single());Assert.True(Mask(read).Contains(new Vector3(9,2,21)));
                paint.paint.Set(new Vector2Int(-1,0),true);Assert.False(Mask(read).Contains(new Vector3(9,2,21)));
                w.ChangeLayer(board,0);StringAssert.Contains("existing blackboard layer",Assert.Throws<InvalidOperationException>(()=>Mask(read)).Message);
            } finally {Object.DestroyImmediate(w);}
        }
        [TestCase(false)][TestCase(true)] public void MultiLayerWorldMaskUnionsIntersectsAndSubtracts(bool baked)
        {
            var area=N(SopOp.SetLayerBlackboard);var ways=N(SopOp.SetLayerBlackboard);var board=N(SopOp.GlobalBlackboard,area);
            var road=new BoardLayer{name="Ways",type=BoardLayerType.Dictionary};board.board.layers.Add(road);board.inputs=new[]{area.id,ways.id};
            area.paint.Set(Vector2Int.zero,false);area.paint.Set(Vector2Int.right,false);
            ways.paint.brushEntries.Add(new BoardEntry{key="cost",value=new BoardValue{number=8}});
            ways.paint.Set(Vector2Int.right,false);ways.paint.Set(Vector2Int.right*2,false);
            if(baked)BoardBake.Bake(graph,board);
            var get=N(SopOp.GetBlackboard);var r=get.read;
            var other=new BoardLayerRule{layerId=road.id,key="cost",query=BoardQuery.CompareNumber,comparison=PointComparison.Greater,threshold=5};r.additionalLayers.Add(other);
            bool[] Sample(){var mask=Mask(get);Assert.AreEqual(2,mask.LayerCount);Assert.AreSame(mask.Layer,mask.GetLayer(0));
                return Enumerable.Range(0,4).Select(i=>mask.Contains(Vector3.right*i)).ToArray();}
            CollectionAssert.AreEqual(new[]{true,true,true,false},Sample());r.match=BoardMatch.All;
            CollectionAssert.AreEqual(new[]{false,true,false,false},Sample());other.negateLayer=true;
            CollectionAssert.AreEqual(new[]{true,false,false,false},Sample());r.invert=true;
            CollectionAssert.AreEqual(new[]{false,true,true,true},Sample());
            var far=Vector3.right*25;Assert.True(Mask(get).MayOverlap(far,far,far));r.invert=false;r.match=BoardMatch.Any;
            Assert.True(Mask(get).MayOverlap(far,far,far));other.negateLayer=false;Assert.False(Mask(get).MayOverlap(far,far,far));
            var plane=N(SopOp.Primitive);plane.scale=new Vector3(8,1,8);var scatter=N(SopOp.ScatterSurface,plane,get);scatter.count=40;
            var pts=new SopCook(graph).Run(scatter.id).points;Assert.AreEqual(40,pts.Count);Assert.True(pts.Any(pt=>pt.v.p.x>=2));
            var raw=N(SopOp.ScatterSurface,plane);raw.count=600;var filter=N(SopOp.FilterPointsByBlackboard,raw,get);var cook=new SopCook(graph);
            var mask2=Mask(get);var expected=cook.Run(raw.id).points.Where(pt=>mask2.Contains(pt.v.p)).Select(pt=>pt.v.p).ToArray();Assert.IsNotEmpty(expected);
            CollectionAssert.AreEqual(expected,cook.Run(filter.id).points.Select(pt=>pt.v.p));
            if(baked){ways.paint.marks.Clear();Assert.True(Mask(get).Contains(Vector3.right*2));BoardBake.BakeLayer(graph,board,road.id);Assert.False(Mask(get).Contains(Vector3.right*2));}
            other.layerId="removed";Assert.Throws<InvalidOperationException>(()=>Mask(get));
        }
        [Test]public void MultiLayerQueriesSurviveUnityAssetReload()
        {
            string path=AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-multi-read.asset"),copy=AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-multi-read-copy.asset");
            try{
                var paint=N(SopOp.SetLayerBlackboard);var board=N(SopOp.GlobalBlackboard,paint);var read=N(SopOp.GetBlackboard);
                var def=new BoardLayer{type=BoardLayerType.Dictionary};board.board.layers.Add(def);board.inputs=new[]{paint.id,paint.id};
                paint.paint.brushEntries.Add(new BoardEntry{key="kind",value=new BoardValue{type=BoardValueType.Text,text="forest"}});paint.paint.Set(Vector2Int.zero,false);
                read.read.match=BoardMatch.All;read.read.additionalLayers.Add(new BoardLayerRule{layerId=def.id,key="kind",query=BoardQuery.TextEquals,text="forest"});
                AssetDatabase.CreateAsset(graph,path);AssetDatabase.SaveAssets();Assert.True(AssetDatabase.CopyAsset(path,copy));
                var loaded=AssetDatabase.LoadAssetAtPath<SceneSopGraph>(copy);var n=loaded.nodes.Single(t=>t.op==SopOp.GetBlackboard);
                var rule=n.read.additionalLayers.Single();Assert.AreEqual(def.id,rule.layerId);Assert.AreEqual(BoardMatch.All,n.read.match);
                Assert.True(new SopCook(loaded).Run(n.id).mask.Contains(Vector3.zero));rule.text="road";Assert.False(new SopCook(loaded).Run(n.id).mask.Contains(Vector3.zero));
            }finally{AssetDatabase.DeleteAsset(copy);AssetDatabase.DeleteAsset(path);}
        }
        [Test] public void DictionaryValuesPersistAndSupportTypedPredicates()
        {
            string path=AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-board-test.asset"),copy=AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-board-copy.asset");
            try{
                var paint=N(SopOp.SetLayerBlackboard); var board=N(SopOp.GlobalBlackboard,paint); board.board.layers[0].type=BoardLayerType.Dictionary;
                var get=N(SopOp.GetBlackboard); paint.paint.brushEntries.Add(new BoardEntry{key="cost",value=new BoardValue{number=4}});
                paint.paint.brushEntries.Add(new BoardEntry{key="road",value=new BoardValue{type=BoardValueType.Bool,flag=true}});
                paint.paint.brushEntries.Add(new BoardEntry{key="biome",value=new BoardValue{type=BoardValueType.Text,text="forest"}});
                paint.paint.Set(Vector2Int.zero,false);paint.paint.brushEntries.Clear();AssetDatabase.CreateAsset(graph,path);AssetDatabase.SaveAssets();
                Assert.True(AssetDatabase.CopyAsset(path,copy));var loaded=AssetDatabase.LoadAssetAtPath<SceneSopGraph>(copy);var q=loaded.nodes.Last().read;
                bool Hit()=>new SopCook(loaded).Run(get.id).mask.Contains(Vector3.zero);
                q.key="road";q.query=BoardQuery.BoolIsTrue;Assert.True(Hit());q.key="biome";Assert.False(Hit());q.query=BoardQuery.TextEquals;q.text="forest";Assert.True(Hit());
                q.key="cost";q.query=BoardQuery.CompareNumber;q.threshold=3;Assert.True(Hit());q.threshold=4;Assert.False(Hit());
                q.key="missing";q.query=BoardQuery.HasKey;Assert.False(Hit());q.invert=true;Assert.True(Hit());
            }finally{AssetDatabase.DeleteAsset(copy);AssetDatabase.DeleteAsset(path);}
        }
        [Test] public void TextureChannelsMapFromLowerLeftWithinWorldExtentOnly()
        {
            var src=N(SopOp.TextureBlackboard);var board=N(SopOp.GlobalBlackboard,src);var get=N(SopOp.GetBlackboard);
            var tex=new Texture2D(2,2,TextureFormat.RGBA32,false,true);
            try {
                tex.SetPixels(new[]{Color.black,new Color(0,.75f,0,.3f),Color.blue,Color.red});tex.Apply();
                src.image.texture=tex;src.image.firstCell=new Vector2Int(-2,-4);src.image.cellCount=new Vector2Int(4,4);src.image.channel=BoardChannel.G;
                var m=Mask(get);Assert.True(m.Contains(new Vector3(0,50,-3)));Assert.False(m.Contains(new Vector3(-1,0,-3)));Assert.False(m.Contains(new Vector3(0,0,-2)));
                Assert.False(m.Contains(new Vector3(2,0,-3)));board.board.layers[0].type=BoardLayerType.Dictionary;src.image.keyA="weight";
                get.read.key="weight";get.read.query=BoardQuery.CompareNumber;get.read.threshold=.2f; m=Mask(get);
                Assert.True(m.Layer.TryRead(new Vector3(0,0,-3),"weight",out var value));Assert.AreEqual(.3f,value.number,.005f);Assert.False(m.Contains(Vector3.zero));
                tex.Apply(false,true);StringAssert.Contains("readable",Assert.Throws<InvalidOperationException>(()=>Mask(get)).Message);
            }finally{Object.DestroyImmediate(tex);}
        }
        [Test] public void ShippedBoardExampleGeneratesRepeatsAndClears()
        {
            var demo=AssetDatabase.LoadAssetAtPath<SceneSopGraph>("Assets/PDG/Samples/BlackboardScatter.asset"); Assert.NotNull(demo);
            var go=new GameObject("Board demo");
            try {
                var host=go.AddComponent<SceneSopHost>();host.graph=demo;
                var scatter=demo.nodes.Single(n=>n.op==SopOp.ScatterSurface);var filter=demo.nodes.Single(n=>n.op==SopOp.FilterPointsByBlackboard);
                host.Generate();Assert.AreEqual(160,host.last.results[scatter.id].points.Count);var positions=host.last.results[filter.id].points.Select(p=>p.v.p).ToArray();
                Assert.That(positions.Length,Is.InRange(1,159));Assert.NotNull(host.Generated.GetComponentInChildren<MeshFilter>().sharedMesh);
                UnityEngine.Debug.Log($"BlackboardScatter: 160 candidates, {positions.Length} matching boxes");
                host.Generate();CollectionAssert.AreEqual(positions,host.last.results[filter.id].points.Select(p=>p.v.p));host.Clear();Assert.False(host.Generated);
            } finally {Object.DestroyImmediate(go);}
        }
        [Test] public void LegacyScatterGetsAnOptionalSocketAndOnlyCompatibleSourcesCanConnect()
        {
            var plane=N(SopOp.Primitive);var scatter=N(SopOp.ScatterSurface,plane);scatter.inputs=new[]{plane.id};
            var board=N(SopOp.GlobalBlackboard);var get=N(SopOp.GetBlackboard);var source=N(SopOp.TextureBlackboard);
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            try {
                w.Bind(graph);var cards=new System.Collections.Generic.List<CanvasNode>();w.Describe(cards);Assert.AreEqual(2,cards[1].inputs.Length);
                Assert.False(w.Accepts(1,1,4));Assert.True(w.Accepts(1,1,3));Assert.True(w.Accepts(2,0,4));Assert.False(w.Accepts(2,0,3));
                w.SetInput(1,1,3);CollectionAssert.AreEqual(new[]{plane.id,get.id},scatter.inputs);
                Assert.IsEmpty(new SopCook(graph).Run(scatter.id).points);get.read.invert=true;Assert.AreEqual(scatter.count,new SopCook(graph).Run(scatter.id).points.Count);
                w.SetInput(1,1,-1);Assert.AreEqual(scatter.count,new SopCook(graph).Run(scatter.id).points.Count);
            } finally {Object.DestroyImmediate(w);}
        }
        [Test] public void WorldMaskFeedsFixedCountDensityAndPointFilteringOnMovedHost()
        {
            var go=new GameObject("blackboard host");
            try {
                var host=go.AddComponent<SceneSopHost>();host.graph=graph;go.transform.position=new Vector3(20,9,-10);
                var marks=N(SopOp.SetLayerBlackboard);var board=N(SopOp.GlobalBlackboard,marks);var read=N(SopOp.GetBlackboard);
                board.board.originXZ=new Vector2(20,-10);board.board.cellSize=10;marks.paint.Set(Vector2Int.zero,false);
                var plane=N(SopOp.Primitive);plane.scale=new Vector3(10,1,10);var scatter=N(SopOp.ScatterSurface,plane,read);scatter.count=32;
                var v=new SopCook(graph,host).Run(scatter.id);Assert.AreEqual(32,v.points.Count);Assert.True(v.points.All(p=>p.v.p.x>=0 && p.v.p.z>=0));
                var all=N(SopOp.ScatterSurface,plane);all.densityMode=true;all.density=5;
                var filter=N(SopOp.FilterPointsByBlackboard,all,read);scatter.densityMode=true;scatter.density=5;
                var cook=new SopCook(graph,host);var expected=cook.Run(filter.id).points;Assert.That(expected.Count,Is.InRange(60,190));
                CollectionAssert.AreEqual(expected.Select(p=>p.v.p),cook.Run(scatter.id).points.Select(p=>p.v.p));
                var box=N(SopOp.Primitive);box.shape=Shape.Box;var copies=N(SopOp.CopyToPoints,scatter,box);N(SopOp.SceneOutput,copies);
                host.Generate();Assert.True(host.Generated);marks.paint.marks.Clear();scatter.densityMode=false;
                var empty=new SopCook(graph,host).Run(scatter.id);Assert.IsEmpty(empty.points);Assert.NotNull(empty.notice);
                marks.paint.Set(new Vector2Int(-1,-1),false);host.Generate();Assert.True(host.last.results[scatter.id].points.All(p=>p.v.p.x<0 && p.v.p.z<0));host.Clear();Assert.False(host.Generated);
            } finally {Object.DestroyImmediate(go);}
        }
    }
}

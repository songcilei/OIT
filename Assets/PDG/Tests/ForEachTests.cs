using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using PdgWorld.Sop;
using PdgWorld.Editor;
using Object=UnityEngine.Object;

namespace PdgWorld.Tests
{
    public sealed class ForEachTests
    {
        SceneSopGraph g;
        [SetUp] public void Setup() => g=Object.Instantiate(AssetDatabase.LoadAssetAtPath<SceneSopGraph>(ForEachExample.GraphPath));
        [TearDown] public void Cleanup() => Object.DestroyImmediate(g);
        SopNode N(SopOp op)=>g.nodes.Single(n=>n.op==op);
        static Vector3 Center(Piece p)
        {
            var vs=p.Realize().SelectMany(x=>x.v).ToArray(); return vs.Aggregate(Vector3.zero,(s,v)=>s+v.p)/vs.Length;
        }
        [Test] public void HipFrameOneMatchesAllSixCentersAndUsesSharedGeometry()
        {
            var cook=new SopCook(g); var output=cook.Run(); var classes=cook.Run(N(SopOp.Connectivity).id);
            Vector3[] expected={new Vector3(0,0,1),new Vector3(1,0,-1),new Vector3(2,1,0),new Vector3(3,-1,0),new Vector3(5,0,0),new Vector3(4,0,0)};
            Assert.AreEqual(6,output.pieces.Count);
            Assert.AreEqual(24,output.Parts().Sum(p=>p.v.Length)); Assert.AreEqual(12,output.Parts().Sum(p=>p.tri.Length/3));
            for(int i=0;i<6;i++)
            {
                Assert.AreEqual(expected[i],Center(output.pieces[i])); Assert.AreEqual(i,output.pieces[i].classId);
                Assert.AreSame(classes.pieces[i].parts,output.pieces[i].parts);
            }
        }
        [Test] public void SparseClassValueIterationCountAndGroupedPassesAreDistinct()
        {
            var classes=N(SopOp.Connectivity);classes.classStart=10;classes.classStep=20;
            var begin=N(SopOp.ForEachBegin);var end=N(SopOp.ForEachEnd);var tx=N(SopOp.Transform);
            var merge=g.Add(SopOp.Merge,"duplicate upstream",Vector2.zero,classes,classes);begin.inputs[0]=merge.id;
            tx.counterWires=Array.Empty<CounterWire>(); // Exercise legacy Translate Binding, independently of the new sample wire.
            foreach(var bind in new[]{LoopParameter.Value,LoopParameter.Iteration,LoopParameter.Count})
            {
                tx.translateBinding=bind;var cook=new SopCook(g);var single=cook.PreviewIteration(end.id,2);
                Assert.AreEqual(2,single.pieces.Count);Assert.AreEqual(50,single.pieces[0].classId);
                Assert.AreEqual(new Vector3(bind==LoopParameter.Value?50:bind==LoopParameter.Iteration?2:6,1,0),Center(single.pieces[0]));
                Assert.AreEqual(12,cook.Run().pieces.Count); Assert.False(cook.results.ContainsKey(tx.id));
                Assert.Throws<ArgumentOutOfRangeException>(()=>cook.PreviewIteration(end.id,6));
            }
            classes.classStep=0;Assert.AreEqual(12,new SopCook(g).PreviewIteration(end.id,0).pieces.Count);
            begin.loopMode=LoopMode.Piece;Assert.AreEqual(1,new SopCook(g).PreviewIteration(end.id,11).pieces.Count);
        }
        [Test] public void LoopPairMenuWiresAndDeletesTogetherAndStillRejectsBadBodies()
        {
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            try
            {
                w.Bind(g);var menu=new Dictionary<string,Action>();w.AddNodeCommands(Vector2.one,menu.Add);int before=g.nodes.Count;
                menu["Create SOP/Loop/For Each Piece"]();var end=g.nodes.Last();var begin=g.nodes[before];
                Assert.AreEqual(begin.id,end.inputs[0]);Assert.AreEqual(begin.id,end.beginId);
                begin.inputs[0]=N(SopOp.Primitive).id;Assert.AreEqual(1,new SopCook(g).Run(end.id).pieces.Count);
                end.inputs[0]=begin.inputs[0];Assert.That(Assert.Throws<InvalidOperationException>(()=>new SopCook(g).Run(end.id)).Message,Does.Contain("paired Begin"));
                end.inputs[0]=end.id;Assert.That(Assert.Throws<InvalidOperationException>(()=>new SopCook(g).Run(end.id)).Message,Does.Contain("Cycle"));
                w.DeleteNodes(new[]{before});Assert.AreEqual(before,g.nodes.Count);
                N(SopOp.ForEachBegin).inputs[0]=N(SopOp.Primitive).id;
                Assert.That(Assert.Throws<InvalidOperationException>(()=>new SopCook(g).Run()).Message,Does.Contain("Missing integer class"));
            }finally{Object.DestroyImmediate(w);}
        }
        [Test] public void ConnectedBoxIsOneIslandWithoutFaceSplitAndDisconnectedTrianglesStaySeparate()
        {
            var classes=N(SopOp.Connectivity);classes.inputs[0]=N(SopOp.Primitive).id;
            Assert.AreEqual(1,new SopCook(g).Run().pieces.Count);
            var mesh=new Mesh();
            try
            {
                mesh.vertices=new[]{Vector3.zero,Vector3.right,Vector3.up,Vector3.zero,Vector3.right,Vector3.up};mesh.triangles=new[]{0,1,2,3,4,5};
                var src=g.Add(SopOp.GetAsset,"mesh",Vector2.zero);src.asset=mesh;classes.inputs[0]=src.id;
                Assert.AreEqual(2,new SopCook(g).Run().pieces.Count);
                var split=N(SopOp.SplitFaces);split.inputs[0]=src.id;Assert.AreEqual(2,new SopCook(g).Run(split.id).pieces.Count);
            }finally{Object.DestroyImmediate(mesh);}
        }
        [Test] public void CounterFanoutSharesScopeButNeverMutatesAuthoringData()
        {
            var b=N(SopOp.ForEachBegin);var e=N(SopOp.ForEachEnd);var tx=N(SopOp.Transform);
            var scatter=g.Add(SopOp.ScatterSurface,"scatter",Vector2.zero,b);
            var copy=g.Add(SopOp.CopyToPoints,"copy",Vector2.zero,scatter,tx);e.inputs[0]=copy.id;
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            try {
                w.Bind(g);int bi=g.nodes.IndexOf(b), si=g.nodes.IndexOf(scatter), ti=g.nodes.IndexOf(tx);
                Assert.False(w.AcceptsWire(si,0,bi,-3));Assert.False(w.AcceptsWire(si,scatter.Ports,bi,-1));
                w.ConnectWire(si,scatter.Ports,bi,-4); // Count drives quantity; iteration and value drive independent consumers.
                w.ConnectWire(si,scatter.Ports+1,bi,-5);w.ConnectWire(ti,tx.Ports,bi,-3);
                var cards=new List<CanvasNode>();w.Describe(cards);var regions=new List<CanvasRegion>();w.Regions(cards,regions);
                CollectionAssert.AreEquivalent(new[]{bi,si,ti,g.nodes.IndexOf(copy),g.nodes.IndexOf(e)},regions.Single().members);
                var cook=new SopCook(g);Assert.AreEqual(36,cook.Run().pieces.Count); Assert.AreEqual(10,scatter.count); Assert.AreEqual(0,scatter.seed);
                w.ConnectWire(si,scatter.Ports,bi,-3);Assert.AreEqual(15,new SopCook(g).Run().pieces.Count);
                Assert.AreEqual(2,scatter.counterWires.Length);w.SetInput(si,scatter.Ports,-1);Assert.AreEqual(60,new SopCook(g).Run().pieces.Count);
                w.DisconnectNode(bi,true);Assert.IsEmpty(scatter.counterWires);Assert.IsEmpty(tx.counterWires);
            }finally{Object.DestroyImmediate(w);}
        }
        [Test] public void MetadataOnlyBranchIsLocalAndAnotherBeginIsRejected()
        {
            var begin=N(SopOp.ForEachBegin);var end=N(SopOp.ForEachEnd);var tx=N(SopOp.Transform);
            tx.inputs[0]=N(SopOp.Primitive).id; // No geometry from Begin; only its metadata enters the body.
            N(SopOp.Connectivity).classStart=12;tx.counterWires[0].output=LoopParameter.Value;
            Assert.AreEqual(14,Center(new SopCook(g).PreviewIteration(end.id,2).pieces.Single()).x);
            var b2=g.AddLoop(Vector2.one,out _);tx.counterWires[0].beginId=b2.id;
            Assert.That(Assert.Throws<InvalidOperationException>(()=>new SopCook(g).Run()).Message,Does.Contain("another loop"));
        }
        [Test] public void CounterOnlyBodyStillWatchesLiveBeginGeometry()
        {
            var go=new GameObject("Counter watch QA");var src=GameObject.CreatePrimitive(PrimitiveType.Cube);
            try {
                var host=go.AddComponent<SceneSopHost>();host.graph=g;host.Clear();
                var geo=g.Add(SopOp.GetGeo,"live",Vector2.zero);geo.liveWorldMesh=true;host.Bind(geo.id,src);
                var b=N(SopOp.ForEachBegin);b.inputs[0]=geo.id;b.loopMode=LoopMode.Piece;
                N(SopOp.Transform).inputs[0]=N(SopOp.Primitive).id;host.Generate();var old=host.Generated;
                src.transform.position+=Vector3.up;double now=Time.realtimeSinceStartupAsDouble+1;
                host.PollLiveSources(now,false);Assert.AreSame(old,host.Generated);host.PollLiveSources(now+1,false);
                Assert.IsFalse(old);Assert.IsTrue(host.Generated);host.Clear();
            }finally{Object.DestroyImmediate(go);Object.DestroyImmediate(src);}
        }
        [Test] public void DebugChangesDownstreamAndPreviewDoesNotOverridePublishedIndex()
        {
            var h=new GameObject("Counter debug QA").AddComponent<SceneSopHost>();
            try {
                h.graph=g;var e=N(SopOp.ForEachEnd);e.debugMode=true;e.debugIteration=4;h.Generate();
                Assert.AreEqual(new Vector3(5,0,0),Center(h.last.results[g.output].pieces.Single()));var old=h.Generated;
                Assert.AreEqual(4,old.GetComponentInChildren<MeshFilter>().sharedMesh.vertexCount);
                Assert.AreEqual(2,h.InspectIteration(e.id,2).pieces.Single().classId); Assert.AreSame(old,h.Generated);
                e.debugIteration=42;Assert.Throws<InvalidOperationException>(()=>h.Generate());Assert.AreSame(old,h.Generated);
                e.debugMode=false;h.Generate();Assert.AreEqual(6,h.last.results[g.output].pieces.Count);h.Clear();
            }finally{Object.DestroyImmediate(h.gameObject);}
        }
        [UnityEngine.TestTools.UnityTest] public System.Collections.IEnumerator DragBeginCounterAndMoveRegionHeader()
        {
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)Assert.Ignore("Needs GUI");
            var w=ScriptableObject.CreateInstance<SceneSopWindow>(); var b=N(SopOp.ForEachBegin);var tx=N(SopOp.Transform);var e=N(SopOp.ForEachEnd);
            try {
                w.Bind(g);w.position=new Rect(90,90,1120,660);w.ShowUtility();w.Focus();w.Repaint();
                double until=EditorApplication.timeSinceStartup+5;while(w.CanvasCenter==Vector2.zero && EditorApplication.timeSinceStartup<until)yield return null;
                void Drag(Vector2 from, Vector2 to) {
                    var a=w.WindowPoint(from);var z=w.WindowPoint(to);
                    w.SendEvent(new Event{type=EventType.MouseDown,button=0,mousePosition=a});
                    w.SendEvent(new Event{type=EventType.MouseDrag,button=0,mousePosition=z,delta=z-a});
                    w.SendEvent(new Event{type=EventType.MouseUp,button=0,mousePosition=z});
                }
                Drag(b.position+new Vector2(156,72),tx.position+new Vector2(6,73));
                Assert.AreEqual(LoopParameter.Count,tx.counterWires.Single().output);
                var before=b.position;var tail=e.position;var elsewhere=N(SopOp.SceneOutput).position;
                var from=b.position+new Vector2(21,-23);var delta=new Vector2(18,34);Drag(from,from+delta);
                Assert.That((b.position-before-delta).magnitude,Is.LessThan(.05f));Assert.That((e.position-tail-delta).magnitude,Is.LessThan(.05f));
                Assert.AreEqual(3,w.SelectionCount);Assert.AreEqual(elsewhere,N(SopOp.SceneOutput).position);
            }finally{w.Close();}
        }
        [UnityEngine.TestTools.UnityTest] public System.Collections.IEnumerator ToolbarGroupDragsPersistsCopiesAndUndoes()
        {
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)Assert.Ignore("Needs GUI");
            var graph=ScriptableObject.CreateInstance<SceneSopGraph>();var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            string path=AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-group-layout-test.asset");
            try {
                var a=graph.Add(SopOp.Primitive,"box",new Vector2(40,60));
                var b=graph.Add(SopOp.Transform,"transform",new Vector2(260,60),a);
                var outPos=new Vector2(400,225);var output=graph.Add(SopOp.SceneOutput,"out",outPos,b);
                w.Bind(graph);w.position=new Rect(80,80,1200,700);w.ShowUtility();w.Focus();w.Repaint();
                double until=EditorApplication.timeSinceStartup+5;while(w.CreateGroupButton.width<1 && EditorApplication.timeSinceStartup<until)yield return null;
                void Mouse(EventType type,Vector2 window)=>w.SendEvent(new Event{type=type,button=0,mousePosition=window});
                void Drag(Vector2 start,Vector2 end){Mouse(EventType.MouseDown,w.WindowPoint(start));Mouse(EventType.MouseDrag,w.WindowPoint(end));Mouse(EventType.MouseUp,w.WindowPoint(end));}
                Drag(a.position-Vector2.one*7,b.position+new Vector2(150,60));Assert.AreEqual(2,w.SelectionCount);
                var button=w.CreateGroupButton.center;Undo.IncrementCurrentGroup();Mouse(EventType.MouseDown,button);Mouse(EventType.MouseUp,button);
                CollectionAssert.AreEqual(new[]{a.id,b.id},graph.groups.Single().members);
                Assert.AreEqual(b.id,output.inputs[0]);Assert.AreEqual(output.id,graph.output);
                Undo.FlushUndoRecordObjects();Undo.PerformUndo();Assert.IsEmpty(graph.groups);Undo.PerformRedo();Assert.AreEqual(1,graph.groups.Count);
                var start=graph.nodes[0].position;var delta=new Vector2(29,16);var header=start+new Vector2(15,-46);
                Undo.IncrementCurrentGroup();Drag(header,header+delta);Assert.That((graph.nodes[0].position-start-delta).magnitude,Is.LessThan(.05f));
                Assert.That((graph.nodes[1].position-new Vector2(260,60)-delta).magnitude,Is.LessThan(.05f));Assert.AreEqual(outPos,graph.nodes[2].position);
                var clip=w.CaptureNodes(new[]{0,1});w.PasteNodes(clip,Vector2.one);Assert.AreEqual(2,graph.groups.Count);
                CollectionAssert.AreEqual(new[]{graph.nodes[3].id,graph.nodes[4].id},graph.groups[1].members);
                w.DeleteNodes(new[]{3,4});Assert.AreEqual(1,graph.groups.Count);
                AssetDatabase.CreateAsset(Object.Instantiate(graph),path);AssetDatabase.SaveAssets();
                AssetDatabase.ImportAsset(path,ImportAssetOptions.ForceUpdate);
                var loaded=AssetDatabase.LoadAssetAtPath<SceneSopGraph>(path);CollectionAssert.AreEqual(graph.groups[0].members,loaded.groups.Single().members);
                Assert.AreEqual(1,new SopCook(loaded).Run().pieces.Count);
            } finally { w.Close();AssetDatabase.DeleteAsset(path);Object.DestroyImmediate(graph); }
        }
        [Test] public void ShippedSceneGeneratesPreviewsOneUpdatesAllAndClears()
        {
            var scene=EditorSceneManager.OpenScene(ForEachExample.ScenePath,OpenSceneMode.Additive);
            try
            {
                var host=scene.GetRootGameObjects().SelectMany(o=>o.GetComponents<SceneSopHost>()).Single(); host.Generate();
                var generated=host.Generated;var mesh=generated.GetComponentInChildren<MeshFilter>().sharedMesh;Assert.AreEqual(24,mesh.vertexCount);
                var single=host.InspectIteration(host.graph.nodes.Single(n=>n.op==SopOp.ForEachEnd).id,3);
                Assert.AreEqual(1,single.pieces.Count); Assert.AreEqual(new Vector3(3,-1,0),Center(single.pieces[0])); Assert.AreSame(generated,host.Generated);
                host.Generate(); Assert.IsFalse(generated); Assert.AreEqual(36,host.Generated.GetComponentInChildren<MeshFilter>().sharedMesh.triangles.Length);
                host.Clear();Assert.IsFalse(host.Generated);
            } finally {EditorSceneManager.CloseScene(scene,true);}
        }
    }
}

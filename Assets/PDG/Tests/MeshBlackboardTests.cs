using System;
using System.Linq;
using NUnit.Framework;
using PdgWorld.Editor;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace PdgWorld.Tests
{
    public class MeshBlackboardTests
    {
        SceneSopGraph graph; SceneSopHost host; GameObject root,child; Mesh mesh; SopNode source,board,read;
        SopNode N(SopOp op, params SopNode[] inputs)=>graph.Add(op,op.ToString(),Vector2.zero,inputs);
        [SetUp] public void Setup()
        {
            graph=ScriptableObject.CreateInstance<SceneSopGraph>();host=new GameObject("host").AddComponent<SceneSopHost>();host.graph=graph;
            source=N(SopOp.SetLayerFromMeshBlackBoard);board=N(SopOp.GlobalBlackboard,source);read=N(SopOp.GetBlackboard);
            root=new GameObject("parent");child=new GameObject("tri");child.transform.SetParent(root.transform,false);
            mesh=new Mesh{vertices=new[]{Vector3.zero,Vector3.right*4,Vector3.forward*4},triangles=new[]{0,1,2}};
            child.AddComponent<MeshFilter>().sharedMesh=mesh;host.Bind(source.id,root);
        }
        [TearDown] public void TearDown()
        { Object.DestroyImmediate(host.gameObject);if(root)Object.DestroyImmediate(root);Object.DestroyImmediate(mesh);if(graph&&!EditorUtility.IsPersistent(graph))Object.DestroyImmediate(graph); }
        WorldBoardMask Read()=>new SopCook(graph,host).Run(read.id).mask;
        [TestCase(BoardLayerType.Bool)][TestCase(BoardLayerType.Dictionary)]
        public void MeshSliverLightsExactlyTheSameWholeTileAsPainting(BoardLayerType type)
        {
            var grid=board.board;grid.mapTileCells=6;grid.cellSize=2.5f;grid.originXZ=new Vector2(19.25f,-11.75f);
            var def=grid.layers[0];def.type=type;read.read.key=source.meshLayer.dictionaryKey;read.read.query=BoardQuery.BoolIsTrue;
            // Tiny transformed triangle completely inside base cell (-2,3) of map tile [-6,0) × [0,6).
            child.transform.localScale=new Vector3(.05f,1,.04f);child.transform.localRotation=Quaternion.Euler(0,24,0);
            root.transform.position=grid.Lattice.Corner(-2,3)+new Vector3(.5f,17,.5f);
            var tile=SceneSopWindow.MapTile(new Vector2Int(-2,3),6);grid.updateMode=BoardUpdateMode.Live;
            for(int pass=0;pass<3;pass++){
                if(pass==1)BoardBake.BakeLayer(graph,board,def.id,host);if(pass==2)BoardBake.Bake(graph,board,host);
                var mask=Read();for(int z=-1;z<=6;z++)for(int x=-7;x<=0;x++)Assert.AreEqual(x>=tile.x0 && x<tile.x1 && z>=tile.z0 && z<tile.z1,mask.Contains(grid.Lattice.Corner(x,z)+new Vector3(.1f,0,.1f)));
                if(pass==0)continue;var f=grid.snapshot.MeshFootprint(def.id);Assert.AreEqual(36,f.CellCount);Assert.AreEqual(1,f.RunCount);
                Assert.AreEqual(36,f.SampleCells(100).Distinct().Count());var debug=new BoardDebugView(graph,board);Assert.AreEqual(6,debug.mapStep);
                var rect=debug.fills.Single().rect;Assert.AreEqual((tile.x0,tile.z0,tile.x1,tile.z1),(rect.x0,rect.z0,rect.x1,rect.z1));
            }
            grid.mapTileCells=2;Assert.Throws<InvalidOperationException>(()=>BoardBake.BakeLayer(graph,board,def.id,host));Assert.AreEqual(6,new BoardDebugView(graph,board).mapStep);
            BoardBake.Bake(graph,board,host);Assert.AreEqual(4,grid.snapshot.MeshFootprint(def.id).CellCount);
        }
        [Test] public void TriangleRowsNotAabbOrVertexStampAndIgnoreY()
        {
            board.board.originXZ=new Vector2(5,-7);board.board.cellSize=2;
            root.transform.position=new Vector3(1,13,-9); child.transform.localScale=new Vector3(2,1,2);
            BoardBake.Bake(graph,board,host);var m=Read();var f=board.board.snapshot.MeshFootprint(read.read.layerId);
            Assert.AreEqual(10,f.CellCount);Assert.AreEqual(new Vector2Int(-2,-1),f.Min);Assert.AreEqual(new Vector2Int(1,2),f.Max);
            Assert.True(m.Contains(new Vector3(4,-100,-6)));Assert.False(m.Contains(new Vector3(8,0,-2)));Assert.False(m.Contains(new Vector3(9,0,-9)));
            StringAssert.Contains("baked 10 cells",new BoardDebugView(graph,board).caption);
        }
        [Test] public void LiveReprojectsAndIgnoresGeneratedOutputAndOptionalInactive()
        {
            board.board.updateMode=BoardUpdateMode.Live; var first=Read();Assert.True(first.Contains(Vector3.zero));
            root.transform.position=Vector3.right*20;Assert.False(Read().Contains(Vector3.zero));Assert.True(first.Contains(Vector3.zero));
            root.transform.rotation=Quaternion.Euler(0,90,0);var hit=new Vector3(20.5f,0,-.5f);Assert.True(Read().Contains(hit));
            child.SetActive(false);source.meshLayer.includeInactive=false;Assert.False(Read().Contains(hit));
            source.meshLayer.includeInactive=true;Assert.True(Read().Contains(hit));root.AddComponent<SceneSopOutputMarker>();Assert.False(Read().Contains(hit));
        }
        [Test] public void DictionarySnapshotSurvivesBindingLossAndAssetRoundtrip()
        {
            var layer=board.board.layers[0];layer.type=BoardLayerType.Dictionary;source.meshLayer.dictionaryKey="road";
            read.read.key="road";read.read.query=BoardQuery.BoolIsTrue;BoardBake.BakeLayer(graph,board,layer.id,host);
            var prior=board.board.snapshot;host.Bind(source.id,null);Assert.Throws<InvalidOperationException>(()=>BoardBake.Bake(graph,board,host));Assert.AreSame(prior,board.board.snapshot);
            string path=AssetDatabase.GenerateUniqueAssetPath("Assets/MeshBoard-test.asset"), copy=AssetDatabase.GenerateUniqueAssetPath("Assets/MeshBoard-copy.asset");
            try {
                AssetDatabase.CreateAsset(graph,path);AssetDatabase.SaveAssets();Assert.True(AssetDatabase.CopyAsset(path,copy));
                var saved=AssetDatabase.LoadAssetAtPath<SceneSopGraph>(copy);var m=new SopCook(saved).Run(read.id).mask;
                Assert.True(m.Contains(Vector3.one));Assert.False(m.Contains(Vector3.one*12));Assert.False(m.Layer.TryRead(Vector3.one,"occupied",out _));
            } finally {AssetDatabase.DeleteAsset(copy);AssetDatabase.DeleteAsset(path);}
        }
        [Test] public void MultipleSubmeshesAndSeparatedTinyIslandsUnionWithoutBridging()
        {
            mesh.vertices=new[]{Vector3.zero,new Vector3(.1f,0,0),new Vector3(0,0,.1f),Vector3.right*10,new Vector3(10.01f,0,0),new Vector3(10,0,.01f)};
            mesh.subMeshCount=2;mesh.SetTriangles(new[]{0,1,2},0);mesh.SetTriangles(new[]{3,4,5},1);
            root.AddComponent<MeshFilter>().sharedMesh=mesh;BoardBake.Bake(graph,board,host);
            Assert.AreEqual(2,board.board.snapshot.MeshFootprint(read.read.layerId).CellCount);Assert.False(Read().Contains(Vector3.right*5));Assert.True(Read().Contains(Vector3.right*10));
        }
        [Test] public void DebugCoversEveryPublishedCellEvenAfterRewiringOrEditingGrid()
        {
            child.transform.localScale=Vector3.one*8;
            var second=new GameObject("second");second.transform.SetParent(root.transform,false);
            second.transform.localPosition=Vector3.forward*48;second.AddComponent<MeshFilter>().sharedMesh=mesh;
            BoardBake.Bake(graph,board,host);var mask=Read();
            board.inputs[0]=null;board.board.cellSize=100;board.board.originXZ=new Vector2(1000,-500);
            var debug=new BoardDebugView(graph,board);StringAssert.Contains("authored grid changed",debug.caption);
            long cells=0;
            for(int z=-1;z<=53;z++) for(int x=-1;x<=33;x++) {
                int painted=debug.fills.Count(f=>x>=f.rect.x0 && x<f.rect.x1 && z>=f.rect.z0 && z<f.rect.z1);
                Assert.AreEqual(mask.Contains(new Vector3(x+.5f,0,z+.5f))?1:0,painted,$"cell {x},{z}");cells+=painted;
            }
            Assert.AreEqual(538,cells); // 528 on first triangle plus 10 on separate island
        }
        [Test] public void BakedMaskDrivesScatterGenerateUpdateAndClear()
        {
            BoardBake.Bake(graph,board,host);root.transform.position=Vector3.right*100;
            var plane=N(SopOp.Primitive);plane.shape=Shape.Grid;plane.scale=Vector3.one*8;
            var scatter=N(SopOp.ScatterSurface,plane,read);scatter.count=30;var box=N(SopOp.Primitive);box.shape=Shape.Box;
            var copy=N(SopOp.CopyToPoints,scatter,box);N(SopOp.SceneOutput,copy);
            host.Generate();var points=host.last.results[scatter.id].points.Select(p=>p.v.p).ToArray();Assert.AreEqual(30,points.Length);Assert.True(points.All(Read().Contains));
            Assert.NotNull(host.Generated.GetComponentInChildren<MeshFilter>().sharedMesh);host.Generate();CollectionAssert.AreEqual(points,host.last.results[scatter.id].points.Select(p=>p.v.p));host.Clear();Assert.IsNull(host.Generated);
        }
    }
}

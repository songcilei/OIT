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
        [Test] public void ScatterBlackboardUsesLargePublishedMeshTilesWithoutExpandingBaseCells()
        {
            var scatter=N(SopOp.ScatterBlackboard,read);scatter.count=240;board.board.mapTileCells=2048;
            root.transform.position=new Vector3(-100,0,-100);BoardBake.Bake(graph,board,host);
            Assert.AreEqual(2048L*2048,board.board.snapshot.MeshFootprint(read.read.layerId).CellCount);
            host.Bind(source.id,null);var mask=Read();
            foreach(BoardScatterMode mode in Enum.GetValues(typeof(BoardScatterMode))){scatter.boardScatterMode=mode;
                var pts=new SopCook(graph,host).Run(scatter.id).points;Assert.AreEqual(scatter.count,pts.Count);
                var tiles=pts.Select(p=>new Vector2Int(Mathf.FloorToInt(p.v.p.x/2048),Mathf.FloorToInt(p.v.p.z/2048))).Distinct().ToArray();
                Assert.AreEqual(mode==BoardScatterMode.OuterBand?4:1,tiles.Length);
                foreach(var pt in pts)Assert.AreEqual(mode!=BoardScatterMode.OuterBand,mask.Contains(pt.v.p));
                foreach(var tile in tiles)Assert.AreEqual(mode==BoardScatterMode.OuterBand?1:0,Math.Abs(tile.x+1)+Math.Abs(tile.y+1));
            }
        }
        [TestCase(BoardLayerType.Bool)][TestCase(BoardLayerType.Dictionary)]
        public void WiredGeometryProjectsLikeHierarchyAndBakesIndependently(BoardLayerType type)
        {
            var grid=board.board;grid.cellSize=.5f;grid.mapTileCells=2;grid.originXZ=new Vector2(-7.5f,3.25f);
            host.transform.SetPositionAndRotation(new Vector3(12,8,-5),Quaternion.Euler(0,90,0));host.transform.localScale=new Vector3(2,1,3);
            root.transform.SetParent(host.transform,false);root.transform.localPosition=new Vector3(1.125f,7,-2.375f);
            var asset=N(SopOp.GetAsset);asset.asset=mesh;var move=N(SopOp.Transform,asset);move.translate=root.transform.localPosition;
            var projection=N(SopOp.SetLayerFromGeometryBlackboard,move);projection.meshLayer.dictionaryKey="occupied";
            Assert.AreEqual(1,projection.Ports);Assert.True(projection.Accepts(0,Kind.Geometry));Assert.False(projection.Accepts(0,Kind.Points));Assert.True(board.Accepts(0,projection.Output));
            grid.layers[0].type=type;read.read.key="occupied";read.read.query=BoardQuery.BoolIsTrue;
            grid.updateMode=BoardUpdateMode.Live;
            var reference=Read(); board.inputs[0]=projection.id;
            var live=Read(); BoardBake.BakeLayer(graph,board,grid.layers[0].id,host);var baked=Read();var foot=grid.snapshot.MeshFootprint(grid.layers[0].id);
            Assert.Greater(foot.CellCount,0);int inside=0,outside=0;
            for(int z=foot.Min.y-2;z<=foot.Max.y+2;z++)for(int x=foot.Min.x-2;x<=foot.Max.x+2;x++) {
                var point=grid.Lattice.Corner(x,z)+new Vector3(.25f,100,.25f);bool expected=reference.Contains(point);
                Assert.AreEqual(expected,live.Contains(point));Assert.AreEqual(expected,baked.Contains(point));if(expected)inside++;else outside++;
            }
            Assert.AreEqual(foot.CellCount,inside);Assert.Greater(outside,0);
            var debug=new BoardDebugView(graph,board);Assert.IsNotEmpty(debug.fills);
            var saved=grid.snapshot;projection.inputs[0]=null;Assert.Throws<InvalidOperationException>(()=>BoardBake.Bake(graph,board,host));Assert.AreSame(saved,grid.snapshot);
            Assert.AreSame(baked.Layer,Read().Layer,"Manual reads do not cook disconnected geometry");
            projection.inputs[0]=move.id;move.translate+=Vector3.right*50;BoardBake.Bake(graph,board,host);var shifted=grid.snapshot.MeshFootprint(grid.layers[0].id);Assert.AreNotEqual(foot.Min,shifted.Min);
            var scatter=N(SopOp.ScatterBlackboard,read);scatter.count=20;var cook=new SopCook(graph,host);var pts=cook.Run(scatter.id).points;Assert.AreEqual(20,pts.Count);Assert.True(pts.All(p=>cook.Run(read.id).mask.Contains(host.transform.TransformPoint(p.v.p))));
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

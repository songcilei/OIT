using System.Collections;
using System.Linq;
using NUnit.Framework;
using PdgWorld.Editor;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object=UnityEngine.Object;

namespace PdgWorld.Tests
{
    public class BoardPaintGridTests
    {
        SceneSopGraph graph;SceneSopWindow window;SopNode paint,board;
        SopNode N(SopOp op,params SopNode[] inputs)=>graph.Add(op,op.ToString(),Vector2.zero,inputs);
        [SetUp]public void Setup(){graph=ScriptableObject.CreateInstance<SceneSopGraph>();paint=N(SopOp.SetLayerBlackboard);board=N(SopOp.GlobalBlackboard,paint);
            window=ScriptableObject.CreateInstance<SceneSopWindow>();window.Bind(graph);window.SelectIndex(0);}
        [TearDown]public void Cleanup(){Object.DestroyImmediate(window);Object.DestroyImmediate(graph);}
        [Test]public void PaintNeedsSelectedReceivingBoardAndRealLayerSocket()
        {
            var other=N(SopOp.GlobalBlackboard); Assert.False(window.BeginBoardPaint(paint,other));Assert.IsNull(window.ActivePaintOwner());
            other.inputs[0]=paint.id;other.board.cellSize=7; Assert.True(window.BeginBoardPaint(paint,other));Assert.AreSame(other,window.ActivePaintOwner().Value.owner);
            other.inputs=new[]{"",paint.id}; Assert.IsNull(window.ActivePaintOwner()); // stray input past the layer list
            Assert.True(window.BeginBoardPaint(paint,board));board.board.cellSize=float.NaN;Assert.IsNull(window.ActivePaintOwner());
        }
        [Test]public void BrushTextureAndMeshReadSameFractionalNegativeWorldCellBeforeAndAfterBake()
        {
            var image=N(SopOp.TextureBlackboard);var meshNode=N(SopOp.SetLayerFromMeshBlackBoard);var read=N(SopOp.GetBlackboard);
            board.board.layers.Add(new BoardLayer());board.board.layers.Add(new BoardLayer());board.inputs=new[]{paint.id,image.id,meshNode.id};
            var grid=board.board;grid.originXZ=new Vector2(19.25f,-11.75f);grid.cellSize=2.5f;grid.updateMode=BoardUpdateMode.Live;
            var texture=new Texture2D(1,1);var root=new GameObject("source");var host=new GameObject("host").AddComponent<SceneSopHost>();var mesh=new Mesh();
            try {
                host.graph=graph;host.Bind(meshNode.id,root);var cell=new Vector2Int(-3,2);var corner=grid.Lattice.Corner(cell.x,cell.y);
                var hit=corner+new Vector3(.15f,0,.15f);Assert.True(SceneSopWindow.PickPaintCell(grid,new Ray(hit+Vector3.up*15,Vector3.down),out var picked));Assert.AreEqual(cell,picked);
                paint.paint.Set(picked,false);image.image.texture=texture;image.image.firstCell=cell;image.image.cellCount=Vector2Int.one;
                texture.SetPixel(0,0,Color.white);texture.Apply();mesh.vertices=new[]{Vector3.zero,Vector3.right*.5f,Vector3.forward*.5f};mesh.triangles=new[]{0,1,2};
                root.transform.position=hit;root.AddComponent<MeshFilter>().sharedMesh=mesh;
                for(int pass=0;pass<2;pass++){
                    if(pass==1)BoardBake.Bake(graph,board,host);
                    foreach(var l in grid.layers){read.read.layerId=l.id;var mask=new SopCook(graph,host).Run(read.id).mask;
                        Assert.True(mask.Contains(corner));Assert.True(mask.Contains(hit));Assert.False(mask.Contains(corner+Vector3.right*grid.cellSize));}
                }
                grid.originXZ+=Vector2.one*50;grid.cellSize=.5f;
                Assert.AreEqual(grid.Lattice.Corner(-3,2),new BoardDebugView(graph,board,true).lattice.Corner(-3,2));
                Assert.AreEqual(corner,new BoardDebugView(graph,board).lattice.Corner(-3,2));
            }finally{Object.DestroyImmediate(root);Object.DestroyImmediate(host.gameObject);Object.DestroyImmediate(mesh);Object.DestroyImmediate(texture);}
        }
        [Test]public void PublishedPaintFillsAllLitCellsIncludingBeyondOldOverlayLimit()
        {
            paint.paint.SetRect(-300,2,1,3,false);paint.paint.brushBool=false;paint.paint.Set(new Vector2Int(-8,2),false);
            for(int i=0;i<2;i++){
                if(i==1)BoardBake.BakeLayer(graph,board,board.board.layers[0].id);
                var runs=new BoardDebugView(graph,board,i==0).fills;Assert.AreEqual(2,runs.Count);
                Assert.AreEqual(-300,runs[0].rect.x0);Assert.AreEqual(-8,runs[0].rect.x1);
                Assert.AreEqual(-7,runs[1].rect.x0);Assert.AreEqual(1,runs[1].rect.x1);
            }
        }
        [UnityTest] public IEnumerator SceneClickAndEraseUseBoardGridWithoutEnablingDebug()
        {
            if(SystemInfo.graphicsDeviceType==UnityEngine.Rendering.GraphicsDeviceType.Null)Assert.Ignore("Requires SceneView");
            board.board.originXZ=new Vector2(105.25f,-60.5f);board.board.cellSize=2.5f;
            // The saved XinPP map spans ~350 base cells; its visible tiles are six by six.
            paint.paint.Set(new Vector2Int(-173,-173),false);paint.paint.Set(new Vector2Int(180,180),false);
            BoardBake.Bake(graph,board);Assert.AreEqual(6,new BoardDebugView(graph,board).display.Stride);
            var center=board.board.Lattice.Corner(-2,3)+new Vector3(1.25f,0,1.25f);
            var view=ScriptableObject.CreateInstance<SceneView>();Vector2 gui=default;bool seen=false;int green=0;var pixels=new Texture2D(64,64,TextureFormat.RGB24,false);
            void Observe(SceneView s){if(s==view && Event.current.type==EventType.Repaint){gui=HandleUtility.WorldToGUIPoint(center);var rt=RenderTexture.active;if(!rt)return;
                pixels.ReadPixels(new Rect((rt.width-64)/2,(rt.height-64)/2,64,64),0,0);pixels.Apply();
                green=pixels.GetPixels32().Count(c=>c.g>c.r*1.3f && c.g>c.b*1.3f);seen=true;}}
            IEnumerator Frame(){seen=false;double end=EditorApplication.timeSinceStartup+5;while(!seen && EditorApplication.timeSinceStartup<end){view.Repaint();yield return null;}Assert.True(seen);}
            try {
                Assert.True(window.BeginBoardPaint(paint,board));view.position=new Rect(100,100,600,460);view.ShowUtility();view.drawGizmos=true;view.showGrid=false;
                view.LookAt(center,Quaternion.Euler(90,0,0),5,true,true);SceneView.duringSceneGui+=Observe;yield return Frame();yield return Frame();
                int background=green;
                for(int i=0;i<2;i++){
                    var modifiers=i==1?EventModifiers.Shift:EventModifiers.None;
                    foreach(var kind in new[]{EventType.MouseMove,EventType.MouseDown,EventType.MouseUp}){
                        view.SendEvent(new Event{type=kind,button=0,mousePosition=gui,modifiers=modifiers});yield return Frame();}
                    if(i==0){Assert.AreEqual(38,paint.paint.marks.Count);
                        for(int x=-6;x<0;x++)for(int z=0;z<6;z++)Assert.True(paint.paint.marks.Any(m=>m.cell==new Vector2Int(x,z)));
                        Assert.Greater(green,background+1500,"Map renderer must light the tile interior, not a diagonal or cursor outline");
                    }else{Assert.AreEqual(2,paint.paint.marks.Count);Assert.LessOrEqual(green,background+32);}
                }
            } finally {SceneView.duringSceneGui-=Observe;view.Close();Object.DestroyImmediate(pixels);}
        }
    }
}

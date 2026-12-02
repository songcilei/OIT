using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using PdgWorld.Editor;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;
using Object=UnityEngine.Object;

namespace PdgWorld.Tests
{
    public sealed class BoardBakeTests
    {
        SceneSopGraph g; SopNode paint,board,read;
        [SetUp] public void Setup()
        {
            g=ScriptableObject.CreateInstance<SceneSopGraph>();paint=N(SopOp.SetLayerBlackboard);board=N(SopOp.GlobalBlackboard,paint);read=N(SopOp.GetBlackboard);
        }
        [TearDown] public void TearDown(){if(g && !EditorUtility.IsPersistent(g))Object.DestroyImmediate(g);}
        SopNode N(SopOp op,params SopNode[] src)=>g.Add(op,op.ToString(),Vector2.zero,src);
        WorldBoardMask Mask()=>new SopCook(g).Run(read.id).mask;
        [Test] public void SingleBakePublishesOnlySelectedLayerAndReusesOtherReaders()
        {
            var img=N(SopOp.TextureBlackboard); // deliberately unreadable, must not block the other layer
            var a=board.board.layers[0];var b=new BoardLayer{name="Other"};board.board.layers.Add(b);
            board.inputs=new[]{paint.id,img.id};board.board.updateMode=BoardUpdateMode.Live;
            paint.paint.Set(Vector2Int.zero,false);BoardBake.BakeLayer(g,board,a.id);
            Assert.AreEqual(BoardUpdateMode.ManualBake,board.board.updateMode);Assert.AreEqual(1,board.board.snapshot.Definitions.Count);
            var old=Mask();Assert.True(old.Contains(Vector3.zero));read.read.layerId=b.id;
            Assert.Throws<InvalidOperationException>(()=>Mask());var first=board.board.snapshot;
            Assert.Throws<InvalidOperationException>(()=>BoardBake.BakeLayer(g,board,b.id));Assert.AreSame(first,board.board.snapshot);
            board.inputs[1]=paint.id;paint.paint.Set(Vector2Int.zero,true);BoardBake.BakeLayer(g,board,b.id);
            var other=Mask();Assert.False(other.Contains(Vector3.zero));read.read.layerId=a.id;Assert.AreSame(old.Layer,Mask().Layer);
            // Reorder ports and rename; replacement is keyed by stable layer ID, not slot or name.
            board.board.layers.Reverse();board.inputs=new[]{img.id,paint.id};a.name="Renamed";
            BoardBake.BakeLayer(g,board,a.id);Assert.AreEqual(2,board.board.snapshot.Definitions.Count);
            Assert.AreEqual("Renamed",board.board.snapshot.Definitions.Single(l=>l.id==a.id).name);
            Assert.False(Mask().Contains(Vector3.zero));Assert.True(old.Contains(Vector3.zero));
            read.read.layerId=b.id;Assert.AreSame(other.Layer,Mask().Layer);
            var last=board.board.snapshot;board.board.originXZ=Vector2.one;
            Assert.Throws<InvalidOperationException>(()=>BoardBake.BakeLayer(g,board,a.id));board.board.originXZ=Vector2.zero;board.board.cellSize=2;
            Assert.Throws<InvalidOperationException>(()=>BoardBake.BakeLayer(g,board,b.id));Assert.AreSame(last,board.board.snapshot);
            board.inputs[0]=null;BoardBake.Bake(g,board);Assert.True(board.board.snapshot.MatchesGrid(board.board));
        }
        [Test] public void SingleBakeEditorActionSupportsUndoRedoAndAssetReload()
        {
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();string path=AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-layer-bake.asset"),copy=AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-layer-copy.asset");
            try
            {
                var id=board.board.layers[0].id;var other=new BoardLayer{name="Unchanged"};board.board.layers.Add(other);board.inputs=new[]{paint.id,paint.id};
                paint.paint.Set(Vector2Int.zero,false);BoardBake.Bake(g,board);paint.paint.marks.Clear();AssetDatabase.CreateAsset(g,path);w.Bind(g);
                Undo.IncrementCurrentGroup();w.PublishBoard(board,id);Assert.False(Mask().Contains(Vector3.zero));
                Undo.FlushUndoRecordObjects();Undo.PerformUndo();Assert.True(Mask().Contains(Vector3.zero));Undo.PerformRedo();Assert.False(Mask().Contains(Vector3.zero));
                EditorUtility.SetDirty(g);AssetDatabase.SaveAssets();Assert.True(AssetDatabase.CopyAsset(path,copy));var loaded=AssetDatabase.LoadAssetAtPath<SceneSopGraph>(copy);
                var r=loaded.nodes.Single(n=>n.op==SopOp.GetBlackboard);Assert.False(new SopCook(loaded).Run(r.id).mask.Contains(Vector3.zero));
                r.read.layerId=other.id;Assert.True(new SopCook(loaded).Run(r.id).mask.Contains(Vector3.zero));
            } finally {Object.DestroyImmediate(w);AssetDatabase.DeleteAsset(copy);AssetDatabase.DeleteAsset(path);}
        }
        [Test] public void ManualBakeFreezesInputsAndGridAcrossCooksAndPublishesAtomically()
        {
            Assert.AreEqual(BoardUpdateMode.ManualBake,board.board.updateMode);StringAssert.Contains("Click Bake",Assert.Throws<InvalidOperationException>(()=>Mask()).Message);
            var image=N(SopOp.TextureBlackboard);board.board.layers.Add(new BoardLayer{name="Second"});board.inputs=new[]{paint.id,(string)null};
            paint.paint.Set(Vector2Int.zero,false);BoardBake.Bake(g,board);var old=Mask();Assert.True(old.Contains(Vector3.zero));
            board.board.originXZ=Vector2.one*8;board.board.cellSize=4;paint.paint.marks[0].flag=false;paint.paint.Set(Vector2Int.one,false);
            board.inputs[1]=image.id;Assert.Throws<InvalidOperationException>(()=>BoardBake.Bake(g,board));
            var cook=new SopCook(g);var same=cook.Run(read.id).mask;Assert.AreSame(old.Layer,same.Layer);Assert.True(same.Contains(Vector3.zero));
            Assert.False(cook.results.ContainsKey(paint.id));Assert.False(cook.results.ContainsKey(image.id));
            board.inputs[1]=null;BoardBake.Bake(g,board);var fresh=Mask();Assert.AreNotSame(fresh.Layer,old.Layer);
            Assert.False(fresh.Contains(Vector3.zero));Assert.True(fresh.Contains(new Vector3(12,2,12)));Assert.True(old.Contains(Vector3.zero));
            board.board.layers.RemoveAt(0);board.inputs=new string[1];Assert.True(Mask().Contains(new Vector3(12,2,12)));
            BoardBake.Bake(g,board);StringAssert.Contains("not in this snapshot",Assert.Throws<InvalidOperationException>(()=>Mask()).Message);
        }
        [TestCase(BoardLayerType.Bool)] [TestCase(BoardLayerType.Dictionary)]
        public void TextureSnapshotMatchesLiveAndSurvivesSaveReloadWithoutSource(BoardLayerType type)
        {
            var tex=new Texture2D(3,5,TextureFormat.RGBAFloat,false,true);string path=AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-baked-board.asset"),copy=AssetDatabase.GenerateUniqueAssetPath("Assets/PDG-baked-copy.asset");
            try
            {
                for(int z=0;z<5;z++)for(int x=0;x<3;x++)tex.SetPixel(x,z,new Color(x+z*.125f,.6f,x/2f,1));tex.Apply();
                var source=N(SopOp.TextureBlackboard);board.inputs[0]=source.id;board.board.layers[0].type=type;var img=source.image;
                img.texture=tex;img.cellCount=new Vector2Int(7,3);img.firstCell=new Vector2Int(-4,-2);img.threshold=.9f;img.keyR="heat";img.keyG="";
                read.read.key="heat";read.read.query=BoardQuery.CompareNumber;read.read.threshold=.9f;board.board.updateMode=BoardUpdateMode.Live;
                var coords=(from x in Enumerable.Range(-5,9) from z in Enumerable.Range(-3,5) select new Vector3(x+.3f,19,z+.1f)).ToArray();
                var live=Mask();var reference=coords.Select(live.Contains).ToArray();Assert.Contains(true,reference);Assert.Contains(false,reference);
                var values=coords.Select(p=>live.Layer.TryRead(p,"heat",out var value)?value.number:-99f).ToArray();
                BoardBake.Bake(g,board);Assert.AreEqual(BoardUpdateMode.ManualBake,board.board.updateMode);
                tex.Apply(false,true);img.texture=null;g.nodes.Remove(source);board.inputs[0]=null;
                AssetDatabase.CreateAsset(g,path);AssetDatabase.SaveAssets();Assert.True(AssetDatabase.CopyAsset(path,copy));
                var loaded=AssetDatabase.LoadAssetAtPath<SceneSopGraph>(copy);var fromCopy=new SopCook(loaded).Run(read.id).mask;
                CollectionAssert.AreEqual(reference,coords.Select(fromCopy.Contains));
                CollectionAssert.AreEqual(values,coords.Select(p=>fromCopy.Layer.TryRead(p,"heat",out var value)?value.number:-99f));
            }finally{AssetDatabase.DeleteAsset(copy);AssetDatabase.DeleteAsset(path);Object.DestroyImmediate(tex);}
        }
        [Test] public void CardBakeFreezesDictionaryAndUndoRestoresPreviousPublication()
        {
            var w=ScriptableObject.CreateInstance<SceneSopWindow>();
            try
            {
                board.board.layers[0].type=BoardLayerType.Dictionary;paint.paint.brushEntries.Add(new BoardEntry{key="biome",value=new BoardValue{type=BoardValueType.Text,text="forest"}});
                paint.paint.Set(Vector2Int.zero,false);read.read.key="biome";read.read.query=BoardQuery.TextEquals;read.read.text="forest";
                w.Bind(g);var cards=new List<CanvasNode>();w.Describe(cards);Assert.AreEqual("Bake",cards[1].actionLabel);Assert.IsNull(cards[0].actionLabel);
                w.InvokeNodeAction(1);Assert.True(Mask().Contains(Vector3.zero));paint.paint.marks[0].entries.Clear();Assert.True(Mask().Contains(Vector3.zero));
                Undo.IncrementCurrentGroup();w.InvokeNodeAction(1);Assert.False(Mask().Contains(Vector3.zero));
                Undo.FlushUndoRecordObjects();Undo.PerformUndo();Assert.True(Mask().Contains(Vector3.zero));Undo.PerformRedo();Assert.False(Mask().Contains(Vector3.zero));
            }finally{Object.DestroyImmediate(w);}
        }
        [Test] public void RepeatedCooksReuseOneSparseReader()
        {
            for(int i=0;i<20000;i++) paint.paint.marks.Add(new BoardMark{cell=new Vector2Int(i,-i)});
            board.board.updateMode=BoardUpdateMode.Live;var clock=Stopwatch.StartNew();
            for(int i=0;i<40;i++) Assert.True(Mask().Contains(Vector3.zero));
            double live=clock.Elapsed.TotalMilliseconds;BoardBake.Bake(g,board);var first=Mask();clock.Restart();
            for(int i=0;i<40;i++){var mask=Mask();Assert.AreSame(first.Layer,mask.Layer);Assert.True(mask.Contains(Vector3.zero));}
            UnityEngine.Debug.Log($"Board lookup only: 20k marks × 40 new cooks: Live {live:F2} ms, Manual warm {clock.Elapsed.TotalMilliseconds:F2} ms (excludes Bake and first read)");
        }
    }
}

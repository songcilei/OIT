using System;
using System.Linq;
using PdgWorld.Sop;
using UnityEditor;
using UnityEngine;

namespace PdgWorld.Editor
{
    public sealed partial class SceneSopWindow
    {
        string paintNode, paintBoard;
        bool stroke;
        long paintStep=1; // Freeze the visible global map spacing for this paint session.
        BoardExtent lastPaintTile;
        SceneView strokeView;
        static void Field(SerializedProperty root,string name) => EditorGUILayout.PropertyField(root.FindPropertyRelative(name),true);

        internal override void InvokeNodeAction(int i)=>PublishBoard(graph.nodes[i],null);
        internal void PublishBoard(SopNode owner,string layerId)
        {
            if(owner.ignored || owner.op!=SopOp.GlobalBlackboard) return;
            Run(()=>
            {
                Undo.RegisterCompleteObjectUndo(graph,layerId==null?"Bake GlobalBlackboard":"Bake Blackboard Layer");
                string scope=layerId==null?owner.id:owner.id+"/"+layerId;
                try {
                    if(layerId==null) BoardBake.Bake(graph,owner,host); else BoardBake.BakeLayer(graph,owner,layerId,host);
                    bakeIssues.Resolve(graph,scope,layerId==null);
                } catch(Exception e) {
                    string failedLayer=e.Data[SopFault.LayerKey] as string;
                    bakeIssues.Fail(graph,failedLayer!=null?owner.id+"/"+failedLayer:scope,e,owner.id);throw;
                }
                boardViews.Remove(owner.id);boardViews.Remove("paint:"+owner.id); // Saving a clean asset can reset its dirty revision.
                EditorUtility.SetDirty(graph);
                if(EditorUtility.IsPersistent(graph)) AssetDatabase.SaveAssetIfDirty(graph);
                Repaint();
            });
        }
        void DrawBoardGrid(SopNode owner,SerializedObject so,SerializedProperty prop)
        {
            bool debug=debugIds.Contains(owner.id);
            if (EditorGUILayout.Toggle(new GUIContent("Debug","Show world XZ grid, layer extents and cell size in Scene view (Gizmos on)."),debug)!=debug)
                SetDebug(owner.id,!debug);
            Field(prop,"originXZ"); Field(prop,"cellSize"); Field(prop,"mapTileCells");
            EditorGUILayout.HelpBox("One input per layer. Read it from GetBlackboard in this graph; no output wire is needed.",MessageType.None);
            Field(prop,"updateMode");
            if(GUILayout.Button("Bake All Layers"))
            {
                so.ApplyModifiedProperties(); InvokeNodeAction(graph.nodes.IndexOf(owner)); so.Update();
            }
            var grid=owner.board;
            string state=grid.updateMode==BoardUpdateMode.Live?"Live: baking switches to Manual Bake. Only published layers can then be read.":
                grid.snapshot==null?"Not baked yet. Click Bake before generating.":$"Baked: {grid.snapshot.Definitions.Count} layers. Source edits take effect only on the next Bake.";
            EditorGUILayout.HelpBox(state,MessageType.Info);
            bool canBakeLayer=grid.snapshot==null || grid.snapshot.MatchesGrid(grid);
            if(!canBakeLayer) EditorGUILayout.HelpBox("Origin, cell size or map tile size changed. Use Bake All Layers to update the shared grid.",MessageType.Warning);
            var layers=prop.FindPropertyRelative("layers");
            for (int i=0;i<layers.arraySize;i++)
            {
                var layer=layers.GetArrayElementAtIndex(i);
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    EditorGUILayout.LabelField("Input " + i,EditorStyles.boldLabel); Field(layer,"name"); Field(layer,"type");
                    string id=layer.FindPropertyRelative("id").stringValue;
                    bool published=grid.snapshot!=null && grid.snapshot.Definitions.Any(l=>l.id==id);
                    var footprint=grid.snapshot?.MeshFootprint(id);
                    EditorGUILayout.LabelField(footprint!=null?$"Baked mesh: {footprint.CellCount:N0} occupied cells":published?"Has baked snapshot":"Not baked",EditorStyles.miniLabel);
                    using(new EditorGUI.DisabledScope(!canBakeLayer))
                        if(GUILayout.Button(new GUIContent("Bake Layer","Publish only this layer; keep all other snapshots.")))
                        {so.ApplyModifiedProperties();PublishBoard(owner,id);so.Update();break;}
                    if (GUILayout.Button("Remove Layer")) {so.ApplyModifiedProperties(); ChangeLayer(owner,i); so.Update(); break;}
                }
            }
            if (GUILayout.Button("+ Add Layer")) {so.ApplyModifiedProperties(); ChangeLayer(owner,-1); so.Update();}
        }
        internal void ChangeLayer(SopNode owner,int remove) => Edit(remove<0?"Add blackboard layer":"Remove blackboard layer",()=>
        {
            var layers=owner.board.layers;
            if (remove<0) { layers.Add(new BoardLayer {name="Layer " + (layers.Count+1)}); Array.Resize(ref owner.inputs,layers.Count); }
            else {layers.RemoveAt(remove); owner.inputs=owner.inputs.Where((s,i)=>i!=remove).ToArray();}
        });
        static void DrawBoardTexture(SerializedProperty p)
        {
            Field(p,"texture"); Field(p,"firstCell"); Field(p,"cellCount"); Field(p,"channel"); Field(p,"threshold");
            EditorGUILayout.LabelField("Dictionary channel keys (empty = skip)",EditorStyles.wordWrappedMiniLabel);
            foreach (string key in new[]{"keyR","keyG","keyB","keyA"}) Field(p,key);
            EditorGUILayout.HelpBox("First Cell and Cell Count are X/Z cell indices. Bool reads channel >= threshold. For masks use Read/Write On, sRGB Off and uncompressed texture import.",MessageType.None);
        }
        static string PickId(string label,string current,string[] ids,string[] names)
        {
            int index=Array.IndexOf(ids,current)+1;
            var next=EditorGUILayout.Popup(label,index,new[]{"— Select —"}.Concat(names).ToArray());
            return next==index ? current : next==0 ? "" : ids[next-1];
        }
        void DrawBoardRead(SerializedProperty p)
        {
            var boards=graph.nodes.Where(n=>n.op==SopOp.GlobalBlackboard).ToArray();
            var board=p.FindPropertyRelative("boardId"); var layer=p.FindPropertyRelative("layerId");
            string id=PickId("Blackboard",board.stringValue,boards.Select(n=>n.id).ToArray(),boards.Select((n,i)=>$"{i+1}: {n.label}").ToArray());
            var extra=p.FindPropertyRelative("additionalLayers");
            if(id!=board.stringValue){board.stringValue=id;layer.stringValue="";extra.ClearArray();}
            var owner=boards.FirstOrDefault(n=>n.id==id);
            if(owner==null){EditorGUILayout.HelpBox("Choose a GlobalBlackboard in this graph.",MessageType.Info);return;}
            var layers=owner.board.ReadLayers;
            var ids=layers.Select(l=>l.id).ToArray();var names=layers.Select((l,i)=>$"{i}: {l.name}").ToArray();
            if(extra.arraySize>0)Field(p,"match");
            var used=new System.Collections.Generic.HashSet<string>();
            for(int i=0;i<=extra.arraySize;i++){
                var row=i==0?p:extra.GetArrayElementAtIndex(i-1);
                using(new EditorGUILayout.VerticalScope(EditorStyles.helpBox)){
                    var prop=row.FindPropertyRelative("layerId");
                    prop.stringValue=PickId($"Layer {i+1}",prop.stringValue,ids,names);used.Add(prop.stringValue);
                    var chosen=layers.FirstOrDefault(l=>l.id==prop.stringValue);
                    if(chosen==null)EditorGUILayout.HelpBox("Choose an available layer or remove this row.",MessageType.Warning);
                    else if(chosen.type==BoardLayerType.Dictionary){
                        Field(row,"key");Field(row,"query");var query=(BoardQuery)row.FindPropertyRelative("query").intValue;
                        if(query==BoardQuery.CompareNumber){Field(row,"comparison");Field(row,"threshold");}
                        if(query==BoardQuery.TextEquals)Field(row,"text");
                    }
                    Field(row,"negateLayer");
                    if(extra.arraySize>0 && GUILayout.Button("Remove Layer Rule")){
                        if(i==0){var next=extra.GetArrayElementAtIndex(0);CopyRule(next,p);}
                        extra.DeleteArrayElementAtIndex(Math.Max(0,i-1));break;
                    }
                }
            }
            using(new EditorGUI.DisabledScope(ids.Length==0)){
                if(GUILayout.Button("+ Add Layer")){
                    int at=extra.arraySize++;var row=extra.GetArrayElementAtIndex(at);
                    row.FindPropertyRelative("layerId").stringValue=ids.FirstOrDefault(x=>!used.Contains(x))??ids[0];
                    row.FindPropertyRelative("key").stringValue="r";row.FindPropertyRelative("query").intValue=(int)BoardQuery.HasKey;
                    row.FindPropertyRelative("comparison").intValue=(int)PointComparison.Greater;row.FindPropertyRelative("threshold").floatValue=0;
                    row.FindPropertyRelative("text").stringValue="";row.FindPropertyRelative("negateLayer").boolValue=false;
                }
            }
            Field(p,"invert");EditorGUILayout.HelpBox("Any = union; All = intersection. Negate Layer reverses only that rule. Invert reverses the final World Mask.",MessageType.None);
        }
        static void CopyRule(SerializedProperty src,SerializedProperty dst)
        {
            foreach(var key in new[]{"layerId","key","text"})dst.FindPropertyRelative(key).stringValue=src.FindPropertyRelative(key).stringValue;
            foreach(var key in new[]{"query","comparison"})dst.FindPropertyRelative(key).intValue=src.FindPropertyRelative(key).intValue;
            dst.FindPropertyRelative("threshold").floatValue=src.FindPropertyRelative("threshold").floatValue;
            dst.FindPropertyRelative("negateLayer").boolValue=src.FindPropertyRelative("negateLayer").boolValue;
        }
        // Only actual receiving layer sockets define a paint grid.
        internal (SopNode source,SopNode owner)? ActivePaintOwner()
        {
            if(!graph || paintNode==null || paintNode!=selected)return null;
            var source=graph.nodes.Find(n=>n.id==paintNode && n.op==SopOp.SetLayerBlackboard);
            var owner=graph.nodes.Find(n=>n.id==paintBoard && ReceivesPaint(n,paintNode));
            if(source?.paint==null || source.ignored || owner==null || owner.ignored || !owner.board.Lattice.Valid)return null;
            return (source,owner);
        }
        static bool ReceivesPaint(SopNode n,string id)
        {
            if(n.op!=SopOp.GlobalBlackboard || n.board==null || n.inputs==null)return false;
            for(int i=0;i<n.inputs.Length && i<n.board.layers.Count;i++)if(n.inputs[i]==id)return true;
            return false;
        }
        internal bool BeginBoardPaint(SopNode source,SopNode owner)
        {
            if(!graph || source?.op!=SopOp.SetLayerBlackboard || source.ignored || owner?.ignored==true || source.id!=selected || owner==null || !ReceivesPaint(owner,source.id) || !owner.board.Lattice.Valid)return false;
            bool authored=owner.board.updateMode==BoardUpdateMode.ManualBake && owner.board.snapshot!=null && !owner.board.snapshot.MatchesGrid(owner.board);
            paintStep=BoardView(owner,authored).mapStep;
            SceneSopPreview.Stop(host);paintNode=source.id;paintBoard=owner.id;SceneView.RepaintAll();return true;
        }
        void DrawBoardBrush(SopNode source,SerializedProperty p)
        {
            var owners=graph.nodes.Where(n=>ReceivesPaint(n,source.id)).ToArray();
            Field(p,"brushBool");Field(p,"brushEntries");
            if (!owners.Any(n=>n.id==paintBoard)){paintNode=null;paintBoard=owners.Length==1?owners[0].id:null;}
            if(owners.Length>1){
                var id=PickId("GlobalBlackboard grid",paintBoard,owners.Select(n=>n.id).ToArray(),owners.Select((n,i)=>$"{i+1}: {n.label}").ToArray());
                if(id!=paintBoard){paintNode=null;paintBoard=id;SceneView.RepaintAll();}
                EditorGUILayout.HelpBox("Shared source: marks are cell indices on each receiving board. For independent painting, use separate source nodes.",MessageType.Info);
            }
            var owner=owners.FirstOrDefault(n=>n.id==paintBoard);
            if(owner!=null){
                var grid=owner.board;EditorGUILayout.LabelField("Grid owner",owner.label);
                EditorGUILayout.LabelField("World XZ",$"Origin {grid.originXZ}   Cell {grid.cellSize:G6}");
                if(grid.updateMode==BoardUpdateMode.ManualBake && grid.snapshot!=null && !grid.snapshot.MatchesGrid(grid))
                    EditorGUILayout.HelpBox("Board grid changed. Paint uses the current grid. Use Bake All Layers to publish it.",MessageType.Warning);
                using(new EditorGUI.DisabledScope(!grid.Lattice.Valid)){
                    bool on=GUILayout.Toggle(paintNode==source.id,"Paint in Scene", "Button");
                    if(on!=(paintNode==source.id)){if(on)BeginBoardPaint(source,owner);else paintNode=null;SceneView.RepaintAll();}
                }
                if(paintNode==source.id){EditorGUILayout.LabelField("Visible map tile",$"{paintStep} × {paintStep} base cells");
                    if(paintStep>MaxPaintStep)EditorGUILayout.HelpBox("Map tiles are too large to paint safely. Increase the board Cell Size or reduce its input extent, then re-enter Paint.",MessageType.Warning);}
                EditorGUILayout.HelpBox("Enable Scene Gizmos. Left click/drag to mark the highlighted global cell; Shift to erase. Manual Bake: Bake Layer to publish.",MessageType.None);
            } else EditorGUILayout.HelpBox(owners.Length==0?"Connect this source to a GlobalBlackboard layer to enable painting.":"Select a GlobalBlackboard grid to paint.",MessageType.Info);
            Field(p,"marks");
        }
        readonly Vector3[] brushCorners=new Vector3[4];
        const long MaxPaintStep=128; // Bound serialized mark allocations per input event.
        internal static BoardExtent MapTile(Vector2Int cell,long step)
        {
            int s=checked((int)step);long x=BoardMapBounds.Tile(cell.x,s),z=BoardMapBounds.Tile(cell.y,s);var tile=new BoardExtent();
            tile.Include(BoardMapBounds.Edge(x,s),BoardMapBounds.Edge(z,s),BoardMapBounds.Edge(x+1,s),BoardMapBounds.Edge(z+1,s));return tile;
        }
        void PaintOutline(BoardLattice g,BoardExtent r,Color color)
        {
            brushCorners[0]=g.Corner(r.x0,r.z0);brushCorners[1]=g.Corner(r.x0,r.z1);
            brushCorners[2]=g.Corner(r.x1,r.z1);brushCorners[3]=g.Corner(r.x1,r.z0);
            Handles.DrawSolidRectangleWithOutline(brushCorners,Color.clear,color);
        }
        internal static bool PickPaintCell(BoardGrid grid,Ray ray,out Vector2Int cell)
        {
            cell=default;return grid.Lattice.Valid && new Plane(Vector3.up,0).Raycast(ray,out float t) && grid.Lattice.TryCell(ray.GetPoint(t),out cell);
        }
        void DrawBoardPaint(SceneView view)
        {
            var e=Event.current;
            if(stroke && view==strokeView && (e.rawType==EventType.MouseUp || e.rawType==EventType.Ignore || e.type==EventType.KeyDown && e.keyCode==KeyCode.Escape))
            { stroke=false; strokeView=null; GUIUtility.hotControl=0; }
            if(SceneSopPreview.IsSoloView(view) || !view.drawGizmos || !view.camera ||
                (host && (!host.isActiveAndEnabled || SceneVisibilityManager.instance.IsHidden(host.gameObject) ||
                !UnityEditor.SceneManagement.StageUtility.IsGameObjectRenderedByCamera(host.gameObject,view.camera))))return;
            var target=ActivePaintOwner();if(!target.HasValue)return;
            var (src,owner)=target.Value;var grid=owner.board;
            if(!PickPaintCell(grid,HandleUtility.GUIPointToWorldRay(e.mousePosition),out var cell))return;
            var tile=MapTile(cell,paintStep);
            int control=GUIUtility.GetControlID(FocusType.Passive);
            if(e.type==EventType.Layout && !e.alt) HandleUtility.AddDefaultControl(control);
            if(e.type==EventType.MouseMove) view.Repaint();
            if(e.type==EventType.Repaint)
            {
                var depth=Handles.zTest;
                try {
                    Handles.zTest=UnityEngine.Rendering.CompareFunction.Always;
                    using(new Handles.DrawingScope(Color.white,Matrix4x4.identity)) {
                        PaintOutline(grid.Lattice,tile,e.shift?Color.red:Color.yellow);
                    }
                } finally {Handles.zTest=depth;}
            }
            if(e.alt || e.button!=0 || paintStep>MaxPaintStep) return;
            if(e.type==EventType.MouseDown && HandleUtility.nearestControl==control)
            {
                GUIUtility.hotControl=control; Undo.RegisterCompleteObjectUndo(graph,"Paint world blackboard"); stroke=true; strokeView=view;
            }
            else if(e.type!=EventType.MouseDrag || !stroke || view!=strokeView || (tile.x0==lastPaintTile.x0 && tile.z0==lastPaintTile.z0)) return;
            src.paint.SetRect(tile.x0,tile.z0,tile.x1,tile.z1,e.shift); lastPaintTile=tile; EditorUtility.SetDirty(graph); e.Use();SceneView.RepaintAll();Repaint();
        }
    }
}

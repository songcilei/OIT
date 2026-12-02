using System.Collections.Generic;
using PdgWorld.Sop;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace PdgWorld.Editor
{
    // Cache only the displayed, host-local geometry. Camera motion never realizes the SOP mesh again.
    [InitializeOnLoad]
    internal sealed class SceneSopPreview
    {
        const int Limit = 4000;
        static SceneSopPreview active;
        static readonly Dictionary<Camera,int> savedMasks = new Dictionary<Camera,int>();
        const string SizeKey="PDG.SceneSopPreview.PointDiameter";
        internal const float MinDiameter=3, MaxDiameter=48;
        static float diameter=Mathf.Clamp(EditorPrefs.GetFloat(SizeKey,12),MinDiameter,MaxDiameter);
        internal static float Diameter {
            get => diameter;
            set { var size=Mathf.Clamp(value,MinDiameter,MaxDiameter);if(size==diameter)return;
                diameter=size;EditorPrefs.SetFloat(SizeKey,size);SceneView.RepaintAll(); }
        }
        static bool Valid => active!=null && active.host && active.host.isActiveAndEnabled && active.host.last!=null && active.host.preview==active.node;
        internal static bool IsActive(SceneSopHost owner)=>Valid && active.host==owner;
        internal static bool IsSoloView(SceneView v)=>Valid && v.drawGizmos && v.camera &&
            !SceneVisibilityManager.instance.IsHidden(active.host.gameObject) && StageUtility.IsGameObjectRenderedByCamera(active.host.gameObject,v.camera);
        internal static bool IsSoloNode(SceneSopHost owner,string id)=>IsActive(owner) && active.node==id;
        readonly SceneSopHost host;
        readonly System.WeakReference cook;
        readonly string node;
        readonly Vector3[] points, lines;

        SceneSopPreview(SceneSopHost host, Value value)
        {
            this.host = host;
            cook = new System.WeakReference(host.last);
            node = host.preview;
            points = new Vector3[Mathf.Min(Limit, value.points.Count)];
            for (int i = 0; i < points.Length; i++) points[i] = value.points[i].v.p;
            int remaining = Limit - points.Length;
            var edges = new List<Vector3>();
            foreach (var curve in value.curves)
            {
                if (remaining == 0) break;
                for (int j = 1; j < curve.Length && remaining > 0; j++, remaining--)
                { edges.Add(curve[j-1]); edges.Add(curve[j]); }
            }
            foreach (var piece in value.pieces)
            {
                if (remaining == 0) break;
                var matrix = piece.source * piece.frame;
                foreach (var part in piece.parts)
                {
                    if (remaining == 0) break;
                    for (int j = 0; j < part.tri.Length && remaining > 0; j += 3, remaining--)
                    {
                        Vector3 a = matrix.MultiplyPoint3x4(part.v[part.tri[j]].p),
                                b = matrix.MultiplyPoint3x4(part.v[part.tri[j+1]].p),
                                c = matrix.MultiplyPoint3x4(part.v[part.tri[j+2]].p);
                        edges.Add(a); edges.Add(b); edges.Add(b); edges.Add(c); edges.Add(c); edges.Add(a);
                    }
                }
            }
            lines = edges.ToArray();
        }

        internal static void Show(SceneSopHost host, Value value)
        {
            var next=new SceneSopPreview(host,value);
            if(active==null) Subscribe();
            else if(active.host && active.host!=host) active.host.EndInspection();
            active=next;
            SceneView.RepaintAll();
        }

        internal static void Stop(SceneSopHost owner)
        {
            if(active!=null && active.host==owner) Close();
        }
        static void Subscribe()
        {
            SceneView.duringSceneGui+=Draw;
            SceneView.beforeSceneGui+=BeforeScene;
            EditorApplication.update+=Check;AssemblyReloadEvents.beforeAssemblyReload+=Close;
            EditorApplication.playModeStateChanged+=PlayState;
        }
        static void Check() { if(!Valid) Close(); }
        static void PlayState(PlayModeStateChange state) { Close(); }
        static void Close()
        {
            if(active==null)return;
            if(active.host && active.host.preview==active.node)active.host.EndInspection();
            active=null;
            SceneView.duringSceneGui-=Draw;
            SceneView.beforeSceneGui-=BeforeScene;
            EditorApplication.update-=Check;AssemblyReloadEvents.beforeAssemblyReload-=Close;
            EditorApplication.playModeStateChanged-=PlayState;
            foreach(var pair in savedMasks) if(pair.Key)pair.Key.cullingMask=pair.Value;
            savedMasks.Clear();SceneView.RepaintAll();
        }
        // SceneView sets its camera's normal layer mask immediately before this callback. Restrict only
        // its scene pass, then restore before the overlay. No renderer, layer or Game camera is edited.
        static void BeforeScene(SceneView view)
        {
            if(Event.current.type!=EventType.Repaint || !IsSoloView(view))return;
            var cam=view.camera;if(!savedMasks.ContainsKey(cam))savedMasks.Add(cam,cam.cullingMask);
            cam.cullingMask=0;
        }
        static void AfterCamera(Camera cam)
        {
            if(savedMasks.TryGetValue(cam,out var mask)) {cam.cullingMask=mask;savedMasks.Remove(cam);}
        }
        static SceneSopPreview(){SceneView.duringSceneGui+=DrawPublishedMarkers;}
        static void DrawPublishedMarkers(SceneView view)
        {
            if(Event.current.type!=EventType.Repaint || !view.drawGizmos || !view.camera || IsSoloView(view))return;
            var depth=Handles.zTest;try{Handles.zTest=CompareFunction.Always;
                foreach(var h in SceneSopHost.MarkerHosts)if(h && h.Generated && h.isActiveAndEnabled && !SceneVisibilityManager.instance.IsHidden(h.gameObject) && StageUtility.IsGameObjectRenderedByCamera(h.gameObject,view.camera))
                    DrawSpheres(view,h.transform.localToWorldMatrix,h.markerPositions);
            }finally{Handles.zTest=depth;}
        }
        static void DrawSpheres(SceneView view,Matrix4x4 matrix,Vector3[] positions)
        {
                // A GUI point covers pixelsPerPoint framebuffer pixels. Project each centre (not each host axis),
                // so perspective depth, ortho zoom and a nonuniform host scale cannot distort the screen diameter.
                using(new Handles.DrawingScope(Color.yellow,Matrix4x4.identity)) {
                    var cam=view.camera;var eye=cam.transform.position;var forward=cam.transform.forward;
                    float unit=diameter*EditorGUIUtility.pixelsPerPoint*2f/(Mathf.Abs(cam.projectionMatrix.m11)*Mathf.Max(cam.pixelHeight,1));
                    foreach(var local in positions) {
                        var world=matrix.MultiplyPoint3x4(local);float z=Vector3.Dot(world-eye,forward);
                        if(z<cam.nearClipPlane || z>cam.farClipPlane)continue;
                        Handles.SphereHandleCap(0,world,Quaternion.identity,unit*(cam.orthographic?1:z),EventType.Repaint);
                    }
                }
        }
        static void Draw(SceneView view)
        {
            if(view.camera)AfterCamera(view.camera);
            if(Event.current.type!=EventType.Repaint || !IsSoloView(view))return;
            var p=active;var fresh=p.host.IterationPreview;
            if(p.host.last!=p.cook.Target && (fresh!=null || p.host.last.results.TryGetValue(p.node,out fresh)))
                active=p=new SceneSopPreview(p.host,fresh);
            var depth=Handles.zTest;
            try {
                Handles.zTest=CompareFunction.Always;
                var matrix=p.host.transform.localToWorldMatrix;
                using(new Handles.DrawingScope(Color.yellow,matrix))
                    if(p.lines.Length!=0) Handles.DrawLines(p.lines);
                DrawSpheres(view,matrix,p.points);
            } finally {Handles.zTest=depth;}
        }
    }
}

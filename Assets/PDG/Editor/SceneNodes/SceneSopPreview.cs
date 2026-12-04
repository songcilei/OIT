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
        // Cache topology once per shared SOP part. Copies add only a matrix and mesh reference.
        struct WireInstance { public Mesh mesh; public Matrix4x4 matrix; }
        readonly List<WireInstance> instances = new List<WireInstance>();
        readonly List<Mesh> owned = new List<Mesh>();
        static Material wireMaterial;
        Texture2D grayTexture;
        Material grayMaterial;
        Mesh grayPlane;
        void BuildGray(WorldGrayTex field)
        {
            var r=field.Bounds;
            grayTexture=new Texture2D(field.Size,field.Size,TextureFormat.R8,false,true){name="SOP GrayTex preview",hideFlags=HideFlags.HideAndDontSave,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            grayTexture.LoadRawTextureData(field.pixels);grayTexture.Apply(false,true);
            grayMaterial=new Material(Shader.Find("Hidden/PDG/SopPreviewGray")){hideFlags=HideFlags.HideAndDontSave,mainTexture=grayTexture};
            grayPlane=new Mesh{name="World XZ GrayTex",hideFlags=HideFlags.HideAndDontSave};owned.Add(grayPlane);
            grayPlane.vertices=new[]{new Vector3(r.xMin,0,r.yMin),new Vector3(r.xMax,0,r.yMin),new Vector3(r.xMax,0,r.yMax),new Vector3(r.xMin,0,r.yMax)};
            grayPlane.uv=new[]{Vector2.zero,Vector2.right,Vector2.one,Vector2.up};grayPlane.triangles=new[]{0,2,1,0,3,2};
        }
        static readonly Plane[] planes = new Plane[6];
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
            points = new Vector3[value.points.Count];
            for (int i = 0; i < points.Length; i++) points[i] = value.points[i].v.p;
            var edges = new List<Vector3>();
            foreach (var curve in value.curves)
                for (int j = 1; j < curve.Length; j++) { edges.Add(curve[j-1]); edges.Add(curve[j]); }
            lines = edges.ToArray();
            var cache = new Dictionary<Part,Mesh>();
            try {
                if(value.grayTex!=null)BuildGray(value.grayTex);
                foreach (var piece in value.pieces)
                {
                    var matrix = piece.source * piece.frame;
                    foreach (var part in piece.parts)
                    {
                        if (part.tri.Length == 0) continue;
                        if (!cache.TryGetValue(part,out var mesh)) {
                            mesh = new Mesh { name="SOP preview wire", hideFlags=HideFlags.HideAndDontSave };
                            owned.Add(mesh); BuildWire(mesh,part); cache.Add(part,mesh);
                        }
                        instances.Add(new WireInstance {mesh=mesh,matrix=matrix});
                    }
                }
            } catch { Release(); throw; }
        }

        static void BuildWire(Mesh mesh,Part part)
        {
            var vertices = System.Array.ConvertAll(part.v, v=>v.p);
            var indices = new List<int>(); var seen = new HashSet<ulong>();
            void Edge(int i,int j) {
                ulong key=((ulong)(uint)Mathf.Min(i,j)<<32) | (uint)Mathf.Max(i,j);
                if (i!=j && seen.Add(key)) { indices.Add(i);indices.Add(j); }
            }
            for(int i=0;i<part.tri.Length;i+=3) {
                int a=part.tri[i],b=part.tri[i+1],c=part.tri[i+2]; Edge(a,b);Edge(b,c);Edge(c,a);
            }
            mesh.indexFormat=vertices.Length>65535 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.vertices=vertices; mesh.SetIndices(indices,MeshTopology.Lines,0,true); mesh.UploadMeshData(true);
        }
        void Release() { if(grayMaterial)Object.DestroyImmediate(grayMaterial);if(grayTexture)Object.DestroyImmediate(grayTexture);
            foreach(var mesh in owned) if(mesh) Object.DestroyImmediate(mesh); owned.Clear(); }
        static Bounds WorldBounds(Bounds b,Matrix4x4 m)
        {
            var e=b.extents;
            return new Bounds(m.MultiplyPoint3x4(b.center),2*new Vector3(
                Mathf.Abs(m.m00)*e.x+Mathf.Abs(m.m01)*e.y+Mathf.Abs(m.m02)*e.z,
                Mathf.Abs(m.m10)*e.x+Mathf.Abs(m.m11)*e.y+Mathf.Abs(m.m12)*e.z,
                Mathf.Abs(m.m20)*e.x+Mathf.Abs(m.m21)*e.y+Mathf.Abs(m.m22)*e.z));
        }
        void DrawWires(Camera camera,Matrix4x4 hostMatrix)
        {
            if(instances.Count==0)return;
            if(!wireMaterial) wireMaterial=new Material(Shader.Find("Hidden/PDG/SopPreviewWire")){hideFlags=HideFlags.HideAndDontSave};
            GeometryUtility.CalculateFrustumPlanes(camera,planes);
            if(!wireMaterial.SetPass(0))return;
            foreach(var item in instances) {
                var m=hostMatrix*item.matrix;
                if(GeometryUtility.TestPlanesAABB(planes,WorldBounds(item.mesh.bounds,m))) Graphics.DrawMeshNow(item.mesh,m);
            }
        }

        internal static void Show(SceneSopHost host, Value value)
        {
            var next=new SceneSopPreview(host,value);
            if(active==null) Subscribe();
            else if(active.host && active.host!=host) active.host.EndInspection();
            active?.Release(); active=next;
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
            active.Release(); active=null;
            if(wireMaterial) Object.DestroyImmediate(wireMaterial);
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
                if(positions.Length==0)return;
                // A GUI point covers pixelsPerPoint framebuffer pixels. Project each centre (not each host axis),
                // so perspective depth, ortho zoom and a nonuniform host scale cannot distort the screen diameter.
                using(new Handles.DrawingScope(Color.yellow,Matrix4x4.identity)) {
                    var cam=view.camera;var eye=cam.transform.position;var forward=cam.transform.forward;
                    float unit=diameter*EditorGUIUtility.pixelsPerPoint*2f/(Mathf.Abs(cam.projectionMatrix.m11)*Mathf.Max(cam.pixelHeight,1));
                    GeometryUtility.CalculateFrustumPlanes(cam,planes);
                    foreach(var local in positions) {
                        var world=matrix.MultiplyPoint3x4(local);float z=Vector3.Dot(world-eye,forward);
                        if(z<cam.nearClipPlane || z>cam.farClipPlane)continue;
                        float size=unit*(cam.orthographic?1:z);
                        if(GeometryUtility.TestPlanesAABB(planes,new Bounds(world,Vector3.one*size)))
                            Handles.SphereHandleCap(0,world,Quaternion.identity,size,EventType.Repaint);
                    }
                }
        }
        static void Draw(SceneView view)
        {
            if(view.camera)AfterCamera(view.camera);
            if(Event.current.type!=EventType.Repaint || !IsSoloView(view))return;
            var p=active;var fresh=p.host.IterationPreview;
            if(p.host.last!=p.cook.Target && (fresh!=null || p.host.last.results.TryGetValue(p.node,out fresh)))
                { var next=new SceneSopPreview(p.host,fresh); p.Release(); active=p=next; }
            var depth=Handles.zTest;
            try {
                Handles.zTest=CompareFunction.Always;
                var matrix=p.host.transform.localToWorldMatrix;
                if(p.grayPlane && p.grayMaterial.SetPass(0))Graphics.DrawMeshNow(p.grayPlane,Matrix4x4.identity);
                p.DrawWires(view.camera,matrix);
                using(new Handles.DrawingScope(Color.yellow,matrix))
                    if(p.lines.Length!=0) Handles.DrawLines(p.lines);
                DrawSpheres(view,matrix,p.points);
            } finally {Handles.zTest=depth;}
        }
    }
}

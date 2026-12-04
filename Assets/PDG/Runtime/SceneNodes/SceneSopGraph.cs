using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PdgWorld.Sop
{
    public enum SopOp
    {
        GetGeo,
        GetAsset,
        Primitive,
        Transform,
        Merge,
        CopyToPoints,
        ScatterSurface,
        ClusterPoints,
        PointAttributes,
        AssignPiece,
        FilterByDistance,
        FilterByAttribute,
        ExtractCentroid,
        PointReplicate,
        ConnectNearest,
        ResampleCurve,
        NoiseOffset,
        SmoothCurve,
        SweepRibbon,
        GeometryView,
        DeleteNearVertices,
        ClipPlane,
        SceneOutput,
        CurvePoints,
        GlobalBlackboard, TextureBlackboard, SetLayerBlackboard, GetBlackboard, FilterPointsByBlackboard,
        GetAssets, SplitFaces, ExplodedView, Connectivity, ForEachBegin, ForEachEnd, SetLayerFromMeshBlackBoard, ScatterBlackboard, SetLayerFromGeometryBlackboard, Voronoi
    }

    public enum BoardScatterMode { Interior, InnerEdge, OuterBand }
    public enum LoopMode { Piece, IntegerClass }
    public enum LoopParameter { None, Iteration, Count, Value }

    public enum Kind
    {
        Geometry,
        Points,
        Curves,
        Prototypes,
        Scene, LayerSource, Blackboard, WorldMask, GrayTex
    }

    public enum MergeMode
    {
        Scene,
        Prototypes,
        Points
    }

    public enum Shape
    {
        Grid,
        Box,
        Tube,
        Sphere
    }

    public enum PieceMode
    {
        First,
        Cycle,
        Weighted
    }

    public enum ReplicateShape
    {
        Circle,
        Grid
    }

    [Serializable]
    public sealed partial class SopNode
    {
        public string id = Guid.NewGuid().ToString("N"), label;
        public Vector2 position;
        public SopOp op;
        public string[] inputs;
        public Object asset;
        public LoopMode loopMode;
        public BoardScatterMode boardScatterMode;
        [Min(0)] public int outwardCells = 1;
        public LoopParameter translateBinding;
        public Vector3 bindingMultiplier = Vector3.right;
        public string beginId;
        public int classStart, classStep = 1;
        [SerializeReference] public WeightedPrefabSet prefabSet;
        [SerializeReference] public BoardGrid board;
        [SerializeReference] public BoardTexture image;
        [SerializeReference] public BoardPaint paint;
        [SerializeReference] public BoardMeshSettings meshLayer;
        [SerializeReference] public BoardRead read;
        public bool ignored;
        public bool HasGrayInput => op==SopOp.ScatterSurface || op==SopOp.ScatterBlackboard;
        bool HasOptionalWorldMask => op == SopOp.ScatterSurface || op == SopOp.PointReplicate || op == SopOp.ScatterBlackboard;
        public bool OptionalInput(int i)=>HasGrayInput && i==2 || op==SopOp.Merge || op==SopOp.GlobalBlackboard || (HasOptionalWorldMask || op==SopOp.CopyToPoints) && i==1;
        public bool includeChildren = true;
        [Tooltip("Bake scene transforms into GetGeo vertices and refresh once after the bound MeshFilters stop changing (after Generate or Preview).")]
        public bool liveWorldMesh;
        // Zero enum values preserve the original Cd.r <= threshold behavior of serialized graphs.
        public PointFilterAttribute filterAttribute;
        public PointComparison comparison;
        public Vector3 compareVector;
        [ColorUsage(true, true)] public Color compareColor = Color.white;
        public bool writeRotation, writeScale;
        public Shape shape;
        public MergeMode merge;
        public PieceMode choice;
        public bool overridePoolChoice;
        public ReplicateShape distribution;
        public int seed, count = 10, relax, iterations = 1, segments = 12, rows = 10, columns = 10;
        public float radius = .5f, topRadius = .5f, length = .1f, strength = .38f, frequency = 1, density = 1, threshold = 1, planeOffset;
        public Vector3 translate, rotation, scale = Vector3.one, normal = Vector3.forward;
        public bool densityMode, useCluster, randomYaw, randomScale, writeColor, projectY, retainParents, avoidMutual = true, invert;
        public Vector2 yawRange = new Vector2(0, 360), scaleRange = new Vector2(.75f, 1.25f);
        public Color color = Color.white;
        public float[] weights = new float[]
        {
            1
        };
        public Kind Output
        {
            get
            {
                switch (op)
                {
                    case SopOp.Voronoi: return Kind.GrayTex;
                    case SopOp.GlobalBlackboard: return Kind.Blackboard;
                    case SopOp.TextureBlackboard:
                    case SopOp.SetLayerFromGeometryBlackboard:
                    case SopOp.SetLayerFromMeshBlackBoard:
                    case SopOp.SetLayerBlackboard: return Kind.LayerSource;
                    case SopOp.GetBlackboard: return Kind.WorldMask;
                    case SopOp.FilterPointsByBlackboard: return Kind.Points;
                    case SopOp.SceneOutput:
                        return Kind.Scene;
                    case SopOp.Merge:
                        return merge == MergeMode.Points ? Kind.Points : merge == MergeMode.Prototypes ? Kind.Prototypes : Kind.Scene;
                    case SopOp.ScatterBlackboard:
                    case SopOp.ScatterSurface:
                    case SopOp.ExtractCentroid:
                    case SopOp.PointReplicate:
                    case SopOp.PointAttributes:
                    case SopOp.FilterByDistance:
                    case SopOp.FilterByAttribute:
                    case SopOp.AssignPiece:
                    case SopOp.CurvePoints:
                        return Kind.Points;
                    case SopOp.ConnectNearest:
                    case SopOp.ResampleCurve:
                    case SopOp.NoiseOffset:
                    case SopOp.SmoothCurve:
                        return Kind.Curves;
                    default:
                        return Kind.Geometry;
                }
            }
        }

        public int Ports => op == SopOp.GlobalBlackboard ? (board?.layers.Count ?? 1) :
            op == SopOp.TextureBlackboard || op == SopOp.SetLayerFromMeshBlackBoard || op == SopOp.SetLayerBlackboard || op == SopOp.GetBlackboard ? 0 :
            HasGrayInput ? 3 : HasOptionalWorldMask || op == SopOp.FilterPointsByBlackboard ? 2 : op == SopOp.Merge ? 16 : op == SopOp.GetGeo || op == SopOp.GetAsset || op == SopOp.GetAssets || op == SopOp.Primitive ? 0 : op == SopOp.CopyToPoints || op == SopOp.FilterByDistance || op == SopOp.DeleteNearVertices || op == SopOp.AssignPiece ? 2 : 1;

        public string PortName(int i)
        {
            if(HasGrayInput && i==2)return "GrayTex (density, optional)";
            switch (op)
            {
                case SopOp.GlobalBlackboard: return board?.layers[i].name ?? "Layer";
                case SopOp.ScatterBlackboard: return i==0 ? "Use Layer" : "World Mask (optional)";
                case SopOp.PointReplicate: return i==0 ? "Points" : "World mask (optional)";
                case SopOp.FilterPointsByBlackboard: return i==0 ? "Points" : "World mask";
                case SopOp.ScatterSurface: return i==0 ? "Geometry / scene" : "World mask (optional)";
                case SopOp.Merge:
                    return merge.ToString();
                case SopOp.CopyToPoints:return i==0?"Target points":"Prototype(s) (optional)";
                case SopOp.AssignPiece:
                    return i == 0 ? "Target points" : "Prototype(s)";
                case SopOp.DeleteNearVertices:
                    return i == 0 ? "Geometry" : "Reference points";
                case SopOp.FilterByDistance:
                    return i == 0 ? "Candidates" : "Reference points";
                case SopOp.Voronoi:
                case SopOp.PointAttributes:
                case SopOp.FilterByAttribute:
                case SopOp.ConnectNearest:
                    return "Points";
                case SopOp.SweepRibbon:
                case SopOp.ResampleCurve:
                case SopOp.NoiseOffset:
                case SopOp.SmoothCurve:
                case SopOp.CurvePoints:
                    return "Curves";
                default:
                    return "Geometry / scene";
            }
        }

        public bool Accepts(int i, Kind k)
        {
            if (i < 0 || i >= Ports)
                return false;
            if (HasGrayInput && i==2) return k==Kind.GrayTex;
            if (op == SopOp.GlobalBlackboard) return k == Kind.LayerSource;
            if ((op == SopOp.FilterPointsByBlackboard || HasOptionalWorldMask) && i == 1) return k == Kind.WorldMask;
            if (op == SopOp.Merge)
                return merge == MergeMode.Points ? k == Kind.Points || k == Kind.Curves : merge == MergeMode.Prototypes ? k == Kind.Geometry || k == Kind.Prototypes : k == Kind.Geometry || k == Kind.Scene;
            switch (PortName(i))
            {
                case "Use Layer":
                case "World mask": return k == Kind.WorldMask;
                case "Target points":
                case "Reference points":
                case "Candidates":
                case "Points":
                    return k == Kind.Points;
                case "Curves":
                    return k == Kind.Curves;
                case "Prototype(s) (optional)":
                case "Prototype(s)":
                    return k == Kind.Geometry || k == Kind.Prototypes;
                default:
                    return k == Kind.Geometry || k == Kind.Scene;
            }
        }
    }

    // Editor layout metadata. Groups are not SOPs and never participate in a cook.
    [Serializable] public sealed class SopNodeGroup
    {
        public string title;
        public List<string> members = new List<string>();
    }

    [CreateAssetMenu(menuName = "PDG/Scene SOP Graph")]
    public sealed class SceneSopGraph : ScriptableObject
    {
        public List<SopNode> nodes = new List<SopNode>();
        [HideInInspector] public List<SopNodeGroup> groups = new List<SopNodeGroup>();
        public string output;
        public SopNode AddLoop(Vector2 at, out SopNode end)
        {
            var begin = Add(SopOp.ForEachBegin, "ForEach Begin", at);
            end = Add(SopOp.ForEachEnd, "ForEach End", at + Vector2.right * 420, begin);
            end.beginId = begin.id;
            return begin;
        }
        public SopNode Add(SopOp op, string label, Vector2 at, params SopNode[] sources)
        {
            var n = new SopNode
            {
                op = op,
                label = label,
                position = at
            };
            switch(op)
            {
                case SopOp.ExplodedView: n.strength = 1; break;
                case SopOp.GetAssets: n.prefabSet = new WeightedPrefabSet(); break;
                case SopOp.GlobalBlackboard: n.board = new BoardGrid { updateMode=BoardUpdateMode.ManualBake }; break;
                case SopOp.TextureBlackboard: n.image = new BoardTexture(); break;
                case SopOp.SetLayerFromGeometryBlackboard:
                case SopOp.SetLayerFromMeshBlackBoard: n.meshLayer = new BoardMeshSettings(); break;
                case SopOp.SetLayerBlackboard: n.paint = new BoardPaint(); break;
                case SopOp.GetBlackboard:
                    var b = nodes.Find(node => node.op == SopOp.GlobalBlackboard);
                    n.read = new BoardRead { boardId=b?.id, layerId=b!=null && b.board.ReadLayers.Count>0 ? b.board.ReadLayers[0].id : null }; break;
            }
            n.inputs = new string[n.Ports];
            for (int i = 0; i < sources.Length; i++)
                n.inputs[i] = sources[i]?.id;
            nodes.Add(n);
            if (op == SopOp.SceneOutput)
                output = n.id;
            return n;
        }
    }
}

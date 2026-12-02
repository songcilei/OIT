using System;
using System.Collections.Generic;
using UnityEngine;

namespace PdgWorld
{
    public enum Op
    {
        HeightField = 0,
        PointWrangle = 1,
        VertexWrangle = 2,
        TerrainOutput = 3,
        Scatter = 4,
        RoadMask = 5,
        DensityWrangle = 6,
        CustomHeight = 7,
        ForestOutput = 8,
        CopyToPoints = 9
    }

    [Serializable]
    public sealed class WorldNode
    {
        public string id, input;
        public Op op;
        public Vector2 position;
        public float value = 1;
        public string expression;
        public HeightExtension extension;
        public GameObject prefab;
        public bool meshInstancesOnly;
        [HideInInspector] public string prefabGuid;
        public static WorldNode Create(Op op, Vector2 at) => new WorldNode
        {
            id = Guid.NewGuid().ToString("N"),
            op = op,
            position = at,
            value = op == Op.Scatter ? 24 : op == Op.HeightField ? 4 : 3,
            expression = op == Op.PointWrangle ? "@P.y = @P.y + sin(@P.x * 0.05)" : op == Op.VertexWrangle ? "@uv.x = @uv.x" : "@density = @density * 0.45"
        };
    }

    [CreateAssetMenu(menuName = "PDG/World Graph")]
    public sealed class WorldGraph : ScriptableObject
    {
        public int schema = PdgVersion.Graph, seed = 1234;
        [Range(1, 128)]
        public int tiles = 8;
        [Range(4, 512)]
        public int tileSize = 32;
        [Range(2, 64)]
        public int resolution = 16;
        public GeometryGraph geometry;
        public Vector2 roadA = new Vector2(10, 20), roadB = new Vector2(175, 110);
        public Color foliage = new Color(.13f, .39f, .18f);
        public List<WorldNode> nodes = new List<WorldNode>();
        public void MakeExample()
        {
            nodes.Clear();
            WorldNode Add(Op op, int x, int y, WorldNode parent = null)
            {
                var n = WorldNode.Create(op, new Vector2(x, y));
                n.input = parent?.id;
                nodes.Add(n);
                return n;
            }

            var h = Add(Op.HeightField, 20, 60);
            var p = Add(Op.PointWrangle, 210, 60, h);
            var v = Add(Op.VertexWrangle, 400, 30, p);
            Add(Op.TerrainOutput, 590, 30, v);
            var s = Add(Op.Scatter, 400, 150, p);
            var r = Add(Op.RoadMask, 590, 150, s);
            var d = Add(Op.DensityWrangle, 780, 150, r);
            Add(Op.ForestOutput, 970, 150, d);
        }
    }
}

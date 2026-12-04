using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using PdgWorld.Sop;

namespace PdgWorld.Editor
{
    // A session-local value snapshot, not references to the live editable nodes.
    internal sealed class NodeClip
    {
        [Serializable] internal sealed class Data
        {
            public WorldNode[] world;
            public GeoNode[] geo;
            public SopNode[] sop;
            public SopNodeGroup[] groups;
        }
        internal readonly Type kind;
        readonly string json;
        internal readonly Vector2 origin;
        internal readonly int[] indices;
        internal readonly GameObject[] bindings;
        internal readonly UnityEngine.Object source;
        internal NodeClip(GraphCanvasWindow window, Data data, int[] indices, IEnumerable<Vector2> positions, GameObject[] bindings = null)
        {
            kind = window.GetType(); source = window.Asset; this.indices = indices; this.bindings = bindings;
            origin = positions.Aggregate(Vector2.Min); json = JsonUtility.ToJson(data);
        }
        internal Data Unpack() => JsonUtility.FromJson<Data>(json);
        internal static Dictionary<string,string> NewIds(IEnumerable<string> ids) => ids.ToDictionary(id => id, id => Guid.NewGuid().ToString("N"));
        internal static string Map(Dictionary<string,string> map, string id) => id != null && map.TryGetValue(id,out var copy) ? copy : null;
    }
}

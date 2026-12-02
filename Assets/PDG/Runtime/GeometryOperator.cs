using UnityEngine;

namespace PdgWorld
{
    [System.Serializable]
    public struct GeometryInfluence
    {
        public bool bounded;
        public Rect worldXZ;
        public int passthroughInput;
        internal bool Touches(int x, int z, int size, int n)
        {
            float halo = (float)size / n;
            return !bounded || x * size - halo <= worldXZ.xMax && (x + 1) * size + halo >= worldXZ.xMin && z * size - halo <= worldXZ.yMax && (z + 1) * size + halo >= worldXZ.yMin;
        }
    }

    // Compile on main thread. Kernels may run concurrently: do not mutate inputs or capture Unity Objects.
    public abstract class GeometryOperator : ScriptableObject
    {
        public abstract Port[] Inputs { get; }
        public abstract Port Output { get; }
        public abstract string[] Reads { get; }
        public abstract string[] Writes { get; }
        public abstract string VersionKey { get; }
        public virtual GeometryInfluence Influence => default;
        public virtual string ParameterKey => JsonUtility.ToJson(this);

        public abstract GeoKernel Compile();
    }
}

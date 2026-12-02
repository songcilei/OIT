using UnityEngine;

namespace PdgWorld.Sop
{
    public enum PointFilterAttribute
    {
        VertexColorR = 0, VertexColorG, VertexColorB, VertexColorA, VertexColor,
        Position, PositionX, PositionY, PositionZ,
        Rotation, RotationX, RotationY, RotationZ,
        Scale, ScaleX, ScaleY, ScaleZ
    }

    public enum PointComparison
    {
        [InspectorName("<=")] LessOrEqual = 0,
        [InspectorName("<")] Less,
        [InspectorName("==")] Equal,
        [InspectorName("!=")] NotEqual,
        [InspectorName(">")] Greater,
        [InspectorName(">=")] GreaterOrEqual
    }

    public static class PointFilter
    {
        public static bool IsVector(PointFilterAttribute a) => a == PointFilterAttribute.Position ||
            a == PointFilterAttribute.VertexColor || a == PointFilterAttribute.Rotation || a == PointFilterAttribute.Scale;

        internal static bool Compare(float a, float b, PointComparison op)
        {
            switch (op)
            {
                case PointComparison.LessOrEqual: return a <= b;
                case PointComparison.Less: return a < b;
                case PointComparison.Equal: return Mathf.Approximately(a,b);
                case PointComparison.NotEqual: return !Mathf.Approximately(a,b);
                case PointComparison.Greater: return a > b;
                case PointComparison.GreaterOrEqual: return a >= b;
                default: throw new System.ArgumentOutOfRangeException(nameof(op));
            }
        }

        static bool CompareChannels(Vector4 a, Vector4 b, int channels, PointComparison op)
        {
            // Vector inequality is the complement of equality, not "all channels differ".
            if (op == PointComparison.NotEqual) return !CompareChannels(a, b, channels, PointComparison.Equal);
            for (int i = 0; i < channels; i++)
                if (!Compare(a[i], b[i], op)) return false;
            return true;
        }

        internal static bool Matches(SopNode n, in Site point)
        {
            float value;
            switch (n.filterAttribute)
            {
                case PointFilterAttribute.VertexColorR: value = point.v.cd.r; break;
                case PointFilterAttribute.VertexColorG: value = point.v.cd.g; break;
                case PointFilterAttribute.VertexColorB: value = point.v.cd.b; break;
                case PointFilterAttribute.VertexColorA: value = point.v.cd.a; break;
                case PointFilterAttribute.PositionX: value = point.v.p.x; break;
                case PointFilterAttribute.PositionY: value = point.v.p.y; break;
                case PointFilterAttribute.PositionZ: value = point.v.p.z; break;
                case PointFilterAttribute.RotationX: value = point.rotation.x; break;
                case PointFilterAttribute.RotationY: value = point.rotation.y; break;
                case PointFilterAttribute.RotationZ: value = point.rotation.z; break;
                case PointFilterAttribute.ScaleX: value = point.scaleXYZ.x; break;
                case PointFilterAttribute.ScaleY: value = point.scaleXYZ.y; break;
                case PointFilterAttribute.ScaleZ: value = point.scaleXYZ.z; break;
                case PointFilterAttribute.Position: return CompareChannels(point.v.p, n.compareVector, 3, n.comparison);
                case PointFilterAttribute.Rotation: return CompareChannels(point.rotation, n.compareVector, 3, n.comparison);
                case PointFilterAttribute.Scale: return CompareChannels(point.scaleXYZ, n.compareVector, 3, n.comparison);
                case PointFilterAttribute.VertexColor: return CompareChannels(point.v.cd, n.compareColor, 4, n.comparison);
                default: throw new System.ArgumentOutOfRangeException(nameof(n.filterAttribute));
            }
            return Compare(value, n.threshold, n.comparison);
        }
    }
}

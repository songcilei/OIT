using UnityEngine;

namespace PdgWorld
{
    [CreateAssetMenu(menuName = "PDG/Extensions/Offset Along Normals")]
    public sealed class NormalOffsetOperator : GeometryOperator
    {
        public float metres = .2f;
        public override Port[] Inputs => new[]
        {
            Port.Mesh
        };
        public override Port Output => Port.Mesh;
        public override string[] Reads => new[]
        {
            "P",
            "N"
        };
        public override string[] Writes => new[]
        {
            "P"
        };
        public override string VersionKey => "normal-offset/1";

        public override GeoKernel Compile()
        {
            float amount = metres;
            return (c, inputs) =>
            {
                var mesh = inputs[0].mesh.Copy();
                for (int i = 0; i < mesh.P.Length; i++)
                    mesh.P[i] += mesh.N[i] * amount;
                return new GeoValue
                {
                    type = Port.Mesh,
                    mesh = mesh
                };
            };
        }
    }
}

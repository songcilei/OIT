namespace PdgWorld.Tests
{
    public sealed class PointCountHeightFixture : GeometryOperator
    {
        public override Port[] Inputs => new[]
        {
            Port.Height,
            Port.Points
        };
        public override Port Output => Port.Height;
        public override string[] Reads => new[]
        {
            "height",
            "P"
        };
        public override string[] Writes => new[]
        {
            "height"
        };
        public override string VersionKey => "fixture/1";

        public override GeoKernel Compile() => (c, inputs) =>
        {
            var h = new float[inputs[0].height.Length];
            int count = inputs[1].points.rows.Length;
            for (int i = 0; i < h.Length; i++)
                h[i] = count;
            return new GeoValue
            {
                type = Port.Height,
                height = h
            };
        };
    }
}

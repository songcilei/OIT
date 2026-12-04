using System;

namespace PdgWorld.Sop
{
    [Serializable]
    public sealed class CounterWire
    {
        public string beginId;
        public LoopParameter output;
        public CounterInput input;
    }
    public enum CounterInput { Translate, Count, Seed, Iterations, Radius, Strength, Threshold, Length, Density, PlaneOffset }

    public sealed partial class SopNode
    {
        public CounterWire[] counterWires = Array.Empty<CounterWire>();
        public bool debugMode;
        [UnityEngine.Min(0)] public int debugIteration;
        static readonly CounterInput[] translation={CounterInput.Translate}, countSeed={CounterInput.Count,CounterInput.Seed},
            scatter={CounterInput.Count,CounterInput.Seed,CounterInput.Density}, cluster={CounterInput.Count,CounterInput.Iterations,CounterInput.Seed},
            seedOnly={CounterInput.Seed},radiusOnly={CounterInput.Radius}, strengthOnly={CounterInput.Strength},
            noise={CounterInput.Strength,CounterInput.Seed}, smooth={CounterInput.Iterations,CounterInput.Strength},
            thresholdOnly={CounterInput.Threshold}, lengthOnly={CounterInput.Length}, plane={CounterInput.PlaneOffset};
        public CounterInput[] CounterInputs
        {
            get { switch(op) {
                case SopOp.Transform: return translation;
                case SopOp.ScatterBlackboard: case SopOp.ScatterSurface: return scatter;
                case SopOp.PointReplicate: return countSeed;
                case SopOp.ClusterPoints: return cluster;
                case SopOp.CopyToPoints: case SopOp.GetAssets: case SopOp.PointAttributes: case SopOp.AssignPiece: return seedOnly;
                case SopOp.FilterByDistance: case SopOp.DeleteNearVertices: case SopOp.ConnectNearest: return radiusOnly;
                case SopOp.ExplodedView: return strengthOnly;
                case SopOp.NoiseOffset: return noise;
                case SopOp.SmoothCurve: return smooth;
                case SopOp.FilterByAttribute: return thresholdOnly;
                case SopOp.ResampleCurve: case SopOp.SweepRibbon: return lengthOnly;
                case SopOp.ClipPlane: return plane;
                default: return Array.Empty<CounterInput>();
            }}
        }
        internal SopNode CookCopy() => (SopNode)MemberwiseClone();
        internal void ApplyCounter(CounterInput target,int k,SopNode original)
        {
            switch(target) {
                case CounterInput.Translate: translateBinding=LoopParameter.None;translate=original.translate+original.bindingMultiplier*k;break;
                case CounterInput.Count: count=k;break; case CounterInput.Seed: seed=k;break;
                case CounterInput.Iterations: iterations=k;break; case CounterInput.Radius: radius=k;break;
                case CounterInput.Strength: strength=k;break; case CounterInput.Threshold: threshold=k;break;
                case CounterInput.Length: length=k;break; case CounterInput.Density: density=k;break;
                case CounterInput.PlaneOffset: planeOffset=k;break;
                default: throw new ArgumentException("Unknown counter input: "+target);
            }
        }
    }
}

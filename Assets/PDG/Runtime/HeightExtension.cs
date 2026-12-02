using System;
using UnityEngine;

namespace PdgWorld
{
    // Compile on the main thread. Returned function must be immutable, deterministic,
    // thread-safe and must not access UnityEngine.Objects. Key covers all settings + implementation revision.
    public abstract class HeightExtension : ScriptableObject
    {
        public abstract string CacheKey { get; }

        public abstract Func<float, float, float, float> Compile(); // world x,z,current height -> height
    }
}

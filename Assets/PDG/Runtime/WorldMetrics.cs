using System;
using System.Collections.Generic;

namespace PdgWorld
{
    [Serializable]
    public struct WorldTickSample
    {
        public double tickMs, submitMs, meshCreateMs, meshUploadMs, sceneCreateMs, packReadMs;
        public long submitted, terrain, generated, disk, obsolete, payloadBytes, reservedBytes, unityAllocatedBytes;
    }

    [Serializable]
    public sealed class PhaseMetrics
    {
        public string phase;
        public int ticks;
        public double meshCreateTotalMs, meshUploadTotalMs, sceneCreateTotalMs, packReadTotalMs;
        public double tickP95Ms, tickP99Ms, tickMaxMs, submitP95Ms, submitMaxMs;
        public long submitted, terrain, generated, disk, obsolete, payloadBytes, peakReservedBytes, peakUnityAllocatedBytes;
        // Nearest-rank percentile, including zero-cost/idle ticks. Work is outside the timed interval.
        public static PhaseMetrics Summarize(string phase, List<WorldTickSample> rows)
        {
            if (rows == null || rows.Count == 0)
                throw new ArgumentException("A phase must contain samples");
            var m = new PhaseMetrics
            {
                phase = phase,
                ticks = rows.Count
            };
            var tick = new double[rows.Count];
            var submit = new double[rows.Count];
            for (int i = 0; i < rows.Count; i++)
            {
                var r = rows[i];
                tick[i] = r.tickMs;
                submit[i] = r.submitMs;
                m.meshCreateTotalMs += r.meshCreateMs;
                m.meshUploadTotalMs += r.meshUploadMs;
                m.sceneCreateTotalMs += r.sceneCreateMs;
                m.packReadTotalMs += r.packReadMs;
                m.submitted += r.submitted;
                m.terrain += r.terrain;
                m.disk += r.disk;
                m.generated += r.generated;
                m.obsolete += r.obsolete;
                m.payloadBytes += r.payloadBytes;
                m.peakReservedBytes = Math.Max(m.peakReservedBytes, r.reservedBytes);
                m.peakUnityAllocatedBytes = Math.Max(m.peakUnityAllocatedBytes, r.unityAllocatedBytes);
            }

            Array.Sort(tick);
            Array.Sort(submit);
            int P(double q) => (int)Math.Ceiling(q * rows.Count) - 1;
            m.tickP95Ms = tick[P(.95)];
            m.tickP99Ms = tick[P(.99)];
            m.tickMaxMs = tick[tick.Length - 1];
            m.submitP95Ms = submit[P(.95)];
            m.submitMaxMs = submit[submit.Length - 1];
            return m;
        }
    }
}

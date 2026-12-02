using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace PdgWorld.Tests
{
    public class MetricsTests
    {
        [Test]
        public void SummaryUsesNearestRankAndSumsOnlyDeltas()
        {
            var rows = new List<WorldTickSample>();
            for (int i = 100; i >= 1; i--)
                rows.Add(new WorldTickSample { tickMs = i, submitMs = i / 2.0, payloadBytes = 8, submitted = 1, terrain = i % 2, reservedBytes = i * 8, unityAllocatedBytes = i * 16 });
            var m = PhaseMetrics.Summarize("test", rows);
            Assert.AreEqual(95, m.tickP95Ms);
            Assert.AreEqual(99, m.tickP99Ms);
            Assert.AreEqual(100, m.tickMaxMs);
            Assert.AreEqual(47.5, m.submitP95Ms);
            Assert.AreEqual(50, m.terrain);
            Assert.AreEqual(100, m.submitted);
            Assert.AreEqual(800, m.payloadBytes);
            Assert.AreEqual(800, m.peakReservedBytes);
            Assert.AreEqual(1600, m.peakUnityAllocatedBytes);
            Assert.AreEqual(100, rows[0].tickMs);
        }

        [Test]
        public void RejectsEmptyPhase() => Assert.Throws<ArgumentException>(() => PhaseMetrics.Summarize("empty", new List<WorldTickSample>()));
    }
}

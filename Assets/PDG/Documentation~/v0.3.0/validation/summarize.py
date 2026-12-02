"""Summarize PackDrive result.json; stdout is JSON. No third-party dependencies."""
import json
import math
import statistics
import sys
from pathlib import Path

r = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8-sig"))
rows = r["samples"]
full = [v for i, v in enumerate(rows) if v["seconds"] - (rows[i-1]["seconds"] if i else 0) >= 55]
if not r["passed"] or not full:
    raise SystemExit("Drive did not pass or has no complete minute")
first = [row['lastUnity'] for row in full[:3]]
last = [row['lastUnity'] for row in full[-3:]]
t = [row['seconds']/60 for row in full]
y = [row['lastUnity']/2**20 for row in full]
mt, my = statistics.mean(t), statistics.mean(y)
slope = sum((a-mt)*(b-my) for a,b in zip(t,y)) / max(1e-16,sum((a-mt)**2 for a in t))
out = dict(seconds=rows[-1]['seconds'], completeMinutes=len(full), tilesVisited=r['tilesVisited'],
    committedReads=sum(a['reads'] for a in rows),generated=sum(a['generated'] for a in rows),
    minuteTickP95RangeMs=[min(a['tickP95'] for a in full),max(a['tickP95'] for a in full)],
    maxTickMs=max(a['tickMax'] for a in rows),maxFrameMs=max(a['frameMax'] for a in rows),
    minuteFrameP95RangeMs=[min(a['frameP95'] for a in full),max(a['frameP95'] for a in full)],
    minuteFrameP99RangeMs=[min(a['frameP99'] for a in full),max(a['frameP99'] for a in full)],
    residentPeak=max(a['maxResident'] for a in rows),reservedPeakBytes=max(a['reservedPeak'] for a in rows),
    unityPeakBytes=max(a['peakUnity'] for a in rows),managedPeakBytes=max(a['peakManaged'] for a in rows),
    firstThreeMinuteEndMeanMiB=statistics.mean(first)/2**20,lastThreeMinuteEndMeanMiB=statistics.mean(last)/2**20,
    differenceMiB=(statistics.mean(last)-statistics.mean(first))/2**20,
    observedMinuteEndSlopeMiBPerMinute=slope,minuteEndRangeMiB=[min(y),max(y)],
    note="Full-minute P95/P99 ranges are not percentiles of the concatenated run. Peak values include cold startup and any partial final window. Memory is Unity allocated memory, not RSS/VRAM.")
print(json.dumps(out,indent=2))

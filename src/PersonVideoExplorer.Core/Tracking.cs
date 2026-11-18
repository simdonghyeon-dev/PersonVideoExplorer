namespace PersonVideoExplorer.Core;

public readonly record struct Box(float X, float Y, float Width, float Height)
{
    public float IoU(Box b)
    {
        var w = Math.Max(0, Math.Min(X + Width, b.X + b.Width) - Math.Max(X, b.X));
        var h = Math.Max(0, Math.Min(Y + Height, b.Y + b.Height) - Math.Max(Y, b.Y));
        var intersection = w * h;
        return intersection / Math.Max(1e-6f, Width * Height + b.Width * b.Height - intersection);
    }
}
public record Detection(Box Box, float Confidence);
public record TrackedDetection(int TrackId, Box Box, float Confidence);
public readonly record struct FrameDetection(TimeSpan Timestamp, int TrackId, Box Box);
public record Appearance(int TrackId, TimeSpan Start, TimeSpan End)
{
    public string Person => $"사람 {TrackId}";
    public string StartText => VideoTime.Format(Start);
    public string EndText => VideoTime.Format(End);
    public TimeSpan Duration => End - Start;
    public string DurationText => VideoTime.Format(Duration);
}
public static class VideoTime
{
    public static string Format(TimeSpan t) => t.TotalHours >= 1
        ? $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds:000}"
        : $"{(int)t.TotalMinutes:00}:{t.Seconds:00}.{t.Milliseconds:000}";
}

public sealed class DetectionTimeline
{
    private readonly Dictionary<int, FrameDetection[]> detectionsByTrack;

    public DetectionTimeline(IEnumerable<FrameDetection> detections) =>
        detectionsByTrack = detections.GroupBy(d => d.TrackId)
            .ToDictionary(group => group.Key, group => group.OrderBy(d => d.Timestamp).ToArray());

    public bool TryGetAtOrBefore(int trackId, TimeSpan timestamp, TimeSpan maximumAge, out FrameDetection detection)
    {
        if (maximumAge < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(maximumAge));
        if (!detectionsByTrack.TryGetValue(trackId, out var frames)) { detection = default; return false; }

        int low = 0, high = frames.Length;
        while (low < high)
        {
            int middle = low + (high - low) / 2;
            if (frames[middle].Timestamp <= timestamp) low = middle + 1;
            else high = middle;
        }
        if (low == 0) { detection = default; return false; }

        detection = frames[low - 1];
        if (timestamp - detection.Timestamp <= maximumAge) return true;
        detection = default;
        return false;
    }
}

// A native C# multi-object tracker: constant-velocity prediction, global assignment,
// then a second association pass for low-confidence detections. No appearance/Re-ID.
public sealed class MultiObjectTracker
{
    private sealed class Track(int id, Detection d, double time)
    {
        public int Id = id;
        public Box Box = d.Box;
        public double Last = time;
        public float Vx, Vy;
        public Box Predict(double now) => Box with { X = Box.X + Vx * (float)(now - Last), Y = Box.Y + Vy * (float)(now - Last) };
        public void Update(Detection d, double now)
        {
            var dt = now - Last;
            if (dt > 1e-6) { Vx = .5f * Vx + .5f * (d.Box.X - Box.X) / (float)dt; Vy = .5f * Vy + .5f * (d.Box.Y - Box.Y) / (float)dt; }
            Box = d.Box; Last = now;
        }
    }
    private readonly List<Track> tracks = [];
    private int nextId = 1;
    public IReadOnlyList<TrackedDetection> Update(IReadOnlyList<Detection> detections, TimeSpan timestamp)
    {
        double now = timestamp.TotalSeconds;
        tracks.RemoveAll(t => now - t.Last > 1.0);
        var remaining = new HashSet<Track>(tracks);
        var result = new List<TrackedDetection>();
        var high = detections.Where(d => d.Confidence >= .45f).ToList();
        var low = detections.Where(d => d.Confidence >= .1f && d.Confidence < .45f).ToList();
        Associate(high, true);
        Associate(low, false);
        return result;

        void Associate(List<Detection> candidates, bool create)
        {
            var available = remaining.OrderBy(t => t.Id).ToArray();
            // Dummy columns allow each track to stay unmatched at a fixed cost.
            var cost = new double[available.Length, candidates.Count + available.Length];
            for (int i = 0; i < available.Length; i++)
                for (int j = 0; j < cost.GetLength(1); j++)
                    cost[i, j] = j < candidates.Count
                        ? (available[i].Predict(now).IoU(candidates[j].Box) is var iou && iou >= .2f ? 1 - iou : 100)
                        : .81;
            var used = new HashSet<int>();
            var assignment = Assignment.Solve(cost);
            for (int i = 0; i < assignment.Length; i++)
            {
                int j = assignment[i];
                if (j < 0 || j >= candidates.Count || cost[i, j] >= .81) continue;
                var t = available[i]; var d = candidates[j];
                t.Update(d, now); remaining.Remove(t); used.Add(j);
                result.Add(new(t.Id, d.Box, d.Confidence));
            }
            if (!create) return;
            for (int j = 0; j < candidates.Count; j++)
            {
                if (used.Contains(j)) continue;
                var t = new Track(nextId++, candidates[j], now); tracks.Add(t);
                result.Add(new(t.Id, t.Box, candidates[j].Confidence));
            }
        }
    }
}

// Rectangular Hungarian minimum-cost assignment, rows <= columns.
public static class Assignment
{
    public static int[] Solve(double[,] cost)
    {
        int n = cost.GetLength(0), m = cost.GetLength(1);
        if (n > m) throw new ArgumentException("rows must be <= columns");
        var u = new double[n + 1]; var v = new double[m + 1];
        var p = new int[m + 1]; var way = new int[m + 1];
        for (int i = 1; i <= n; i++)
        {
            p[0] = i; int j0 = 0;
            var min = Enumerable.Repeat(double.PositiveInfinity, m + 1).ToArray(); var used = new bool[m + 1];
            do
            {
                used[j0] = true; int i0 = p[j0], j1 = 0; double delta = double.PositiveInfinity;
                for (int j = 1; j <= m; j++) if (!used[j])
                {
                    double cur = cost[i0 - 1, j - 1] - u[i0] - v[j];
                    if (cur < min[j]) { min[j] = cur; way[j] = j0; }
                    if (min[j] < delta) { delta = min[j]; j1 = j; }
                }
                for (int j = 0; j <= m; j++) if (used[j]) { u[p[j]] += delta; v[j] -= delta; } else min[j] -= delta;
                j0 = j1;
            } while (p[j0] != 0);
            do { int j1 = way[j0]; p[j0] = p[j1]; j0 = j1; } while (j0 != 0);
        }
        var result = Enumerable.Repeat(-1, n).ToArray();
        for (int j = 1; j <= m; j++) if (p[j] != 0) result[p[j] - 1] = j - 1;
        return result;
    }
}

public sealed class SegmentBuilder
{
    private readonly Dictionary<int, Appearance> active = [];
    private readonly List<Appearance> finished = [];
    public void Add(TimeSpan time, IEnumerable<TrackedDetection> detections)
    {
        foreach (var d in detections)
        {
            if (active.TryGetValue(d.TrackId, out var previous))
            {
                if (time - previous.End <= TimeSpan.FromSeconds(.5)) { active[d.TrackId] = previous with { End = time }; continue; }
                finished.Add(previous);
            }
            active[d.TrackId] = new(d.TrackId, time, time);
        }
        foreach (var id in active.Where(p => time - p.Value.End > TimeSpan.FromSeconds(.5)).Select(p => p.Key).ToArray())
        { finished.Add(active[id]); active.Remove(id); }
    }
    public IReadOnlyList<Appearance> Finish() => finished.Concat(active.Values).OrderBy(s => s.Start).ThenBy(s => s.TrackId).ToArray();
}

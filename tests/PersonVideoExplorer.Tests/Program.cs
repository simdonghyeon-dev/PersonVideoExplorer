using PersonVideoExplorer.Core;
using OpenCvSharp;
using System.Diagnostics;

int checks = 0;
void Check(bool condition, string message) { if (!condition) throw new Exception("FAIL: " + message); checks++; Console.WriteLine("PASS: " + message); }
TimeSpan T(double seconds) => TimeSpan.FromSeconds(seconds);
Detection D(float x, float confidence = .9f) => new(new(x, 10, 60, 160), confidence);
var tracker = new MultiObjectTracker();
var first = tracker.Update(new[] { D(10), D(200) }, T(0));
var next = tracker.Update(new[] { D(202), D(12) }, T(.1));
Check(first.Count == 2 && first.Select(x => x.TrackId).Distinct().Count() == 2, "simultaneous people receive distinct IDs");
Check(next.Single(x => x.Box.X == 12).TrackId == first[0].TrackId, "reordered detections preserve IDs");
Check(tracker.Update(new[] { D(14, .2f) }, T(.2)).Single().TrackId == first[0].TrackId, "low confidence association preserves established track");
Check(new MultiObjectTracker().Update(new[] { D(10, .2f) }, T(0)).Count == 0, "low confidence alone cannot create track");
var segments = new SegmentBuilder();
segments.Add(T(0), first); segments.Add(T(.1), next);
segments.Add(T(.6), next); // exactly 0.5 seconds: same segment
Check(segments.Finish().Count == 2, "0.5-second boundary merges independently for two IDs");
segments.Add(T(1.101), next);
Check(segments.Finish().Count == 4, "gap greater than 0.5 seconds splits each person's segment");
Check(segments.Finish().All(s => s.End >= s.Start), "segment durations never negative");
Check(tracker.Update(new[] { D(10) }, T(2)).Single().TrackId > 2, "expired track re-entry creates new ID");
Check(VideoTime.Format(T(65.123)) == "01:05.123" && VideoTime.Format(T(3665.123)) == "01:01:05.123", "minute/hour timestamp formatting");
var clock = new FrameClock();
Check(clock.Read(1000) == T(0) && clock.Read(1040) == T(.04) && clock.Read(1280) == T(.28), "VFR timestamps normalize without accumulated FPS drift");
var timeline = new DetectionTimeline(new[] { new FrameDetection(T(0), 1, new(10, 20, 30, 40)), new FrameDetection(T(.1), 1, new(15, 20, 30, 40)) });
Check(timeline.TryGetAtOrBefore(1, T(.15), T(.1), out var currentBox) && currentBox.Box.X == 15, "overlay timeline returns latest selected-person box before playback time");
Check(!timeline.TryGetAtOrBefore(2, T(.15), T(.1), out _) && !timeline.TryGetAtOrBefore(1, T(.4), T(.2), out _), "overlay hides other people and stale boxes");
try { clock.Read(1280); throw new Exception("duplicate accepted"); } catch (InvalidDataException) { Check(true, "invalid timestamps rejected"); }
var assignment = Assignment.Solve(new double[,] { { .1, .2, .81, .81 }, { .11, .9, .81, .81 } });
Check(assignment.SequenceEqual(new[] { 1, 0 }), "global assignment avoids greedy conflict");
Check(AnalysisCompletion.GetWarning(150, 150) is null, "matching frame count does not raise a warning");
Check(AnalysisCompletion.GetWarning(80, 150) is not null, "early decoder stop requires completion review");
Check(AnalysisCompletion.GetWarning(150, 100) is not null, "estimated VFR count mismatch is not silently accepted");
Check(new[] { 0d, -1d, double.NaN, double.PositiveInfinity }.All(n => AnalysisCompletion.GetWarning(10, n) is not null), "missing or invalid frame count requires completion review");

// Two moving boxes cross, with alternating detection order and a short occlusion.
var moving = new MultiObjectTracker();
var movingSegments = new SegmentBuilder();
for (int i = 0; i <= 16; i++)
{
    var boxes = new List<Detection> { D(205 - 12 * i) };
    if (i is not (5 or 6)) boxes.Add(D(10 + 12 * i, i == 7 ? .2f : .9f));
    if (i % 2 == 0) boxes.Reverse();
    var tracked = moving.Update(boxes, T(i * .1));
    Check(tracked.Single(d => d.Box.X == 205 - 12 * i).TrackId == 2 &&
          (i is 5 or 6 || tracked.Single(d => d.Box.X == 10 + 12 * i).TrackId == 1),
          $"moving/crossing boxes preserve IDs at frame {i}");
    movingSegments.Add(T(i * .1), tracked);
}
Check(movingSegments.Finish().Count == 2 && movingSegments.Finish().All(s => s.Start == T(0) && s.End == T(1.6)), "short occlusion preserves both appearance intervals");
var noDetection = moving.Update(Array.Empty<Detection>(), T(1.8));
movingSegments.Add(T(1.8), noDetection);
Check(noDetection.Count == 0 && movingSegments.Finish().All(s => s.End == T(1.6)), "prediction alone does not extend appearance intervals");
if (args.Length >= 2)
{
    var model = Path.GetFullPath(args[0]); var video = Path.GetFullPath(args[1]);
    // Desktop startup initializes ORT before the shell dialog. Keep this environment
    // alive across repeated initialization and GC before creating a model session.
    InferenceRuntime.Initialize();
    InferenceRuntime.Initialize();
    GC.Collect();
    GC.WaitForPendingFinalizers();
    Check(true, "process-wide inference runtime initializes repeatedly before model loading");
    var analyzer = new VideoAnalyzer();
    var allocatedBefore = GC.GetTotalAllocatedBytes(true);
    var analysisWatch = Stopwatch.StartNew();
    var result = await analyzer.AnalyzeAsync(video, model, null, CancellationToken.None);
    analysisWatch.Stop();
    Console.WriteLine($"PERF {result.Frames} frames, {analysisWatch.Elapsed.TotalSeconds:F3} s, {result.Frames / analysisWatch.Elapsed.TotalSeconds:F1} fps, {(GC.GetTotalAllocatedBytes(true) - allocatedBefore) / 1024d / 1024:F1} MiB managed allocations (includes model initialization; ORT environment preinitialized)");
    foreach (var s in result.Segments) Console.WriteLine($"RESULT {s.Person}: {s.StartText} - {s.EndText}");
    Check(result.Segments.Select(s => s.TrackId).Distinct().Count() >= 2, "real ONNX + OpenCV MP4 produces two person tracks");
    Check(result.Segments.Any(a => result.Segments.Any(b => a.TrackId != b.TrackId && a.Start < b.End && b.Start < a.End)), "real inference produces overlapping independent person intervals");
    Check(result.Segments.All(s => s.Start.TotalSeconds >= .9), "video begins empty; detected start uses nonzero PTS");
    Check(result.FrameDetections.Count > 0 && result.FrameDetections.All(d => result.Segments.Any(s => s.TrackId == d.TrackId && d.Timestamp >= s.Start && d.Timestamp <= s.End)), "analysis retains each tracked frame box within its appearance interval");
    Check(result.Warning is null, "complete CFR fixture has no completion warning");
    using (var capture = new VideoCapture(video, VideoCaptureAPIs.FFMPEG))
    using (var frame = new Mat())
    using (var portrait = new Mat())
    using (var reused = new YoloxDetector(model))
    {
        capture.Set(VideoCaptureProperties.PosMsec, 2000);
        Check(capture.Read(frame) && !frame.Empty(), "reuse regression frame decodes");
        var original = reused.Detect(frame, default).ToArray();
        Cv2.Resize(frame, portrait, new Size(240, 600));
        var afterLandscape = reused.Detect(portrait, default).ToArray();
        using var fresh = new YoloxDetector(model);
        Check(afterLandscape.SequenceEqual(fresh.Detect(portrait, default)), "reused input clears padding when aspect ratio changes");
        Check(original.SequenceEqual(reused.Detect(frame, default)), "repeated inference preserves boxes and confidence");
    }
    using var cts = new CancellationTokenSource();
    var watch = Stopwatch.StartNew();
    try { await analyzer.AnalyzeAsync(video, model, new CancelProgress(cts), cts.Token); throw new Exception("cancel failed"); }
    catch (OperationCanceledException) { Check(watch.Elapsed.TotalSeconds < 10, "running analysis cancels after first progress report (<10 seconds)"); }
    try { await analyzer.AnalyzeAsync(video, model + ".missing", null, default); throw new Exception("missing model accepted"); }
    catch (FileNotFoundException ex) { Check(ex.Message.Contains("모델"), "missing model explains cause"); }
    if (args.Length >= 3)
    {
        var empty = await analyzer.AnalyzeAsync(args[2], model, null, default);
        Check(empty.Segments.Count == 0, "empty video returns zero person intervals");
    }
    if (args.Length >= 4)
    {
        using var cap = new VideoCapture(args[3], VideoCaptureAPIs.FFMPEG); using var frame = new Mat();
        var timestamps = new List<double>(); while (cap.Read(frame)) timestamps.Add(cap.Get(VideoCaptureProperties.PosMsec));
        var expected = File.ReadAllLines(args[3] + ".pts").Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Console.WriteLine($"VFR actual count={timestamps.Count}, expected={expected.Length}; actual={string.Join(",", timestamps.Take(8))}; expected={string.Join(",", expected.Take(8))}; last={timestamps.LastOrDefault()}/{expected[^1]}");
        Check(timestamps.Count == expected.Length && timestamps.Zip(expected).All(p => Math.Abs(p.First - p.Second) < .1), "OpenCV FFmpeg VFR PTS match fixture timestamps (<0.1 ms)");
        Check(timestamps.Zip(timestamps.Skip(1), (a,b) => Math.Round(b-a)).Distinct().Count() > 1, "VFR fixture contains unequal frame intervals");
        var vfr = await analyzer.AnalyzeAsync(args[3], model, null, default);
        Check(Math.Abs(vfr.LastTimestamp.TotalMilliseconds - expected[^1]) < .1, "full VFR analysis retains final presentation timestamp");
    }
    if (args.Length >= 5)
    {
        var reports = new RecordedProgress();
        var partial = await analyzer.AnalyzeAsync(args[4], model, reports, default);
        Check(partial.Frames > 0 && partial.Frames < result.Frames && partial.Warning is not null,
            "truncated MP4 returns readable frames with a completion warning");
        Check(reports.Values.Count > 0 && reports.Values.All(p => p.Percent != 100) && reports.Values[^1].Percent is null,
            "truncated analysis never reports 100 percent completion");
    }
}
Console.WriteLine($"ALL {checks} CHECKS PASSED");
sealed class CancelProgress(CancellationTokenSource cts) : IProgress<AnalysisProgress>
{ public void Report(AnalysisProgress value) => cts.Cancel(); }
sealed class RecordedProgress : IProgress<AnalysisProgress>
{
    public List<AnalysisProgress> Values { get; } = [];
    public void Report(AnalysisProgress value) => Values.Add(value);
}

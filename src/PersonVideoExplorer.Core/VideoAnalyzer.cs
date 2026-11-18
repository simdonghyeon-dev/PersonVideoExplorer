using OpenCvSharp;

namespace PersonVideoExplorer.Core;

public record AnalysisProgress(double? Percent, long Frames, TimeSpan Position);
public record AnalysisResult(IReadOnlyList<Appearance> Segments, long Frames, TimeSpan LastTimestamp, IReadOnlyList<FrameDetection> FrameDetections, string? Warning = null);

public static class AnalysisCompletion
{
    // FrameCount is an estimate, especially for VFR. A mismatch is a warning,
    // never proof of corruption; a match cannot prove the decoder reached clean EOF.
    public static string? GetWarning(long frames, double expectedFrames)
    {
        if (!double.IsFinite(expectedFrames) || expectedFrames <= 0)
            return "전체 분석 여부 확인 필요: 영상의 예상 프레임 수를 확인할 수 없습니다. 읽은 구간만 표시합니다.";
        if (Math.Abs(expectedFrames - frames) > .5)
            return $"전체 분석 여부 확인 필요: 예상 {expectedFrames:N0}프레임 중 {frames:N0}프레임을 읽었습니다. 중간 디코딩 실패 또는 영상 메타데이터의 추정 오차일 수 있습니다. 읽은 구간만 표시합니다.";
        return null;
    }
}

public sealed class FrameClock
{
    private double? origin, last;
    public TimeSpan Read(double milliseconds)
    {
        if (!double.IsFinite(milliseconds) || milliseconds < 0 || (last.HasValue && milliseconds <= last.Value))
            throw new InvalidDataException("영상 프레임 타임스탬프가 없거나 순서가 올바르지 않습니다. 정확한 구간을 보장할 수 없어 분석을 중단했습니다. MP4를 다시 내보내세요.");
        origin ??= milliseconds; last = milliseconds;
        return TimeSpan.FromMilliseconds(milliseconds - origin.Value);
    }
}

public sealed class VideoAnalyzer
{
    public Task<AnalysisResult> AnalyzeAsync(string video, string model, IProgress<AnalysisProgress>? progress, CancellationToken token)
        => Task.Run(() => Analyze(video, model, progress, token), token);
    private static AnalysisResult Analyze(string video, string model, IProgress<AnalysisProgress>? progress, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(video)) throw new FileNotFoundException($"영상 파일이 없습니다: {video}");
        using var detector = new YoloxDetector(model);
        using var capture = new VideoCapture(video, VideoCaptureAPIs.FFMPEG);
        if (!capture.IsOpened()) throw new InvalidDataException("영상을 열 수 없습니다. 손상된 MP4, 지원하지 않는 코덱 또는 파일 접근 권한을 확인하세요.");
        var tracker = new MultiObjectTracker(); var segments = new SegmentBuilder(); var clock = new FrameClock();
        var frameDetections = new List<FrameDetection>();
        using var frame = new Mat();
        long frames = 0; TimeSpan time = default; var reportWatch = System.Diagnostics.Stopwatch.StartNew();
        double expectedFrames = capture.FrameCount;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (!capture.Read(frame) || frame.Empty()) break;
            // FFmpeg CAP_PROP_POS_MSEC comes from decoded frame PTS/time_base, not frameIndex / FPS.
            time = clock.Read(capture.Get(VideoCaptureProperties.PosMsec));
            var detections = detector.Detect(frame, token);
            var tracked = tracker.Update(detections, time);
            segments.Add(time, tracked);
            foreach (var detection in tracked)
                frameDetections.Add(new(time, detection.TrackId, detection.Box));
            frames++;
            if (reportWatch.ElapsedMilliseconds >= 100 || frames == 1)
            {
                progress?.Report(new(double.IsFinite(expectedFrames) && expectedFrames > 0 ? Math.Min(99.9, frames * 100 / expectedFrames) : null, frames, time));
                reportWatch.Restart();
            }
        }
        token.ThrowIfCancellationRequested();
        if (frames == 0) throw new InvalidDataException("읽을 수 있는 영상 프레임이 없습니다. 파일 손상 또는 코덱을 확인하세요.");
        var warning = AnalysisCompletion.GetWarning(frames, expectedFrames);
        progress?.Report(new(warning is null ? 100 : null, frames, time));
        return new(segments.Finish(), frames, time, frameDetections.ToArray(), warning);
    }
}

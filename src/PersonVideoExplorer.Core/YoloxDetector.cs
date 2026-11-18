using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using OpenCvSharp;

namespace PersonVideoExplorer.Core;

public sealed class YoloxDetector : IDisposable
{
    private const int Size = 416;
    private readonly InferenceSession session;
    private readonly string inputName;
    // One detector is owned by one sequential analysis; its input buffer is reused.
    private readonly DenseTensor<float> tensor = new(new[] { 1, 3, Size, Size });
    public YoloxDetector(string path)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"사람 감지 모델을 찾을 수 없습니다. scripts/Download-Model.ps1을 실행하세요.\n모델 위치: {path}");
        using var options = new SessionOptions { IntraOpNumThreads = Math.Max(1, Environment.ProcessorCount / 2), GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL };
        session = new InferenceSession(path, options); // Default CPU execution provider.
        try
        {
            if (session.InputMetadata.Count != 1)
                throw new InvalidDataException("입력이 하나인 공식 YOLOX-Tiny 모델이 필요합니다.");
            inputName = session.InputMetadata.Keys.Single();
            if (!session.InputMetadata[inputName].Dimensions.SequenceEqual(new[] { 1, 3, Size, Size }))
                throw new InvalidDataException("공식 YOLOX-Tiny 416×416 ONNX 모델이 필요합니다.");
        }
        catch { session.Dispose(); throw; }
    }
    public IReadOnlyList<Detection> Detect(Mat frame, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        float ratio = Math.Min((float)Size / frame.Width, (float)Size / frame.Height);
        using var resized = new Mat();
        Cv2.Resize(frame, resized, new Size(Math.Max(1, (int)(frame.Width * ratio)), Math.Max(1, (int)(frame.Height * ratio))));
        var input = tensor.Buffer.Span;
        input.Fill(114);
        // Official model uses BGR, CHW, 0..255, top-left letterbox (no RGB/255 normalization).
        int height = resized.Height, width = resized.Width;
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int x = 0; x < width; x++)
            {
                var p = resized.At<Vec3b>(y, x);
                int offset = y * Size + x;
                input[offset] = p.Item0;
                input[Size * Size + offset] = p.Item1;
                input[2 * Size * Size + offset] = p.Item2;
            }
        }
        using var runOptions = new RunOptions();
        using var registration = cancellationToken.Register(() => runOptions.Terminate = true);
        try
        {
            using var outputs = session.Run(new[] { NamedOnnxValue.CreateFromTensor(inputName, tensor) }, session.OutputMetadata.Keys.ToArray(), runOptions);
            var output = outputs.First().AsTensor<float>();
            if (output.Rank != 3 || output.Dimensions[0] != 1 || output.Dimensions[1] != 3549 || output.Dimensions[2] != 85)
                throw new InvalidDataException("모델 출력이 [1,3549,85]가 아닙니다. 지정된 공식 모델을 사용하세요.");
            ReadOnlySpan<float> values = output is DenseTensor<float> dense ? dense.Buffer.Span : output.ToArray();
            var candidates = new List<Detection>(); int row = 0;
            foreach (int stride in new[] { 8, 16, 32 })
            for (int y = 0; y < Size / stride; y++)
            for (int x = 0; x < Size / stride; x++, row++)
            {
                int offset = row * 85;
                float score = values[offset + 4] * values[offset + 5]; // COCO class 0: person
                if (!float.IsFinite(score) || score < .1f) continue;
                float cx = (values[offset] + x) * stride / ratio, cy = (values[offset + 1] + y) * stride / ratio;
                float w = MathF.Exp(values[offset + 2]) * stride / ratio, h = MathF.Exp(values[offset + 3]) * stride / ratio;
                float left = Math.Clamp(cx - w / 2, 0, frame.Width), top = Math.Clamp(cy - h / 2, 0, frame.Height);
                float right = Math.Clamp(cx + w / 2, 0, frame.Width), bottom = Math.Clamp(cy + h / 2, 0, frame.Height);
                if (float.IsFinite(left + top + right + bottom) && right > left && bottom > top)
                    candidates.Add(new(new(left, top, right - left, bottom - top), score));
            }
            var kept = new List<Detection>();
            foreach (var d in candidates.OrderByDescending(d => d.Confidence))
                if (kept.All(k => k.Box.IoU(d.Box) <= .45f)) kept.Add(d);
            cancellationToken.ThrowIfCancellationRequested();
            return kept;
        }
        catch (OnnxRuntimeException) when (cancellationToken.IsCancellationRequested) { throw new OperationCanceledException(cancellationToken); }
    }
    public void Dispose() => session.Dispose();
}

using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PersonVideoExplorer.Core;

namespace PersonVideoExplorer.App;
public partial class MainWindow : Window
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private CancellationTokenSource? analysisCancellation;
    private DetectionTimeline? detectionTimeline;
    private string? videoPath;
    private int? selectedTrackId;
    private TimeSpan? segmentEnd;
    private int playbackRequestVersion;
    private bool updatingSeek, mediaReady, closeAfterCancel;
    public MainWindow()
    {
        InitializeComponent();
        timer.Tick += (_, _) => { if (mediaReady) UpdatePosition(); };
        timer.Start();
        // Optional command-line video simplifies opening local files and acceptance testing.
        Loaded += (_, _) => { var args = Environment.GetCommandLineArgs(); if (args.Length > 1 && File.Exists(args[1])) OpenVideo(args[1]); };
    }
    private void Open_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "MP4 영상 (*.mp4)|*.mp4", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) OpenVideo(dialog.FileName);
    }
    private void OpenVideo(string path)
    {
        segmentEnd = null; playbackRequestVersion++;
        Player.Close(); mediaReady = false; PlayButton.IsEnabled = PauseButton.IsEnabled = Seek.IsEnabled = false;
        detectionTimeline = null; selectedTrackId = null;
        DetectionBox.Visibility = DetectionLabel.Visibility = Visibility.Collapsed;
        videoPath = path; FileLabel.Text = Path.GetFileName(path); Results.ItemsSource = null;
        WarningLabel.Text = ""; WarningLabel.Visibility = Visibility.Collapsed;
        EmptyLabel.Text = "분석 결과가 여기에 표시됩니다."; EmptyLabel.Visibility = Visibility.Visible;
        AnalyzeButton.IsEnabled = true; PreviewHint.Visibility = Visibility.Visible;
        updatingSeek = true; Seek.Value = 0; updatingSeek = false; TimeLabel.Text = "00:00.000 / 00:00.000";
        StatusLabel.Text = "영상 여는 중…";
        Player.Source = new Uri(Path.GetFullPath(path)); Player.Play(); Player.Pause();
    }
    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        if (!Player.NaturalDuration.HasTimeSpan) { ShowError("영상 재생 길이를 읽을 수 없습니다."); return; }
        mediaReady = true; PreviewHint.Visibility = Visibility.Collapsed;
        Seek.Maximum = Math.Max(.001, Player.NaturalDuration.TimeSpan.TotalSeconds);
        PlayButton.IsEnabled = PauseButton.IsEnabled = Seek.IsEnabled = true;
        StatusLabel.Text = "영상을 재생하거나 분석을 시작하세요."; UpdatePosition();
    }
    private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        segmentEnd = null; playbackRequestVersion++;
        mediaReady = false; PlayButton.IsEnabled = PauseButton.IsEnabled = Seek.IsEnabled = false;
        ShowError($"미리보기를 재생할 수 없습니다. MP4 손상 여부와 Windows 코덱을 확인하세요. H.264/AAC MP4를 권장합니다.\n{e.ErrorException.Message}");
    }
    private void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        Player.Pause();
        UpdatePosition();
        segmentEnd = null;
    }
    private void Play_Click(object sender, RoutedEventArgs e)
    {
        if (!mediaReady) return;
        segmentEnd = null; playbackRequestVersion++;
        Player.Play();
    }
    private void Pause_Click(object sender, RoutedEventArgs e)
    {
        playbackRequestVersion++;
        Player.Pause();
    }
    private void Seek_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingSeek || !mediaReady) return;
        segmentEnd = null; playbackRequestVersion++;
        Player.Position = TimeSpan.FromSeconds(e.NewValue);
        UpdatePosition();
    }
    private void UpdatePosition()
    {
        if (segmentEnd is TimeSpan end && Player.Position >= end)
        {
            segmentEnd = null;
            Player.Pause();
            Player.Position = end;
            StatusLabel.Text = $"구간 재생 완료 · {VideoTime.Format(end)}에서 일시정지";
        }
        updatingSeek = true;
        if (!Seek.IsMouseCaptureWithin) Seek.Value = Player.Position.TotalSeconds;
        updatingSeek = false;
        TimeLabel.Text = $"{VideoTime.Format(Player.Position)} / {VideoTime.Format(Player.NaturalDuration.TimeSpan)}";
        UpdateDetectionOverlay();
    }
    private void DetectionOverlay_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateDetectionOverlay();
    private void UpdateDetectionOverlay()
    {
        if (!mediaReady || detectionTimeline is null || selectedTrackId is null ||
            Player.NaturalVideoWidth <= 0 || Player.NaturalVideoHeight <= 0 ||
            DetectionOverlay.ActualWidth <= 0 || DetectionOverlay.ActualHeight <= 0 ||
            !detectionTimeline.TryGetAtOrBefore(selectedTrackId.Value, Player.Position, TimeSpan.FromSeconds(.5), out var detection))
        {
            DetectionBox.Visibility = DetectionLabel.Visibility = Visibility.Collapsed;
            return;
        }

        double scale = Math.Min(DetectionOverlay.ActualWidth / Player.NaturalVideoWidth,
            DetectionOverlay.ActualHeight / Player.NaturalVideoHeight);
        double offsetX = (DetectionOverlay.ActualWidth - Player.NaturalVideoWidth * scale) / 2;
        double offsetY = (DetectionOverlay.ActualHeight - Player.NaturalVideoHeight * scale) / 2;
        double left = offsetX + detection.Box.X * scale;
        double top = offsetY + detection.Box.Y * scale;
        DetectionBox.Width = detection.Box.Width * scale;
        DetectionBox.Height = detection.Box.Height * scale;
        Canvas.SetLeft(DetectionBox, left);
        Canvas.SetTop(DetectionBox, top);
        DetectionLabel.Text = $"사람 {detection.TrackId}";
        Canvas.SetLeft(DetectionLabel, left);
        Canvas.SetTop(DetectionLabel, Math.Max(offsetY, top - 24));
        DetectionBox.Visibility = DetectionLabel.Visibility = Visibility.Visible;
    }
    private async void Analyze_Click(object sender, RoutedEventArgs e)
    {
        if (videoPath is null || analysisCancellation is not null) return;
        using var cancellation = new CancellationTokenSource(); analysisCancellation = cancellation;
        OpenButton.IsEnabled = AnalyzeButton.IsEnabled = false; CancelButton.IsEnabled = true;
        CancelButton.Visibility = Progress.Visibility = Visibility.Visible; Progress.Value = 0; Progress.IsIndeterminate = true;
        detectionTimeline = null; selectedTrackId = null;
        DetectionBox.Visibility = DetectionLabel.Visibility = Visibility.Collapsed;
        Results.ItemsSource = null; EmptyLabel.Text = "분석 중…"; EmptyLabel.Visibility = Visibility.Visible;
        WarningLabel.Text = ""; WarningLabel.Visibility = Visibility.Collapsed;
        StatusLabel.Text = "모델 및 영상 준비 중…";
        var progress = new Progress<AnalysisProgress>(p =>
        {
            if (analysisCancellation != cancellation || cancellation.IsCancellationRequested) return;
            Progress.IsIndeterminate = p.Percent is null; Progress.Value = p.Percent ?? 0;
            StatusLabel.Text = $"분석 중 {p.Percent?.ToString("F1") ?? "—"}% · {p.Frames:N0} 프레임 · {VideoTime.Format(p.Position)}";
        });
        try
        {
            var result = await new VideoAnalyzer().AnalyzeAsync(videoPath, Path.Combine(AppContext.BaseDirectory, "models", "yolox_tiny.onnx"), progress, cancellation.Token);
            detectionTimeline = new DetectionTimeline(result.FrameDetections);
            Results.ItemsSource = result.Segments;
            WarningLabel.Text = result.Warning ?? "";
            WarningLabel.Visibility = result.Warning is null ? Visibility.Collapsed : Visibility.Visible;
            EmptyLabel.Text = result.Warning is null ? "감지된 사람 없음" : "읽은 구간에서 감지된 사람 없음";
            EmptyLabel.Visibility = result.Segments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            var summary = $"{result.Segments.Select(s => s.TrackId).Distinct().Count()}개 사람 트랙 · {result.Segments.Count}개 구간 · {result.Frames:N0} 프레임";
            StatusLabel.Text = result.Warning is null ? $"분석 완료 · {summary}" : $"분석 종료 · 전체 분석 여부 확인 필요 · {summary}";
        }
        catch (OperationCanceledException) { EmptyLabel.Text = "분석이 취소되었습니다."; StatusLabel.Text = "분석 취소 완료 · 부분 결과는 저장하지 않았습니다."; }
        catch (Exception ex) { EmptyLabel.Text = "분석하지 못했습니다."; ShowError(ex.Message); }
        finally
        {
            analysisCancellation = null; OpenButton.IsEnabled = AnalyzeButton.IsEnabled = true;
            CancelButton.Visibility = Progress.Visibility = Visibility.Collapsed;
            if (closeAfterCancel) Close();
        }
    }
    private void Cancel_Click(object sender, RoutedEventArgs e)
    { analysisCancellation?.Cancel(); CancelButton.IsEnabled = false; StatusLabel.Text = "분석 취소 중…"; }
    private void Results_Click(object sender, MouseButtonEventArgs e)
    {
        DependencyObject? element = e.OriginalSource as DependencyObject;
        while (element is not null && element is not DataGridRow) element = VisualTreeHelper.GetParent(element);
        if (element is DataGridRow { Item: Appearance segment }) PlaySegment(segment);
    }
    private void Results_KeyDown(object sender, KeyEventArgs e)
    { if (e.Key == Key.Enter && Results.SelectedItem is Appearance segment) { PlaySegment(segment); e.Handled = true; } }
    private void PlaySegment(Appearance segment)
    {
        if (!mediaReady) { ShowError("미리보기를 재생할 수 없어 구간 이동을 실행하지 못했습니다. Windows에서 재생 가능한 코덱인지 확인하세요."); return; }
        selectedTrackId = segment.TrackId;
        segmentEnd = null;
        int requestVersion = ++playbackRequestVersion;
        // Let the WPF media state transition to Play before applying a seek.
        // Otherwise the first Play after opening can overwrite the pending position.
        var source = Player.Source;
        Player.Play();
        Dispatcher.BeginInvoke(DispatcherPriority.ContextIdle, new Action(() =>
        {
            if (!mediaReady || Player.Source != source || playbackRequestVersion != requestVersion) return;
            Player.Position = segment.Start;
            segmentEnd = segment.End;
            UpdatePosition();
        }));
        StatusLabel.Text = $"{segment.Person} · {segment.StartText} ~ {segment.EndText} 구간 재생";
    }
    private void ShowError(string message) { StatusLabel.Text = message; MessageBox.Show(this, message, "Person Video Explorer", MessageBoxButton.OK, MessageBoxImage.Warning); }
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (analysisCancellation is not null) { e.Cancel = true; closeAfterCancel = true; analysisCancellation.Cancel(); StatusLabel.Text = "분석을 취소하고 종료하는 중…"; return; }
        timer.Stop(); Player.Close();
    }
}

using Microsoft.ML.OnnxRuntime;

namespace PersonVideoExplorer.Core;

public static class InferenceRuntime
{
    /// <summary>
    /// Initializes the process-wide inference environment. Desktop hosts should call
    /// this before opening native shell dialogs, which load third-party extensions.
    /// No model or video is loaded. OrtEnv owns a process-wide singleton; do not dispose it here.
    /// </summary>
    public static void Initialize() => _ = OrtEnv.Instance();
}

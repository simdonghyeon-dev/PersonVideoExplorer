using System.Windows;
using PersonVideoExplorer.Core;
namespace PersonVideoExplorer.App;
public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        try
        {
            // Initialize before StartupUri creates the window and before OpenFileDialog.
            // On affected machines, first ORT initialization after the shell dialog
            // caused a fatal CLR access violation (ordinary catch cannot recover it).
            InferenceRuntime.Initialize();
        }
        catch (Exception ex)
        {
            MessageBox.Show($"분석 엔진을 초기화하지 못했습니다.\n{ex.Message}",
                "Person Video Explorer", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }
        base.OnStartup(e);
    }
}

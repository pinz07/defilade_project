using System.Windows;
using DefiladeReconAssistant.ViewModels;
using DefiladeReconAssistant.Views;

namespace DefiladeReconAssistant;

public partial class App : Application
{
    private MainViewModel? _viewModel;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _viewModel = new MainViewModel();
        var mainWindow = new MainWindow
        {
            DataContext = _viewModel
        };
        _viewModel.AttachMainWindow(mainWindow);
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Dispose();
        _viewModel = null;
        base.OnExit(e);
    }
}

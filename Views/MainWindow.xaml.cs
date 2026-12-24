using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using DefiladeReconAssistant.Services;
using DefiladeReconAssistant.ViewModels;

namespace DefiladeReconAssistant.Views;

public partial class MainWindow : Window
{
    private MainViewModel? _boundVm;

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        DataContextChanged += OnDataContextChanged;
        Closed += OnWindowClosed;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        if (DataContext is MainViewModel vm)
        {
            ApplyWindowOpacity(vm.WindowOpacityPercent);
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_boundVm is not null)
        {
            _boundVm.PropertyChanged -= OnViewModelPropertyChanged;
        }

        _boundVm = e.NewValue as MainViewModel;
        if (_boundVm is not null)
        {
            _boundVm.PropertyChanged += OnViewModelPropertyChanged;
            ApplyWindowOpacity(_boundVm.WindowOpacityPercent);
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.WindowOpacityPercent) && _boundVm is not null)
        {
            ApplyWindowOpacity(_boundVm.WindowOpacityPercent);
        }
    }

    private void ApplyWindowOpacity(int opacityPercent)
    {
        IntPtr hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        int clamped = Math.Clamp(opacityPercent, 35, 100);
        nint exStyle = WinApi.GetWindowLongAuto(hwnd, WinApi.GWL_EXSTYLE);
        if ((exStyle & WinApi.WS_EX_LAYERED) == 0)
        {
            WinApi.SetWindowLongAuto(hwnd, WinApi.GWL_EXSTYLE, exStyle | WinApi.WS_EX_LAYERED);
        }

        byte alpha = (byte)Math.Round(clamped / 100.0 * 255.0);
        WinApi.SetLayeredWindowAttributes(hwnd, 0, alpha, WinApi.LWA_ALPHA);
    }

    private void OnNumericBoxKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && sender is TextBox tb)
        {
            BindingExpression? expr = tb.GetBindingExpression(TextBox.TextProperty);
            expr?.UpdateSource();
            Keyboard.ClearFocus();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_boundVm is not null)
        {
            _boundVm.PropertyChanged -= OnViewModelPropertyChanged;
        }
        if (DataContext is MainViewModel vm)
        {
            vm.Dispose();
        }
    }
}

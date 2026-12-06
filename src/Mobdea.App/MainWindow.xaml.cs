using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using Mobdea.App.Services;
using Mobdea.App.ViewModels;

namespace Mobdea.App;

public partial class MainWindow : Window
{
    private readonly ShellViewModel _viewModel;
    private WindowState _preImmersiveState = WindowState.Normal;
    private Rect _preImmersiveBounds;
    private bool _preImmersiveTopmost;
    private bool _wasImmersive;
    private bool _immersiveTransitioning;
    private bool _closeApproved;
    private bool _closeSaveRunning;

    public MainWindow(ShellViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;

        SourceInitialized += OnSourceInitialized;
        StateChanged += OnStateChanged;
        Loaded += OnLoaded;
        viewModel.PropertyChanged += ViewModelOnPropertyChanged;
        viewModel.Player.FullscreenRequested += (_, _) => SetImmersive(!_viewModel.IsImmersive);
        PreviewKeyDown += OnPreviewKeyDown;
        Closing += OnClosing;
    }

    public void SetImmersive(bool immersive)
    {
        if (_viewModel.IsImmersive == immersive) return;
        if (_immersiveTransitioning) return;

        // Fullscreen changes WindowChrome, bounds, topmost and native layout.
        // Rapid double-clicks / Alt+Enter repeats must not interleave those
        // transitions (which can recreate the video host and restart libmpv).
        _immersiveTransitioning = true;
        try
        {
            _viewModel.IsImmersive = immersive;
        }
        finally
        {
            _ = ReleaseImmersiveLockAsync();
        }
    }

    private async Task ReleaseImmersiveLockAsync()
    {
        await Task.Delay(350);
        _immersiveTransitioning = false;
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closeApproved) return;

        // Flush history and detach the engine before the window closes. The
        // Closing event itself cannot await: WPF forbids calling Close() while
        // the event is still unwinding. Cancel this attempt, then close from a
        // later dispatcher turn after the async save/detach completes.
        e.Cancel = true;
        if (_closeSaveRunning) return;
        _closeSaveRunning = true;

        Dispatcher.BeginInvoke(new Action(async () =>
        {
            try
            {
                await _viewModel.Player.SaveHistoryNowAsync();
                await _viewModel.Player.DetachAsync(keepPlaylist: true);
            }
            catch
            {
                // Closing must still complete if history I/O fails.
            }

            _closeApproved = true;
            try
            {
                Close();
            }
            catch
            {
                // The window may already be gone.
            }
        }), DispatcherPriority.Background);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            await _viewModel.StartAsync();
            ApplyViewportLayout();
            if (Environment.GetCommandLineArgs().Contains("--minimized", StringComparer.OrdinalIgnoreCase))
            {
                WindowState = WindowState.Minimized;
            }
        }
        catch
        {
            // Startup failures are logged by the view models.
        }
    }

    private void ViewModelOnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ShellViewModel.IsImmersive))
        {
            ApplyImmersive(_viewModel.IsImmersive);
            ApplyViewportLayout();
        }
        else if (e.PropertyName == nameof(ShellViewModel.CurrentViewModel))
        {
            AnimatePage();
            ApplyViewportLayout();
        }
    }

    private void AnimatePage()
    {
        PageHost.Opacity = 0;
        var transform = new TranslateTransform(0, 10);
        PageHost.RenderTransform = transform;
        PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        transform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(260))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    private void ApplyImmersive(bool immersive)
    {
        if (immersive == _wasImmersive) return;
        _wasImmersive = immersive;

        if (immersive)
        {
            _preImmersiveState = WindowState;
            _preImmersiveBounds = WindowState == WindowState.Maximized
                ? RestoreBounds
                : new Rect(Left, Top, Width, Height);
            _preImmersiveTopmost = Topmost;

            // Keep WindowChrome, ResizeMode and WindowState untouched. Replacing
            // the chrome or toggling resize mode forces non-client/DWM work that
            // makes the native video HWND go black for several frames.
            Topmost = true;
            GoTrueFullscreen();
            RootBorder.BorderThickness = new Thickness(0);
            Activate();
            Focus();
            SetFocus(new WindowInteropHelper(this).Handle);
            return;
        }

        Topmost = _preImmersiveTopmost;
        WindowState = WindowState.Normal;

        if (_preImmersiveBounds.Width > 0 && _preImmersiveBounds.Height > 0)
        {
            Left = _preImmersiveBounds.Left;
            Top = _preImmersiveBounds.Top;
            Width = _preImmersiveBounds.Width;
            Height = _preImmersiveBounds.Height;
        }

        if (_preImmersiveState == WindowState.Maximized)
        {
            WindowState = WindowState.Maximized;
        }

        RootBorder.BorderThickness = WindowState == WindowState.Maximized
            ? new Thickness(0)
            : new Thickness(1);
    }

    private void ApplyViewportLayout()
    {
        var playerMode = _viewModel.CurrentPage == PageKey.Player;
        var immersive = _viewModel.IsImmersive;
        var wideViewport = playerMode || immersive;

        // During player/fullscreen mode the sidebar gets no column width at all;
        // simply hiding it would leave the fixed 252 px gap on the left.
        SidebarContainer.Visibility = wideViewport ? Visibility.Collapsed : Visibility.Visible;
        SidebarColumn.Width = wideViewport ? new GridLength(0) : new GridLength(252);
        Grid.SetColumn(PlayerViewportContainer, wideViewport ? 0 : 1);
        Grid.SetColumnSpan(PlayerViewportContainer, wideViewport ? 2 : 1);
        PlayerViewportContainer.Margin = new Thickness(0);
        PlayerViewportContainer.Background = wideViewport ? Brushes.Black : Brushes.Transparent;
        PageHost.Margin = wideViewport ? new Thickness(0) : new Thickness(0, 8, 0, 0);
    }

    private void GoTrueFullscreen()
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;

        var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero) return;

        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return;

        var width = info.Monitor.Right - info.Monitor.Left;
        var height = info.Monitor.Bottom - info.Monitor.Top;
        // Do not pass SWP_FRAMECHANGED: it invalidates the non-client frame and
        // contributes to the black frame when the video host is resized.
        SetWindowPos(handle, HwndTopmost,
            info.Monitor.Left, info.Monitor.Top, width, height,
            SwpShowWindow);
    }

    private static WindowChrome CreateWindowChrome(double captionHeight, double resizeBorder, double cornerRadius) =>
        new()
        {
            CaptionHeight = captionHeight,
            ResizeBorderThickness = new Thickness(resizeBorder),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(cornerRadius),
            UseAeroCaptionButtons = false
        };

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        try
        {
            var handle = new WindowInteropHelper(this).Handle;
            var dark = 1;
            DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            var corner = 2;
            DwmSetWindowAttribute(handle, 33, ref corner, sizeof(int));
        }
        catch
        {
            // Older Windows builds simply keep square corners.
        }
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (MaximizeGlyph is null) return;
        MaximizeGlyph.Data = WindowState == WindowState.Maximized
            ? Geometry.Parse("M7 7h10v10H7z M10 4h10v10")
            : Geometry.Parse("M5 5h14v14H5z");
        RootBorder.BorderThickness = WindowState == WindowState.Maximized ? new Thickness(0) : new Thickness(1);
    }

    private void TitleBar_OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleMaximize();
            return;
        }

        if (e.ButtonState == MouseButtonState.Pressed)
        {
            try
            {
                DragMove();
            }
            catch { }
        }
    }

    private void MinimizeButton_OnClick(object sender, RoutedEventArgs e) =>
        WindowState = WindowState.Minimized;

    private void MaximizeButton_OnClick(object sender, RoutedEventArgs e) => ToggleMaximize();

    private void CloseButton_OnClick(object sender, RoutedEventArgs e) => Close();

    private void ToggleMaximize() =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var focused = Keyboard.FocusedElement;
        var typing = focused is TextBoxBase;

        if (e.Key == Key.Escape && _viewModel.IsImmersive)
        {
            SetImmersive(false);
            e.Handled = true;
            return;
        }

        if (_viewModel.CurrentPage != PageKey.Player || typing) return;
        var player = _viewModel.Player;

        switch (e.Key)
        {
            case Key.Space:
                player.TogglePause();
                e.Handled = true;
                break;
            case Key.Left:
                player.SeekBy(e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Shift) ? -30 : -5);
                e.Handled = true;
                break;
            case Key.Right:
                player.SeekBy(e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Shift) ? 30 : 5);
                e.Handled = true;
                break;
            case Key.F11:
                SetImmersive(!_viewModel.IsImmersive);
                e.Handled = true;
                break;
            case Key.Enter when e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Alt):
                SetImmersive(!_viewModel.IsImmersive);
                e.Handled = true;
                break;
            case Key.Tab when _viewModel.IsImmersive:
                _viewModel.Player.RequestHudToggle();
                e.Handled = true;
                break;
            case Key.I when e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Control):
                player.ToggleInfoCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.O when e.KeyboardDevice.Modifiers.HasFlag(ModifierKeys.Control):
                player.OpenFiles();
                e.Handled = true;
                break;
        }
    }

    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpFrameChanged = 0x0020;
    private static readonly IntPtr HwndTopmost = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr window);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}

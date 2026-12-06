using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Mobdea.App.ViewModels;

namespace Mobdea.App.Views;

public partial class PlayerView : UserControl
{
    private readonly DispatcherTimer _hudTimer;
    private readonly DispatcherTimer _positionTimer;
    private readonly DispatcherTimer _singleClickTimer;
    private readonly LowLevelMouseProc _mouseHookProc;
    private IntPtr _mouseHook;
    private bool _attached;
    private bool _unloaded;
    private Point _lastCursor = new(double.NaN, double.NaN);
    private DateTime _lastMovement = DateTime.UtcNow;
    private Window? _owner;
    private PlayerViewModel? _viewModel;
    private bool _pendingSingleClick;
    private bool _isHudOpen;
    private DateTime _hudRevealAllowedAt = DateTime.MinValue;
    private DateTime _lastClickAt = DateTime.MinValue;
    private Point _lastClickPoint;
    private readonly int _doubleClickMilliseconds = Math.Min(GetDoubleClickTime(), 400);

    public PlayerView()
    {
        InitializeComponent();

        _hudTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(160)
        };
        _hudTimer.Tick += HudTimer_OnTick;

        _positionTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(400)
        };
        _positionTimer.Tick += (_, _) => UpdateHudPosition();

        // libmpv renders in a child HWND, so WPF never receives its mouse
        // events. A low-level mouse hook is the reliable way to distinguish a
        // single click (pause) from a double click (fullscreen). It is only
        // installed while this player view is loaded.
        _mouseHookProc = MouseHookCallback;
        _singleClickTimer = new DispatcherTimer(DispatcherPriority.Input)
        {
            Interval = TimeSpan.FromMilliseconds(_doubleClickMilliseconds)
        };
        _singleClickTimer.Tick += SingleClickTimer_OnTick;

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
        DataContextChanged += OnDataContextChanged;
        VideoHost.HandleCreated += OnVideoHandleCreated;
        VideoHost.SizeChanged += (_, _) => UpdateHudPosition();
        VideoArea.SizeChanged += (_, _) => UpdateHudPosition();
        FullscreenHud.Root.SizeChanged += (_, _) => UpdateHudPosition();
        TopToolbarRoot.SizeChanged += (_, _) => UpdateTopToolbarPosition();

    }

    // WPF airspace note: libmpv renders into a native HwndHost, which always
    // draws above WPF content in the same HWND. The HUD is therefore an owned,
    // non-topmost Popup anchored to the video; it is not a cross-application
    // window. CanShowHud() and the owner events below keep it scoped to this
    // MainWindow's visibility, activation and foreground state.
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        _unloaded = false;
        _owner = Window.GetWindow(this);
        UpdateHudPlacement();
        if (_owner is not null)
        {
            _owner.Deactivated += Owner_OnDeactivated;
            _owner.StateChanged += Owner_OnStateChanged;
            _owner.IsVisibleChanged += Owner_OnIsVisibleChanged;
            _owner.LocationChanged += Owner_OnLocationChanged;
            _owner.SizeChanged += Owner_OnLocationChanged;
        }

        InstallMouseHook();

        if (VideoHost.Handle != IntPtr.Zero && !_attached)
        {
            await AttachAsync();
        }

        _hudTimer.Start();
        _positionTimer.Start();
    }

    private async void OnUnloaded(object sender, RoutedEventArgs e)
    {
        _unloaded = true;
        _attached = false;
        _hudTimer.Stop();
        _positionTimer.Stop();
        _singleClickTimer.Stop();
        _pendingSingleClick = false;
        CloseHudOverlays();
        UninstallMouseHook();
        SetHudOpen(false);
        TopToolbarPopup.IsOpen = false;

        if (_owner is not null)
        {
            _owner.Deactivated -= Owner_OnDeactivated;
            _owner.StateChanged -= Owner_OnStateChanged;
            _owner.IsVisibleChanged -= Owner_OnIsVisibleChanged;
            _owner.LocationChanged -= Owner_OnLocationChanged;
            _owner.SizeChanged -= Owner_OnLocationChanged;
        }

        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= ViewModel_OnPropertyChanged;
            _viewModel.HudToggleRequested -= ViewModel_OnHudToggleRequested;
            await _viewModel.DetachAsync(keepPlaylist: true);
        }
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= ViewModel_OnPropertyChanged;
        }

        _viewModel = e.NewValue as PlayerViewModel;
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged += ViewModel_OnPropertyChanged;
            _viewModel.HudToggleRequested += ViewModel_OnHudToggleRequested;
            FullscreenHudPopup.DataContext = _viewModel;
            TopToolbarPopup.DataContext = _viewModel;
            DockedHud.HudToggleRequested += HudView_OnHudToggleRequested;
            FullscreenHud.HudToggleRequested += HudView_OnHudToggleRequested;
            UpdateHudPlacement();
        }
    }

    private void ViewModel_OnHudToggleRequested(object? sender, EventArgs e) =>
        ToggleFullscreenHud();

    private void HudView_OnHudToggleRequested(object? sender, EventArgs e) =>
        ToggleFullscreenHud();

    private void ToggleFullscreenHud()
    {
        if (_viewModel?.IsImmersive != true) return;
        if (_isHudOpen)
        {
            SetHudOpen(false);
            return;
        }

        ShowHud(force: true);
    }

    private async void OnVideoHandleCreated(object? sender, EventArgs e)
    {
        if (!_attached && !_unloaded)
        {
            await AttachAsync();
        }
    }

    private async Task AttachAsync()
    {
        if (_viewModel is null || VideoHost.Handle == IntPtr.Zero) return;
        _attached = false;
        await _viewModel.AttachAsync(VideoHost.Handle);
        _attached = _viewModel.IsEngineAvailable;
    }

    private void ViewModel_OnPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_viewModel is null) return;
        if (e.PropertyName is nameof(PlayerViewModel.ShowVideoSurface) or nameof(PlayerViewModel.HasMedia))
        {
            if (_viewModel.ShowVideoSurface)
            {
                if (!_viewModel.IsImmersive) DockedHud.Visibility = Visibility.Visible;
            }
            else
            {
                SetHudOpen(false);
            }
        }

        if (e.PropertyName is nameof(PlayerViewModel.IsInfoOpen) or nameof(PlayerViewModel.IsNetworkDialogOpen))
        {
            if (_viewModel.IsOverlayOpen)
            {
                SetHudOpen(false);
                TopToolbarPopup.IsOpen = false;
            }
        }

        if (e.PropertyName == nameof(PlayerViewModel.IsImmersive))
        {
            if (!_viewModel.IsImmersive) TopToolbarPopup.IsOpen = false;
            UpdateHudPlacement();
        }

        if (e.PropertyName == nameof(PlayerViewModel.IsPlaying))
        {
            _lastMovement = DateTime.UtcNow;
        }
    }

    private void HudTimer_OnTick(object? sender, EventArgs e)
    {
        if (_unloaded || _viewModel is null) return;

        // Windowed controls are a persistent dock, not an auto-hide overlay.
        if (!_viewModel.IsImmersive) return;

        if (!_viewModel.ShowVideoSurface || !CanShowHud())
        {
            SetHudOpen(false);
            return;
        }

        if (!GetCursorPos(out var cursor)) return;

        var screenPoint = new Point(cursor.X, cursor.Y);
        Point local;
        bool insideVideo;
        try
        {
            local = VideoArea.PointFromScreen(screenPoint);
            insideVideo = local.X >= 0 && local.Y >= 0 &&
                          local.X <= VideoArea.ActualWidth && local.Y <= VideoArea.ActualHeight;
        }
        catch
        {
            return;
        }

        UpdateTopToolbarVisibility(insideVideo, local);

        // Reveal range: the bottom strip of the video, or the HUD itself.
        // Entering it shows the overlay; leaving it hides the overlay. The
        // native video HWND is never resized by this behavior.
        var overHud = FullscreenHud.IsMouseOver;
        var inBottomRange = insideVideo &&
                            local.Y >= VideoArea.ActualHeight - 120 &&
                            DateTime.UtcNow >= _hudRevealAllowedAt;

        if (overHud || inBottomRange)
        {
            ShowHud(force: true);
            _lastMovement = DateTime.UtcNow;
        }
        else if (_isHudOpen)
        {
            SetHudOpen(false);
        }
    }

    private void ShowHud(bool force = false)
    {
        if (_viewModel is null) return;
        if (!_viewModel.IsImmersive)
        {
            SetHudOpen(true);
            return;
        }

        if (!force && DateTime.UtcNow < _hudRevealAllowedAt) return;
        if (!_viewModel.ShowVideoSurface || _viewModel.IsOverlayOpen || !CanShowHud()) return;
        SetHudOpen(true);
        _hudTimer.Start();
    }

    private void SetHudOpen(bool open)
    {
        if (_viewModel is null) return;

        if (!_viewModel.IsImmersive)
        {
            // Windowed mode: docked bar is always visible; no Popup overlay.
            DockedHud.Visibility = Visibility.Visible;
            DockedBarRoot.Visibility = Visibility.Visible;
            FullscreenHudPopup.IsOpen = false;
            FullscreenHud.Visibility = Visibility.Collapsed;
            _isHudOpen = true;
            _viewModel.SetHudVisible(false);
            return;
        }

        if (open && (!_viewModel.ShowVideoSurface || !CanShowHud())) return;
        _isHudOpen = open;
        if (open)
        {
            DockedHud.Visibility = Visibility.Collapsed;
            DockedBarRoot.Visibility = Visibility.Collapsed;
            FullscreenHud.Visibility = Visibility.Visible;
            FullscreenHud.SetFullscreen();
            FullscreenHudPopup.IsOpen = true;
            FullscreenHud.UpdateLayout();
            UpdateHudPosition();
        }
        else
        {
            FullscreenHudPopup.IsOpen = false;
            FullscreenHud.Visibility = Visibility.Collapsed;
            DockedBarRoot.Visibility = Visibility.Collapsed;
        }
        _viewModel.SetHudVisible(open);
    }

    private void UpdateHudPlacement()
    {
        if (_viewModel is null) return;

        if (_viewModel.IsImmersive)
        {
            DockedHud.Visibility = Visibility.Collapsed;
            DockedBarRoot.Visibility = Visibility.Collapsed;
            FullscreenHud.Visibility = Visibility.Collapsed;
            FullscreenHudPopup.IsOpen = false;
            _lastCursor = new Point(double.NaN, double.NaN);
            _lastMovement = DateTime.UtcNow;
            _hudRevealAllowedAt = DateTime.UtcNow.AddMilliseconds(350);
            _isHudOpen = false;
            _viewModel.SetHudVisible(false);
        }
        else
        {
            DockedHud.SetDocked();
            DockedHud.Visibility = Visibility.Visible;
            DockedBarRoot.Visibility = Visibility.Visible;
            FullscreenHudPopup.IsOpen = false;
            FullscreenHud.Visibility = Visibility.Collapsed;
            _isHudOpen = true;
            _viewModel.SetHudVisible(false);
        }
    }

    private bool CanShowHud()
    {
        if (_owner is null || _unloaded || !_owner.IsVisible ||
            _owner.WindowState == WindowState.Minimized)
        {
            return false;
        }

        // A Popup is its own HWND. It is allowed to stay above the libmpv child
        // only while this process owns the foreground window; it is never set
        // Topmost and must vanish as soon as another app takes focus.
        var foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;
        _ = GetWindowThreadProcessId(foreground, out var foregroundProcess);
        return foregroundProcess == (uint)Environment.ProcessId;
    }

    private void CloseHudOverlays()
    {
        SetHudOpen(false);
        TopToolbarPopup.IsOpen = false;
    }

    private void UpdateTopToolbarVisibility(bool insideVideo, Point local)
    {
        if (_viewModel is null || !_viewModel.IsImmersive || !_viewModel.ShowVideoSurface || _viewModel.IsOverlayOpen)
        {
            TopToolbarPopup.IsOpen = false;
            return;
        }

        if (TopToolbarRoot.IsMouseOver)
        {
            ShowTopToolbar();
            return;
        }

        if (!insideVideo)
        {
            TopToolbarPopup.IsOpen = false;
            return;
        }

        if (local.Y <= 64)
        {
            ShowTopToolbar();
        }
        else if (TopToolbarPopup.IsOpen && local.Y > 78)
        {
            TopToolbarPopup.IsOpen = false;
        }
    }

    private void ShowTopToolbar()
    {
        if (_viewModel is null || !_viewModel.IsImmersive || !CanShowHud()) return;
        if (!TopToolbarPopup.IsOpen)
        {
            TopToolbarPopup.IsOpen = true;
            UpdateTopToolbarPosition();
        }
    }

    private void UpdateTopToolbarPosition()
    {
        if (!TopToolbarPopup.IsOpen) return;
        var width = Math.Max(560, Math.Min(900, VideoArea.ActualWidth - 24));
        TopToolbarRoot.Width = width;
        TopToolbarPopup.HorizontalOffset = Math.Max(12, (VideoArea.ActualWidth - width) / 2);
        TopToolbarPopup.VerticalOffset = 12;
    }

    private void UpdateHudPosition()
    {
        if (!FullscreenHudPopup.IsOpen) return;
        FullscreenHud.Width = Math.Max(320, VideoArea.ActualWidth);
        FullscreenHud.UpdateLayout();
        var height = FullscreenHud.ActualHeight > 0 ? FullscreenHud.ActualHeight : 64;
        FullscreenHudPopup.HorizontalOffset = 0;
        FullscreenHudPopup.VerticalOffset = Math.Max(0, VideoArea.ActualHeight - height);
    }

    private void InstallMouseHook()
    {
        if (_mouseHook != IntPtr.Zero) return;
        _mouseHook = SetWindowsHookEx(WhMouseLowLevel, _mouseHookProc, GetModuleHandle(null), 0);
    }

    private void UninstallMouseHook()
    {
        if (_mouseHook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_mouseHook);
        _mouseHook = IntPtr.Zero;
    }

    private IntPtr MouseHookCallback(int code, IntPtr message, IntPtr data)
    {
        if (code >= 0 && message == (IntPtr)WmLeftButtonDown)
        {
            var info = Marshal.PtrToStructure<MsllHookStruct>(data);
            var point = new Point(info.Point.X, info.Point.Y);
            Dispatcher.BeginInvoke(new Action(() => ProcessVideoMouseDown(point)));
        }
        else if (code >= 0 && message == (IntPtr)WmMouseWheel)
        {
            var info = Marshal.PtrToStructure<MsllHookStruct>(data);
            var point = new Point(info.Point.X, info.Point.Y);
            var delta = (short)((info.MouseData >> 16) & 0xffff);
            Dispatcher.BeginInvoke(new Action(() => ProcessVideoWheel(point, delta)));
        }

        return CallNextHookEx(_mouseHook, code, message, data);
    }

    private void ProcessVideoWheel(Point screenPoint, int delta)
    {
        if (_unloaded || _viewModel is null || _owner is null || !_viewModel.ShowVideoSurface) return;
        if (!_owner.IsActive) return;
        if (IsPointOverPopup(FullscreenHudPopup, FullscreenHud.Root, screenPoint) ||
            IsPointOverPopup(TopToolbarPopup, TopToolbarRoot, screenPoint)) return;

        Point local;
        try
        {
            local = VideoArea.PointFromScreen(screenPoint);
        }
        catch
        {
            return;
        }

        if (local.X < 0 || local.Y < 0 ||
            local.X > VideoArea.ActualWidth || local.Y > VideoArea.ActualHeight) return;

        var steps = delta / 120;
        if (steps == 0) steps = delta > 0 ? 1 : -1;
        _viewModel.Volume = Math.Clamp(_viewModel.Volume + steps * 5, 0, 130);
    }

    private void ProcessVideoMouseDown(Point screenPoint)
    {
        if (_unloaded || _viewModel is null || _owner is null || !_viewModel.ShowVideoSurface)
        {
            return;
        }

        // The click may be the activation click that brings Mobdea forward, so
        // do not require IsActive. Verify instead that the HWND under the
        // cursor belongs to this process (the libmpv child or the main HWND).
        var nativePoint = new PointStruct { X = (int)screenPoint.X, Y = (int)screenPoint.Y };
        var hitWindow = WindowFromPoint(nativePoint);
        if (hitWindow == IntPtr.Zero) return;
        _ = GetWindowThreadProcessId(hitWindow, out var hitProcess);
        if (hitProcess != (uint)Environment.ProcessId) return;

        // The HUD is a separate top-level Popup HWND over the airspace video
        // host. A click whose root is not this MainWindow belongs to the HUD or
        // top toolbar, never to the video, even if its screen rect overlaps the
        // video rectangle.
        var ownerHandle = new WindowInteropHelper(_owner).Handle;
        if (GetAncestor(hitWindow, GaRoot) != GetAncestor(ownerHandle, GaRoot)) return;

        if (IsPointOverPopup(FullscreenHudPopup, FullscreenHud.Root, screenPoint) ||
            IsPointOverPopup(TopToolbarPopup, TopToolbarRoot, screenPoint))
        {
            return;
        }

        Point local;
        try
        {
            local = VideoArea.PointFromScreen(screenPoint);
        }
        catch
        {
            return;
        }

        if (local.X < 0 || local.Y < 0 || local.X > VideoArea.ActualWidth || local.Y > VideoArea.ActualHeight)
        {
            return;
        }

        FocusOwnerForKeyboard();
        HandleVideoClick(local);
    }

    private void HandleVideoClick(Point localPoint)
    {
        var now = DateTime.UtcNow;
        var isDoubleClick = _pendingSingleClick &&
                            (now - _lastClickAt).TotalMilliseconds <= _doubleClickMilliseconds &&
                            Math.Abs(localPoint.X - _lastClickPoint.X) < 8 &&
                            Math.Abs(localPoint.Y - _lastClickPoint.Y) < 8;

        if (isDoubleClick)
        {
            _pendingSingleClick = false;
            _singleClickTimer.Stop();
            FocusOwnerForKeyboard();
            _viewModel?.FullscreenCommand.Execute(null);
            return;
        }

        _pendingSingleClick = true;
        _lastClickAt = now;
        _lastClickPoint = localPoint;
        _singleClickTimer.Stop();
        _singleClickTimer.Start();
    }

    private void SingleClickTimer_OnTick(object? sender, EventArgs e)
    {
        _singleClickTimer.Stop();
        if (!_pendingSingleClick) return;
        _pendingSingleClick = false;
        _viewModel?.TogglePause();
        FocusOwnerForKeyboard();
    }

    private void FocusOwnerForKeyboard()
    {
        if (_owner is null) return;
        try
        {
            _owner.Focus();
            SetFocus(new WindowInteropHelper(_owner).Handle);
        }
        catch { }
    }

    private static bool IsPointOverPopup(Popup popup, FrameworkElement root, Point screenPoint)
    {
        if (!popup.IsOpen || root.ActualWidth <= 0 || root.ActualHeight <= 0) return false;
        try
        {
            var origin = root.PointToScreen(new Point(0, 0));
            return new Rect(origin, new Size(root.ActualWidth, root.ActualHeight)).Contains(screenPoint);
        }
        catch
        {
            return false;
        }
    }

    private void HudRoot_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_viewModel is null) return;
        var alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
        if ((e.Key == Key.Enter && alt) || e.Key == Key.F11)
        {
            _viewModel.FullscreenCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape && _viewModel.IsImmersive)
        {
            _viewModel.FullscreenCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.Space)
        {
            _viewModel.TogglePause();
            e.Handled = true;
        }
        else if (e.Key == Key.Tab && _viewModel.IsImmersive)
        {
            _viewModel.RequestHudToggle();
            e.Handled = true;
        }
    }

    private void VideoArea_OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateHudPosition();
        UpdateTopToolbarPosition();
    }

    private void Owner_OnDeactivated(object? sender, EventArgs e)
    {
        // Let an owned HUD popup finish handling its click; close immediately
        // only when the foreground process is a different application.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!CanShowHud()) CloseHudOverlays();
        }));
    }

    private void Owner_OnStateChanged(object? sender, EventArgs e)
    {
        if (_owner is null) return;
        if (_owner.WindowState == WindowState.Minimized || !_owner.IsVisible)
        {
            CloseHudOverlays();
        }
    }

    private void Owner_OnIsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is false) CloseHudOverlays();
    }

    private void Owner_OnLocationChanged(object? sender, EventArgs e)
    {
        UpdateHudPosition();
        UpdateTopToolbarPosition();
    }

    private void Root_OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Root_OnDrop(object sender, DragEventArgs e)
    {
        if (_viewModel is null || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            await _viewModel.AddFilesAsync(files);
        }
        e.Handled = true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct
    {
        public int X;
        public int Y;
    }

    private const int WhMouseLowLevel = 14;
    private const int WmLeftButtonDown = 0x0201;
    private const int WmMouseWheel = 0x020A;
    private const uint GaRoot = 2;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr LowLevelMouseProc(int code, IntPtr message, IntPtr data);

    [StructLayout(LayoutKind.Sequential)]
    private struct MsllHookStruct
    {
        public PointStruct Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public IntPtr ExtraInfo;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out PointStruct point);

    [DllImport("user32.dll")]
    private static extern int GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr window);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(
        int hookType, LowLevelMouseProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(PointStruct point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}



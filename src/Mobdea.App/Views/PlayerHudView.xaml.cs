using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Mobdea.App.ViewModels;

namespace Mobdea.App.Views;

public partial class PlayerHudView : UserControl
{
    private PlayerViewModel? _viewModel;
    private bool _isUserSeeking;
    private bool _seekPointerCaptured;
    private bool _volumePointerCaptured;

    public PlayerHudView()
    {
        InitializeComponent();
        DataContextChanged += (_, e) => _viewModel = e.NewValue as PlayerViewModel;
    }

    public event EventHandler? HudToggleRequested;
    public Border Root => HudRoot;

    public void SetDocked()
    {
        HudRoot.CornerRadius = new CornerRadius(0);
        HudRoot.Width = double.NaN;
        HudRoot.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    public void SetFullscreen()
    {
        HudRoot.CornerRadius = new CornerRadius(14, 14, 0, 0);
        HudRoot.Width = double.NaN;
        HudRoot.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    private void HudRoot_OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_viewModel is null) return;
        _viewModel.Volume = Math.Clamp(_viewModel.Volume + (e.Delta > 0 ? 5 : -5), 0, 130);
        e.Handled = true;
    }

    private void HudRoot_OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_viewModel is null) return;
        if (e.Key == Key.Space)
        {
            _viewModel.TogglePause();
            e.Handled = true;
        }
        else if (e.Key == Key.Tab)
        {
            HudToggleRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        }
    }

    private void BeginSeeking()
    {
        if (_isUserSeeking) return;
        _isUserSeeking = true;
        _viewModel?.SetSeeking(true);
    }

    private void EndSeeking()
    {
        if (_seekPointerCaptured)
        {
            _seekPointerCaptured = false;
            SeekHitSurface.ReleaseMouseCapture();
        }

        if (!_isUserSeeking) return;
        _isUserSeeking = false;
        _viewModel?.SetSeeking(false);
    }

    private void SeekHitSurface_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (_viewModel is null) return;
        BeginSeeking();
        _seekPointerCaptured = SeekHitSurface.CaptureMouse();
        ApplySeekFromPoint(e.GetPosition(SeekHitSurface));
        e.Handled = true;
    }

    private void SeekHitSurface_OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isUserSeeking || !_seekPointerCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndSeeking();
            return;
        }

        ApplySeekFromPoint(e.GetPosition(SeekHitSurface));
        e.Handled = true;
    }

    private void SeekHitSurface_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        EndSeeking();
        e.Handled = true;
    }

    private void SeekHitSurface_OnLostMouseCapture(object sender, MouseEventArgs e)
    {
        _seekPointerCaptured = false;
        EndSeeking();
    }

    private void ApplySeekFromPoint(Point point)
    {
        var range = SeekSlider.Maximum - SeekSlider.Minimum;
        if (range <= 0 || SeekHitSurface.ActualWidth <= 0) return;
        var ratio = Math.Max(0, Math.Min(1, point.X / SeekHitSurface.ActualWidth));
        SeekSlider.Value = SeekSlider.Minimum + range * ratio;
    }

    private void VolumeHitSurface_OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _volumePointerCaptured = VolumeHitSurface.CaptureMouse();
        ApplyVolumeFromPoint(e.GetPosition(VolumeHitSurface));
        e.Handled = true;
    }

    private void VolumeHitSurface_OnPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!_volumePointerCaptured) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndVolumeInteraction();
            return;
        }

        ApplyVolumeFromPoint(e.GetPosition(VolumeHitSurface));
        e.Handled = true;
    }

    private void VolumeHitSurface_OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        EndVolumeInteraction();
        e.Handled = true;
    }

    private void VolumeHitSurface_OnLostMouseCapture(object sender, MouseEventArgs e) =>
        _volumePointerCaptured = false;

    private void EndVolumeInteraction()
    {
        if (!_volumePointerCaptured) return;
        _volumePointerCaptured = false;
        VolumeHitSurface.ReleaseMouseCapture();
    }

    private void ApplyVolumeFromPoint(Point point)
    {
        if (VolumeHitSurface.ActualWidth <= 0) return;
        var ratio = Math.Max(0, Math.Min(1, point.X / VolumeHitSurface.ActualWidth));
        VolumeSlider.Value = VolumeSlider.Minimum +
                             (VolumeSlider.Maximum - VolumeSlider.Minimum) * ratio;
    }
}

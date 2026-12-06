using Avalonia;
using Avalonia.Controls;
using MDownPad.Core.Settings;

namespace MDownPad.App.Views;

/// <summary>Restoring the saved size, position and maximized state, and saving them when the window closes.</summary>
public partial class MainWindow
{
    /// <summary>The height of the strip at the top of the window that must be on a screen (to drag the window).</summary>
    private const int TitleStripHeight = 32;

    /// <summary>How much of the title strip must be on one screen for a saved placement to be used.</summary>
    private const int MinVisibleWidth = 64;
    private const int MinVisibleHeight = 16;

    /// <summary>The size and position the window had when it was last in the normal state (not maximized or
    /// minimized): saved with the maximized flag, so a maximized window un-maximizes to it next time.</summary>
    private WindowPlacement? _normalPlacement;

    /// <summary>Applies a saved placement before the window is shown, when it is on one of the current screens.</summary>
    public void RestorePlacement(WindowPlacement? placement) =>
        RestorePlacement(placement, Screens.All.Select(s => s.WorkingArea).ToList());

    /// <summary>
    /// Applies <paramref name="placement"/> if its title strip is on one of <paramref name="workingAreas"/>;
    /// otherwise (or without placement or screens) the window keeps its default size and position. Returns true
    /// when the placement was applied.
    /// </summary>
    internal bool RestorePlacement(WindowPlacement? placement, IReadOnlyList<PixelRect> workingAreas)
    {
        if (placement is null || !IsReachable(placement, workingAreas))
        {
            return false;
        }

        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(placement.X, placement.Y);
        Width = placement.Width;
        Height = placement.Height;
        _normalPlacement = placement with { Maximized = false };
        if (placement.Maximized)
        {
            WindowState = WindowState.Maximized;
        }

        return true;
    }

    private static bool IsReachable(WindowPlacement placement, IReadOnlyList<PixelRect> workingAreas)
    {
        var titleStrip = new PixelRect(placement.X, placement.Y, placement.Width, TitleStripHeight);
        return workingAreas.Any(area =>
            area.Intersect(titleStrip) is var visible && visible.Width >= MinVisibleWidth && visible.Height >= MinVisibleHeight);
    }

    private void InitializePlacementTracking()
    {
        Opened += (_, _) => TrackNormalPlacement();
        PositionChanged += (_, _) => TrackNormalPlacement();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ClientSizeProperty || change.Property == WindowStateProperty)
        {
            TrackNormalPlacement();
        }
    }

    private void TrackNormalPlacement()
    {
        if (IsVisible && WindowState == WindowState.Normal && ClientSize is { Width: > 0, Height: > 0 } size)
        {
            _normalPlacement = new WindowPlacement(
                Position.X, Position.Y, (int)Math.Round(size.Width), (int)Math.Round(size.Height), Maximized: false);
        }
    }

    /// <summary>Stores this window's placement in the settings (the last window closed wins) and asks for a save.</summary>
    private void SavePlacement()
    {
        if (_workspace is null || _normalPlacement is null)
        {
            return;
        }

        _workspace.Settings.Window = _normalPlacement with { Maximized = WindowState == WindowState.Maximized };
        _workspace.RequestSettingsSave();
    }
}

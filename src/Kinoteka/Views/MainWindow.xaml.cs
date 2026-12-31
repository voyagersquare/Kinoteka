using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shell;
using System.Windows.Threading;
using Kinoteka.Models;
using Kinoteka.Services;
using Kinoteka.ViewModels;
using Microsoft.Win32;

namespace Kinoteka.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly DispatcherTimer _idleTimer;

    private WindowState _previousWindowState = WindowState.Normal;
    private Rect _restoreBounds = new(120, 80, 1120, 740);
    private Point _lastMousePosition;
    private bool _isClosing;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        ApplyWindowedChrome();

        _viewModel = viewModel;
        DataContext = _viewModel;
        VideoOverlayRoot.DataContext = _viewModel;

        Width = _viewModel.SettingsService.Current.WindowWidth;
        Height = _viewModel.SettingsService.Current.WindowHeight;

        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _idleTimer.Tick += OnIdleTimerTick;

        _viewModel.PlaybackService.VideoSurfaceBindingHandler = async mp =>
        {
            await Dispatcher.InvokeAsync(() =>
            {
                if (!_isClosing)
                    PlayerVideoView.MediaPlayer = mp;
            });
        };
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.OpenFileRequested += OnOpenFileRequested;
        _viewModel.OpenFilesRequested += OnOpenFilesRequested;
        _viewModel.OpenFolderRequested += OnOpenFolderRequested;
        _viewModel.OpenSubtitleRequested += OnOpenSubtitleRequested;
        _viewModel.OpenSettingsRequested += OnOpenSettingsRequested;
        _viewModel.SaveM3uRequested += OnSaveM3uRequested;
        _viewModel.LoadM3uRequested += OnLoadM3uRequested;
    }

    private void ApplyWindowedChrome()
    {
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            CornerRadius = new CornerRadius(0),
            GlassFrameThickness = new Thickness(0),
            ResizeBorderThickness = new Thickness(6)
        });
    }

    private void TvShellGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateBezelGeometry(e.NewSize.Width, e.NewSize.Height);
    }

    private void UpdateBezelGeometry(double totalW, double totalH)
    {
        if (_viewModel.IsFullscreen)
        {
            BezelTopRow.Height = new GridLength(0);
            BezelBottomRow.Height = new GridLength(0);
            BezelLeftCol.Width = new GridLength(0);
            BezelRightCol.Width = new GridLength(0);
            return;
        }

        if (totalH <= 0 || totalW <= 0)
            return;

        // Exact pixel ratios from 2000x1460 sleek Philips TX-12 Cycles render (slice_master.py):
        //   Top row    = 142 / 1460
        //   Bottom row = 194 / 1460
        //   Left col   = 148 / 1460
        //   Right col  = 80 / 1460
        //   CRT corner = 175 / 1460
        var topH = Math.Round(totalH * (142.0 / 1460.0));
        var botH = Math.Round(totalH * (194.0 / 1460.0));
        var leftW = Math.Round(totalH * (148.0 / 1460.0));
        var rightW = Math.Round(totalH * (80.0 / 1460.0));

        // Clamp horizontal bezels gently if window is made unusually narrow
        var maxSideTotal = Math.Max(48.0, totalW * 0.22);
        if (leftW + rightW > maxSideTotal)
        {
            var scale = maxSideTotal / (leftW + rightW);
            leftW = Math.Round(leftW * scale);
            rightW = Math.Round(rightW * scale);
        }

        BezelTopRow.Height = new GridLength(topH);
        BezelBottomRow.Height = new GridLength(botH);
        BezelLeftCol.Width = new GridLength(leftW);
        BezelRightCol.Width = new GridLength(rightW);

        // Non-stretching curved CRT inner corner masks (always proportional to TV height!)
        var cornerSize = Math.Clamp(Math.Round(totalH * (175.0 / 1460.0)), 22, 140);
        CrtCornerTL.Width = CrtCornerTL.Height = cornerSize;
        CrtCornerTR.Width = CrtCornerTR.Height = cornerSize;
        CrtCornerBL.Width = CrtCornerBL.Height = cornerSize;
        CrtCornerBR.Width = CrtCornerBR.Height = cornerSize;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsFullscreen))
        {
            ApplyFullscreenState(_viewModel.IsFullscreen);
        }
        else if (e.PropertyName == nameof(MainViewModel.IsMiniMode))
        {
            ApplyMiniModeState(_viewModel.IsMiniMode);
        }
    }

    private void ApplyFullscreenState(bool fullscreen)
    {
        if (fullscreen)
        {
            _previousWindowState = WindowState;
            if (WindowState == WindowState.Normal)
                _restoreBounds = new Rect(Left, Top, Width, Height);

            // Remove WindowChrome and set exact Win32 physical monitor bounds so fullscreen
            // covers 100% of the screen including the Windows 10/11 taskbar.
            WindowChrome.SetWindowChrome(this, null);
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;

            var monitorBounds = Win32FullscreenHelper.GetMonitorBoundsInDips(this);
            Left = monitorBounds.Left;
            Top = monitorBounds.Top;
            Width = monitorBounds.Width;
            Height = monitorBounds.Height;
            Topmost = true;

            UpdateBezelGeometry(Width, Height);
            ResetIdleTimer();
        }
        else
        {
            _idleTimer.Stop();
            RestoreCursor();
            _viewModel.IsControlsVisible = true;

            Topmost = _viewModel.AlwaysOnTop;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            WindowStyle = WindowStyle.None;
            ApplyWindowedChrome();

            WindowState = WindowState.Normal;
            Left = _restoreBounds.Left;
            Top = _restoreBounds.Top;
            Width = Math.Max(560, _restoreBounds.Width);
            Height = Math.Max(380, _restoreBounds.Height);
            if (_previousWindowState == WindowState.Maximized)
                WindowState = WindowState.Maximized;

            UpdateBezelGeometry(TvShellGrid.ActualWidth, TvShellGrid.ActualHeight);
        }
    }

    private void ApplyMiniModeState(bool mini)
    {
        if (mini)
        {
            if (WindowState == WindowState.Normal)
                _restoreBounds = new Rect(Left, Top, Width, Height);
            WindowState = WindowState.Normal;
            Width = 580;
            Height = 390;
        }
        else
        {
            Left = _restoreBounds.Left;
            Top = _restoreBounds.Top;
            Width = Math.Max(640, _restoreBounds.Width);
            Height = Math.Max(440, _restoreBounds.Height);
        }
    }

    private void OnIdleTimerTick(object? sender, EventArgs e)
    {
        _idleTimer.Stop();
        if (_viewModel.IsFullscreen && _viewModel.IsPlaying && !_viewModel.HasAnyOverlayPanelOpen)
        {
            _viewModel.IsControlsVisible = false;
            Mouse.OverrideCursor = Cursors.None;
        }
    }

    private void ResetIdleTimer()
    {
        RestoreCursor();
        _viewModel.IsControlsVisible = true;
        if (_viewModel.IsFullscreen)
        {
            _idleTimer.Stop();
            _idleTimer.Start();
        }
    }

    private static void RestoreCursor()
    {
        if (Mouse.OverrideCursor == Cursors.None)
            Mouse.OverrideCursor = null;
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(this);
        if ((pos - _lastMousePosition).Length > 2.5)
        {
            _lastMousePosition = pos;
            ResetIdleTimer();
        }
    }

    private void VideoOverlay_MouseMove(object sender, MouseEventArgs e)
    {
        var pos = e.GetPosition(VideoOverlayRoot);
        if ((pos - _lastMousePosition).Length > 2.5)
        {
            _lastMousePosition = pos;
            ResetIdleTimer();
        }
    }

    private void VideoClickSurface_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ResetIdleTimer();
        if (_viewModel.HasAnyOverlayPanelOpen)
            _viewModel.CloseFloatingPanelsCommand.Execute(null);

        if (e.ClickCount == 2)
        {
            _viewModel.ToggleFullscreenCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void RecentItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MediaHistoryEntry entry })
            _viewModel.OpenRecentFileCommand.Execute(entry);
    }

    private void SpeedItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: float speed })
            _viewModel.SetSpeedCommand.Execute(speed);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        ResetIdleTimer();

        switch (e.Key)
        {
            case Key.Space:
                _viewModel.TogglePlayPauseCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Left:
                _viewModel.SeekBackwardCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Right:
                _viewModel.SeekForwardCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Up:
                _viewModel.VolumeUpCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Down:
                _viewModel.VolumeDownCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.F:
                _viewModel.ToggleFullscreenCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.L:
                _viewModel.Playlist.ToggleOpenCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Escape:
                if (_viewModel.HasAnyOverlayPanelOpen)
                {
                    _viewModel.CloseFloatingPanelsCommand.Execute(null);
                    if (_viewModel.Playlist.IsOpen && _viewModel.IsFullscreen)
                        _viewModel.Playlist.IsOpen = false;
                    e.Handled = true;
                }
                else if (_viewModel.IsFullscreen)
                {
                    _viewModel.ExitFullscreenCommand.Execute(null);
                    e.Handled = true;
                }
                break;
            case Key.M:
                _viewModel.ToggleMuteCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.N:
                _viewModel.NextTrackCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.P:
                _viewModel.PreviousTrackCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.S:
                _viewModel.TakeSnapshotCommand.Execute(null);
                e.Handled = true;
                break;
        }
    }

    private void SeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _viewModel.BeginSeek();
    }

    private void SeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        _viewModel.CommitSeek(SeekSlider.Value);
    }

    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            _viewModel.IsDragOver = true;
            e.Handled = true;
        }
    }

    private void Window_DragLeave(object sender, DragEventArgs e)
    {
        _viewModel.IsDragOver = false;
    }

    private async void Window_Drop(object sender, DragEventArgs e)
    {
        _viewModel.IsDragOver = false;
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files &&
            files.Length > 0)
        {
            await _viewModel.OpenPathsAsync(files, replaceQueue: true);
            e.Handled = true;
        }
    }

    private async void OnOpenFileRequested(object? sender, EventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Instance["MenuOpenFile"],
            Filter = LocalizationService.Instance["FilterMediaFiles"],
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
            await _viewModel.OpenPathsAsync([dialog.FileName], replaceQueue: true);
    }

    private async void OnOpenFilesRequested(object? sender, EventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Instance["MenuOpenFiles"],
            Filter = LocalizationService.Instance["FilterMediaFiles"],
            Multiselect = true
        };

        if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
            await _viewModel.OpenPathsAsync(dialog.FileNames, replaceQueue: !_viewModel.HasActiveMedia);
    }

    private async void OnOpenFolderRequested(object? sender, EventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Instance["MenuOpenFolder"],
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
            await _viewModel.OpenPathsAsync([dialog.FolderName], replaceQueue: !_viewModel.HasActiveMedia);
    }

    private async void OnOpenSubtitleRequested(object? sender, EventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Instance["MenuOpenSubtitle"],
            Filter = LocalizationService.Instance["FilterSubtitleFiles"],
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
            await _viewModel.LoadExternalSubtitleAsync(dialog.FileName);
    }

    private async void OnOpenSettingsRequested(object? sender, EventArgs e)
    {
        var settingsVm = new SettingsViewModel(
            _viewModel.SettingsService.Current,
            _viewModel.SettingsService.GetEffectiveSnapshotDirectory());

        var window = new SettingsWindow(settingsVm)
        {
            Owner = this
        };

        if (window.ShowDialog() == true)
        {
            var updated = settingsVm.BuildUpdatedSettings(_viewModel.SettingsService.Current);
            await _viewModel.ApplySettingsFromDialogAsync(updated);
        }
    }

    private async void OnSaveM3uRequested(object? sender, EventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = LocalizationService.Instance["PlaylistSaveM3u"],
            Filter = LocalizationService.Instance["FilterM3uFiles"],
            DefaultExt = ".m3u",
            FileName = "Kinoteka_Playlist.m3u"
        };

        if (dialog.ShowDialog(this) == true)
            await _viewModel.SaveM3uPlaylistAsync(dialog.FileName);
    }

    private async void OnLoadM3uRequested(object? sender, EventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = LocalizationService.Instance["PlaylistLoadM3u"],
            Filter = LocalizationService.Instance["FilterM3uFiles"],
            Multiselect = false
        };

        if (dialog.ShowDialog(this) == true)
            await _viewModel.LoadM3uPlaylistAsync(dialog.FileName);
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
            MaximizeRestore_Click(sender, e);
        else
            DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeRestore_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        _isClosing = true;
        _idleTimer.Stop();
        RestoreCursor();
        _viewModel.PlaybackService.VideoSurfaceBindingHandler = null;
        PlayerVideoView.MediaPlayer = null;

        if (!_viewModel.IsFullscreen && !_viewModel.IsMiniMode && WindowState == WindowState.Normal)
        {
            _viewModel.SettingsService.Current.WindowWidth = Width;
            _viewModel.SettingsService.Current.WindowHeight = Height;
        }
    }
}

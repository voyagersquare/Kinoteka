using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Kinoteka.Services;
using Kinoteka.ViewModels;
using Microsoft.Win32;

namespace Kinoteka.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly DispatcherTimer _idleTimer;

    private WindowState _previousWindowState = WindowState.Normal;
    private Rect _restoreBounds = new(120, 80, 1180, 780);
    private Point _lastMousePosition;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = _viewModel;
        VideoOverlayRoot.DataContext = _viewModel;

        Width = _viewModel.SettingsService.Current.WindowWidth;
        Height = _viewModel.SettingsService.Current.WindowHeight;

        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _idleTimer.Tick += OnIdleTimerTick;

        _viewModel.MediaPlayerChanged += (_, mp) => PlayerVideoView.MediaPlayer = mp;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.OpenFileRequested += OnOpenFileRequested;
        _viewModel.OpenFilesRequested += OnOpenFilesRequested;
        _viewModel.OpenFolderRequested += OnOpenFolderRequested;
        _viewModel.OpenSubtitleRequested += OnOpenSubtitleRequested;
        _viewModel.OpenSettingsRequested += OnOpenSettingsRequested;
        _viewModel.SaveM3uRequested += OnSaveM3uRequested;
        _viewModel.LoadM3uRequested += OnLoadM3uRequested;
    }

    private void TvShellGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var h = e.NewSize.Height;
        if (h <= 0) return;

        // Exact proportions from tools/blender/generate_tv_ui.py (total TV height = 7.30 units)
        // Guarantees sub-pixel seam alignment between the screen bezel and the Viewbox right panel at any resolution.
        BezelTopImage.Height = Math.Round(h * (0.93 / 7.30));
        BezelBottomImage.Height = Math.Round(h * (1.03 / 7.30));

        var maxSideBudget = Math.Max(40, e.NewSize.Width * 0.22);
        BezelLeftImage.Width = Math.Round(Math.Min(h * (1.04 / 7.30), maxSideBudget * 0.62));
        BezelRightImage.Width = Math.Round(Math.Min(h * (0.68 / 7.30), maxSideBudget * 0.38));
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

            WindowState = WindowState.Normal;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            ResetIdleTimer();
        }
        else
        {
            _idleTimer.Stop();
            RestoreCursor();
            _viewModel.IsControlsVisible = true;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            WindowState = _previousWindowState;
            if (_previousWindowState == WindowState.Normal)
            {
                Left = _restoreBounds.Left;
                Top = _restoreBounds.Top;
                Width = _restoreBounds.Width;
                Height = _restoreBounds.Height;
            }
        }
    }

    private void ApplyMiniModeState(bool mini)
    {
        if (mini)
        {
            if (WindowState == WindowState.Normal)
                _restoreBounds = new Rect(Left, Top, Width, Height);
            WindowState = WindowState.Normal;
            Width = 520;
            Height = 360;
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

    private void VideoOverlay_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        ResetIdleTimer();
        if (ReferenceEquals(e.OriginalSource, VideoOverlayRoot) && _viewModel.HasAnyOverlayPanelOpen)
        {
            _viewModel.CloseFloatingPanelsCommand.Execute(null);
        }

        if (e.ClickCount == 2 && ReferenceEquals(e.OriginalSource, VideoOverlayRoot))
        {
            _viewModel.ToggleFullscreenCommand.Execute(null);
            e.Handled = true;
        }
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
            case Key.Escape:
                if (_viewModel.HasAnyOverlayPanelOpen)
                {
                    _viewModel.CloseFloatingPanelsCommand.Execute(null);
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
        _idleTimer.Stop();
        RestoreCursor();
        PlayerVideoView.MediaPlayer = null;

        if (!_viewModel.IsFullscreen && !_viewModel.IsMiniMode && WindowState == WindowState.Normal)
        {
            _viewModel.SettingsService.Current.WindowWidth = Width;
            _viewModel.SettingsService.Current.WindowHeight = Height;
        }
    }
}

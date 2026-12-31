using System.Globalization;
using System.Text;
using System.Windows;
using Kinoteka.Services;
using Kinoteka.ViewModels;
using Kinoteka.Views;

namespace Kinoteka;

public partial class App : Application
{
    private ISettingsService? _settingsService;
    private IHistoryService? _historyService;
    private IPlaylistService? _playlistService;
    private ISubtitleService? _subtitleService;
    private IMediaPlaybackService? _playbackService;
    private IThemeService? _themeService;
    private MainViewModel? _mainViewModel;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            _mainViewModel?.ReportError(args.Exception.Message);
        };

        _settingsService = new SettingsService();
        var settings = await _settingsService.LoadAsync();

        LocalizationService.Instance.CurrentCulture = new CultureInfo(settings.CultureName);

        _themeService = new ThemeService();
        _themeService.ApplyTheme(settings.Theme);

        _historyService = new HistoryService(_settingsService);
        await _historyService.LoadAsync();

        _playlistService = new PlaylistService();
        _subtitleService = new SubtitleService();
        _playbackService = new LibVlcPlaybackService();

        _mainViewModel = new MainViewModel(
            _playbackService,
            _settingsService,
            _historyService,
            _playlistService,
            _subtitleService,
            _themeService);

        var mainWindow = new MainWindow(_mainViewModel);
        MainWindow = mainWindow;
        mainWindow.Show();

        await _mainViewModel.InitializeAsync(e.Args);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _mainViewModel?.Dispose();
        _playbackService?.Dispose();
        _subtitleService?.Dispose();
        base.OnExit(e);
    }
}

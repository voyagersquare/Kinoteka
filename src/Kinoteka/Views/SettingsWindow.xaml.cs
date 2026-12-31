using System.Windows;
using Kinoteka.Services;
using Kinoteka.ViewModels;
using Microsoft.Win32;

namespace Kinoteka.Views;

public partial class SettingsWindow : Window
{
    public SettingsViewModel ViewModel { get; }

    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        ViewModel = viewModel;
        DataContext = ViewModel;

        ViewModel.BrowseSnapshotFolderRequested += OnBrowseSnapshotFolderRequested;
        ViewModel.CloseRequested += (_, accepted) =>
        {
            DialogResult = accepted;
            Close();
        };
    }

    private void OnBrowseSnapshotFolderRequested(object? sender, EventArgs e)
    {
        var dialog = new OpenFolderDialog
        {
            Title = LocalizationService.Instance["SettingsSnapshotFolder"],
            InitialDirectory = ViewModel.SnapshotDirectory
        };

        if (dialog.ShowDialog(this) == true && !string.IsNullOrWhiteSpace(dialog.FolderName))
        {
            ViewModel.SnapshotDirectory = dialog.FolderName;
        }
    }
}

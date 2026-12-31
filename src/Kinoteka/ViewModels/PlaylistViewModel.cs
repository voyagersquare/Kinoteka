using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Kinoteka.Models;

namespace Kinoteka.ViewModels;

public sealed partial class PlaylistViewModel : ObservableObject
{
    private readonly Random _random = new();
    private readonly Stack<PlaylistItem> _shuffleHistory = new();

    public ObservableCollection<PlaylistItem> Items { get; } = [];

    [ObservableProperty] private PlaylistItem? _currentItem;
    [ObservableProperty] private PlaylistItem? _selectedItem;
    [ObservableProperty] private RepeatMode _repeatMode = RepeatMode.Off;
    [ObservableProperty] private bool _isShuffleEnabled;
    [ObservableProperty] private bool _isOpen;

    public bool HasItems => Items.Count > 0;
    public int CurrentIndex => CurrentItem is not null ? Items.IndexOf(CurrentItem) : -1;

    public string RepeatIcon => RepeatMode switch
    {
        RepeatMode.One => "🔂",
        RepeatMode.All => "🔁",
        _ => "➡"
    };

    public event EventHandler<PlaylistItem>? PlayItemRequested;
    public event EventHandler? AddFilesRequested;
    public event EventHandler? AddFolderRequested;
    public event EventHandler? SaveM3uRequested;
    public event EventHandler? LoadM3uRequested;
    public event EventHandler? SettingsChanged;

    public PlaylistViewModel()
    {
        Items.CollectionChanged += (_, _) =>
        {
            ReindexItems();
            OnPropertyChanged(nameof(HasItems));
        };
    }

    public void LoadSettings(RepeatMode repeatMode, bool shuffle, bool isOpen)
    {
        RepeatMode = repeatMode;
        IsShuffleEnabled = shuffle;
        IsOpen = isOpen;
    }

    public void ReplaceItems(IEnumerable<PlaylistItem> newItems)
    {
        Items.Clear();
        _shuffleHistory.Clear();
        CurrentItem = null;
        foreach (var item in newItems)
            Items.Add(item);
        ReindexItems();
    }

    public void AppendItems(IEnumerable<PlaylistItem> newItems)
    {
        var existing = new HashSet<string>(Items.Select(i => i.FilePath), StringComparer.OrdinalIgnoreCase);
        foreach (var item in newItems)
        {
            if (existing.Add(item.FilePath))
                Items.Add(item);
        }
        ReindexItems();
    }

    public void SetCurrentItem(PlaylistItem? item)
    {
        if (CurrentItem is not null)
            CurrentItem.IsCurrent = false;

        CurrentItem = item;
        if (CurrentItem is not null)
        {
            CurrentItem.IsCurrent = true;
            SelectedItem = CurrentItem;
        }
        OnPropertyChanged(nameof(CurrentIndex));
    }

    public PlaylistItem? GetNextItem(bool manualTrigger)
    {
        if (Items.Count == 0)
            return null;

        if (!manualTrigger && RepeatMode == RepeatMode.One && CurrentItem is not null)
            return CurrentItem;

        if (IsShuffleEnabled)
        {
            if (CurrentItem is not null)
                _shuffleHistory.Push(CurrentItem);

            if (Items.Count == 1)
                return RepeatMode == RepeatMode.Off && !manualTrigger ? null : Items[0];

            var candidates = Items.Where(i => !ReferenceEquals(i, CurrentItem)).ToList();
            return candidates[_random.Next(candidates.Count)];
        }

        var idx = CurrentIndex;
        if (idx < 0)
            return Items[0];

        if (idx + 1 < Items.Count)
            return Items[idx + 1];

        if (RepeatMode == RepeatMode.All || manualTrigger)
            return Items[0];

        return null;
    }

    public PlaylistItem? GetPreviousItem()
    {
        if (Items.Count == 0)
            return null;

        if (IsShuffleEnabled && _shuffleHistory.Count > 0)
        {
            while (_shuffleHistory.Count > 0)
            {
                var prev = _shuffleHistory.Pop();
                if (Items.Contains(prev))
                    return prev;
            }
        }

        var idx = CurrentIndex;
        if (idx <= 0)
            return Items[^1];

        return Items[idx - 1];
    }

    public void MoveItem(int oldIndex, int newIndex)
    {
        if (oldIndex < 0 || oldIndex >= Items.Count || newIndex < 0 || newIndex >= Items.Count || oldIndex == newIndex)
            return;

        Items.Move(oldIndex, newIndex);
        ReindexItems();
    }

    [RelayCommand]
    private void ToggleOpen()
    {
        IsOpen = !IsOpen;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void PlaySelected()
    {
        if (SelectedItem is not null)
            PlayItemRequested?.Invoke(this, SelectedItem);
    }

    [RelayCommand]
    private void PlayItem(PlaylistItem? item)
    {
        if (item is not null)
            PlayItemRequested?.Invoke(this, item);
    }

    [RelayCommand]
    private void MoveSelectedUp()
    {
        if (SelectedItem is null) return;
        var idx = Items.IndexOf(SelectedItem);
        if (idx > 0)
            MoveItem(idx, idx - 1);
    }

    [RelayCommand]
    private void MoveSelectedDown()
    {
        if (SelectedItem is null) return;
        var idx = Items.IndexOf(SelectedItem);
        if (idx >= 0 && idx < Items.Count - 1)
            MoveItem(idx, idx + 1);
    }

    [RelayCommand]
    private void RemoveItem(PlaylistItem? item)
    {
        var target = item ?? SelectedItem;
        if (target is null) return;

        var idx = Items.IndexOf(target);
        if (idx < 0) return;

        if (ReferenceEquals(target, CurrentItem))
            CurrentItem = null;

        Items.RemoveAt(idx);
        if (Items.Count > 0)
            SelectedItem = Items[Math.Clamp(idx, 0, Items.Count - 1)];
    }

    [RelayCommand]
    private void Clear()
    {
        Items.Clear();
        _shuffleHistory.Clear();
        CurrentItem = null;
        SelectedItem = null;
    }

    [RelayCommand]
    private void CycleRepeatMode()
    {
        RepeatMode = RepeatMode switch
        {
            RepeatMode.Off => RepeatMode.All,
            RepeatMode.All => RepeatMode.One,
            _ => RepeatMode.Off
        };
        OnPropertyChanged(nameof(RepeatIcon));
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void ToggleShuffle()
    {
        IsShuffleEnabled = !IsShuffleEnabled;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand]
    private void RequestAddFiles() => AddFilesRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void RequestAddFolder() => AddFolderRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void RequestSaveM3u() => SaveM3uRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void RequestLoadM3u() => LoadM3uRequested?.Invoke(this, EventArgs.Empty);

    partial void OnRepeatModeChanged(RepeatMode value) => OnPropertyChanged(nameof(RepeatIcon));

    private void ReindexItems()
    {
        for (var i = 0; i < Items.Count; i++)
            Items[i].IndexDisplay = i + 1;
    }
}

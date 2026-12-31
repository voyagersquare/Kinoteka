using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Kinoteka.Models;
using Kinoteka.ViewModels;

namespace Kinoteka.Controls;

public partial class PlaylistPanel : UserControl
{
    private Point _dragStartPoint;
    private PlaylistItem? _draggedItem;

    public PlaylistPanel()
    {
        InitializeComponent();
    }

    private void ListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is PlaylistViewModel vm && PlaylistListBox.SelectedItem is PlaylistItem item)
        {
            vm.PlayItemCommand.Execute(item);
        }
    }

    private void ListBox_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _dragStartPoint = e.GetPosition(null);
        var container = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        _draggedItem = container?.DataContext as PlaylistItem;
    }

    private void ListBox_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _draggedItem is null)
            return;

        var currentPos = e.GetPosition(null);
        if (Math.Abs(currentPos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(currentPos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var data = new DataObject(typeof(PlaylistItem), _draggedItem);
        DragDrop.DoDragDrop(PlaylistListBox, data, DragDropEffects.Move);
        _draggedItem = null;
    }

    private void ListBox_DragOver(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(typeof(PlaylistItem)))
        {
            e.Effects = DragDropEffects.Move;
            e.Handled = true;
        }
    }

    private void ListBox_Drop(object sender, DragEventArgs e)
    {
        if (DataContext is not PlaylistViewModel vm ||
            !e.Data.GetDataPresent(typeof(PlaylistItem)) ||
            e.Data.GetData(typeof(PlaylistItem)) is not PlaylistItem sourceItem)
        {
            return;
        }

        var targetContainer = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
        var targetItem = targetContainer?.DataContext as PlaylistItem;

        var oldIndex = vm.Items.IndexOf(sourceItem);
        var newIndex = targetItem is not null ? vm.Items.IndexOf(targetItem) : vm.Items.Count - 1;
        if (oldIndex >= 0 && newIndex >= 0 && oldIndex != newIndex)
        {
            vm.MoveItem(oldIndex, newIndex);
            vm.SelectedItem = sourceItem;
        }

        e.Handled = true;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match)
                return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }
}

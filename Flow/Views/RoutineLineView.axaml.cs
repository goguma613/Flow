using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Flow.ViewModels;

namespace Flow.Views;

public partial class RoutineLineView : UserControl
{
    public RoutineLineView() => AvaloniaXamlLoader.Load(this);

    private void OnMenuOpened(object? sender, RoutedEventArgs e)
        => RowMenus.Fill(sender, TopLevel.GetTopLevel(this)?.DataContext as MainViewModel);

    private void OnLineClick(object? sender, RoutedEventArgs e) => RowMenus.MarkUndone(sender);

    private void OnMoreClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (this.FindControl<Button>("Line") is { ContextMenu: { } menu } line) menu.Open(line);
    }

    private void OnLineExited(object? sender, PointerEventArgs e) => (sender as Button)?.Classes.Remove("undone");

    private void OnRenameAttached(object? sender, VisualTreeAttachmentEventArgs e) => RowMenus.FocusWhenShown(sender);

    private void OnRenameKeyDown(object? sender, KeyEventArgs e) => RowMenus.RenameKey(sender, e);

    private void OnRenameLostFocus(object? sender, RoutedEventArgs e) => RowMenus.RenameDone(sender);
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Flow.ViewModels;

namespace Flow.Views;

public partial class RowView : UserControl
{
    public RowView() => AvaloniaXamlLoader.Load(this);

    private void OnMenuOpened(object? sender, RoutedEventArgs e)
        => RowMenus.Fill(sender, TopLevel.GetTopLevel(this)?.DataContext as MainViewModel);

    /// <summary>⋯. 오른쪽 클릭과 같은 메뉴를 연다. 메뉴가 있는 줄 모르는 사람을 위한 것이다.</summary>
    private void OnMoreClick(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (this.FindControl<Button>("Line") is { ContextMenu: { } menu } line) menu.Open(line);
    }

    private void OnRenameAttached(object? sender, VisualTreeAttachmentEventArgs e) => RowMenus.FocusWhenShown(sender);

    private void OnRenameKeyDown(object? sender, KeyEventArgs e) => RowMenus.RenameKey(sender, e);

    private void OnRenameLostFocus(object? sender, RoutedEventArgs e) => RowMenus.RenameDone(sender);
}

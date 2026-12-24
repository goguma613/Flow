using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Flow.ViewModels;

namespace Flow.Views;

public partial class RowView : UserControl
{
    public static readonly StyledProperty<bool> HidesDayProperty = AvaloniaProperty.Register<RowView, bool>(nameof(HidesDay));

    /// <summary>예정 탭은 왼쪽에 날짜가 있어 오른쪽에는 시각만 쓴다.</summary>
    public bool HidesDay
    {
        get => GetValue(HidesDayProperty);
        set => SetValue(HidesDayProperty, value);
    }

    public RowView() => AvaloniaXamlLoader.Load(this);

    private void OnMenuOpened(object? sender, RoutedEventArgs e)
        => RowMenus.Fill(sender, TopLevel.GetTopLevel(this)?.DataContext as MainViewModel);

    /// <summary>펼친 단계가 목록 아래로 잘리면 보이게 굴린다.</summary>
    private void OnLineClick(object? sender, RoutedEventArgs e)
    {
        RowMenus.MarkUndone(sender);
        Dispatcher.UIThread.Post(() =>
        {
            if (DataContext is not RowBase { IsStepsOpen: true }) return;
            UpdateLayout();
            this.BringIntoView();
        }, DispatcherPriority.Background);
    }

    /// <summary>⋯. 오른쪽 클릭과 같은 메뉴를 연다. 메뉴가 있는 줄 모르는 사람을 위한 것이다.</summary>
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

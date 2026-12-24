using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Reactive;
using Avalonia.Threading;
using Avalonia;
using Flow.ViewModels;

namespace Flow.Views;

/// <summary>할 일 · 루틴 줄의 메뉴와 이름 바꾸기 칸. 오늘 · 예정의 줄과 루틴 탭의 줄이 같이 쓴다.</summary>
internal static class RowMenus
{
    /// <summary>끝낸 줄을 눌러 되돌리는 참이면 표시한다. 마우스가 떠날 때까지 ⋯ 와 휴지통이 안 나온다. 누름은 명령보다 먼저 온다.</summary>
    public static void MarkUndone(object? line)
    {
        if (line is Button { DataContext: RowBase row } button) button.Classes.Set("undone", row.IsDone);
    }

    /// <summary>
    /// 줄 우클릭 메뉴가 열렸다. '메모 연결' 아래를 지금 메모 목록으로 새로 채운다 —
    /// 메뉴를 열 때만 만들어 메모가 많아도 줄마다 미리 들고 있지 않는다.
    ///
    /// Opening 이 아니라 Opened 에서 한다. Opening 은 메뉴가 줄에 매달리기 전에 울려서,
    /// 줄을 새로 만든 뒤 처음 여는 메뉴는 DataContext 가 아직 비어 있다.
    /// Opened 는 Open() 이 팝업을 줄에 매달고 PlacementTarget 을 정한 뒤에 울린다.
    /// 그래도 DataContext 에만 기대지 않고 메뉴를 띄운 줄(PlacementTarget·부모)에서도 찾는다.
    /// 하위 메뉴는 '메모 연결'에 마우스를 올려야 펼쳐지므로 그 전에 다 채워진다.
    /// </summary>
    public static void Fill(object? sender, MainViewModel? vm)
    {
        if (sender is not ContextMenu menu || RowOf(menu) is not { } row || vm is null) return;

        MenuItem? host = null;
        foreach (var item in menu.Items)
        {
            if (item is MenuItem candidate && Equals(candidate.Tag, "memo")) host = candidate;
        }
        if (host is null) return;

        host.Items.Clear();
        host.Items.Add(new MenuItem { Header = "새 메모 만들기", Command = row.LinkNewMemoCommand });

        var choices = vm.MemoChoices;
        if (choices.Count > 0)
        {
            host.Items.Add(new Separator());
            foreach (var choice in choices)
            {
                host.Items.Add(new MenuItem
                {
                    Header = MenuText(choice.Title),
                    ToggleType = MenuItemToggleType.CheckBox,
                    IsChecked = choice.Id == row.MemoId,
                    Command = row.LinkMemoCommand,
                    CommandParameter = choice.Id,
                });
            }
        }

        if (row.MemoId is not null)
        {
            host.Items.Add(new Separator());
            host.Items.Add(new MenuItem { Header = "연결 끊기", Command = row.UnlinkMemoCommand });
        }
    }

    /// <summary>메뉴가 딸린 줄. 메뉴의 DataContext, 띄운 자리, 팝업이 띄운 자리, 부모 순으로 본다.</summary>
    private static RowBase? RowOf(ContextMenu menu)
        => menu.DataContext as RowBase
           ?? menu.PlacementTarget?.DataContext as RowBase
           ?? (menu.Parent as Avalonia.Controls.Primitives.Popup)?.PlacementTarget?.DataContext as RowBase
           ?? (menu.Parent as Control)?.DataContext as RowBase;

    /// <summary>메뉴 글. '_' 는 단축 글자 표시로 먹히므로 겹쳐 쓰고, 너무 긴 제목은 줄인다(이모지 반쪽은 남기지 않는다).</summary>
    private static string MenuText(string title)
    {
        const int Max = 40;
        var text = title;
        if (title.Length > Max)
        {
            var cut = char.IsHighSurrogate(title[Max - 1]) ? Max - 1 : Max;
            text = title[..cut].TrimEnd() + "…";
        }
        return text.Replace("_", "__");
    }

    /// <summary>이보다 짧으면 '갈아치우려는 것'으로 보고 전체를 선택해 준다.</summary>
    private const int ShortTitleLength = 24;

    public static void FocusWhenShown(object? sender)
    {
        if (sender is not TextBox box) return;

        // 이 이벤트는 행이 만들어질 때 한 번만 발생한다. 그 시점의 편집 상자는 아직 숨어 있고,
        // 숨은 컨트롤에는 포커스가 가지 않는다. 그래서 '보이게 되는 순간'을 따로 지켜본다.
        box.GetObservable(Visual.IsVisibleProperty).Subscribe(new AnonymousObserver<bool>(visible =>
        {
            if (!visible) return;

            Dispatcher.UIThread.Post(() =>
            {
                box.Focus();

                // 짧은 이름은 통째로 갈아치우려는 것이니 전체 선택이 편하다.
                // 길게 적어 둔 것은 한 글자만 잘못 눌러도 전부 날아가므로 고르지 않고 끝에 커서만 둔다.
                // (줄바꿈이 되니 가운데를 고치려면 그 자리를 바로 누르면 된다)
                var length = box.Text?.Length ?? 0;
                if (length <= ShortTitleLength) box.SelectAll();
                else box.CaretIndex = length;
            }, DispatcherPriority.Background);
        }));
    }

    public static void RenameKey(object? sender, KeyEventArgs e)
    {
        if (sender is not TextBox { DataContext: RowBase row }) return;

        switch (e.Key)
        {
            case Key.Enter:
                row.CommitRename();
                e.Handled = true;
                break;
            case Key.Escape:
                row.CancelRename();
                e.Handled = true;
                break;
        }
    }

    public static void RenameDone(object? sender)
    {
        if (sender is TextBox { DataContext: RowBase row }) row.CommitRename();
    }
}

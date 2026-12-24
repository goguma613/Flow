using System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flow.Services;

namespace Flow.ViewModels;

/// <summary>위젯 메모 탭의 한 줄. 요약만 들고 있고 본문은 들지 않는다.</summary>
public sealed partial class MemoRow : ObservableObject
{
    private readonly MainViewModel _owner;

    /// <summary>컴팩트 모드에서는 줄 높이를 줄인다. 다른 탭의 줄과 같은 규칙.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    private bool _isCompact;

    /// <summary>메모 창에 지금 열려 있는 메모. 메모 창 목록에서만 칠한다.</summary>
    [ObservableProperty] private bool _isCurrent;

    public MemoRow(MemoSummary summary, MainViewModel owner)
    {
        _owner = owner;
        IsCompact = owner.IsCompact;
        Id = summary.Id;
        // 목록에는 줄 머리 기호(# · 1. · - · [ ])를 뗀 제목을 보인다. 파일 이름·검색은 원래 제목 그대로.
        Title = MemoFormat.PlainTitle(summary.Title);
        // 읽지 못한 파일의 요약은 이전 값일 수 있어 그대로 믿지 않고 상태만 알린다.
        Preview = summary.Unreadable ? "읽지 못함" : summary.Preview;
        IsPinned = summary.Pinned;
        IsDaily = summary.Daily;
        IsUnreadable = summary.Unreadable;
        Touch(summary.Updated);
    }

    private DateTime _updated;

    /// <summary>"2일 전". 메모 탭에서만 쓴다.</summary>
    [ObservableProperty] private string _agoText = "";

    /// <summary>고친 때만 달라졌을 때와 시간이 흘렀을 때. 줄을 새로 만들지 않고 글만 바꾼다.</summary>
    public void Touch(DateTime? updated = null)
    {
        if (updated is { } at) _updated = at.Kind == DateTimeKind.Utc ? at.ToLocalTime() : at;
        AgoText = RowWords.Ago(_updated, DateTime.Now);
    }

    public bool HasPreview => Preview.Length > 0 && !IsCompact;

    public Guid Id { get; }
    public string Title { get; }
    public string Preview { get; }
    public bool IsPinned { get; }
    public bool IsDaily { get; }

    /// <summary>잠겼거나 덜 받아진 파일. 흐리게 보이고 열리지 않는다.</summary>
    public bool IsUnreadable { get; }

    /// <summary>이 요약으로 만들어도 보이는 것이 같은지(목록을 다시 맞출 때 바뀐 줄만 바꾸려고).</summary>
    public bool Shows(MemoSummary summary)
        => summary.Id == Id && MemoFormat.PlainTitle(summary.Title) == Title
           && (summary.Unreadable ? "읽지 못함" : summary.Preview) == Preview
           && summary.Pinned == IsPinned && summary.Daily == IsDaily && summary.Unreadable == IsUnreadable;

    [RelayCommand]
    private void Open() => _owner.OpenMemo(Id);
}

/// <summary>태그 칩 하나. 눌린 태그는 다시 누르면 풀린다. 빈 태그는 맨 앞의 "전체"다.</summary>
public sealed partial class MemoTagChip : ObservableObject
{
    private readonly MainViewModel _owner;

    public MemoTagChip(string tag, bool active, MainViewModel owner)
    {
        Tag = tag;
        IsActive = active;
        _owner = owner;
    }

    public string Tag { get; }
    public string Text => Tag.Length == 0 ? "전체" : "#" + Tag;
    public bool IsActive { get; }

    [RelayCommand]
    private void Toggle() => _owner.ToggleMemoTag(Tag);
}

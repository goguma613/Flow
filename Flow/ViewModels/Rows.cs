using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flow.Models;
using Flow.Services;

namespace Flow.ViewModels;

public abstract partial class RowBase : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EditSpan))]
    private bool _isEditing;

    /// <summary>
    /// 고치는 동안 제목 칸이 줄 전체를 쓰게 한다. 오른쪽 글은 그동안 볼 일이 없다.
    /// 칸 수보다 큰 값을 줘도 Grid 가 남은 칸까지만 잡는다.
    /// </summary>
    public int EditSpan => IsEditing ? 9 : 1;

    /// <summary>컴팩트 모드에서는 곁다리(이어 온 날)를 접고 줄 높이를 줄인다.</summary>
    [ObservableProperty] private bool _isCompact;

    /// <summary>
    /// 알림이 울려서 아직 처리되지 않은 상태. 처리할 때까지 물든 채로 남는다 —
    /// 신호가 사라지지 않으면 창 가림 감지도, 재알림도 필요 없다.
    /// </summary>
    [ObservableProperty] private bool _isRinging;

    /// <summary>물든 줄의 오른쪽에 적는 말. "지금" 또는 "10분 지남".</summary>
    [ObservableProperty] private string _ringText = "";

    [ObservableProperty] private bool _isDone;
    [ObservableProperty] private string _title = "";

    partial void OnIsCompactChanged(bool value)
    {
        RefreshRight();
        RefreshSteps();
    }

    partial void OnIsRingingChanged(bool value) => RefreshRight();

    partial void OnRingTextChanged(string value) => RefreshRight();

    partial void OnIsDoneChanged(bool value)
    {
        RefreshRight();
        if (!Suppressed) ApplyDone(value);
    }

    partial void OnTitleChanged(string value)
    {
        if (Suppressed || string.IsNullOrWhiteSpace(value)) return;
        ModelTitle = value.Trim();
        Owner.Persist();
    }

    /// <summary>모델에서 뷰로 값을 밀어 넣는 동안 변경 콜백이 되돌아 실행되는 것을 막는다.</summary>
    protected bool Suppressed { get; private set; }

    /// <summary>모델의 제목과 완료 여부를 화면 값에 옮긴다. 저장은 하지 않는다.</summary>
    protected void Show(string title, bool done)
    {
        Suppressed = true;
        Title = title;
        IsDone = done;
        Suppressed = false;
    }

    public abstract Guid Id { get; }

    protected abstract string ModelTitle { get; set; }

    protected abstract void ApplyDone(bool done);

    protected abstract bool IsRoutineItem { get; }

    // ── 오른쪽 글 ──

    protected abstract int OverdueCount { get; }

    protected abstract string WhenText { get; }

    /// <summary>시각만. 날짜가 이미 옆에 있는 예정 탭이 쓴다.</summary>
    public virtual string ClockText => "";

    protected virtual int StreakCount => 0;

    protected virtual bool IsDaily => true;

    /// <summary>알림이 원래 울렸어야 할 때. 시각이 없으면 null.</summary>
    public abstract DateTime? RingsAt(int dayStartHour);

    /// <summary>
    /// 끝낸 뒤에는 끝내기 전의 글을 그대로 붙들고 있는다. 화면에서는 안 보이고 자리만 지킨다 —
    /// 자리가 달라지면 긴 제목의 줄 수가 바뀌어 아래 줄이 다 움직인다.
    /// </summary>
    private (RightKind Kind, string Text) _right;

    private (RightKind Kind, string Text) Right => _right;

    public string RightText => Right.Text;
    public bool IsRightRinging => Right.Kind == RightKind.Ringing;
    public bool IsRightOverdue => Right.Kind == RightKind.Overdue;
    public bool IsRightPlain => Right.Kind is RightKind.When or RightKind.Streak;

    /// <summary>
    /// 제목에 마우스를 올렸을 때. 오른쪽에는 하나만 보이므로 거기서 진 것과 이어 온 날을 여기서 말한다.
    /// 말할 것이 없으면 null 이라 아무것도 안 뜬다.
    /// </summary>
    public string? TitleTip
    {
        get
        {
            if (IsDone) return null;
            var kind = Right.Kind;
            var parts = new List<string>();
            if (kind == RightKind.Ringing && OverdueCount > 0) parts.Add(RowWords.Overdue(OverdueCount));
            if (kind is RightKind.Ringing or RightKind.Overdue && WhenText.Length > 0) parts.Add(WhenText);
            if (StreakCount >= 2) parts.Add($"{StreakCount}번 이어서 했어요");
            return parts.Count == 0 ? null : string.Join(" · ", parts);
        }
    }

    protected virtual void RefreshRight()
    {
        if (!IsDone) _right = RowWords.Right(IsRinging ? RingText : "", OverdueCount, WhenText, IsCompact ? 0 : StreakCount, IsDaily);

        OnPropertyChanged(nameof(RightText));
        OnPropertyChanged(nameof(ClockText));
        OnPropertyChanged(nameof(IsRightRinging));
        OnPropertyChanged(nameof(IsRightOverdue));
        OnPropertyChanged(nameof(IsRightPlain));
        OnPropertyChanged(nameof(TitleTip));
        OnPropertyChanged(nameof(IsActive));
        OnPropertyChanged(nameof(CanEdit));
        OnPropertyChanged(nameof(CanChangePriority));
        OnPropertyChanged(nameof(CanMute));
    }

    // ── 중요도 (동그라미 굵기) ──

    public virtual bool IsHigh => false;
    public virtual bool IsMedium => false;
    public virtual bool IsLow => false;

    public bool IsNoPriority => !IsHigh && !IsMedium && !IsLow;

    public string? PriorityTip => IsHigh ? "중요도 높음" : IsMedium ? "중요도 보통" : IsLow ? "중요도 낮음" : null;

    // ── 메뉴에 무엇이 나오는지 ──

    public bool IsActive => !IsDone;
    public bool IsRoutine => IsRoutineItem;
    public bool IsTask => !IsRoutineItem;

    /// <summary>끝낸 할 일은 옮기거나 지우기만 한다. 루틴은 끝냈어도 내일 또 오므로 언제나 고칠 수 있다.</summary>
    public bool CanEdit => IsRoutineItem || !IsDone;
    public bool CanChangePriority => IsTask && !IsDone;
    public bool CanMute => HasReminder && CanEdit;

    /// <summary>알림이 걸려 있는지. 우클릭 메뉴의 '알림 끄기'가 이걸 본다.</summary>
    public abstract bool HasReminder { get; }

    /// <summary>동그라미. 언제나 완료다.</summary>
    [RelayCommand]
    private void Toggle()
    {
        if (CanToggle) IsDone = !IsDone;
    }

    /// <summary>
    /// 줄. 보통은 줄 전체가 완료라 작은 원을 정확히 노릴 필요가 없다.
    /// 단계가 있는 줄은 펼치거나 접는다. 끝낸 줄은 단계가 있어도 되돌리기다.
    /// </summary>
    [RelayCommand]
    private void Press()
    {
        if (HasSteps && !IsDone) Owner.ToggleSteps(this);
        else Toggle();
    }

    protected virtual bool CanToggle => true;

    [RelayCommand]
    private void Delete() => DeleteItem();

    protected abstract void DeleteItem();

    [RelayCommand]
    private void Snooze() => Owner.SnoozeReminder(this, Id, IsRoutineItem);

    [RelayCommand]
    private void Mute() => Owner.MuteReminder(Id, IsRoutineItem);

    [RelayCommand]
    private void SetPriority(Priority priority)
    {
        if (this is TaskRow task) Owner.SetPriority(task, priority);
    }

    /// <summary>할 일을 반복 루틴으로 옮긴다(반복 창이 뜬다).</summary>
    [RelayCommand]
    private void MoveToRoutine()
    {
        if (this is TaskRow task) Owner.MoveToRoutine(task);
    }

    [RelayCommand]
    private void MoveToTask()
    {
        if (this is RoutineRow routine) Owner.MoveToTask(routine);
    }

    [RelayCommand]
    private void ChangeRepeat()
    {
        if (this is RoutineRow routine) Owner.ChangeRepeat(routine);
    }

    // ── 이름 바꾸기 ──

    private string? _titleBeforeEdit;

    [RelayCommand]
    private void BeginRename()
    {
        _titleBeforeEdit = ModelTitle;
        IsEditing = true;
    }

    /// <summary>이름 편집을 끝내고 값을 확정한다. (Enter · 포커스 이탈)</summary>
    public void CommitRename()
    {
        _titleBeforeEdit = null;
        IsEditing = false;
        Show(ModelTitle, IsDone);
        Owner.RowRenamed();
    }

    /// <summary>편집을 취소하고 원래 이름으로 되돌린다. (Esc)</summary>
    public void CancelRename()
    {
        if (_titleBeforeEdit is not null)
        {
            ModelTitle = _titleBeforeEdit;
            _titleBeforeEdit = null;
            Owner.Persist();
        }

        IsEditing = false;
        // 빈 제목으로 저장하려 한 경우 등, 화면 값을 모델 값으로 되돌린다.
        Show(ModelTitle, IsDone);
    }

    // ── 메모 연결 ──

    /// <summary>메모 아이콘을 그릴지. 연결이 있고 그 메모가 지금 목록에 있을 때만. 없거나 휴지통이면 연결 값은 두고 숨긴다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMemoIcon))]
    private bool _hasMemo;

    // ── 단계 (연결한 메모의 체크 줄) ──

    /// <summary>단계를 보일지. 컴팩트와 "끝낸 일"에서는 보통 줄이다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMemoIcon))]
    [NotifyPropertyChangedFor(nameof(StepsTip))]
    private bool _hasSteps;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StepsTip))]
    private bool _isStepsOpen;

    /// <summary>"2/4"</summary>
    [ObservableProperty] private string _stepsText = "";

    /// <summary>루틴에 연결한 메모가 매일 풀리지 않을 때 보이는 스위치.</summary>
    [ObservableProperty] private bool _showDailySwitch;
    [ObservableProperty] private bool _isMemoDaily;

    /// <summary>단계가 있는 줄에서는 "2/4"가 그 자리를 쓰고, 메모는 펼친 뒤 "메모 열기"로 연다.</summary>
    public bool ShowMemoIcon => HasMemo && !HasSteps;

    public string? StepsTip => !HasSteps ? null : IsStepsOpen ? "접기" : "모든 단계 보기";

    /// <summary>지금 보이는 단계. 펼쳤으면 모두, 접었으면 다음 할 것 하나.</summary>
    public ObservableCollection<StepRow> Steps { get; } = [];

    private IReadOnlyList<MemoStep> _allSteps = [];

    /// <summary>화면을 맞출 때 본 단계들.</summary>
    public IReadOnlyList<MemoStep> AllSteps => _allSteps;

    /// <summary>메모 · 펼침 · 머무름이 바뀐 뒤 단계를 다시 맞춘다. 글이 같은 단계와 접힌 줄의 한 칸은 그대로 둔다. 새로 만들면 누르던 것과 초점이 사라진다.</summary>
    public void RefreshSteps()
    {
        if (!IsReady) return;

        _allSteps = HasMemo ? Owner.StepsOf(MemoId) : [];

        HasSteps = _allSteps.Count > 0 && !IsCompact && (!IsDone || Owner.IsLingering(Id));
        IsStepsOpen = HasSteps && Owner.IsStepsOpen(Id);
        StepsText = HasSteps ? MemoSteps.Count(_allSteps) : "";
        IsMemoDaily = HasSteps && Owner.IsMemoDaily(MemoId);
        // 스위치는 누르는 순간 스스로 넘어간다. 바꾸지 못했으면 값이 그대로라도 알려야 제자리로 돌아온다.
        OnPropertyChanged(nameof(IsMemoDaily));
        ShowDailySwitch = IsStepsOpen && IsRoutineItem && (!IsMemoDaily || Owner.KeepsDailySwitch(Id));

        var held = Owner.HeldStep(MemoId) is { } line ? _allSteps.FirstOrDefault(s => s.Line == line && s.Done) : null;
        var next = held ?? MemoSteps.Next(_allSteps);
        IReadOnlyList<MemoStep> shown = !HasSteps ? [] : IsStepsOpen ? _allSteps : next is null ? [] : [next with { Indent = 0 }];

        for (var i = 0; i < shown.Count; i++)
        {
            if (i == Steps.Count) Steps.Add(new StepRow(shown[i], this));
            else if (!Steps[i].TryFollow(shown[i], anyText: !IsStepsOpen)) Steps[i] = new StepRow(shown[i], this);
        }
        while (Steps.Count > shown.Count) Steps.RemoveAt(Steps.Count - 1);
    }

    /// <summary>만드는 도중에는 모델이 아직 없어 단계를 읽을 수 없다.</summary>
    protected bool IsReady { get; set; }

    public void PressStep(StepRow step) => Owner.CheckStep(this, step);

    [RelayCommand]
    private void ToggleMemoDaily() => Owner.SetMemoDaily(this, !IsMemoDaily);

    /// <summary>연결한 메모 id. 모델 값을 그대로 읽고 쓴다.</summary>
    public abstract Guid? MemoId { get; set; }

    /// <summary>'새 메모 만들기'의 본문이 될 제목.</summary>
    public string ItemTitle => ModelTitle;

    protected abstract MainViewModel Owner { get; }

    /// <summary>메모 목록이나 연결이 바뀐 뒤 메모 아이콘을 다시 맞춘다.</summary>
    public void RefreshMemo(ISet<Guid> liveIds)
    {
        HasMemo = MemoLinks.IsAlive(MemoId, liveIds);
        RefreshSteps();
    }

    /// <summary>줄 안의 단추라 눌러도 줄 체크로 번지지 않는다.</summary>
    [RelayCommand]
    private void OpenMemo() => Owner.OpenLinkedMemo(this);

    [RelayCommand]
    private void LinkNewMemo() => Owner.LinkNewMemo(this);

    [RelayCommand]
    private void LinkMemo(Guid id) => Owner.LinkMemo(this, id);

    [RelayCommand]
    private void UnlinkMemo() => Owner.UnlinkMemo(this);
}

/// <summary>오늘 화면에 보이는 단계 하나.</summary>
public sealed partial class StepRow : ObservableObject
{
    private readonly RowBase _row;

    [ObservableProperty] private bool _done;

    public StepRow(MemoStep step, RowBase row)
    {
        _row = row;
        TryFollow(step, anyText: true);
    }

    public int Line { get; private set; }
    [ObservableProperty] private string _text = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Inset))]
    private int _indent;

    public Thickness Inset => new(Indent * 16, 0, 0, 0);

    /// <summary>글이 같은 단계면 줄 번호와 체크만 따라간다. 다른 단계면 false.</summary>
    public bool TryFollow(MemoStep step, bool anyText = false)
    {
        if (!anyText && (step.Text != Text || step.Indent != Indent)) return false;
        Text = step.Text;
        Indent = step.Indent;
        Line = step.Line;
        Done = step.Done;
        return true;
    }

    [RelayCommand]
    private void Press() => _row.PressStep(this);
}

public sealed partial class RoutineRow : RowBase
{
    private static readonly string[] ShortDayNames = ["일", "월", "화", "수", "목", "금", "토"];

    private readonly MainViewModel _owner;

    public RoutineRow(Routine model, MainViewModel owner)
    {
        Model = model;
        _owner = owner;
        IsCompact = owner.IsCompact;
        HasMemo = owner.IsMemoAlive(model.MemoId);
        Sync();
        IsReady = true;
        RefreshSteps();
    }

    protected override MainViewModel Owner => _owner;

    public override Guid? MemoId
    {
        get => Model.MemoId;
        set => Model.MemoId = value;
    }

    public override Guid Id => Model.Id;

    protected override string ModelTitle
    {
        get => Model.Title;
        set => Model.Title = value;
    }

    protected override bool IsRoutineItem => true;

    protected override bool CanToggle => IsScheduledToday;

    protected override void ApplyDone(bool done) => _owner.SetRoutineDone(this, done);

    protected override void DeleteItem() => _owner.DeleteRoutine(this);

    protected override int OverdueCount => DayEngine.OverdueDays(Model, _owner.Today);

    protected override string WhenText => RowWords.When(null, Model.Time, _owner.Today);

    /// <summary>남는 항목에는 연속 기록이 없다. 대신 "사흘 밀림" · "다음 11/25"가 보인다.</summary>
    protected override int StreakCount => IsSticky ? 0 : Model.Streak;

    protected override bool IsDaily => Model.IsEveryDay && !DayEngine.HasRule(Model);

    public override DateTime? RingsAt(int dayStartHour)
        => Model.Time is { } time ? DayEngine.AtLogicalTime(_owner.Today, time, dayStartHour) : null;

    protected override void RefreshRight()
    {
        base.RefreshRight();
        OnPropertyChanged(nameof(ShowStreak));
        OnPropertyChanged(nameof(HasReminder));
        OnPropertyChanged(nameof(StreakText));
        OnPropertyChanged(nameof(ShowLate));
        OnPropertyChanged(nameof(EveryText));
        OnPropertyChanged(nameof(MarkTip));
    }

    public Routine Model { get; }

    // 아래는 루틴 탭의 줄이 쓴다. 오늘 화면은 RightText 하나로 된다.

    /// <summary>울리는 동안에는 그 자리를 알림 표시에 내준다. 둘이 겹치면 시끄럽다.</summary>
    public bool ShowStreak => StreakCount > 1 && !IsCompact && !IsRinging && IsScheduledToday;

    public string StreakText => RowWords.Streak(StreakCount, IsDaily);

    public bool ShowLate => HasOverdue && !IsRinging;

    /// <summary>"매일" · "매일 22시" · "매월 25일".</summary>
    public string EveryText => Model.Time is { } time ? $"{RepeatText} {RowWords.Clock(time)}" : RepeatText;

    public string? MarkTip => IsScheduledToday ? null : IsRepeatMissing ? "반복 정보가 없어요. 오른쪽 클릭에서 반복을 다시 정해 주세요" : "오늘은 차례가 아니에요";

    public override bool HasReminder => Model.Remind;

    public bool IsEveryDay => Model.IsEveryDay;

    /// <summary>오늘 해야 하는 루틴인지. 아닌 날에는 체크할 수 없다.</summary>
    public bool IsScheduledToday => _owner.CanToggleRoutine(this);

    public string DaysText => Model.IsEveryDay
        ? "매일"
        : string.Join(" ", Model.Days
            .OrderBy(d => ((int)d + 6) % 7)
            .Select(d => ShortDayNames[(int)d]));

    // ── 반복 ──

    /// <summary>못 하면 할 때까지 오늘에 남는 항목인지.</summary>
    public bool IsSticky => DayEngine.IsSticky(Model);

    /// <summary>반복 정보를 잃었거나 아직 못 받았거나 더 새 버전이 만든 루틴. 흐리게 보이고 체크할 수 없다.</summary>
    public bool IsRepeatMissing => DayEngine.IsRepeatMissing(Model);

    /// <summary>루틴 탭 줄의 반복 글. "매일" · "월 수 금" · "매월 25일" · "격주 월" · "반복 정보 없음".</summary>
    public string RepeatText => IsRepeatMissing ? "반복 정보 없음"
        : DayEngine.HasRule(Model) ? RepeatEngine.Describe(Model.Repeat!)
        : DaysText;

    /// <summary>오늘 차례가 아닌 루틴이 다음에 오는 날. "모레" · "11/25". 오늘 있는 것은 빈 글.</summary>
    public string NextText
    {
        get
        {
            if (IsScheduledToday || IsRepeatMissing) return "";
            return DayEngine.NextDay(Model, _owner.Today) is { } next ? RowWords.NextDay(next, _owner.Today) : "";
        }
    }

    public bool HasNext => NextText.Length > 0;

    /// <summary>남는 항목이 며칠 밀렸는지. 할 일과 같은 글.</summary>
    public string OverdueText => RowWords.Overdue(OverdueCount);

    public bool HasOverdue => OverdueText.Length > 0;

    public void Sync()
    {
        Show(Model.Title, Model.DoneToday);

        OnPropertyChanged(nameof(DaysText));
        OnPropertyChanged(nameof(IsEveryDay));
        OnPropertyChanged(nameof(IsScheduledToday));
        OnPropertyChanged(nameof(IsSticky));
        OnPropertyChanged(nameof(IsRepeatMissing));
        OnPropertyChanged(nameof(RepeatText));
        OnPropertyChanged(nameof(NextText));
        OnPropertyChanged(nameof(HasNext));
        OnPropertyChanged(nameof(OverdueText));
        OnPropertyChanged(nameof(HasOverdue));
        RefreshRight();
    }
}

public sealed partial class TaskRow : RowBase
{
    private readonly MainViewModel _owner;

    public TaskRow(TaskItem model, MainViewModel owner, DateOnly today)
    {
        Model = model;
        _owner = owner;
        IsCompact = owner.IsCompact;
        HasMemo = owner.IsMemoAlive(model.MemoId);
        Today = today;
        Sync(today);
        IsReady = true;
        RefreshSteps();
    }

    protected override MainViewModel Owner => _owner;

    public override Guid? MemoId
    {
        get => Model.MemoId;
        set => Model.MemoId = value;
    }

    public override Guid Id => Model.Id;

    protected override string ModelTitle
    {
        get => Model.Title;
        set => Model.Title = value;
    }

    protected override bool IsRoutineItem => false;

    public override string ClockText => Model.DueTime is { } time ? RowWords.Clock(time) : "";

    protected override void ApplyDone(bool done) => _owner.SetTaskDone(this, done);

    protected override void DeleteItem() => _owner.DeleteTask(this);

    public TaskItem Model { get; }
    public DateOnly Today { get; private set; }

    public override bool IsHigh => Model.Priority == Priority.High;
    public override bool IsMedium => Model.Priority == Priority.Medium;
    public override bool IsLow => Model.Priority == Priority.Low;

    /// <summary>
    /// 밀린 날. 날이 바뀔 때 마감을 오늘로 옮기며 센 것에, '미완료 넘기기'를 꺼 둬서
    /// 지난 날짜 그대로 남은 만큼을 더한다. 앞날로 잡힌 것은 밀린 것이 아니다.
    /// </summary>
    protected override int OverdueCount => Model.Due is { } due
        ? due > Today ? 0 : Model.CarryOverCount + Today.DayNumber - due.DayNumber
        : Model.CarryOverCount;

    protected override string WhenText => RowWords.When(Model.Due, Model.DueTime, Today);

    public override bool HasReminder => Model.Remind;

    public override DateTime? RingsAt(int dayStartHour) => Model.DueTime is { } time
        ? DayEngine.AtLogicalTime(Model.Due ?? Today, time, dayStartHour)
        : null;

    public void Sync(DateOnly today)
    {
        Today = today;
        Show(Model.Title, Model.Done);

        OnPropertyChanged(nameof(IsHigh));
        OnPropertyChanged(nameof(IsMedium));
        OnPropertyChanged(nameof(IsLow));
        OnPropertyChanged(nameof(IsNoPriority));
        OnPropertyChanged(nameof(PriorityTip));
        RefreshRight();
    }
}

public sealed partial class BackupRow : ObservableObject
{
    private readonly MainViewModel _owner;

    [ObservableProperty] private bool _isConfirming;

    public BackupRow(BackupEntry entry, MainViewModel owner)
    {
        Entry = entry;
        _owner = owner;
    }

    public BackupEntry Entry { get; }

    public string WhenText => Entry.CreatedAt.ToString("M월 d일 (ddd) HH:mm");

    public string DetailText => Entry.Memos > 0
        ? $"루틴 {Entry.Routines} · 할 일 {Entry.Tasks} · 메모 {Entry.Memos}"
        : $"루틴 {Entry.Routines} · 할 일 {Entry.Tasks}";

    public bool HasTag => Entry.Tag.Length > 0;

    public string TagText => Entry.Tag switch
    {
        "update" => "업데이트 직전",
        "manual" => "직접 만듦",
        "before-restore" => "되돌리기 직전",
        _ => Entry.Tag
    };

    [RelayCommand]
    private void Ask() => IsConfirming = true;

    [RelayCommand]
    private void Cancel() => IsConfirming = false;

    [RelayCommand]
    private void Confirm() => _owner.RestoreFrom(this);
}

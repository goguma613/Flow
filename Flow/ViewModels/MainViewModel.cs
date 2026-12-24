using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Flow.Models;
using Flow.Services;

namespace Flow.ViewModels;

public sealed partial class MainViewModel : ObservableObject, IDisposable
{
    /// <summary>
    /// 분 경계를 얼마나 지나서 깨울지. 0으로 두면 타이머가 살짝 이르게 깨어
    /// 아직 그 분이 되지 않았다고 판정하고 다음 분까지 통째로 놓친다.
    /// </summary>
    private static readonly TimeSpan TickGuard = TimeSpan.FromMilliseconds(150);

    /// <summary>이만큼 기다려도 저장 폴더가 안 오면 알린다. 부팅 직후의 몇 초 지연은 넘긴다.</summary>
    private static readonly TimeSpan FolderWarnAfter = TimeSpan.FromSeconds(25);


    /// <summary>켜 둔 동안 다시 확인하는 주기. 시작할 때는 이와 무관하게 한 번 본다.</summary>
    private static readonly TimeSpan UpdateCheckInterval = TimeSpan.FromMinutes(30);

    /// <summary>
    /// 창이 뜨고 자리를 잡을 때까지만 기다린다.
    /// 확인 자체는 배경에서 도는 작은 요청이라 시작을 늦추지 않는다.
    /// </summary>
    private static readonly TimeSpan UpdateCheckDelay = TimeSpan.FromSeconds(0.8);

    /// <summary>
    /// 진행 표시를 최소 이만큼은 띄워 둔다.
    /// 회선이 빠르면 47MB가 2초 만에 끝나는데, 그대로면 번쩍하고 사라져 고장처럼 보인다.
    /// </summary>
    private static readonly TimeSpan MinimumBusyDisplay = TimeSpan.FromSeconds(1.6);

    /// <summary>"내일 3시"는 새벽 3시로 읽힌다. 예시를 그대로 따라 해도 어긋나지 않게 오후를 적는다.</summary>
    private const string TodayPlaceholder = "할 일 추가 — 내일 오후 3시 회의";

    private readonly DataStore _store;
    private readonly UpdateService _updates = new();
    private DispatcherTimer? _updateTimer;

    /// <summary>30분 확인의 내려받기가 실패하면 이때까지 30분 확인을 쉰다. 메모리에만 둔다(다음 실행 때 다시 해 본다).</summary>
    private DateTime? _periodicUpdatePausedUntil;
    private DateTime _busyStartedAt;
    private readonly DispatcherTimer _timer;
    private readonly DispatcherTimer _statusTimer;
    private readonly DispatcherTimer _busyTimer;
    private readonly DispatcherTimer _foldTimer;

    /// <summary>마지막으로 끝낸 때부터 이만큼 지나면 끝낸 줄을 한꺼번에 접는다.</summary>
    private static readonly TimeSpan FoldDelay = TimeSpan.FromSeconds(3);

    /// <summary>
    /// 끝냈지만 아직 제자리에 머무는 것들. 저장은 이미 됐고 화면에서만 머문다 —
    /// 이어서 여러 개를 끝내는 동안 줄이 밀려 엉뚱한 것을 누르지 않게 한다.
    /// </summary>
    private readonly HashSet<Guid> _lingering = [];
    private DateOnly _headerDay;
    private readonly DispatcherTimer _memoScanTimer;

    /// <summary>드라이브가 다른 PC 의 메모를 내려받는 것을 따라가는 주기.</summary>
    private static readonly TimeSpan MemoScanInterval = TimeSpan.FromSeconds(10);

    private AppData _data;
    private DateOnly _today;

    [ObservableProperty] private string _monthText = "";
    [ObservableProperty] private string _dayText = "";
    [ObservableProperty] private string _weekdayText = "";
    [ObservableProperty] private bool _isSaturday;
    [ObservableProperty] private bool _isSunday;

    /// <summary>"저장됨" 같은 잠깐 뜨는 말. 6초 뒤 지워진다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderNote))]
    private string _statusText = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderNote))]
    [NotifyPropertyChangedFor(nameof(ShowCount))]
    [NotifyPropertyChangedFor(nameof(ShowCompactNote))]
    private bool _hasStatus;

    /// <summary>"지금 · 약 먹기". 처리할 때까지 남는다. 오늘 탭에서는 물든 줄이 대신한다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderNote))]
    private string _ringingText = "";

    [ObservableProperty] private double _progress;

    /// <summary>오늘 남은 개수. 0 이면 다 한 것이거나 아무것도 없는 것이다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LeftCountText))]
    [NotifyPropertyChangedFor(nameof(LeftWord))]
    [NotifyPropertyChangedFor(nameof(CompactHeadline))]
    [NotifyPropertyChangedFor(nameof(CompactCount))]
    private int _leftCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCount))]
    [NotifyPropertyChangedFor(nameof(LeftWord))]
    [NotifyPropertyChangedFor(nameof(CompactHeadline))]
    [NotifyPropertyChangedFor(nameof(CompactCount))]
    private bool _hasTodayItems;

    /// <summary>오늘 것을 다 끝냈고, 끝낸 줄도 접혔다. "참 잘했어요" 도장을 찍을 때다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowPraise))]
    private bool _allDone;
    [ObservableProperty] private string _quickAddText = "";

    /// <summary>적는 중에 입력칸 위에 뜨는 작은 날짜 장. 비어 있으면 안 뜬다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreview))]
    [NotifyPropertyChangedFor(nameof(ShowPinnedMemos))]
    private string _previewMain = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPreviewSub))]
    private string _previewSub = "";
    [ObservableProperty] private string _previewDay = "";
    [ObservableProperty] private bool _previewSaturday;
    [ObservableProperty] private bool _previewSunday;
    [ObservableProperty] private string _quickAddPlaceholder = TodayPlaceholder;
    [ObservableProperty] private int _selectedTab;

    /// <summary>메모 탭의 검색어. 바뀌면 목록을 다시 거른다.</summary>
    [ObservableProperty] private string _memoSearch = "";

    /// <summary>메모 탭에서 눌러 둔 태그('#' 없이). 다시 누르면 비운다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMemoTag))]
    [NotifyPropertyChangedFor(nameof(ShowMemoTags))]
    private string? _memoTag;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowMemoTags))]
    private bool _hasMemoTags;

    [ObservableProperty] private bool _memosEmpty;
    [ObservableProperty] private string _memosEmptyText = "";
    [ObservableProperty] private bool _isSettingsOpen;
    [ObservableProperty] private bool _isHelpOpen;

    /// <summary>창을 직접 작게 줄였을 때. 머리말을 접어 목록에 자리를 내준다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChromeVisible))]
    [NotifyPropertyChangedFor(nameof(BottomVisible))]
    [NotifyPropertyChangedFor(nameof(ShowBottomHint))]
    [NotifyPropertyChangedFor(nameof(ShowBigDate))]
    [NotifyPropertyChangedFor(nameof(ShowLineDate))]
    [NotifyPropertyChangedFor(nameof(ShowPageTitle))]
    [NotifyPropertyChangedFor(nameof(ShowPraise))]
    [NotifyPropertyChangedFor(nameof(UpdateRow))]
    [NotifyPropertyChangedFor(nameof(ListRowSpan))]
    [NotifyPropertyChangedFor(nameof(BottomSheetVisible))]
    [NotifyPropertyChangedFor(nameof(ShowRoutineLabel))]
    [NotifyPropertyChangedFor(nameof(ShowTaskLabel))]
    [NotifyPropertyChangedFor(nameof(ShowSideStrap))]
    [NotifyPropertyChangedFor(nameof(ShowCompactNote))]
    private bool _isCompact;

    /// <summary>창이 낮아 큰 날짜를 그리면 목록이 안 남을 때. 날짜를 한 줄로 줄인다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowBigDate))]
    [NotifyPropertyChangedFor(nameof(ShowLineDate))]
    [NotifyPropertyChangedFor(nameof(ShowPraise))]
    private bool _isShort;

    /// <summary>창이 좁아 컴팩트에서 왼쪽 띠를 놓을 자리가 없는지.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSideStrap))]
    private bool _isNarrow;

    /// <summary>컴팩트일 때 마우스가 창 위에 있거나 입력칸에 커서가 놓인 상태.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChromeVisible))]
    private bool _compactRevealed;

    /// <summary>컴팩트일 때 아래쪽 묶음(탭·입력칸)이 올라와 있는 상태.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BottomVisible))]
    [NotifyPropertyChangedFor(nameof(ShowBottomHint))]
    [NotifyPropertyChangedFor(nameof(BottomSheetVisible))]
    private bool _compactBottomRevealed;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateNotice))]
    [NotifyPropertyChangedFor(nameof(BottomSheetVisible))]
    private bool _updateReady;
    [ObservableProperty] private string _updateText = "";
    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private string _updateStatus = "";

    /// <summary>확인·내려받기가 진행 중일 때만 켜진다. 위쪽에 진행 줄을 띄운다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateNotice))]
    [NotifyPropertyChangedFor(nameof(BottomSheetVisible))]
    private bool _isUpdateBusy;

    /// <summary>
    /// 저장 폴더가 아직 안 나타난 상태. 클라우드 폴더는 그 프로그램이 떠야 존재한다.
    /// 이때는 아무것도 저장하지 않는다 — 쓰는 순간 진짜 데이터를 덮어쓰기 때문이다.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUpdateNotice))]
    [NotifyPropertyChangedFor(nameof(BottomSheetVisible))]
    private bool _waitingForFolder;
    [ObservableProperty] private bool _isUpdateDownloading;
    [ObservableProperty] private string _updateBusyText = "";
    [ObservableProperty] private string _updatePercentText = "";
    [ObservableProperty] private double _updateProgress;
    [ObservableProperty] private string _backupSummary = "";
    [ObservableProperty] private bool _isRestoreOpen;
    [ObservableProperty] private bool _hasBackups;
    [ObservableProperty] private bool _showCompleted;

    /// <summary>오늘 화면 아래에서 예정 목록을 펼쳐 놓았는지.</summary>
    [ObservableProperty] private bool _showUpcomingOnToday;
    [ObservableProperty] private string _completedHeader = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTail))]
    private bool _hasCompleted;
    [ObservableProperty] private string _upcomingHeader = "";
    [ObservableProperty] private string _upcomingTip = "";
    [ObservableProperty] private bool _todayIsEmpty;
    [ObservableProperty] private string _upcomingEmptyText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderNote))]
    private string _streakSummary = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeaderNote))]
    private string _memoCountText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowRoutineLabel))]
    private bool _hasTodayRoutines;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowTaskLabel))]
    private bool _hasTodayTasks;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTail))]
    private bool _hasUpcoming;
    [ObservableProperty]
    private bool _hasRoutines;
    [ObservableProperty] private bool _upcomingIsEmpty;

    public MainViewModel()
    {
        _store = new DataStore();
        _data = _store.Load();
        _today = DayEngine.LogicalDate(DateTime.Now, _data.Settings.DayStartHour);

        // 매월 · 격주 같은 반복은 규칙 파일에 있다. 폰의 일을 넣거나 하루를 넘기기 전에 달아야 한다.
        Repeats = new RepeatStore(DataStore.Directory, () => !_store.WaitingForFolder);
        AttachRepeats();

        // 폰에서 온 일은 롤오버 앞뒤로 한 번씩 넣는다. 월요일 밤 폰으로 한 체크를
        // 화요일 아침에 받았다면, 롤오버 전이라야 월요일 몫으로 들어가 연속 기록에 잡힌다.
        _phone = new PhoneLinkStore(DataStore.Directory);
        // 메모 체크는 여기서 넣지 않는다 — 아래 매일 초기화가 끝난 뒤에 넣어야 오늘 넣은 체크가 바로 풀리지 않는다.
        if (!_store.WaitingForFolder) _phoneOps = _phone.ReadInbox();
        var fromPhone = ApplyPhoneOps(withMemos: false);

        var result = DayEngine.Rollover(_data, _today);

        var fromPhoneToday = ApplyPhoneOps(withMemos: false);
        fromPhone += fromPhoneToday;

        DayEngine.SyncToday(_data, _today);
        Save();

        // 폰이 볼 화면은 바뀐 직후에 몰아서 쓴다. 연달아 체크하는 동안 매번 올리지 않도록.
        _phoneViewTimer = new DispatcherTimer { Interval = PhoneViewDelay };
        _phoneViewTimer.Tick += (_, _) =>
        {
            _phoneViewTimer.Stop();
            PushToPhone();
        };

        _phonePollTimer = new DispatcherTimer { Interval = PhonePollInterval };
        _phonePollTimer.Tick += (_, _) => PollPhone();
        _phonePollTimer.Start();
        RefreshPhoneLinkStatus();

        // 고정 주기로 돌면 앱을 켠 시점에 따라 분 경계와 어긋난다.
        // 21:22 알림이 21:22:28에 울리는 식인데, 사람은 그걸 늦다고 느낀다.
        // 알림 시각은 늘 분 단위이므로 분 경계 바로 뒤로 맞춘다 —
        // 늦는 느낌이 사라지고, 깨는 횟수는 분당 2번에서 1번으로 오히려 줄어든다.
        WaitingForFolder = _store.WaitingForFolder;
        if (WaitingForFolder) _waitingSince = DateTime.Now;

        // 메모는 파일마다 따로 있어 data.json 과 별개로 훑는다. 목록에는 요약만 올린다.
        Memos = new MemoStore(DataStore.Directory, () => !_store.WaitingForFolder, () => DateTime.Now);
        Memos.Scan();
        Memos.PurgeTrash(_today);

        // 하루가 바뀐 뒤 처음 켰으면 '매일 초기화' 메모의 체크를 푼다. 그 전에 하루치 백업을 남겨
        // 어제 마지막 체크가 백업에 담기게 한다(CheckRollover 와 같은 순서).
        // 아직 메모 창이 없으니 먼저 저장할 글도, 건너뛸 메모도 없다. 못 푼 것은 매 분 다시 해 본다.
        BackUpIfDue();
        _memoResetTried = _today;
        MarkMemoReset(Memos.ResetDaily(_today));

        // 폰에서 온 메모의 일(체크·고치기·연결)은 매일 초기화 뒤에. 아직 메모 창이 없으니 쓰는 중인 메모도 없다.
        var fromPhoneMemos = ApplyPhoneOps();
        if (fromPhoneMemos.NeedsSave) Save();
        fromPhone += fromPhoneMemos;

        // MemoStore 는 스레드 안전하지 않으므로 UI 스레드 타이머로만 훑는다.
        _memoScanTimer = new DispatcherTimer { Interval = MemoScanInterval };
        _memoScanTimer.Tick += (_, _) =>
        {
            ScanRepeats();
            if (!Memos.Scan()) return;
            RefreshMemos();
            MemosChanged?.Invoke();
        };
        _memoScanTimer.Start();

        // 부팅 직후라면 클라우드가 곧 붙는다. 분 단위 틱으로는 너무 늦어 따로 자주 본다.
        _recoverTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _recoverTimer.Tick += (_, _) =>
        {
            TryRecoverDataFolder();
            WarnIfFolderStaysMissing();
        };
        if (WaitingForFolder) _recoverTimer.Start();

        _timer = new DispatcherTimer();
        _timer.Tick += (_, _) =>
        {
            ScheduleNextTick();
            RefreshPaper(DateTime.Now);
            SyncFromDisk();
            CheckRollover();
            SyncWithPhone();
            FireDueReminders(DateTime.Now);
            // "지금"이 "10분 지남"으로 넘어간다.
            if (HasRinging) RefreshRinging();
            // "방금"이 "1분 전"으로 넘어간다.
            foreach (var row in MemoRows) row.Touch();
            MinutePassed?.Invoke();
        };

        RefreshPaper(DateTime.Now);
        ScheduleNextTick();
        _timer.Start();

        _busyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _busyTimer.Tick += (_, _) =>
        {
            _busyTimer.Stop();
            IsUpdateBusy = false;
        };

        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        _statusTimer.Tick += (_, _) =>
        {
            _statusTimer.Stop();
            HasStatus = false;
        };

        _foldTimer = new DispatcherTimer { Interval = FoldDelay };
        _foldTimer.Tick += (_, _) => FoldFinished();

        _stepTimer = new DispatcherTimer { Interval = StepDelay };
        _stepTimer.Tick += (_, _) => PassSteps();

        _deletedTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _deletedTimer.Tick += (_, _) => ForgetDeleted();

        // exe 위치가 바뀌었을 수 있으니 자동 시작 등록을 다시 맞춘다.
        if (_data.Settings.RunAtStartup) StartupService.SetEnabled(true);

        // 처음 켠 사람에게는 사용법을 먼저 보여준다.
        IsHelpOpen = _store.StartedFresh;

        UpdateService.CleanUpAfterUpdate();
        ScheduleUpdateCheck();
        RefreshBackupSummary();

        RebuildAll();
        RefreshMemos();
        if (result.Changed) Announce(result.DaysElapsed == 1
            ? "새 하루가 시작돼 루틴 체크를 풀었어요"
            : $"{result.DaysElapsed}일이 지나 기록을 정리하고 체크를 풀었어요");
        else if (fromPhone.Changed > 0) Announce(PhoneLinkEngine.Describe(fromPhone));
        AnnounceUnsavedMemos();

        PushToPhone();
    }

    /// <summary>지난번 끝날 때 저장하지 못해 이 PC 에 따로 남긴 메모가 있으면 알린다. 다른 안내보다 앞선다.</summary>
    private void AnnounceUnsavedMemos()
    {
        var folder = DeviceStore.UnsavedMemoFolder;
        int count;
        try
        {
            count = System.IO.Directory.Exists(folder) ? System.IO.Directory.EnumerateFiles(folder, "*.md").Count() : 0;
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            return;
        }

        if (count > 0) Announce($"저장하지 못한 메모 {count}개를 따로 남겨 두었어요 · {folder} 의 파일을 저장 폴더의 memos로 옮기면 다시 보여요");
    }

    public ObservableCollection<RoutineRow> TodayRoutines { get; } = [];
    public ObservableCollection<RoutineRow> AllRoutines { get; } = [];
    public ObservableCollection<TaskRow> TodayTasks { get; } = [];
    /// <summary>오늘 끝낸 루틴과 할 일. 목록 맨 아래 "끝낸 일 n개" 밑에 접혀 있다.</summary>
    public ObservableCollection<RowBase> CompletedRows { get; } = [];
    public ObservableCollection<TaskRow> UpcomingTasks { get; } = [];
    /// <summary>루틴 탭의 달력. 최근 네 주, 월요일부터.</summary>
    [ObservableProperty] private IReadOnlyList<CalendarDay> _calendar = [];

    /// <summary>예정 탭. UpcomingTasks 와 같은 줄을 날짜로 묶은 것.</summary>
    public ObservableCollection<UpcomingDay> UpcomingDays { get; } = [];
    public ObservableCollection<BackupRow> Backups { get; } = [];
    public ObservableCollection<MemoRow> MemoRows { get; } = [];

    /// <summary>고정한 메모. 위젯 아래(입력칸 위)에 늘 보여 바로 연다. 메모 탭에서는 목록 맨 위에 있으니 숨긴다.</summary>
    public ObservableCollection<MemoRow> PinnedMemos { get; } = [];

    public bool ShowPinnedMemos => PinnedMemos.Count > 0 && !IsMemoTab && !HasPreview;
    public ObservableCollection<string> MemoTags { get; } = [];
    public ObservableCollection<MemoTagChip> MemoTagChips { get; } = [];

    /// <summary>메모 폴더. 메모 창도 같은 것을 쓴다(한 곳에서만 훑고 쓰도록).</summary>
    public MemoStore Memos { get; }

    /// <summary>메모를 열어 달라는 요청(메모, 바로 쓰기). null 이면 메모 창만 연다. 창은 MainWindow 가 만든다.</summary>
    public event Action<Guid?, bool>? MemoOpenRequested;

    /// <summary>훑기나 되돌리기로 메모 목록이 바뀌었을 때. 열려 있는 메모 창이 듣는다.</summary>
    public event Action? MemosChanged;

    /// <summary>반복을 골랐으니 이제 제목을 적을 차례다. 입력칸을 누르지 않아도 되게.</summary>
    public event Action? QuickAddFocusRequested;

    /// <summary>분이 바뀌었다. 메모 창의 "방금 고쳤어요"가 멈춰 있지 않게.</summary>
    public event Action? MinutePassed;

    /// <summary>되돌리기·폴더 옮기기·업데이트 직전. 열려 있는 메모 창이 쓰던 글을 먼저 저장한다.</summary>
    public event Action? MemoFlushRequested;

    /// <summary>열려 있는 메모 창이 쓰던 글을 지금 저장하게 한다.</summary>
    public void FlushMemos() => MemoFlushRequested?.Invoke();

    /// <summary>할 일·루틴의 메모 연결이나 그 목록이 바뀌었을 때. 메모 창이 '연결:' 줄을 다시 맞춘다.</summary>
    public event Action? MemoLinksChanged;

    /// <summary>
    /// 열린 메모 창이 그 메모를 저장 안 된 글과 함께(또는 쓰기 모드로) 들고 있는지. 메모 창을 만들 때 MainWindow 가 꽂고 닫힐 때 뺀다.
    /// 매일 초기화가 이 메모를 이번에는 건너뛰고 매 분 다시 해 본다 — 풀어 버리면 쓰던 글과 엇갈린다.
    /// </summary>
    public Func<Guid, bool>? IsMemoDirty { get; set; }

    /// <summary>메모 창에 열린 메모(없으면 null). 롤오버에서 그 메모가 풀 차례일 때만 먼저 저장하게 한다. IsMemoDirty 와 함께 꽂고 뺀다.</summary>
    public Func<Guid?>? OpenMemoId { get; set; }

    /// <summary>지금 목록에 있는 메모 id. 메모 아이콘을 그릴지 정한다. RefreshMemos 가 맞춘다.</summary>
    private HashSet<Guid> _liveMemoIds = [];

    /// <summary>매일 초기화를 마지막으로 끝낸 논리적 날짜. 날짜를 다른 길(동기화·되돌리기)로 바꿔도 놓치지 않게.
    /// 건너뛴 메모가 남아 있으면 적지 않고, 매 분 남은 것만 다시 해 본다.</summary>
    private DateOnly? _memoResetDay;

    /// <summary>그 날 첫 매일 초기화(열린 메모 저장 포함)를 해 본 날. 같은 날 다시 할 때는 열린 메모를 건드리지 않는다.</summary>
    private DateOnly? _memoResetTried;

    /// <summary>
    /// 울렸는데 아직 처리되지 않은 항목들. 파일에 남기지 않는다 —
    /// 앱을 껐다 켜면 사라지지만, 그때는 목록에 마감 시각이 그대로 보인다.
    /// </summary>
    private readonly HashSet<Guid> _ringing = [];

    /// <summary>저장 폴더가 돌아왔는지 짧게 되풀이해 보는 타이머. 기다리는 동안에만 돈다.</summary>
    private readonly DispatcherTimer _recoverTimer;

    /// <summary>기다리기 시작한 시각. 잠깐 늦는 것과 정말 안 오는 것을 가르는 데 쓴다.</summary>
    private DateTime? _waitingSince;

    /// <summary>이번에 기다리는 동안 이미 한 번 알렸는지. 부팅할 때마다 잔소리하지 않는다.</summary>
    private bool _warnedAboutFolder;

    public AppSettings Settings => _data.Settings;

    /// <summary>새 버전을 받아 적용했을 때. 창에서 앱을 다시 시작시킨다.</summary>
    public event Action? RestartRequested;

    public string AppVersionText => $"버전 {UpdateService.CurrentText}";

    public bool AutoUpdate
    {
        get => _data.Settings.AutoUpdate;
        set
        {
            if (_data.Settings.AutoUpdate == value) return;
            _data.Settings.AutoUpdate = value;
            OnPropertyChanged();
            Persist();
        }
    }

    public string DataPath => DataStore.Directory;

    /// <summary>기본 자리가 아니라 사용자가 직접 고른 폴더를 쓰고 있는지.</summary>
    public bool UsesCustomFolder => DataLocation.Chosen is not null;

    public bool AutoBackup
    {
        get => _data.Settings.AutoBackup;
        set
        {
            if (_data.Settings.AutoBackup == value) return;
            _data.Settings.AutoBackup = value;
            OnPropertyChanged();
            Persist();
        }
    }

    public bool IsTodayTab => SelectedTab == 0;
    public bool IsRoutineTab => SelectedTab == 1;
    public bool IsUpcomingTab => SelectedTab == 2;
    public bool IsMemoTab => SelectedTab == 3;

    partial void OnSelectedTabChanged(int value)
    {
        OnPropertyChanged(nameof(IsTodayTab));
        OnPropertyChanged(nameof(IsRoutineTab));
        OnPropertyChanged(nameof(IsUpcomingTab));
        OnPropertyChanged(nameof(IsMemoTab));
        OnPropertyChanged(nameof(ShowPinnedMemos));
        OnPropertyChanged(nameof(ShowBigDate));
        OnPropertyChanged(nameof(ShowLineDate));
        OnPropertyChanged(nameof(ShowPageTitle));
        OnPropertyChanged(nameof(ShowPraise));
        OnPropertyChanged(nameof(PageTitle));
        OnPropertyChanged(nameof(HeaderNote));

        RefreshExamples();

        if (value == 3) RefreshMemos();

        // 탭이 바뀌면 같은 문장도 다르게 해석되므로 미리보기를 다시 만든다.
        UpdateQuickAddHint(QuickAddText);
    }

    /// <summary>입력칸의 예시. 날짜가 들어가 있어 날이 바뀌면 다시 만든다.</summary>
    private void RefreshExamples()
    {
        UpcomingEmptyText = $"예정된 할 일이 없어요\n\"{RowWords.ExampleDate(_today)} 세금 신고\"처럼 적어 보세요";
        QuickAddPlaceholder = SelectedTab switch
        {
            1 => "루틴 추가 — 매주 월요일 회의",
            2 => $"예정 추가 — {RowWords.ExampleDate(_today)} 세금 신고",
            3 => "새 메모 제목",
            _ => TodayPlaceholder
        };
    }

    /// <summary>
    /// 머리말 버튼을 지금 보여줄지. 보통 모드에서는 늘 보이고,
    /// 컴팩트에서는 마우스가 창 위에 있을 때만 보인다.
    /// 버튼은 머리말에 비워 둔 자리에 뜨므로 목록을 가리지 않는다.
    /// </summary>
    public bool ChromeVisible => !IsCompact || CompactRevealed;

    /// <summary>
    /// 탭과 입력칸을 지금 보여줄지.
    /// 이 둘은 목록을 덮으므로 컴팩트에서는 아래쪽 끝에 다가갔을 때만 올라온다.
    /// 목록 위에서 떠 버리면 누르려던 항목을 가려 체크를 막는다.
    /// </summary>
    public bool BottomVisible => !IsCompact || CompactBottomRevealed;

    /// <summary>아래쪽에 뭔가 숨어 있다는 것을 알려 주는 손잡이.</summary>
    public bool ShowBottomHint => IsCompact && !CompactBottomRevealed;

    // ── 머리말. 넷 가운데 하나만 보인다(컴팩트는 철심 띠에 얹는다). ──
    public bool ShowBigDate => IsTodayTab && !IsCompact && !IsShort;
    public bool ShowLineDate => IsTodayTab && !IsCompact && IsShort;
    public bool ShowPageTitle => !IsTodayTab && !IsCompact;
    public string PageTitle => SelectedTab switch { 1 => "루틴", 2 => "예정", 3 => "메모", _ => "" };

    /// <summary>다른 탭의 제목 오른쪽 글. 잠깐 뜨는 말이 먼저, 다음이 울리는 알림, 보통 때는 그 탭의 수.</summary>
    public string HeaderNote => HasStatus ? StatusText : RingingText.Length > 0 ? RingingText : SelectedTab switch
    {
        1 => StreakSummary,
        2 => UpcomingTasks.Count > 0 ? $"할 일 {UpcomingTasks.Count}개" : "",
        3 => MemoCountText,
        _ => ""
    };

    /// <summary>"8개 남았어요" 줄. 상태 글이 뜨면 그동안 자리를 내준다.</summary>
    public bool ShowCount => HasTodayItems && !HasStatus;
    public bool ShowPraise => AllDone && ShowBigDate;
    public string LeftCountText => LeftCount > 0 ? $"{LeftCount}개" : "";
    public string LeftWord => !HasTodayItems ? "" : LeftCount > 0 ? "남았어요" : "오늘 할 일을 다 했어요";
    /// <summary>컴팩트의 날짜 띠를 왼쪽에 세울지.</summary>
    public bool ShowSideStrap => IsCompact && !IsNarrow;

    /// <summary>컴팩트에서 잠깐 뜨는 말. 지운 뒤의 "되돌리기" 띠와 같은 자리라 그때는 비켜 준다.</summary>
    public bool ShowCompactNote => IsCompact && HasStatus && !HasDeleted;

    /// <summary>왼쪽 띠의 "8개 남음".</summary>
    public string CompactCount => !HasTodayItems ? "" : LeftCount > 0 ? $"{LeftCount}개 남음" : "다 했어요";

    public string CompactHeadline => !HasTodayItems ? $"{DayText} {WeekdayText}"
        : LeftCount > 0 ? $"{DayText} {WeekdayText} · {LeftCount}개 남음"
        : $"{DayText} {WeekdayText} · 다 했어요";

    public bool HasPreview => PreviewMain.Length > 0;
    public bool HasPreviewSub => PreviewSub.Length > 0;

    /// <summary>
    /// 업데이트 소식이 놓이는 줄.
    ///
    /// 컴팩트에서는 탭·입력칸보다 아래, 맨 끝 줄로 내린다.
    /// 그 위에 두면 묶음이 펼쳐질 때 목록 줄이 줄어들면서 이 띠가 위로 밀려 올라간다.
    /// 그러면 띠를 누르러 올라간 마우스가 유지 구역을 벗어나 묶음이 접히고,
    /// 띠는 다시 내려오고, 마우스는 다시 구역에 들어가며 깜빡임이 반복된다.
    /// 맨 끝 줄은 위 줄들이 자라도 자리가 그대로라 이 고리가 끊긴다.
    /// </summary>
    public int UpdateRow => IsCompact ? 6 : 3;

    /// <summary>
    /// 컴팩트에서는 목록이 아래쪽 줄들까지 덮는다.
    /// 그래야 탭과 입력칸이 나타나고 사라져도 목록의 크기가 그대로다.
    /// </summary>
    public int ListRowSpan => IsCompact ? 5 : 1;

    /// <summary>아래쪽 알림 띠가 자리를 차지해야 하는지. 업데이트 소식이거나 폴더를 기다리는 중.</summary>
    public bool HasUpdateNotice => IsUpdateBusy || UpdateReady || WaitingForFolder;

    /// <summary>
    /// 아래 묶음의 받침. 업데이트 띠만 떠 있을 때도 깔아야 그 뒤로 목록 글자가 안 비친다.
    /// </summary>
    public bool BottomSheetVisible => IsCompact && (CompactBottomRevealed || HasUpdateNotice);

    /// <summary>목록 맨 아래의 "예정 n개 · 끝낸 일 n개" 줄이 있는지.</summary>
    public bool HasTail => HasUpcoming || HasCompleted;

    public bool ShowRoutineLabel => HasTodayRoutines && !IsCompact;
    public bool ShowTaskLabel => HasTodayTasks && !IsCompact;

    /// <summary>설정에 저장되는 컴팩트 모드. 창을 작게 줄여 자동으로 걸린 것과는 별개다.</summary>
    public bool CompactMode
    {
        get => _data.Settings.CompactMode;
        set
        {
            if (_data.Settings.CompactMode == value) return;
            _data.Settings.CompactMode = value;
            OnPropertyChanged();
            PersistDevice();
            CompactModeChanged?.Invoke();
        }
    }

    /// <summary>창 쪽에서 실제 접힘 여부를 다시 계산하도록 알린다.</summary>
    public event Action? CompactModeChanged;

    [RelayCommand]
    private void ToggleCompact() => CompactMode = !CompactMode;

    // ── 종이 색 ─────────────────────────────────────────────────────────

    /// <summary>지금 어두운 종이를 쓰는 중인지. App 이 이것을 보고 창 전체의 색을 바꾼다.</summary>
    [ObservableProperty] private bool _isDarkPaper;

    public bool IsPaperNight => PaperRule.Normalize(_data.Settings.PaperMode) == PaperRule.NightOnly;
    public bool IsPaperLight => PaperRule.Normalize(_data.Settings.PaperMode) == PaperRule.Light;
    public bool IsPaperDark => PaperRule.Normalize(_data.Settings.PaperMode) == PaperRule.Dark;

    [RelayCommand]
    private void SetPaperMode(string value)
    {
        if (!int.TryParse(value, out var mode)) return;

        _data.Settings.PaperMode = PaperRule.Normalize(mode);
        RefreshPaper(DateTime.Now);
        PersistDevice();
    }

    /// <summary>
    /// 저녁 7시 · 아침 7시를 지났으면 종이를 바꾼다. 매 분, 창이 앞으로 올 때, 설정을 바꿀 때 부른다.
    /// 다음 바뀔 시각을 재어 두지 않는 까닭: PC 가 잠들었다 깨면 그 시계는 어긋난다.
    /// </summary>
    public void RefreshPaper(DateTime now)
    {
        IsDarkPaper = PaperRule.IsDark(_data.Settings.PaperMode, now);
        OnPropertyChanged(nameof(IsPaperNight));
        OnPropertyChanged(nameof(IsPaperLight));
        OnPropertyChanged(nameof(IsPaperDark));
    }

    public bool RemindersEnabled
    {
        get => _data.Settings.RemindersEnabled;
        set
        {
            if (_data.Settings.RemindersEnabled == value) return;
            _data.Settings.RemindersEnabled = value;
            OnPropertyChanged();
            Persist();

            // 끄면 물든 줄도 같이 걷는다. 끈 기능이 화면에 남아 있으면 안 된다.
            if (!value)
            {
                _ringing.Clear();
                RefreshRinging();
            }
        }
    }

    public bool ReminderSound
    {
        get => _data.Settings.ReminderSound;
        set
        {
            if (_data.Settings.ReminderSound == value) return;
            _data.Settings.ReminderSound = value;
            OnPropertyChanged();
            Persist();
        }
    }

    /// <summary>설정 화면에 "다음 알림 09:00"을 적어 기능이 살아 있음을 보인다.</summary>
    public string NextReminderText
    {
        get
        {
            if (!_data.Settings.RemindersEnabled) return "꺼짐";
            if (ReminderEngine.NextAt(_data, DateTime.Now) is not { } next) return "예정된 알림이 없어요";

            var days = DateOnly.FromDateTime(next).DayNumber - DateOnly.FromDateTime(DateTime.Now).DayNumber;
            var when = days switch
            {
                0 => "오늘",
                1 => "내일",
                _ => $"{next.Month}/{next.Day}"
            };

            return $"다음은 {when} {RowWords.Clock(TimeOnly.FromDateTime(next))}";
        }
    }

    public bool AlwaysOnTop
    {
        get => _data.Settings.AlwaysOnTop;
        set
        {
            if (_data.Settings.AlwaysOnTop == value) return;
            _data.Settings.AlwaysOnTop = value;
            OnPropertyChanged();
            Persist();
        }
    }

    public bool CarryOverIncomplete
    {
        get => _data.Settings.CarryOverIncomplete;
        set
        {
            if (_data.Settings.CarryOverIncomplete == value) return;
            _data.Settings.CarryOverIncomplete = value;
            OnPropertyChanged();
            Persist();
        }
    }

    public bool RunAtStartup
    {
        get => _data.Settings.RunAtStartup;
        set
        {
            if (_data.Settings.RunAtStartup == value) return;
            _data.Settings.RunAtStartup = value;
            StartupService.SetEnabled(value);
            OnPropertyChanged();
            PersistDevice();
        }
    }

    // ── 어디서나 창 부르기 ──────────────────────────────────────────────

    /// <summary>조합이 바뀌면 실제 등록을 다시 걸도록 App 이 여기에 꽂는다.</summary>
    public Action<HotKeyCombo?>? HotKeyChanged { get; set; }

    /// <summary>지금 걸어 둔 조합. 안 쓰기로 했으면 null.</summary>
    public HotKeyCombo? HotKey => HotKeyCombo.Parse(_data.Settings.HotKey);

    public string HotKeyText => HotKey?.Text ?? "안 씀";

    /// <summary>− 버튼 설명. 숨긴 창을 어떻게 되부르는지가 여기 말고는 적힌 데가 없다.</summary>
    public string MinimizeHint => HotKey is { } key
        ? $"트레이로 숨기기  ({key.Text} 로 다시 열기)"
        : "트레이로 숨기기  (트레이 아이콘으로 다시 열기)";

    /// <summary>버튼 글자. 잡는 동안에는 누르라고 말한다.</summary>
    public string HotKeyButtonText => IsCapturingHotKey ? "키를 누르세요" : "바꾸기";

    /// <summary>잡는 중인지. 이 동안 창이 받는 키는 전부 여기로 온다.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HotKeyButtonText))]
    private bool _isCapturingHotKey;

    /// <summary>왜 안 걸렸는지, 또는 어떻게 잡는지. 빈 문자열이면 아무 말도 없다.</summary>
    [ObservableProperty] private string _hotKeyStatus = "";

    /// <summary>
    /// 새 조합을 잡기 시작한다. 잡는 동안에는 <b>지금 조합을 떼어 둔다</b> —
    /// 걸려 있는 채로는 바로 그 조합을 눌러 봐도 창만 튀어나오고 키가 우리에게 오지 않는다.
    /// </summary>
    [RelayCommand]
    private void CaptureHotKey()
    {
        if (IsCapturingHotKey)
        {
            CancelHotKeyCapture();
            return;
        }

        IsCapturingHotKey = true;
        HotKeyStatus = "Ctrl · Alt · Win 과 함께 누르세요. Esc 는 취소.";
        HotKeyChanged?.Invoke(null);
    }

    /// <summary>잡기를 그만둔다. 떼어 뒀던 조합을 도로 건다.</summary>
    public void CancelHotKeyCapture()
    {
        if (!IsCapturingHotKey) return;

        IsCapturingHotKey = false;
        HotKeyStatus = "";
        HotKeyChanged?.Invoke(HotKey);
    }

    /// <summary>뷰가 잡은 키. 쓸 수 없는 조합이면 까닭만 말하고 계속 기다린다.</summary>
    public void FinishHotKeyCapture(bool ctrl, bool alt, bool shift, bool win, string? keyName)
    {
        if (!IsCapturingHotKey) return;

        var combo = HotKeyCombo.From(ctrl, alt, shift, win, keyName, out var reason);
        if (combo is null)
        {
            HotKeyStatus = reason;
            return;
        }

        IsCapturingHotKey = false;
        ApplyHotKey(combo);
    }

    /// <summary>단축키를 안 쓴다. 다른 프로그램과 부딪힐 때 가장 확실한 수단이다.</summary>
    [RelayCommand]
    private void ClearHotKey()
    {
        IsCapturingHotKey = false;
        ApplyHotKey(null);
    }

    [RelayCommand]
    private void ResetHotKey()
    {
        IsCapturingHotKey = false;
        ApplyHotKey(HotKeyCombo.Default);
    }

    private void ApplyHotKey(HotKeyCombo? combo)
    {
        _data.Settings.HotKey = combo?.Saved ?? "";

        OnPropertyChanged(nameof(HotKey));
        OnPropertyChanged(nameof(HotKeyText));
        OnPropertyChanged(nameof(MinimizeHint));

        HotKeyStatus = combo is null ? "이제 트레이 아이콘으로만 불러올 수 있어요." : "";

        PersistDevice();
        HotKeyChanged?.Invoke(combo);
    }

    /// <summary>
    /// 등록이 어떻게 됐는지 App 이 알려 준다.
    /// 실패는 거의 언제나 다른 프로그램이 그 조합을 먼저 쥐고 있다는 뜻이다.
    /// 말해 주지 않으면 사용자는 눌러도 아무 일이 없는 이유를 영영 모른다.
    /// </summary>
    public void ReportHotKeyRegistered(HotKeyCombo? combo, bool ok)
    {
        if (IsCapturingHotKey) return;
        if (ok) return;

        HotKeyStatus = $"{combo?.Text} 은(는) 다른 프로그램이 쓰고 있어요. 다른 조합으로 잡아 보세요.";

        // 머리말에도 한 번 띄운다. 설정을 열어 볼 생각을 못 하면
        // "눌러도 안 뜨네" 하고 앱이 고장 난 줄로만 안다.
        // 조합 이름까지 넣으면 머리말 폭을 넘어 잘리므로, 자세한 것은 설정에만 적는다.
        Announce("단축키가 겹쳐요 · 설정에서 바꾸세요");
    }

    public double IdleOpacity
    {
        get => _data.Settings.IdleOpacity;
        set
        {
            var clamped = Math.Clamp(Math.Round(value, 2), 0.35, 1.0);
            if (Math.Abs(_data.Settings.IdleOpacity - clamped) < 0.001) return;
            _data.Settings.IdleOpacity = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsOpacityFull));
            OnPropertyChanged(nameof(IsOpacityHigh));
            OnPropertyChanged(nameof(IsOpacityMid));
            OnPropertyChanged(nameof(IsOpacityLow));
            Persist();
        }
    }

    public int DayStartHour
    {
        get => _data.Settings.DayStartHour;
        set
        {
            var clamped = Math.Clamp(value, 0, 23);
            if (_data.Settings.DayStartHour == clamped) return;
            _data.Settings.DayStartHour = clamped;
            OnPropertyChanged();
            OnPropertyChanged(nameof(DayStartHourText));
            Persist();
            CheckRollover();
        }
    }

    public string DayStartHourText => _data.Settings.DayStartHour == 0 ? "자정"
        : RowWords.Clock(new TimeOnly(_data.Settings.DayStartHour, 0));

    private static readonly double[] OpacityPresets = [1.00, 0.92, 0.80, 0.65];

    /// <summary>저장된 값이 프리셋과 정확히 일치하지 않아도(옛 버전 등) 가장 가까운 칩을 켜 준다.</summary>
    private double NearestOpacityPreset
        => OpacityPresets.MinBy(preset => Math.Abs(preset - IdleOpacity));

    public bool IsOpacityFull => Near(NearestOpacityPreset, 1.00);
    public bool IsOpacityHigh => Near(NearestOpacityPreset, 0.92);
    public bool IsOpacityMid => Near(NearestOpacityPreset, 0.80);
    public bool IsOpacityLow => Near(NearestOpacityPreset, 0.65);

    private static bool Near(double a, double b) => Math.Abs(a - b) < 0.005;

    [RelayCommand]
    private void SetIdleOpacity(string value)
    {
        if (double.TryParse(value, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
            IdleOpacity = parsed;
    }

    [RelayCommand]
    private void StepDayStartHour(string delta)
    {
        if (!int.TryParse(delta, out var step)) return;
        DayStartHour = (DayStartHour + step + 24) % 24;
    }

    /// <summary>다음 분 경계 바로 뒤에 깨도록 간격을 다시 잡는다.</summary>
    private void ScheduleNextTick()
    {
        var now = DateTime.Now;
        var intoMinute = TimeSpan.FromSeconds(now.Second) + TimeSpan.FromMilliseconds(now.Millisecond);

        _timer.Interval = TimeSpan.FromMinutes(1) - intoMinute + TickGuard;
    }

    /// <summary>창이 다시 활성화되었다. 다른 PC에서 돌아온 참일 수 있으니 바로 맞춰 본다.</summary>
    public void OnActivated()
    {
        RefreshPaper(DateTime.Now);
        SyncFromDisk();
        CheckRollover();
    }

    /// <summary>매 분, 그리고 창이 활성화될 때마다 날짜가 넘어갔는지 확인한다.</summary>
    public void CheckRollover()
    {
        var current = DayEngine.LogicalDate(DateTime.Now, _data.Settings.DayStartHour);
        if (current == _today)
        {
            DayEngine.SyncToday(_data, _today);
            // 다른 PC 의 변경을 읽으며 날짜가 먼저 넘어갔으면 메모는 여기서 푼다.
            // 이미 해 봤는데 건너뛴 메모가 남았으면 그것만 다시 해 본다.
            if (_memoResetDay != _today)
            {
                if (_memoResetTried == _today) RetryDailyMemos();
                else ResetDailyMemos();
            }
            return;
        }

        _today = current;

        // 정산하기 전에 반복 규칙을 다시 읽는다. 훑기는 10초마다라, 방금 다른 PC 가 바꾼 반복이
        // 아직 안 달려 있으면 어제의 차례를 옛 규칙으로 센다.
        if (!_store.WaitingForFolder) AttachRepeats();

        var result = DayEngine.Rollover(_data, current);
        DayEngine.SyncToday(_data, current);
        Save();

        _ringing.Clear();
        ReminderEngine.ClearStaleSnoozes(_data, DateTime.Now);

        BackUpIfDue();
        RefreshBackupSummary();
        RebuildAll();
        ResetDailyMemos();
        PurgeMemoTrash();

        if (result.Changed)
        {
            Announce(result.DaysElapsed == 1
                ? "새 하루가 시작돼 루틴 체크를 풀었어요"
                : $"{result.DaysElapsed}일이 지나 기록을 정리하고 체크를 풀었어요");
        }
    }

    /// <summary>
    /// 기다리던 저장 폴더가 돌아왔는지 본다. 돌아왔으면 그 데이터로 갈아끼우고 이어서 쓴다.
    /// </summary>
    private void TryRecoverDataFolder()
    {
        if (_store.TryRecover() is not { } recovered)
        {
            if (!_store.WaitingForFolder) StopWaiting();
            return;
        }

        _data = recovered;
        AttachRepeats();
        _today = DayEngine.LogicalDate(DateTime.Now, _data.Settings.DayStartHour);
        DayEngine.Rollover(_data, _today);
        DayEngine.SyncToday(_data, _today);
        ReminderEngine.ClearStaleSnoozes(_data, DateTime.Now);

        StopWaiting();
        Save();

        RaiseSettingsChanged();
        RebuildAll();
        RefreshBackupSummary();
        // 기다리는 동안은 메모를 훑지도 풀지도 못했다. 이제 훑어 연결(메모 아이콘)도 맞추고 오늘 몫을 푼다.
        ResetDailyMemos(rescan: true);
        PurgeMemoTrash();
        Announce("저장 폴더를 찾았어요");
    }

    /// <summary>휴지통에서 30일 지난 메모를 비운다. 켤 때만 하면 며칠씩 켜 두는 PC 에서는 안 비워진다.</summary>
    private void PurgeMemoTrash()
    {
        if (Memos.PurgeTrash(_today) > 0) MemosChanged?.Invoke();
    }

    /// <summary>
    /// 다른 PC가 저장 폴더의 내용을 바꿨는지 보고, 바꿨으면 그것으로 갈아끼운다.
    ///
    /// 갈아끼우기 직전에 지금 메모리에 있는 것을 백업으로 남긴다. 그래야 겹쳐 쓴 경우에도
    /// '백업에서 되돌리기'로 살릴 수 있다.
    ///
    /// 읽은 뒤 되쓰지 않는 것이 중요하다. 되쓰면 저쪽이 그것을 또 남의 변경으로 보고
    /// 둘이 끝없이 주고받는다.
    /// </summary>
    private void SyncFromDisk()
    {
        if (!_store.ChangedOutside()) return;

        BackupService.CreateFromJson(DataStore.Serialize(_data), "before-sync");

        if (_store.ReadOutside() is not { } incoming) return;

        _data = incoming;
        AttachRepeats();
        _today = DayEngine.LogicalDate(DateTime.Now, _data.Settings.DayStartHour);
        DayEngine.Rollover(_data, _today);
        DayEngine.SyncToday(_data, _today);

        _ringing.Clear();

        RaiseSettingsChanged();
        RebuildAll();
        RefreshBackupSummary();
        Announce("다른 기기의 변경을 가져왔어요");
    }

    private void StopWaiting()
    {
        WaitingForFolder = false;
        _waitingSince = null;
        _warnedAboutFolder = false;
        _recoverTimer.Stop();
    }

    /// <summary>
    /// 저장 폴더가 계속 안 오면 한 번 알린다.
    ///
    /// 곧바로 알리지 않는 이유: 부팅 직후에는 클라우드가 몇 초 늦게 뜨는 일이 흔하다.
    /// 그때마다 경고하면 잔소리가 되고, 진짜 문제일 때 무시하게 된다.
    /// 잠깐 기다려 보고도 안 오면 그때 알린다.
    /// </summary>
    private void WarnIfFolderStaysMissing()
    {
        if (!WaitingForFolder || _warnedAboutFolder) return;
        if (_waitingSince is not { } since) return;
        if ((DateTime.Now - since) < FolderWarnAfter) return;

        _warnedAboutFolder = true;
        FolderMissing?.Invoke(DataStore.Directory);
    }

    /// <summary>저장 폴더가 한참째 안 온다. 어떻게 알릴지는 창이 정한다.</summary>
    public event Action<string>? FolderMissing;

    /// <summary>
    /// 알림이 새로 울렸다. 창을 밝힐지, 창이 숨어 있으니 Windows 알림을 띄울지는 창이 정한다.
    /// 인자는 머리말에 적는 것과 같은 한 줄.
    /// </summary>
    public event Action<string>? ReminderFired;

    /// <summary>Windows 알림에 소리를 낼지.</summary>
    public bool WantsReminderSound => _data.Settings.ReminderSound;

    /// <summary>
    /// 지금 알려야 할 것을 꺼내 화면에 물들인다.
    /// 유예를 넘긴 것은 엔진이 아예 내놓지 않으므로 여기서 걸러낼 것이 없다.
    /// </summary>
    private void FireDueReminders(DateTime now)
    {
        var pending = ReminderEngine.Pending(_data, now);
        if (pending.Count == 0) return;

        foreach (var item in pending)
        {
            ReminderEngine.MarkHandled(_data, item);
            _ringing.Add(item.OwnerId);
        }


        // 바뀐 것은 '울렸음' 표시뿐이다. 그것은 이 PC 것이라 클라우드로 보낼 필요가 없다.
        PersistDevice();
        RefreshRinging();

        ReminderFired?.Invoke(pending.Count == 1
            ? pending[0].Title
            : $"{pending[0].Title} 외 {pending.Count - 1}건");
    }

    /// <summary>울리는 항목에 표시를 입힌다. 목록을 다시 만들 때마다 부른다.</summary>
    private void RefreshRinging()
    {
        foreach (var row in TodayRoutines) Mark(row, row.Model.Id);
        foreach (var row in AllRoutines) Mark(row, row.Model.Id);
        // 끝낸 루틴도 물들 수 있다: 10분 뒤 다시 알림을 걸고 다른 기기에서 끝낸 때.
        foreach (var row in CompletedRows) Mark(row, row.Id);
        foreach (var row in TodayTasks) Mark(row, row.Model.Id);
        foreach (var row in UpcomingTasks) Mark(row, row.Model.Id);

        OnPropertyChanged(nameof(HasRinging));
        RefreshRingingHeader();

        void Mark(RowBase row, Guid id)
        {
            row.IsRinging = _ringing.Contains(id);
            row.RingText = !row.IsRinging ? ""
                : RowWords.Ringing(row.RingsAt(_data.Settings.DayStartHour) is { } at ? (DateTime.Now - at).TotalMinutes : 0);
        }
    }

    public bool HasRinging => _ringing.Count > 0;

    /// <summary>처리했으니 물을 뺀다. 완료·미루기·끄기 모두 여기로 모인다.</summary>
    private void StopRinging(Guid id)
    {
        if (!_ringing.Remove(id)) return;

        RefreshRinging();
    }

    /// <summary>잠깐 뒤에 다시 알린다.</summary>
    public void SnoozeReminder(RowBase row, Guid id, bool isRoutine)
    {
        if (!ReminderEngine.Snooze(_data, id, isRoutine, DateTime.Now, _data.Settings.SnoozeMinutes)) return;

        StopRinging(id);
        PersistDevice();
        Announce($"{_data.Settings.SnoozeMinutes}분 뒤에 다시 알려요");
    }

    /// <summary>이 항목의 알림을 끈다. 시각은 남겨 두어 언제였는지는 계속 보인다.</summary>
    public void MuteReminder(Guid id, bool isRoutine)
    {
        if (isRoutine)
        {
            foreach (var routine in _data.Routines)
            {
                if (routine.Id == id) routine.Remind = false;
            }
        }
        else
        {
            foreach (var task in _data.Tasks)
            {
                if (task.Id == id) task.Remind = false;
            }
        }

        StopRinging(id);
        Persist();
        RebuildAll();
        Announce("알림을 껐어요");
    }

    // ───────────────────────── 업데이트

    private void ScheduleUpdateCheck()
    {
        // 실행할 때마다 한 번 확인한다. 시작을 늦추지 않도록 잠깐만 미룬다.
        var startup = new DispatcherTimer { Interval = UpdateCheckDelay };
        startup.Tick += (_, _) =>
        {
            startup.Stop();
            _ = RunUpdateCheckAsync(manual: false);
        };
        startup.Start();

        // 켜 둔 동안에는 30분마다 다시 본다. 이때는 내려받을 것이 있을 때만 화면에 드러낸다.
        _updateTimer = new DispatcherTimer { Interval = UpdateCheckInterval };
        _updateTimer.Tick += (_, _) => _ = RunUpdateCheckAsync(manual: false, periodic: true);
        _updateTimer.Start();
    }

    [RelayCommand]
    private Task CheckForUpdates() => RunUpdateCheckAsync(manual: true);

    private async Task RunUpdateCheckAsync(bool manual, bool periodic = false)
    {
        // 꺼 둠·확인 중·이미 받아 둠·30분 확인 쉬는 중은 UpdatePolicy 가 가른다.
        var action = UpdatePolicy.Decide(manual, periodic, _data.Settings.AutoUpdate, IsCheckingUpdate,
            UpdateReady, DateTime.Now, _periodicUpdatePausedUntil);
        if (action == UpdateCheckAction.Skip) return;
        if (action == UpdateCheckAction.ShowReady)
        {
            UpdateStatus = UpdateText;
            Announce(UpdateText);
            return;
        }

        IsCheckingUpdate = true;
        UpdateStatus = "확인 중…";

        _busyTimer.Stop();
        IsUpdateBusy = !periodic;
        _busyStartedAt = DateTime.Now;
        IsUpdateDownloading = false;
        UpdateProgress = 0;
        UpdatePercentText = "";
        UpdateBusyText = "새 버전이 있는지 확인하는 중…";

        // 30분 확인은 내려받기가 시작될 때만 진행 줄을 띄운다.
        var downloadStarted = false;
        var progress = new Progress<double>(value =>
        {
            // 내려받기가 시작된 순간부터 진행 줄을 보여준다.
            downloadStarted = true;
            IsUpdateBusy = true;
            IsUpdateDownloading = true;
            UpdateProgress = value;
            UpdatePercentText = $"{Math.Round(value * 100)}%";
            UpdateBusyText = "새 버전을 내려받는 중…";
        });

        var found = await _updates.CheckAndStageAsync(progress).ConfigureAwait(true);
        if (!periodic || downloadStarted) await HoldBusyDisplayAsync().ConfigureAwait(true);

        _data.Settings.LastUpdateCheck = DateTime.Now;
        PersistDevice();
        // 확인 시각은 이 PC 파일에만 남는다. 30분마다 data.json 을 다시 쓰지 않는다.
        if (!periodic) Persist();

        IsCheckingUpdate = false;
        IsUpdateDownloading = false;

        if (found is not null)
        {
            UpdateReady = true;
            UpdateText = $"새 버전 {found.Major}.{found.Minor}.{found.Build} 준비됨";
            UpdateStatus = UpdateText;

            // 준비되면 아래쪽 형광 띠가 대신 알려준다.
            IsUpdateBusy = false;
            Announce(UpdateText);
            return;
        }

        // 30분 확인은 받지 못했으면 조용히 끝낸다. 진행 줄을 걷고 설정의 상태 글만 맞춘다.
        // 내려받다 실패했으면 6시간은 30분 확인을 쉰다(같은 실패를 30분마다 되풀이하지 않게).
        if (periodic)
        {
            _periodicUpdatePausedUntil = UpdatePolicy.PauseAfter(periodic, _updates.LastDownloadFailed,
                DateTime.Now, _periodicUpdatePausedUntil);
            IsUpdateBusy = false;
            UpdateStatus = _updates.LastError is { Length: > 0 } ? "확인하지 못했어요" : "최신 버전이에요";
            return;
        }

        if (_updates.LastError is { Length: > 0 })
        {
            UpdateStatus = "확인하지 못했어요";
            UpdateBusyText = "업데이트를 확인하지 못했어요";
            _busyTimer.Start();
            if (manual) Announce("업데이트를 확인하지 못했어요");
            return;
        }

        UpdateStatus = "최신 버전이에요";
        UpdateBusyText = "최신 버전이에요";
        _busyTimer.Start();
        if (manual) Announce("최신 버전이에요");
    }

    /// <summary>진행 표시가 눈에 남을 만큼은 유지한다.</summary>
    private async Task HoldBusyDisplayAsync()
    {
        var remaining = MinimumBusyDisplay - (DateTime.Now - _busyStartedAt);
        if (remaining > TimeSpan.Zero) await Task.Delay(remaining).ConfigureAwait(true);
    }

    [RelayCommand]
    private void ApplyUpdate()
    {
        // 쓰던 메모를 먼저 저장해야 업데이트 직전 백업에 담긴다.
        FlushMemos();
        FlushNow();

        // 새 버전에 문제가 있어도 되돌릴 수 있게, 갈아타기 직전 상태를 남긴다.
        if (_data.Settings.AutoBackup) BackupService.Create("update");

        if (_updates.ApplyAndRestart()) RestartRequested?.Invoke();
        else UpdateStatus = "적용하지 못했어요 — 파일이 잠겨 있는지 확인하세요";
    }

    // ───────────────────────── 백업

    /// <summary>하루에 한 번만 남긴다. 같은 날 여러 번 켜도 하나뿐이다.</summary>
    private void BackUpIfDue()
    {
        if (!_data.Settings.AutoBackup) return;
        if (_data.Settings.LastBackupDate == _today) return;

        _store.Flush();
        if (BackupService.Create() is null) return;

        _data.Settings.LastBackupDate = _today;
        PersistDevice();
    }

    private void RefreshBackupSummary()
    {
        var (count, newest) = BackupService.Summary();

        HasBackups = count > 0;
        BackupSummary = count == 0
            ? "백업 없음"
            : $"{count}개 · 최근 {newest:M월 d일 HH:mm}";
    }

    [RelayCommand]
    private void ToggleRestore()
    {
        IsRestoreOpen = !IsRestoreOpen;
        if (!IsRestoreOpen) return;

        IsSettingsOpen = false;
        IsHelpOpen = false;
        CloseRepeatEditor();
        RebuildBackupList();
    }

    private void RebuildBackupList()
    {
        Backups.Clear();
        foreach (var entry in BackupService.List()) Backups.Add(new BackupRow(entry, this));
    }

    /// <summary>
    /// 고른 백업으로 되돌리고, 앱을 끄지 않고 그 자리에서 다시 읽어들인다.
    /// </summary>
    public void RestoreFrom(BackupRow row)
    {
        // 쓰던 메모를 먼저 내려놓아야 되돌리기 전 백업에 담기고, 되돌린 뒤 다시 읽을 수 있다.
        MemoFlushRequested?.Invoke();

        // 폴더를 기다리는 동안은 데이터도 메모도 쓰지 않는다.
        if (_store.WaitingForFolder)
        {
            Announce("저장 폴더를 기다리는 중이라 되돌릴 수 없어요");
            return;
        }

        _store.Flush();

        var result = BackupService.RestoreDetailed(row.Entry.Path);
        if (result.Outcome == RestoreOutcome.Failed)
        {
            Announce("되돌리지 못했어요");
            return;
        }

        _data = _store.Load();
        AttachRepeats();   // 되돌리기가 규칙 파일도 백업의 것으로 맞췄다
        _today = DayEngine.LogicalDate(DateTime.Now, _data.Settings.DayStartHour);
        DayEngine.Rollover(_data, _today);
        DayEngine.SyncToday(_data, _today);
        Save();

        RaiseSettingsChanged();
        RebuildAll();
        RefreshBackupSummary();
        RebuildBackupList();

        // 되돌리기가 메모 파일도 바꿨으니 목록과 열려 있는 메모 창이 다시 읽어야 한다.
        Memos.Scan();
        RefreshMemos();
        MemosChanged?.Invoke();

        // 자동 백업은 매일 초기화 전에 찍혀, 되살린 메모에는 어제 체크가 들어 있을 수 있다.
        // 오늘 끝낸 것으로 기억해 두면 그날 다시 안 풀리고(폰의 메모 일도 그날 내내 미뤄진다) — 잊고 다시 푼다.
        Memos.ForgetDailyProgress();
        _memoResetDay = null;
        ResetDailyMemos();

        IsRestoreOpen = false;
        Announce(result.Outcome == RestoreOutcome.MemosPartial
            ? $"되돌렸지만 메모 {result.FailedMemos}개는 되돌리지 못했어요"
            : $"{row.WhenText} 상태로 되돌렸어요");
    }

    /// <summary>설정 값들은 _data 를 직접 보므로, 데이터를 갈아끼우면 다시 읽으라고 알려야 한다.</summary>
    private void RaiseSettingsChanged()
    {
        OnPropertyChanged(nameof(AlwaysOnTop));
        OnPropertyChanged(nameof(CompactMode));
        OnPropertyChanged(nameof(RemindersEnabled));
        OnPropertyChanged(nameof(ReminderSound));
        OnPropertyChanged(nameof(NextReminderText));
        OnPropertyChanged(nameof(CarryOverIncomplete));
        OnPropertyChanged(nameof(RunAtStartup));
        OnPropertyChanged(nameof(HotKey));
        OnPropertyChanged(nameof(HotKeyText));
        OnPropertyChanged(nameof(MinimizeHint));
        OnPropertyChanged(nameof(AutoUpdate));
        OnPropertyChanged(nameof(AutoBackup));
        OnPropertyChanged(nameof(IdleOpacity));
        OnPropertyChanged(nameof(IsOpacityFull));
        OnPropertyChanged(nameof(IsOpacityHigh));
        OnPropertyChanged(nameof(IsOpacityMid));
        OnPropertyChanged(nameof(IsOpacityLow));
        OnPropertyChanged(nameof(DayStartHour));
        OnPropertyChanged(nameof(DayStartHourText));
    }

    [RelayCommand]
    private void BackUpNow()
    {
        _store.Flush();

        if (BackupService.Create("manual") is null)
        {
            Announce("백업하지 못했어요");
            return;
        }

        _data.Settings.LastBackupDate = _today;
        PersistDevice();
        RefreshBackupSummary();
        Announce("백업했어요");
    }

    [RelayCommand]
    private void OpenDataFolder() => OpenFolder(DataStore.Directory);

    [RelayCommand]
    private void OpenBackupFolder()
    {
        System.IO.Directory.CreateDirectory(BackupService.Directory);
        OpenFolder(BackupService.Directory);
    }

    private void OpenFolder(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true
            });
        }
        catch (Exception)
        {
            Announce("폴더를 열지 못했어요");
        }
    }

    public void Persist()
    {
        Save();
        SchedulePhoneView();
    }

    /// <summary>
    /// 저장. 반복 규칙 파일을 먼저 쓰고 data.json 을 맡긴다 — data.json 에는 "이 루틴은 새 반복"(Archived)이라는
    /// 표시만 있어, 규칙 파일 없이 그것만 올라가면 다른 PC 에서 "반복 정보 없음"으로 보인다.
    /// 규칙은 바뀐 것만 쓰므로 체크할 때마다 파일이 올라가지는 않는다.
    /// </summary>
    private void Save()
    {
        SyncRepeats();
        _store.RequestSave(_data);
    }

    /// <summary>못 쓴 반복 규칙이 있다고 이미 알렸는지. 10초마다 같은 말을 되풀이하지 않게 한다.</summary>
    private bool _warnedRepeatSave;

    /// <summary>
    /// 반복 규칙 파일을 맞춘다. 못 쓴 것(드라이브가 파일을 잡고 있음)은 RepeatStore 가 들고 있다가
    /// 다음 훑기(10초마다) · 끌 때 다시 쓴다. 폴더를 기다리는 동안은 원래 아무것도 쓰지 않으니 알리지 않는다.
    /// </summary>
    private void SyncRepeats()
    {
        if (Repeats.Sync(_data))
        {
            _warnedRepeatSave = false;
            return;
        }

        if (_store.WaitingForFolder || _warnedRepeatSave) return;

        _warnedRepeatSave = true;
        Announce("반복 정보를 저장하지 못했어요 · 다시 시도할게요");
    }

    /// <summary>
    /// 데이터를 갈아끼운 뒤(켤 때 · 다른 PC 의 변경 · 폴더가 돌아옴 · 되돌리기) 반복 규칙을 다시 읽어 단다.
    /// 규칙은 data.json 에 없으므로 이걸 빼먹으면 매월 · 격주 루틴이 전부 "반복 정보 없음"이 된다.
    /// 하루 넘기기(Rollover)보다 먼저 해야 지난 날의 차례를 제대로 센다.
    /// </summary>
    private void AttachRepeats()
    {
        Repeats.Scan();
        Repeats.Attach(_data);
    }

    /// <summary>다른 PC 가 반복 규칙 파일을 바꿨거나 뒤늦게 내려왔는지 본다. 바뀌었으면 다시 달고 목록을 그린다.</summary>
    private void ScanRepeats()
    {
        if (_store.WaitingForFolder) return;

        // 지난번에 못 쓴 규칙부터 다시 써 본다
        if (Repeats.HasUnsynced) SyncRepeats();

        CompleteRepeatDeletes();

        if (!Repeats.Scan()) return;

        Repeats.Attach(_data);
        DayEngine.SyncToday(_data, _today);
        RebuildAll();
        SchedulePhoneView();
    }

    /// <summary>
    /// 지운 루틴 · 옛 방식으로 돌아간 루틴의 규칙 파일을 지운다. 그 루틴이 빠진 data.json 이 디스크에 남은 뒤에만 —
    /// 순서가 뒤집히면 그 사이 꺼졌을 때 "반복 정보 없음" 줄이 남는다. 10초마다, 그리고 끌 때 본다.
    /// </summary>
    private void CompleteRepeatDeletes()
    {
        if (Repeats.HasPendingDeletes && _store.IsSaved) Repeats.CompleteDeletes(_data);
    }

    /// <summary>폰 화면 파일을 2초 뒤에 맞춘다(그 사이 또 바뀌면 다시 2초).</summary>
    private void SchedulePhoneView()
    {
        _phoneViewTimer.Stop();
        _phoneViewTimer.Start();
    }

    // ── 폰과 주고받기 ───────────────────────────────────────────────

    /// <summary>바뀐 뒤 이만큼 조용하면 폰 화면 파일을 쓴다. data.json 저장(1초)보다 조금 늦게.</summary>
    private static readonly TimeSpan PhoneViewDelay = TimeSpan.FromSeconds(2);

    /// <summary>폰이 남긴 일을 보러 가는 간격. 크기·시각만 확인하므로 자주 봐도 부담이 없다.</summary>
    private static readonly TimeSpan PhonePollInterval = TimeSpan.FromSeconds(10);

    private readonly PhoneLinkStore _phone;
    private readonly DispatcherTimer _phoneViewTimer;
    private readonly DispatcherTimer _phonePollTimer;

    /// <summary>
    /// 마지막으로 읽은 inbox. 파일이 그대로여도 매분 다시 대 본다 —
    /// 내일 날짜로 온 일(PC가 아직 자정을 안 넘긴 경우)은 롤오버 뒤에야 들어가기 때문이다.
    /// 이미 반영한 것은 번호로 걸러지므로 몇 번을 대도 한 번만 들어간다.
    /// </summary>
    private IReadOnlyList<PhoneOp>? _phoneOps;

    /// <summary>
    /// 폰 화면에 넣은 메모 본문(id → 판·본문). 판이 바뀐 메모만 다시 읽는다 —
    /// 메모 본문이 다 들어가므로 view 를 만들 때마다 파일을 모두 읽지 않도록.
    /// </summary>
    private readonly PhoneMemoCache _phoneMemos = new();

    /// <summary>폰의 메모 체크·고치기를 받는 곳. 메모 창이 쓰는 중으로 들고 있는 메모는 남겨 두었다가 다음에.</summary>
    private PhoneMemoTarget? _phoneMemoTarget;

    /// <summary>
    /// 받아 둔 폰의 일을 넣는다. withMemos 가 거짓이면 메모의 일(체크·고치기·연결)은 손대지도 적지도 않는다(메모 폴더를 아직 안 볼 때).
    /// 메모 창이 쓰는 중인 메모·잠긴 파일의 일은 적지 않아 inbox 에 남고, 매 분 다시 해 본다.
    /// </summary>
    private PhoneApplyResult ApplyPhoneOps(bool withMemos = true)
    {
        // 저장 폴더를 기다리는 중이면 지금 데이터는 빈 자리표시다. 여기에 넣으면 진짜 데이터가 아니다.
        if (_store.WaitingForFolder || _phoneOps is null) return PhoneApplyResult.None;

        var memos = withMemos ? (_phoneMemoTarget ??= new PhoneMemoTarget(Memos, () => IsMemoDirty)) : null;
        var ruled = _data.Routines.Where(DayEngine.HasRule).Select(r => r.Id).ToList();

        var result = PhoneLinkEngine.Apply(_data, _phoneOps, memos);
        if (withMemos) SetPhoneHeld(result.Held);

        // 폰에서 지운 루틴. 이 PC 가 그 루틴을 지운 것이므로 규칙 파일도 같이 치운다.
        if (result.Deleted > 0)
            foreach (var id in ruled.Where(id => _data.Routines.All(r => r.Id != id)))
                Repeats.DeleteLater(id);

        return result;
    }

    /// <summary>쓰는 중이라 마지막으로 남긴 폰 메모 일(체크·고치기·고정 등, 메모 id → 개수). 메모 창이 띠로 알린다.</summary>
    private IReadOnlyDictionary<Guid, int> _phoneHeld = new Dictionary<Guid, int>();

    /// <summary>쓰는 중이라 남긴 폰 메모 일 수가 바뀌었을 때. 메모 창이 띠를 맞춘다.</summary>
    public event Action? PhoneHeldChanged;

    /// <summary>그 메모를 쓰는 중이라 기다리고 있는 폰의 일(체크·고치기·고정·매일·모두 풀기·삭제) 수.</summary>
    public int PhoneEditsWaiting(Guid memoId) => _phoneHeld.GetValueOrDefault(memoId);

    private void SetPhoneHeld(IReadOnlyDictionary<Guid, int>? held)
    {
        held ??= new Dictionary<Guid, int>();
        if (held.Count == _phoneHeld.Count && held.All(h => _phoneHeld.GetValueOrDefault(h.Key) == h.Value)) return;
        _phoneHeld = held;
        PhoneHeldChanged?.Invoke();
    }

    /// <summary>
    /// 메모 창이 메모를 쓰는 중으로 잡거나 놓았다. 폰 화면의 HeldMemos 를 곧 맞추고(2초 뒤),
    /// 놓은 메모에 기다리던 폰의 일이 있으면 분 단위 확인을 기다리지 않고 바로 넣는다.
    /// </summary>
    public void MemoHoldChanged()
    {
        SchedulePhoneView();

        if (_phoneHeld.Count == 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_phoneHeld.Keys.Any(id => IsMemoDirty?.Invoke(id) != true)) ApplyFromPhone();
        });
    }

    /// <summary>지금 메모 창이 쓰는 중으로 들고 있는 메모. 폰 화면의 HeldMemos.</summary>
    private Guid[] HeldForWriting()
        => OpenMemoId?.Invoke() is { } open && IsMemoDirty?.Invoke(open) == true ? [open] : [];

    /// <summary>분마다 한 번. 폰이 남긴 일을 받아 넣고, 폰이 볼 화면을 맞춰 둔다.</summary>
    private void SyncWithPhone()
    {
        if (_store.WaitingForFolder) return;

        if (_phone.ReadInboxIfChanged() is { } ops) _phoneOps = ops;

        ApplyFromPhone();
        PushToPhone();
        RefreshPhoneLinkStatus();
    }

    /// <summary>설정 · 앱의 '휴대폰 연동' 한 줄과 풀이. 분마다, 폰의 일이 들어올 때, 그 묶음을 펼 때 맞춘다.</summary>
    [ObservableProperty] private string _phoneLinkHeadline = "";
    [ObservableProperty] private string _phoneLinkStatus = "";

    private void RefreshPhoneLinkStatus()
    {
        static string When(DateTime? at)
        {
            if (at is not { } t) return "아직 없음";
            var minutes = (int)(DateTime.Now - t).TotalMinutes;
            return t.ToString("HH:mm") + (minutes < 1 ? " (방금)" : minutes < 60 ? $" ({minutes}분 전)" : "");
        }

        if (_store.WaitingForFolder)
        {
            PhoneLinkHeadline = "저장 폴더 기다리는 중";
            PhoneLinkStatus = "저장 폴더가 붙으면 휴대폰과 다시 주고받아요.";
        }
        else if (_phone.FindFolder() is null)
        {
            PhoneLinkHeadline = "연결 안 됨";
            PhoneLinkStatus = "휴대폰 Flow에서 연결하면 저장 폴더 옆에 'Flow 폰' 폴더가 생겨요. 저장 위치가 구글 드라이브일 때만 돼요.";
        }
        else if (!_phone.HasView())
        {
            PhoneLinkHeadline = "연결 준비 중";
            PhoneLinkStatus = "'Flow 폰' 폴더는 있는데 휴대폰이 아직 화면 파일을 만들지 않았어요. 휴대폰에서 연결을 마쳐 주세요.";
        }
        else
        {
            var applied = new HashSet<Guid>(_data.PhoneOpsApplied.Select(a => a.Id));
            var waiting = _phoneOps?.Count(op => !applied.Contains(op.Id)) ?? 0;
            PhoneLinkHeadline = _phone.ViewWriteFailed ? "화면 파일을 못 씀" : "연결됨";
            PhoneLinkStatus = $"휴대폰 일 받은 때 {When(_phone.InboxReadAt)} · 화면 보낸 때 {When(_phone.ViewWrittenAt)}"
                + (waiting > 0 ? $" · 기다리는 일 {waiting}개" : "")
                + (_phone.ViewWriteFailed ? "\n드라이브가 파일을 잡고 있는 것 같아요 · 다시 해 볼게요." : "");
        }
    }

    /// <summary>
    /// 10초마다. 폰이 inbox 를 바꿨을 때만 일이 생긴다 — 파일의 크기와 시각만 보고,
    /// 그대로면 읽지도 않는다. 아무것도 쓰지 않으므로 업로드도 늘지 않는다.
    ///
    /// 분마다 보는 것만으로는 폰에서 체크하고 PC에 뜨기까지 최대 1분이 걸렸다.
    /// 드라이브는 2초 만에 내려 주는데 PC가 늦게 보는 셈이었다.
    /// </summary>
    private void PollPhone()
    {
        if (_store.WaitingForFolder) return;
        if (_phone.ReadInboxIfChanged() is not { } ops) return;

        _phoneOps = ops;
        ApplyFromPhone();
        RefreshPhoneLinkStatus();
    }

    /// <summary>받아 둔 폰의 일을 넣는다. 바뀐 게 있으면 저장하고(폰 화면도 2초 뒤 따라 씀) 목록을 다시 그린다.</summary>
    private void ApplyFromPhone()
    {
        var result = ApplyPhoneOps();
        if (!result.NeedsSave) return;

        DayEngine.SyncToday(_data, _today);
        Persist();

        if (result.Changed == 0) return;

        RebuildAll();
        RefreshStreakSummary();

        // 메모 파일을 고쳤다(체크·고치기·새 메모·충돌 사본·고정·매일·삭제). 목록과, 읽기 모드로 열려 있는 메모 창이 다시 읽는다
        // (쓰는 중인 메모는 애초에 건드리지 않았다). RefreshMemos 가 메모 아이콘도 맞춘다.
        if (result.MemoFilesChanged)
        {
            RefreshMemos();
            MemosChanged?.Invoke();
        }
        else if (result.MemoLinked > 0)
        {
            // 위젯의 '메모 연결'과 같은 길. 메모 창의 "연결: …" 줄도 따라온다.
            RefreshMemoLinks();
        }

        Announce(PhoneLinkEngine.Describe(result));
    }

    /// <summary>폰이 볼 오늘 화면을 쓴다. 폰이 연결을 안 했으면, 또는 내용이 그대로면 아무것도 안 한다.</summary>
    private void PushToPhone()
    {
        // 폰을 연결하지 않았으면 메모 본문을 읽을 까닭이 없다.
        if (_store.WaitingForFolder || !_phone.HasView()) return;

        // 폰의 일을 '처리함'(AppliedOps)으로 알리는 것은 data.json 에 남은 뒤에만. 저장이 빠진 채 알리면 폰은 그 일을 지우고,
        // 그 뒤 PC 가 꺼지면 어디에도 없다. 못 남겼으면 한 번 더 해 보고, 그래도 안 되면 다음 기회(분마다 · 다음 변경)에.
        if (!_store.IsSaved)
        {
            Save();
            _store.Flush();
            if (!_store.IsSaved) return;
        }

        var memos = _phoneMemos.Build(Memos.Memos, Memos.Load);
        _phone.WriteView(PhoneLinkEngine.BuildView(_data, _today, DateTime.Now, memos, HeldForWriting(),
            _phoneOps?.Select(op => op.Id)));
    }

    /// <summary>
    /// 이 PC 것만 바뀌었을 때 쓰는 저장. data.json 은 건드리지 않는다.
    ///
    /// 창 위치나 '알림 울렸음' 표시는 동기화 폴더로 가지 않는 값인데,
    /// 그걸 바꿀 때마다 data.json 까지 쓰면 클라우드가 매번 파일을 올린다.
    /// 창을 조금 옮기기만 해도 업로드가 도는 셈이라 값이 나가지 않는다.
    /// </summary>
    public void PersistDevice() => DeviceStore.Capture(_data);

    public void FlushNow()
    {
        // 끄기 직전의 마지막 기회. 못 쓴 반복 규칙이 있으면 한 번 더 써 본다.
        if (Repeats.HasUnsynced) Repeats.Sync(_data);
        _store.Flush();
        CompleteRepeatDeletes();
    }

    /// <summary>
    /// 오늘 화면에 있는 루틴만 체크할 수 있다 — 오늘이 차례인 것, 그리고 밀려서 남아 있는 것.
    /// 화·목 루틴을 월요일에 체크하면 연속 기록이 망가진다.
    /// </summary>
    public bool CanToggleRoutine(RoutineRow row) => DayEngine.IsDue(row.Model, _today);

    /// <summary>오늘의 논리적 날짜. 줄이 "다음 11/25" · "밀림 3일"을 셀 때 본다.</summary>
    public DateOnly Today => _today;

    public void SetRoutineDone(RoutineRow row, bool done)
    {
        if (!CanToggleRoutine(row)) return;

        if (done) DayEngine.CompleteRoutine(row.Model, _today);
        else DayEngine.UncompleteRoutine(row.Model);

        if (done) StopRinging(row.Model.Id);
        var stays = Linger(row.Model.Id, done);

        SyncRoutineRows(row.Model);
        DayEngine.SyncToday(_data, _today);
        Persist();

        if (!stays)
        {
            RebuildRoutines();
            RefreshRinging();
        }
        RefreshProgress();
        RefreshCalendar();
        RefreshStreakSummary();
    }

    /// <summary>끝냈으면 제자리에 머물게 하고, 머무는 동안 취소했으면 뺀다. 줄이 제자리에 그대로 있으면 참.</summary>
    private bool Linger(Guid id, bool done)
    {
        if (!done) return _lingering.Remove(id);

        _lingering.Add(id);
        _foldTimer.Stop();
        _foldTimer.Interval = FoldDelay;
        _foldTimer.Start();
        return true;
    }

    /// <summary>
    /// 머물던 줄을 "끝낸 일"로 접는다. 목록을 다시 만들지 않고 끝낸 줄만 뺀다 —
    /// 다른 줄의 이름을 고치는 중이면 그 입력칸이 사라져 버리기 때문이다.
    /// </summary>
    private void FoldFinished()
    {
        // 마우스가 목록 위에 있으면 떠날 때까지 기다린다. 누르려는 순간 줄이 올라와
        // "되돌리기" 대신 다른 일의 휴지통을 누르게 된다. 남은 일이 없으면 잘못 누를 것도 없다.
        if (IsListPointed?.Invoke() == true && !(IsTodayTab && LeftCount == 0 && !ShowUpcomingOnToday))
        {
            _foldTimer.Interval = TimeSpan.FromMilliseconds(300);
            return;
        }

        // 끝낸 줄의 이름을 고치는 중이면 다 고칠 때까지 기다린다. "끝낸 일"은 아래에서 통째로 다시 만든다.
        if (TodayRoutines.Any(r => r.IsDone && r.IsEditing) || CompletedRows.Any(r => r.IsEditing)) return;

        _foldTimer.Stop();
        if (_lingering.Count == 0) return;
        _lingering.Clear();

        Drop(TodayRoutines);
        Drop(TodayTasks);
        Drop(UpcomingTasks);
        RebuildCompleted();
        RefreshCounts();
        RefreshProgress();

        static void Drop<T>(ObservableCollection<T> rows) where T : RowBase
        {
            for (var i = rows.Count - 1; i >= 0; i--)
                if (rows[i].IsDone) rows.RemoveAt(i);
        }
    }

    /// <summary>마우스가 목록 위에 있는지. 창이 알려 준다.</summary>
    public Func<bool>? IsListPointed { get; set; }

    /// <summary>같은 루틴을 가리키는 행이 '오늘' 목록과 '루틴' 목록에 따로 있으므로 둘 다 갱신한다.</summary>
    private void SyncRoutineRows(Routine model)
    {
        foreach (var row in TodayRoutines) if (ReferenceEquals(row.Model, model)) row.Sync();
        foreach (var row in AllRoutines) if (ReferenceEquals(row.Model, model)) row.Sync();
        foreach (var row in CompletedRows.OfType<RoutineRow>()) if (ReferenceEquals(row.Model, model)) row.Sync();
    }

    public void SetTaskDone(TaskRow row, bool done)
    {
        row.Model.Done = done;
        row.Model.CompletedDate = done ? _today : null;

        if (done) StopRinging(row.Model.Id);
        var stays = Linger(row.Model.Id, done);

        row.Sync(_today);
        DayEngine.SyncToday(_data, _today);
        Persist();

        if (!stays) RebuildTasks();
        RefreshProgress();
        RefreshCalendar();
    }

    public void SetPriority(TaskRow row, Priority priority)
    {
        row.Model.Priority = priority;

        row.Sync(_today);
        Persist();
        RebuildTasks();
    }

    public void DeleteRoutine(RoutineRow row)
    {
        if (IsSecondClick()) return;

        var at = _data.Routines.IndexOf(row.Model);
        _data.Routines.Remove(row.Model);
        RememberDeleted(row.Model.Id, row.Model.Title, isRoutine: true, () =>
        {
            if (_data.Routines.Any(r => r.Id == row.Model.Id)) return;
            _data.Routines.Insert(Math.Clamp(at, 0, _data.Routines.Count), row.Model);
        });
        Persist();
        RebuildAll();
    }

    // ── 지운 것 되돌리기 ──

    private readonly DispatcherTimer _deletedTimer;
    private (Guid Id, bool IsRoutine, Action PutBack)? _deleted;
    private DateTime _deletedAt;

    /// <summary>휴지통을 두 번 누르면 그새 밑에서 올라온 줄까지 지워진다. 되돌리기는 하나만 되므로 막는다.</summary>
    private bool IsSecondClick() => HasDeleted && (DateTime.UtcNow - _deletedAt).TotalMilliseconds is >= 0 and < 500;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowCompactNote))]
    private bool _hasDeleted;
    [ObservableProperty] private string _deletedText = "";

    /// <summary>
    /// 방금 지운 것을 잠깐 들고 있는다. 데이터에서는 이미 빠졌고 저장도 됐다.
    /// 반복 규칙 파일만은 되돌릴 수 있는 동안 남겨 둔다 — 먼저 지우면 되돌린 루틴이 반복을 잃는다.
    /// </summary>
    private void RememberDeleted(Guid id, string title, bool isRoutine, Action putBack)
    {
        ForgetDeleted();
        _deleted = (id, isRoutine, putBack);
        DeletedText = $"지웠어요 · {title}";
        HasDeleted = true;
        _deletedAt = DateTime.UtcNow;
        _deletedTimer.Start();
    }

    /// <summary>이제 되돌릴 수 없다. 남겨 둔 반복 규칙 파일도 지운다.</summary>
    private void ForgetDeleted()
    {
        _deletedTimer.Stop();
        HasDeleted = false;
        if (_deleted is not { } gone) return;

        _deleted = null;
        if (!gone.IsRoutine) return;
        Repeats.DeleteLater(gone.Id);
        CompleteRepeatDeletes();
    }

    [RelayCommand]
    private void RestoreDeleted()
    {
        _deletedTimer.Stop();
        HasDeleted = false;
        if (_deleted is not { } gone) return;

        _deleted = null;
        gone.PutBack();
        DayEngine.SyncToday(_data, _today);
        Persist();
        RebuildAll();
    }

    // ── 반복: 옮기기 · 바꾸기 ──

    /// <summary>반복 규칙 파일(repeats 폴더). 매월 · 격주처럼 data.json 의 요일 칸으로 못 담는 반복이 여기 있다.</summary>
    public RepeatStore Repeats { get; }

    /// <summary>
    /// 할 일을 루틴으로 옮긴다. 반복 창에서 반복을 고르고 저장하면 할 일은 없어지고 같은 제목의 루틴이 생긴다.
    /// 취소하면 아무 일도 없다.
    /// </summary>
    public void MoveToRoutine(TaskRow row)
    {
        var id = row.Model.Id;
        OpenRepeatEditor(RepeatEditorState.DefaultFor(_today), row.Model.Title, choice =>
        {
            // 창이 떠 있는 사이 다른 PC 의 변경을 읽으면 데이터가 통째로 바뀐다. 그때의 물건이 아니라 Id 로 다시 찾는다 —
            // 물건으로 찾으면 늘 '없음'이라 저장을 눌러도 아무 일도 일어나지 않는다.
            if (_data.Tasks.FirstOrDefault(t => t.Id == id) is not { } task)
            {
                // 그 사이 다른 PC · 폰에서 지웠다
                Announce("그 할 일이 없어져 옮기지 못했어요");
                return;
            }

            _data.Tasks.Remove(task);
            _data.Routines.Add(ItemFactory.ToRoutine(task, choice, _data.Routines.Count));
            StopRinging(task.Id);

            DayEngine.SyncToday(_data, _today);
            Persist();
            RebuildAll();
            Announce($"루틴으로 옮겼어요 · {RepeatEngine.Describe(choice)}");
        });
    }

    /// <summary>루틴의 반복을 바꾼다. 주기가 달라지면 연속 기록은 0 부터 다시 센다.</summary>
    public void ChangeRepeat(RoutineRow row)
    {
        var id = row.Model.Id;
        var opened = row.Model;
        var start = DayEngine.HasRule(opened) ? opened.Repeat!.Clone()
            : opened.Archived ? RepeatEditorState.DefaultFor(_today)   // 반복 정보를 잃은 루틴: 다시 정한다
            : RepeatEngine.FromLegacy(opened.Days);

        OpenRepeatEditor(start, opened.Title, choice =>
        {
            // 창이 떠 있는 사이 데이터가 통째로 바뀌었을 수 있다(다른 PC 의 변경). Id 로 다시 찾는다.
            if (_data.Routines.FirstOrDefault(r => r.Id == id) is not { } routine)
            {
                Announce("그 루틴이 없어져 반복을 바꾸지 못했어요");
                return;
            }

            ItemFactory.SetRepeat(routine, choice);

            // 매일 · 지나가는 매주로 돌아갔으면 규칙 파일은 더 쓸 데가 없다
            if (!routine.Archived) Repeats.DeleteLater(routine.Id);

            DayEngine.SyncToday(_data, _today);
            Persist();
            RebuildAll();
            Announce($"반복을 바꿨어요 · {RepeatEngine.Describe(choice)}");
        });
    }

    // ── 반복 창 ──

    /// <summary>반복 창이 떠 있는지. 설정 · 되돌리기 판처럼 위젯 안에 뜬다.</summary>
    [ObservableProperty] private bool _isRepeatOpen;

    [ObservableProperty] private RepeatEditorViewModel? _repeatEditor;

    /// <summary>
    /// 반복 창을 띄운다. 저장을 누르면 창을 닫고 고른 규칙을 넘긴다. 취소 · Esc 는 아무것도 바꾸지 않는다.
    /// </summary>
    /// <param name="title">무엇의 반복을 정하는지(판 제목 아래에 보인다).</param>
    public void OpenRepeatEditor(RepeatRule start, string title, Action<RepeatRule> onSave)
    {
        IsSettingsOpen = false;
        IsHelpOpen = false;
        IsRestoreOpen = false;

        RepeatEditor = new RepeatEditorViewModel(start, _today, title, rule =>
        {
            CloseRepeatEditor();
            onSave(rule);
        }, CloseRepeatEditor);
        IsRepeatOpen = true;
    }

    [RelayCommand]
    public void CloseRepeatEditor()
    {
        IsRepeatOpen = false;
        RepeatEditor = null;
    }

    // ── 루틴 탭 입력칸의 반복 칩 ──

    /// <summary>
    /// 칩에서 골라 둔 반복. 다음에 추가하는 루틴 하나가 이 반복으로 만들어지고, 그 뒤 칩은 '매일'로 돌아간다.
    /// null 이면 매일.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RepeatChipText))]
    [NotifyPropertyChangedFor(nameof(HasPendingRepeat))]
    private RepeatRule? _pendingRepeat;

    public string RepeatChipText => $"반복: {(PendingRepeat is { } rule ? RepeatEngine.Describe(rule) : "매일")}";

    /// <summary>칩이 '매일'이 아닌 값을 들고 있는지. 눈에 띄게 칠한다.</summary>
    public bool HasPendingRepeat => PendingRepeat is not null;

    [RelayCommand]
    private void PickRepeat()
        => OpenRepeatEditor(PendingRepeat?.Clone() ?? new RepeatRule { Unit = RepeatUnit.Daily }, "새로 추가할 루틴", rule =>
        {
            PendingRepeat = rule.Unit == RepeatUnit.Daily ? null : rule;
            UpdateQuickAddHint(QuickAddText);
            QuickAddFocusRequested?.Invoke();
        });

    /// <summary>
    /// 빠른 추가를 읽은 것에 칩의 반복을 입힌다. 루틴 탭에서, 문장에 반복 말이 없을 때만 —
    /// "매월 25일 정산" · "매일 물" 처럼 문장이 반복을 말하면 문장이 이긴다.
    /// </summary>
    private QuickAddResult WithPendingRepeat(QuickAddResult parsed, string input)
        => IsRoutineTab ? ItemFactory.WithChip(parsed, input, PendingRepeat, _today) : parsed;

    /// <summary>루틴을 할 일로 옮긴다. 날짜 없는 할 일(오늘 화면)이 되고, 알림 시각이 있으면 오늘 그 시각이 마감이 된다.</summary>
    public void MoveToTask(RoutineRow row)
    {
        var routine = row.Model;
        if (!_data.Routines.Remove(routine)) return;

        _data.Tasks.Add(ItemFactory.ToTask(routine, _today, _data.Tasks.Count));
        Repeats.DeleteLater(routine.Id);
        StopRinging(routine.Id);

        DayEngine.SyncToday(_data, _today);
        Persist();
        RebuildAll();
        Announce("할 일로 옮겼어요");
    }

    public void DeleteTask(TaskRow row)
    {
        if (IsSecondClick()) return;

        var at = _data.Tasks.IndexOf(row.Model);
        _data.Tasks.Remove(row.Model);
        RememberDeleted(row.Model.Id, row.Model.Title, isRoutine: false, () =>
        {
            if (_data.Tasks.Any(t => t.Id == row.Model.Id)) return;
            _data.Tasks.Insert(Math.Clamp(at, 0, _data.Tasks.Count), row.Model);
        });
        Persist();
        RebuildTasks();
        RefreshProgress();
    }

    [RelayCommand]
    private void QuickAdd()
    {
        if (IsMemoTab)
        {
            QuickAddMemo();
            return;
        }

        var input = QuickAddText?.Trim();
        if (string.IsNullOrWhiteSpace(input)) return;

        var parsed = WithPendingRepeat(
            QuickAddParser.Parse(input, _today, IsRoutineTab, TimeOnly.FromDateTime(DateTime.Now)), input);
        var title = ItemFactory.TitleOf(parsed, input);

        if (parsed.IsRoutine)
        {
            // 칩에서 고른 반복은 루틴 하나에만 쓴다
            PendingRepeat = null;

            _data.Routines.Add(ItemFactory.CreateRoutine(parsed, title, _data.Routines.Count));
            Announce(RowWords.Added(parsed.Repeat is { } rule
                ? RowWords.AddRoutine(RepeatEngine.Describe(rule))
                : RowWords.AddRoutine(parsed.Days)));
        }
        else
        {
            // 날짜를 안 적었으면 비워 둔다. 날짜 없는 것은 오늘 화면에 놓이므로
            // 눈앞에서 사라지지 않고, 정한 적 없는 마감을 놓쳤다며 밀린 일수가 붙지도 않는다.
            // 다만 '예정' 탭에서 적은 것까지 오늘로 보내면 방금 추가한 게 사라져 보인다.
            var due = parsed.Due ?? (IsUpcomingTab ? _today.AddDays(1) : (DateOnly?)null);

            _data.Tasks.Add(ItemFactory.CreateTask(parsed, title, due, _today, _data.Tasks.Count));
            Announce(RowWords.Added(RowWords.AddTask(due ?? _today, _today)));
        }

        QuickAddText = "";
        Persist();
        RebuildAll();
    }

    /// <summary>메모 탭에서 적은 글이 그대로 본문(첫 줄이 제목)인 새 메모가 된다. 할 일처럼 읽지 않는다.</summary>
    private void QuickAddMemo()
    {
        var input = QuickAddText?.Trim();
        if (string.IsNullOrWhiteSpace(input)) return;

        // 못 만들었으면 글은 그대로 둔다. 폴더가 돌아오면 다시 Enter 만 누르면 된다.
        if (CreateMemo(input) is not { } id) return;

        QuickAddText = "";
        MemoOpenRequested?.Invoke(id, true);
    }

    /// <summary>
    /// 새 메모를 만든다(위젯 메모 탭 · 메모 창의 + 새 메모). 방금 만든 것이 검색 · 태그에 가려지지 않게 거르기를 푼다.
    /// 못 만들면(저장 폴더를 기다리는 중) 알리고 null.
    /// </summary>
    public Guid? CreateMemo(string body)
    {
        var file = Memos.Create(body);
        if (file is null)
        {
            Announce("저장 폴더를 기다리는 중이라 메모를 만들 수 없어요");
            return null;
        }

        MemoSearch = "";
        MemoTag = null;
        RefreshMemos();
        return file.Doc.Id;
    }

    [RelayCommand]
    public void OpenMemo(Guid id)
    {
        var known = Memos.Memos.FirstOrDefault(m => m.Id == id);
        if (known is null || known.Unreadable) return;
        MemoOpenRequested?.Invoke(id, false);
    }

    // ── 할 일·루틴에 메모 연결 ──

    /// <summary>연결 메뉴에 놓을 메모들. 메모 탭과 같은 순서(고정 먼저, 그다음 최근).</summary>
    public IReadOnlyList<MemoChoice> MemoChoices => MemoLinks.Choices(Memos.Memos);

    /// <summary>그 메모를 가리키는 루틴·할 일. 루틴 "제목" / 할 일 "제목".</summary>
    public IReadOnlyList<string> LinkedItems(Guid memoId) => MemoLinks.LinkedItems(_data, memoId);

    /// <summary>연결이 있고 그 메모가 지금 목록에 있는지. 줄을 만들 때 메모 아이콘을 정한다.</summary>
    public bool IsMemoAlive(Guid? memoId) => MemoLinks.IsAlive(memoId, _liveMemoIds);

    /// <summary>메모 목록이나 연결이 바뀌었다. 모든 줄의 메모 아이콘을 다시 맞춘다(같은 루틴이 오늘·전체 두 줄에 있다).</summary>
    private void RefreshMemoLinks(IEnumerable<MemoSummary>? all = null)
    {
        _liveMemoIds = (all ?? Memos.Memos).Select(m => m.Id).ToHashSet();

        foreach (var row in TodayRoutines) row.RefreshMemo(_liveMemoIds);
        foreach (var row in AllRoutines) row.RefreshMemo(_liveMemoIds);
        foreach (var row in TodayTasks) row.RefreshMemo(_liveMemoIds);
        foreach (var row in CompletedRows) row.RefreshMemo(_liveMemoIds);
        foreach (var row in UpcomingTasks) row.RefreshMemo(_liveMemoIds);
        MemoLinksChanged?.Invoke();
    }

    // ── 단계 (연결한 메모의 체크 줄) ──

    /// <summary>접힌 줄에서 체크한 단계가 다음 단계로 바뀌기 전에 머무는 시간. 바로 바뀌면 두 번 누른 사람이 두 단계를 체크한다.</summary>
    private static readonly TimeSpan StepDelay = TimeSpan.FromSeconds(1.2);

    private readonly DispatcherTimer _stepTimer;

    /// <summary>펼쳐 둔 항목. 줄이 다시 만들어져도 펼쳐져 있게 Id 로 기억하고, 저장은 하지 않는다.</summary>
    private readonly HashSet<Guid> _openSteps = [];

    /// <summary>방금 체크해 머무는 단계. 메모 Id → 줄 번호. 같은 메모를 가리키는 다른 줄도 함께 머물러야 누른 자리가 밀리지 않는다.</summary>
    private readonly Dictionary<Guid, int> _heldSteps = [];

    /// <summary>마지막으로 읽은 단계. 메모가 잠기면 단계가 없는 것이 아니라 모르는 것이다. 없다고 치면 펼치려던 사람이 할 일을 끝내 버린다.</summary>
    private readonly Dictionary<Guid, IReadOnlyList<MemoStep>> _knownSteps = [];

    /// <summary>"매일 처음부터 다시"를 켠 항목. 접을 때까지 스위치를 남겨 되돌릴 수 있게 한다.</summary>
    private readonly HashSet<Guid> _dailySwitched = [];

    public bool IsLingering(Guid id) => _lingering.Contains(id);

    public bool IsStepsOpen(Guid id) => _openSteps.Contains(id);

    public bool KeepsDailySwitch(Guid id) => _dailySwitched.Contains(id);

    public int? HeldStep(Guid? memoId) => memoId is { } id && _heldSteps.TryGetValue(id, out var line) ? line : null;

    public bool IsMemoDaily(Guid? memoId) => Memos.Memos.Any(m => m.Id == memoId && m.Daily);

    public IReadOnlyList<MemoStep> StepsOf(Guid? memoId)
    {
        if (memoId is not { } id) return [];
        if (Memos.BodyOf(id) is { } body) _knownSteps[id] = MemoSteps.Of(body);
        return _knownSteps.GetValueOrDefault(id, []);
    }

    /// <summary>그 메모를 가리키는, 단계를 보일 수 있는 줄들.</summary>
    private List<RowBase> RowsOfMemo(Guid memoId) => TodayRoutines.Cast<RowBase>().Concat(TodayTasks).Concat(UpcomingTasks)
        .Where(r => r.MemoId == memoId).ToList();

    public void ToggleSteps(RowBase row)
    {
        if (!_openSteps.Remove(row.Id)) _openSteps.Add(row.Id);
        _dailySwitched.Remove(row.Id);
        if (row.MemoId is not { } id) return;

        _heldSteps.Remove(id);
        foreach (var same in RowsOfMemo(id)) same.RefreshSteps();
    }

    /// <summary>
    /// 단계를 체크하거나 푼다. 휴대폰의 체크를 받아 넣는 것과 같은 길로 메모에 쓴다.
    /// 화면은 메모에 쓴 뒤 메모를 보고 맞추므로, 쓰지 못하면 체크되지 않은 채로 남는다.
    /// </summary>
    public void CheckStep(RowBase row, StepRow step)
    {
        if (row.MemoId is not { } id || IsMemoBusy(id, "체크해")) return;

        // 오늘 몫 초기화가 아직이면 먼저 한다. 나중에 하면 방금 넣은 체크까지 풀린다.
        if (_memoResetDay != _today) RetryDailyMemos();

        var done = !step.Done;
        if (Memos.Load(id) is not { } memo)
        {
            RefreshMemos();
            Announce(IsMemoAlive(id) ? MemoWriteFailure("체크하지") : "연결된 메모를 찾지 못했어요");
            return;
        }

        var found = MemoSteps.Find(row.AllSteps, step.Line, MemoSteps.Of(memo.Doc.Body));
        var result = found is null ? MemoCheckResult.Skipped : Memos.SetLineChecked(id, found.Text, found.Line, done);
        if (result == MemoCheckResult.Applied)
        {
            _heldSteps.Remove(id);
            if (done)
            {
                _heldSteps[id] = found!.Line;
                _stepTimer.Stop();
                _stepTimer.Interval = StepDelay;
                _stepTimer.Start();
            }
        }
        else if (result == MemoCheckResult.Skipped)
        {
            Memos.Scan();
            Announce("메모가 그새 바뀌어 다시 읽었어요");
        }
        else Announce(MemoWriteFailure("체크하지"));

        RefreshMemos();
        MemosChanged?.Invoke();
    }

    /// <summary>"매일 처음부터 다시". 메모 창의 매일 초기화와 같은 값이다. 켠 날에는 풀지 않는다.</summary>
    public void SetMemoDaily(RowBase row, bool daily)
    {
        if (row.MemoId is not { } id || IsMemoBusy(id, "바꿔"))
        {
            row.RefreshSteps();
            return;
        }

        var today = DayEngine.LogicalDate(DateTime.Now, DayStartHour);
        if (Memos.SetDaily(id, daily, today)) _dailySwitched.Add(row.Id);
        else Announce(MemoWriteFailure("바꾸지"));

        RefreshMemos();
        MemosChanged?.Invoke();
    }

    private string MemoWriteFailure(string what) => _store.WaitingForFolder
        ? $"저장 폴더를 기다리는 중이라 {what} 못했어요"
        : "메모 파일을 쓰지 못했어요 · 잠시 뒤 다시 눌러 주세요";

    /// <summary>메모 창에서 고치는 중이면 쓰지 않는다. 쓰면 고치던 글과 엇갈려 충돌 사본이 생긴다.</summary>
    private bool IsMemoBusy(Guid id, string what)
    {
        if (IsMemoDirty?.Invoke(id) != true) return false;
        Announce($"메모를 고치는 중이에요 · 다 고친 뒤 {what} 주세요");
        return true;
    }

    /// <summary>머물던 단계를 다음 단계로 넘긴다. 마지막 단계는 줄이 사라져 아래가 올라오므로 마우스가 떠날 때까지 기다린다.</summary>
    private void PassSteps()
    {
        foreach (var id in _heldSteps.Keys.ToList())
        {
            if (IsListPointed?.Invoke() == true && MemoSteps.Next(StepsOf(id)) is null) continue;
            _heldSteps.Remove(id);
            foreach (var row in RowsOfMemo(id)) row.RefreshSteps();
        }

        if (_heldSteps.Count > 0) _stepTimer.Interval = TimeSpan.FromMilliseconds(300);
        else _stepTimer.Stop();
    }

    /// <summary>메모 아이콘을 눌렀다. 그사이 지워졌을 수 있어 파일을 한 번 더 보고 연다.</summary>
    public void OpenLinkedMemo(RowBase row)
    {
        if (row.MemoId is { } id)
        {
            // Load 는 사라진 파일을 목록에서도 뺀다. 잠긴 파일은 목록에 남으니 열면 메모 창이 띠로 알린다.
            Memos.Load(id);
            if (Memos.Memos.Any(m => m.Id == id))
            {
                MemoOpenRequested?.Invoke(id, false);
                return;
            }
        }

        RefreshMemos();
        Announce("연결된 메모를 찾지 못했어요");
    }

    /// <summary>그 항목 제목으로 새 메모를 만들어 연결하고 연다.</summary>
    public void LinkNewMemo(RowBase row)
    {
        var file = Memos.Create(row.ItemTitle);
        if (file is null)
        {
            Announce(_store.WaitingForFolder
                ? "저장 폴더를 기다리는 중이라 메모를 만들 수 없어요"
                : "메모를 만들지 못했어요");
            return;
        }

        row.MemoId = file.Doc.Id;
        Persist();
        RefreshMemos();
        MemoOpenRequested?.Invoke(file.Doc.Id, true);
    }

    /// <summary>이미 있는 메모에 연결한다. 그 항목 하나만 바꾼다.</summary>
    public void LinkMemo(RowBase row, Guid memoId)
    {
        if (row.MemoId == memoId) return;
        if (!Memos.Memos.Any(m => m.Id == memoId))
        {
            Announce("연결된 메모를 찾지 못했어요");
            return;
        }

        row.MemoId = memoId;
        Persist();
        RefreshMemoLinks();
        Announce("메모를 연결했어요");
    }

    /// <summary>그 항목의 연결만 끊는다. 같은 메모를 가리키는 다른 항목과 메모 자체는 그대로.</summary>
    public void UnlinkMemo(RowBase row)
    {
        if (row.MemoId is null) return;

        row.MemoId = null;
        Persist();
        RefreshMemoLinks();
        Announce("메모 연결을 끊었어요");
    }

    /// <summary>
    /// 하루가 바뀐 자리(롤오버·저장 폴더가 돌아옴)에서 '매일 초기화' 메모의 체크를 푼다.
    /// 메모 창에 열린 메모가 오늘 풀 매일 초기화 메모일 때만 먼저 저장하게 한다(저장하며 쓰기 모드를 빠지게 되므로).
    /// 그래도 쓰는 중인 메모·읽지 못한 메모는 건너뛰고, 매 분 RetryDailyMemos 가 남은 것만 다시 해 본다.
    /// </summary>
    private void ResetDailyMemos(bool rescan = false)
    {
        _memoResetTried = _today;

        var changed = rescan && Memos.Scan();
        var result = MemoLinks.ResetAtRollover(Memos, _today, MemoFlushRequested, OpenMemoId, IsMemoDirty);
        MarkMemoReset(result);
        if (result.Written > 0) changed = true;
        if (!changed) return;

        RefreshMemos();
        MemosChanged?.Invoke();
    }

    /// <summary>
    /// 같은 날 건너뛴 매일 초기화 메모를 다시 해 본다(매 분). 메모 창은 건드리지 않고(쓰기 모드를 빼지 않음),
    /// 아직 쓰는 중인 메모는 또 건너뛴다 — 저장되거나 닫히면 그때 푼다.
    /// </summary>
    private void RetryDailyMemos()
    {
        var result = Memos.ResetDaily(_today, IsMemoDirty);
        MarkMemoReset(result);
        if (result.Written == 0) return;

        RefreshMemos();
        MemosChanged?.Invoke();
    }

    /// <summary>남은 것이 없을 때만 오늘 몫을 끝낸 것으로 적는다.</summary>
    private void MarkMemoReset(DailyResetResult result)
    {
        if (result.Complete) _memoResetDay = _today;
    }

    public void ToggleMemoTag(string tag)
        => MemoTag = tag.Length == 0 || string.Equals(MemoTag, tag, StringComparison.CurrentCultureIgnoreCase) ? null : tag;

    private DispatcherTimer? _memoSearchTimer;

    /// <summary>글자마다 목록을 다시 만들지 않고, 치기를 0.15초 멈추면 한 번 거른다.</summary>
    partial void OnMemoSearchChanged(string value)
    {
        if (_memoSearchTimer is null)
        {
            _memoSearchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _memoSearchTimer.Tick += (_, _) =>
            {
                _memoSearchTimer.Stop();
                RefreshMemos();
            };
        }
        _memoSearchTimer.Stop();
        if (value.Length == 0) RefreshMemos();   // 지우면 바로 다 보인다
        else _memoSearchTimer.Start();
    }

    partial void OnMemoTagChanged(string? value) => RefreshMemos();

    public bool HasMemoTag => !string.IsNullOrEmpty(MemoTag);

    /// <summary>태그 줄. 컴팩트에서는 접지만, 눌러 둔 태그가 있으면 풀 길이 보여야 하므로 남긴다.</summary>
    public bool ShowMemoTags => HasMemoTags && (!IsCompact || HasMemoTag);

    private int _memoStamp;

    /// <summary>위젯 아래 고정 메모 줄. 검색 · 태그와 상관없이 고정한 것 모두. 같으면 그대로 둔다.</summary>
    private void RefreshPinnedMemos(IReadOnlyList<MemoSummary> all)
    {
        // Memos 는 최근 고친 순. 이미 놓인 것은 그 자리에 둔다 — 단계를 체크할 때마다 메모가 고쳐져 단추가 자리를 바꾸면 잘못 누른다.
        var placed = PinnedMemos.Select(p => p.Id).ToList();
        var pinned = all.Where(m => m.Pinned && !m.Unreadable).OrderBy(m => placed.IndexOf(m.Id)).ToList();
        var same = PinnedMemos.Count == pinned.Count
            && PinnedMemos.Zip(pinned).All(p => p.First.Shows(p.Second));
        if (same) return;

        PinnedMemos.Clear();
        foreach (var m in pinned) PinnedMemos.Add(new MemoRow(m, this));
        OnPropertyChanged(nameof(ShowPinnedMemos));
    }

    /// <summary>폰 화면에 가는 메모 값(판 · 머리말 · 고친 때)의 지문. 바뀌었는지만 본다.</summary>
    private static int MemoStamp(IReadOnlyList<MemoSummary> all)
    {
        var hash = new HashCode();
        foreach (var m in all)
        {
            hash.Add(m.Id);
            hash.Add(m.Rev);
            hash.Add(m.Pinned);
            hash.Add(m.Daily);
            hash.Add(m.Reset);
            hash.Add(m.Updated);
            hash.Add(string.Join("\u0001", m.Tags));
        }
        return hash.ToHashCode();
    }

    /// <summary>메모 창이 저장·고정·삭제·되살리기를 한 뒤 목록을 다시 맞춘다.</summary>
    public void RefreshMemoList() => RefreshMemos();

    /// <summary>
    /// 목록을 다시 만든다. 요약만 다루고, 검색어가 있어 제목만으로 못 가릴 때에 한해
    /// MemoQuery 가 본문을 읽는다.
    /// </summary>
    private void RefreshMemos()
    {
        var all = Memos.Memos;
        RefreshMemoLinks(all);

        // 메모가 바뀌었으면(메모 창 저장 · 체크 · 고정 · 삭제 · 빠른 메모 · 다른 곳에서 고친 것) 폰 화면도 2초 뒤에 —
        // 분마다 맞추기를 기다리면 휴대폰에 최대 1분 늦게 간다. 검색 · 태그만 바꾼 것은 그대로라 넘어간다.
        var stamp = MemoStamp(all);
        if (stamp != _memoStamp)
        {
            _memoStamp = stamp;
            SchedulePhoneView();
        }

        // 눌러 둔 태그가 다른 곳에서 사라졌으면 풀어 준다. 풀면 이 함수가 다시 불린다.
        var tags = MemoQuery.AllTags(all);
        if (HasMemoTag && !tags.Any(t => string.Equals(t, MemoTag, StringComparison.CurrentCultureIgnoreCase)))
        {
            MemoTag = null;
            return;
        }

        RefreshPinnedMemos(all);

        // 본문은 훑을 때 읽어 둔 것으로 거른다 — 글자마다 모든 메모 파일을 다시 읽지 않게.
        var shown = MemoQuery.Filter(all, MemoSearch, MemoTag, Memos.BodyOf);

        // 자동 저장마다 불린다. 순서가 같으면 바뀐 줄만 바꿔 목록(위젯 · 메모 창)이 통째로 다시 그려지지 않게 한다.
        if (MemoRows.Count == shown.Count && MemoRows.Select(r => r.Id).SequenceEqual(shown.Select(s => s.Id)))
        {
            for (var i = 0; i < shown.Count; i++)
            {
                if (!MemoRows[i].Shows(shown[i])) MemoRows[i] = new MemoRow(shown[i], this);
                else MemoRows[i].Touch(shown[i].Updated);
            }
        }
        else
        {
            MemoRows.Clear();
            foreach (var summary in shown) MemoRows.Add(new MemoRow(summary, this));
        }

        bool Active(string tag) => string.Equals(tag, MemoTag, StringComparison.CurrentCultureIgnoreCase);
        var chips = tags.Select(t => (Tag: t, On: Active(t))).ToList();
        if (chips.Count > 0) chips.Insert(0, ("", !HasMemoTag));
        var sameTags = MemoTagChips.Select(c => (c.Tag, c.IsActive)).SequenceEqual(chips);
        if (!sameTags)
        {
            MemoTags.Clear();
            MemoTagChips.Clear();
            foreach (var tag in tags) MemoTags.Add(tag);
            foreach (var chip in chips) MemoTagChips.Add(new MemoTagChip(chip.Tag, chip.On, this));
        }
        HasMemoTags = tags.Count > 0;

        MemosEmpty = MemoRows.Count == 0;
        MemosEmptyText = all.Count == 0
            ? "아직 메모가 없어요\n아래에 제목을 적고 Enter를 눌러 보세요"
            : "찾는 메모가 없어요";
        MemoCountText = all.Count == 0 ? "" : MemoRows.Count == all.Count ? $"{all.Count}개" : $"{all.Count}개 중 {MemoRows.Count}개";
    }

    [RelayCommand]
    private void ToggleCompleted() => ShowCompleted = !ShowCompleted;

    partial void OnIsCompactChanged(bool value)
    {
        foreach (var row in TodayRoutines) row.IsCompact = value;
        foreach (var row in AllRoutines) row.IsCompact = value;
        foreach (var row in TodayTasks) row.IsCompact = value;
        foreach (var row in CompletedRows) row.IsCompact = value;
        foreach (var row in UpcomingTasks) row.IsCompact = value;
        foreach (var row in MemoRows) row.IsCompact = value;
        OnPropertyChanged(nameof(ShowMemoTags));
    }

    [RelayCommand]
    private void ToggleUpcomingOnToday() => ShowUpcomingOnToday = !ShowUpcomingOnToday;

    [RelayCommand]
    private void ToggleSettings()
    {
        IsSettingsOpen = !IsSettingsOpen;
        CancelHotKeyCapture();

        if (!IsSettingsOpen) return;

        OnPropertyChanged(nameof(NextReminderText));
        RefreshPhoneLinkStatus();

        IsHelpOpen = false;
        IsRestoreOpen = false;
        CloseRepeatEditor();
    }

    [RelayCommand]
    private void ToggleHelp()
    {
        IsHelpOpen = !IsHelpOpen;
        if (!IsHelpOpen) return;

        IsSettingsOpen = false;
        CloseRepeatEditor();
    }

    [RelayCommand]
    private void SelectTab(string index)
    {
        if (int.TryParse(index, out var value)) SelectedTab = value;
    }

    [RelayCommand]
    private void ClearCompleted()
    {
        _data.Tasks.RemoveAll(t => t.Done);
        Persist();
        RebuildTasks();
        RefreshProgress();
    }

    partial void OnQuickAddTextChanged(string value) => UpdateQuickAddHint(value);

    private void UpdateQuickAddHint(string? value)
    {
        // 메모 탭의 글은 제목일 뿐이라 날짜·우선순위로 읽지 않는다.
        if (IsMemoTab || string.IsNullOrWhiteSpace(value))
        {
            PreviewMain = "";
            return;
        }

        // 미리보기와 실제 추가가 같은 '지금'을 봐야 적힌 것과 들어간 것이 어긋나지 않는다.
        var parsed = WithPendingRepeat(
            QuickAddParser.Parse(value, _today, IsRoutineTab, TimeOnly.FromDateTime(DateTime.Now)), value);

        DateOnly day;
        string main;
        var sub = new List<string>();

        if (parsed.IsRoutine || parsed.Repeat is not null)
        {
            var first = _today;
            if (parsed.Repeat is { } rule)
            {
                main = RowWords.AddRoutine(RepeatEngine.Describe(rule));
                first = RepeatEngine.Next(rule, _today) ?? _today;
            }
            else
            {
                main = RowWords.AddRoutine(parsed.Days);
                while (parsed.Days.Count > 0 && !parsed.Days.Contains(first.DayOfWeek)) first = first.AddDays(1);
            }

            day = first;
            sub.Add(RowWords.FirstDay(first, _today));
        }
        else
        {
            day = parsed.Due ?? (IsUpcomingTab ? _today.AddDays(1) : _today);
            main = RowWords.AddTask(day, _today);
        }

        // 자동으로 붙되, 붙는다는 것을 적는 순간 눈으로 보게 한다.
        // 그리고 안 울릴 것에는 붙이지 않는다 — 붙여 놓고 조용하면 그게 더 나쁘다.
        if (parsed.DueTime is { } time)
            sub.Add(RowWords.Alarm(time, WillRing(parsed, time), _data.Settings.RemindersEnabled));

        if (parsed.Priority != Priority.None)
            sub.Add(parsed.Priority switch
            {
                Priority.High => "중요도 높음",
                Priority.Medium => "중요도 보통",
                _ => "중요도 낮음"
            });

        PreviewDay = day.Day.ToString();
        PreviewSaturday = day.DayOfWeek == DayOfWeek.Saturday;
        PreviewSunday = day.DayOfWeek == DayOfWeek.Sunday;
        PreviewSub = string.Join(" · ", sub);
        PreviewMain = main;
    }

    private void RebuildAll()
    {
        RebuildHeader();
        RebuildRoutines();
        RebuildTasks();
        RefreshProgress();
        RefreshCalendar();
    }

    private void RebuildHeader()
    {
        var date = _today.ToDateTime(TimeOnly.MinValue);
        var korean = CultureInfo.GetCultureInfo("ko-KR");

        MonthText = $"{_today.Month}월";
        DayText = _today.Day.ToString();
        WeekdayText = korean.DateTimeFormat.GetDayName(date.DayOfWeek);
        IsSaturday = date.DayOfWeek == DayOfWeek.Saturday;
        IsSunday = date.DayOfWeek == DayOfWeek.Sunday;
        OnPropertyChanged(nameof(CompactHeadline));
        RefreshExamples();

        // 날이 바뀌었으면 어제 끝낸 것을 오늘 목록에 머물게 하면 안 된다.
        if (_headerDay != _today) _lingering.Clear();
        _headerDay = _today;
    }

    private void RebuildRoutines()
    {
        var byOrder = _data.Routines.OrderBy(r => r.Order).ToList();

        AllRoutines.Clear();
        TodayRoutines.Clear();

        foreach (var routine in byOrder)
        {
            AllRoutines.Add(new RoutineRow(routine, this));
            if (DayEngine.IsDue(routine, _today) && !IsFolded(routine)) TodayRoutines.Add(new RoutineRow(routine, this));
        }

        RebuildCompleted();
        RefreshCounts();
        RefreshStreakSummary();
        // 지우거나 다른 PC 에서 받아 연결 항목이 바뀌었을 수 있다.
        MemoLinksChanged?.Invoke();
    }

    private bool IsFolded(Routine routine) => routine.DoneToday && !_lingering.Contains(routine.Id);

    private IEnumerable<TaskItem> OrderedTasks() => _data.Tasks
        .OrderByDescending(t => (int)t.Priority)
        .ThenBy(t => t.Due ?? DateOnly.MaxValue)
        .ThenBy(t => t.Order);

    private void RebuildCompleted()
    {
        CompletedRows.Clear();

        foreach (var routine in _data.Routines.OrderBy(r => r.Order))
            if (DayEngine.IsDue(routine, _today) && IsFolded(routine)) CompletedRows.Add(new RoutineRow(routine, this));

        foreach (var task in OrderedTasks())
            if (!_lingering.Contains(task.Id) && DayEngine.BucketOf(task, _today) == TaskBucket.DoneToday)
                CompletedRows.Add(new TaskRow(task, this, _today));
    }

    private void RebuildTasks()
    {
        TodayTasks.Clear();
        UpcomingTasks.Clear();

        var upcoming = new List<TaskRow>();

        foreach (var task in OrderedTasks().ToList())
        {
            var row = new TaskRow(task, this, _today);

            // 머무는 동안에는 끝내기 전에 있던 목록에 그대로 둔다.
            var bucket = task.Done && _lingering.Contains(task.Id)
                ? task.Due > _today ? TaskBucket.Upcoming : TaskBucket.Today
                : DayEngine.BucketOf(task, _today);

            switch (bucket)
            {
                case TaskBucket.Upcoming: upcoming.Add(row); break;
                case TaskBucket.Today: TodayTasks.Add(row); break;
                // Archived — 지난 날 완료한 것. 보관만 하고 어느 목록에도 넣지 않는다.
            }
        }

        // 예정은 가까운 날이 먼저다. 중요도로 세우면 다음 달 일이 내일 일보다 위에 온다.
        foreach (var row in upcoming.OrderBy(r => r.Model.Due).ThenBy(r => r.Model.DueTime ?? TimeOnly.MaxValue)) UpcomingTasks.Add(row);

        RebuildCompleted();
        RefreshRinging();
        RefreshCounts();
        MemoLinksChanged?.Invoke();
    }

    /// <summary>묶음 제목과 맨 아래 줄. 목록에서 줄이 들고 날 때마다 부른다.</summary>
    private void RefreshCounts()
    {
        HasRoutines = AllRoutines.Count > 0;
        HasTodayRoutines = TodayRoutines.Count > 0;
        HasTodayTasks = TodayTasks.Count > 0;

        HasCompleted = CompletedRows.Count > 0;
        CompletedHeader = $"끝낸 일 {CompletedRows.Count}개";

        HasUpcoming = UpcomingTasks.Count > 0;
        UpcomingIsEmpty = UpcomingTasks.Count == 0;
        UpcomingDay.Sync(UpcomingDays, UpcomingTasks, _today);
        OnPropertyChanged(nameof(HeaderNote));
        UpcomingHeader = $"예정 {UpcomingTasks.Count}개";
        UpcomingTip = UpcomingTasks.Min(r => r.Model.Due) is { } soonest ? $"가장 빠른 것은 {soonest.Month}월 {soonest.Day}일" : "";

        TodayIsEmpty = TodayRoutines.Count == 0 && TodayTasks.Count == 0 && CompletedRows.Count == 0;
    }

    private void RefreshStreakSummary()
    {
        // 남는 항목에는 연속 기록이 없다(옛 값이 남아 있을 수 있어 뺀다)
        var best = _data.Routines.Where(r => !DayEngine.IsSticky(r)).MaxBy(r => r.Streak);
        StreakSummary = best is { Streak: > 1 }
            ? "최고 " + RowWords.Streak(best.Streak, best.IsEveryDay && !DayEngine.HasRule(best)) : "";
    }

    private void RefreshProgress()
    {
        // 예정에서 미리 끝낸 것도 오늘 한 일이다. 머무는 동안에는 예정 목록에 있다.
        var left = TodayRoutines.Count(r => !r.IsDone) + TodayTasks.Count(r => !r.IsDone);
        var done = CompletedRows.Count + TodayRoutines.Count(r => r.IsDone) + TodayTasks.Count(r => r.IsDone)
                   + UpcomingTasks.Count(r => r.IsDone);

        Progress = left + done == 0 ? 0 : (double)done / (left + done);
        LeftCount = left;
        HasTodayItems = left + done > 0;
        AllDone = left == 0 && done > 0 && _lingering.Count == 0;
    }

    private void RefreshCalendar()
    {
        var days = RoutineCalendar.Build(_data.History, _today);
        if (!days.SequenceEqual(Calendar)) Calendar = days;
    }

    public void Announce(string message)
    {
        StatusText = message;
        HasStatus = true;
        _statusTimer.Stop();
        _statusTimer.Start();
    }

    /// <summary>
    /// 알림 머리말. 6초 뒤에 지워지는 보통 안내와 달리 처리할 때까지 남는다.
    /// 오늘 탭이 아닐 때만 보인다. 오늘 탭에서는 물든 줄이 보인다.
    /// </summary>
    private void RefreshRingingHeader() => RingingText = _ringing.Count == 0 ? ""
        : _ringing.Count == 1 && RingingTitle() is { Length: > 0 } title ? $"지금 · {title}"
        : $"지금 · 알림 {_ringing.Count}건";

    /// <summary>울린 뒤에 이름을 고쳤을 수 있어 그때그때 찾는다.</summary>
    private string? RingingTitle() => _data.Tasks.FirstOrDefault(t => _ringing.Contains(t.Id))?.Title
        ?? _data.Routines.FirstOrDefault(r => _ringing.Contains(r.Id))?.Title;

    /// <summary>줄 이름을 고쳤다.</summary>
    internal void RowRenamed() => RefreshRingingHeader();

    /// <summary>
    /// 지금 적고 있는 것이 실제로 울릴지.
    ///
    /// 밤 9시에 "오후 3시 회의"라고 적으면 오늘 15시가 되어 이미 지난 시각이다.
    /// 날짜를 지어내지 않는 대신, 안 울린다는 것을 적는 순간 보여 준다.
    /// 루틴은 다음 예정일에 다시 오므로 지난 시각이어도 언젠가 울린다.
    /// </summary>
    private bool WillRing(QuickAddResult parsed, TimeOnly time)
    {
        if (parsed.IsRoutine) return true;

        var due = parsed.Due ?? (IsUpcomingTab ? _today.AddDays(1) : _today);
        var at = DayEngine.AtLogicalTime(due, time, _data.Settings.DayStartHour);

        return (DateTime.Now - at).TotalMinutes <= _data.Settings.MissedGraceMinutes;
    }

    public void Dispose()
    {
        _timer.Stop();
        _phonePollTimer.Stop();
        _phoneViewTimer.Stop();
        PushToPhone();
        _statusTimer.Stop();
        _foldTimer.Stop();
        _stepTimer.Stop();
        _busyTimer.Stop();
        _updateTimer?.Stop();
        _memoScanTimer.Stop();
        if (Repeats.HasUnsynced) Repeats.Sync(_data);
        _store.Flush();
        ForgetDeleted();
        CompleteRepeatDeletes();
        _store.Dispose();
    }
}

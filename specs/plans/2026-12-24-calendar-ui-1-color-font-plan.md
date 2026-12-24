# 새 화면 1단계: 색과 글꼴 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 자리는 그대로 두고, 위젯과 메모 창을 흰 종이 · 어두운 종이 두 벌의 색과 새 글꼴로 갈아입힌다.

**Architecture:** 색은 `Flow/Styles/Palette.axaml` 한 곳에 밝은/어두운 두 벌로 두고, 쓰는 쪽은 모두 `DynamicResource` 로 부른다. 어느 종이를 쓸지는 순수 함수 `PaperRule` 이 정하고, `App` 이 그 답을 `RequestedThemeVariant` 에 넣는다. 화면은 리눅스에서도 도는 `Tests/Flow.Shots` 로 찍어 본다.

**Tech Stack:** C# / .NET 10, Avalonia 12.1.2, CommunityToolkit.Mvvm, Avalonia.Headless(그리기 도구에서만)

**Spec:** `specs/2026-12-24-calendar-ui-design.md` 1절, 5절의 설정, 8절의 1

## Global Constraints

- `data.json` · `memos` · `repeats` · 휴대폰 파일의 모양은 바꾸지 않는다. 종이 색은 `DeviceState`(이 PC 것)에만 `int PaperMode` 로 남긴다: 0 밤만 어둡게(처음 값) · 1 흰 종이 · 2 어두운 종이. 모르는 값은 0 으로 본다.
- 밤은 저녁 7시(포함)부터 아침 7시(미포함)까지. 컴퓨터 시계로 본다. 하루 시작 시각과는 상관없다.
- 화면 글: 묶음 이름 `종이 색`, 고르기 `흰 종이` `어두운 종이` `밤만 어둡게`, 설명 `저녁 7시부터 아침 7시까지 어두운 종이로 바뀌어요.`
- 종이 위 글자는 대비 4.5:1 이상. 형광펜 위의 글자는 모두 먹.
- 글꼴은 IBM Plex Sans KR 400 · 500 · 700, Black Han Sans. OFL 글을 함께 넣는다. 없는 글자는 맑은 고딕.
- 시험은 `dotnet run --project Tests/Flow.Tests`(`FLOW_DATA_DIR` 을 새 임시 폴더로)가 `실패 0`. 빌드는 경고 0. 리눅스에서는 `-p:EnableWindowsTargeting=true`.
- 파일의 BOM · 줄바꿈은 그대로. 커밋 글은 한국어. `release.ps1` 은 부르지 않는다.

## Review Focus

1. **켜 둔 채 저녁 7시가 지남** — 창을 다시 열지 않아도 종이가 바뀐다. PC 가 잠들었다 깨어나도 1분 안에 맞는다. → Task 3
2. **켜 둔 채 종이 색을 바꿈** — 옛 색이 남는 자리가 없다(`StaticResource` 로 부른 색이 하나도 없어야 한다). → Task 2
3. **채운 바탕 위의 글자** — 강조색이 민트에서 먹으로 바뀌므로, 그 위에 있던 어두운 글자 · 체크가 안 보일 수 있다. → Task 2
4. **옛 `device-*.json`** — `PaperMode` 가 없는 파일에서 창 위치 · 단축키가 그대로이고 종이는 "밤만 어둡게". → Task 3
5. **따로 뜨는 것** — 오른쪽 클릭 메뉴와 설명 풍선도 같은 글꼴 · 같은 종이. → Task 4

---

### Task 1: 화면 찍는 도구 `Tests/Flow.Shots`

**Files:** Create `Tests/Flow.Shots/Flow.Shots.csproj`, `Program.cs`, `Seed.cs`, `Stubs.cs`

`net10.0`, `AssemblyName` 은 `Flow`(그래야 `avares://Flow/…` 가 맞는다). `Flow/` 의 `.cs` · `.axaml` · `Assets` 를 링크로 물리고, Windows 에서만 되는 `Program.cs` · `Notifier.cs` · `StartupService.cs` · `GlobalHotKey.cs` 는 빼고 같은 이름의 빈 것으로 채운다.

- [x] `dotnet run --project Tests/Flow.Shots -- <나올 폴더> [light|dark|both]` 이 `FLOW_DATA_DIR` 없이도 임시 폴더에 예시 자료(시안과 같은 할 일)를 심고 오늘 · 루틴 · 예정 · 메모 · 설정 · 사용법 · 반복 창 · 컴팩트 · 메모 창을 PNG 로 남긴다
- [x] 바꾸기 전 모습을 찍어 둔다(견줄 것)
- [x] 커밋 `화면 찍는 도구`

### Task 2: 두 벌의 색

**Files:** Create `Flow/Styles/Palette.axaml`; Modify `Flow/App.axaml`, `Flow/Styles/Controls.axaml`, `Flow/Views/MainWindow.axaml`, `Flow/Views/MemoWindow.axaml`; Test `Tests/Flow.Tests/PaletteTests.cs`

**Produces:** 지금 있는 색 이름을 그대로 두고(값만 바꾼다) `OnAccentBrush`(먹으로 채운 것 위의 글자) · `StampBrush` · `OnStampBrush` · `StrapBrush` · `OnStrapBrush` · `HighlightBrush` · `SaturdayBrush` · `SundayBrush` 를 더한다. `AccentBrush` 는 먹, 끝냈다는 동그라미 · 달력 칸은 도장색.

- [x] 시험 `PaletteTests`: 두 벌의 이름이 똑같다 · `.axaml` 어디에도 `StaticResource …Brush` 가 없다 · `Palette.axaml` 밖에 `#색` 이 없다(그림자 하나만 예외) · 글자/바탕 짝마다 대비 4.5 이상
- [x] 실패를 본 뒤 `Palette.axaml` 을 만들고 쓰는 쪽을 `DynamicResource` 로 바꾼다
- [x] 시험 `실패 0`, 두 종이로 찍어 안 보이는 글 · 체크가 없는지 본다
- [x] 커밋 `색을 두 벌의 종이로`

### Task 3: 종이 색 고르기

**Files:** Create `Flow/Services/PaperRule.cs`; Modify `Flow/Models/DeviceState.cs`, `Flow/Models/AppData.cs`(`[JsonIgnore] int PaperMode`), `Flow/Services/DeviceStore.cs`, `Flow/ViewModels/MainViewModel.cs`, `Flow/App.axaml.cs`, `Flow/Views/MainWindow.axaml`(설정 맨 위); Test `Tests/Flow.Tests/PaperTests.cs`

**Produces:**
```csharp
public static class PaperRule {
    public const int NightOnly = 0, Light = 1, Dark = 2;
    public static int Normalize(int mode);               // 모르는 값 → 0
    public static bool IsDark(int mode, DateTime now);   // 19:00 ≤ 밤 < 07:00
}
// MainViewModel
public bool IsDarkPaper { get; }              // 바뀌면 PropertyChanged
public void RefreshPaper(DateTime now);       // 분 틱 · 창이 앞으로 올 때 · 설정을 바꿀 때
public IRelayCommand<string> SetPaperModeCommand { get; }
public bool IsPaperNight, IsPaperLight, IsPaperDark { get; }
```

- [x] 시험: 18:59 밝음 · 19:00 어두움 · 23:59 · 00:00 · 06:59 어두움 · 07:00 밝음, 흰 종이는 늘 밝음, 어두운 종이는 늘 어두움, 99 는 0 과 같음; `DeviceStore` 에 남겼다 읽으면 2 가 돌아옴; `PaperMode` 없는 옛 파일을 읽으면 0 이고 창 위치 · 단축키는 그대로; `data.json` 에 `PaperMode` 가 안 들어감
- [x] 만들고 `실패 0`
- [x] 도구에서 켜 둔 채 흰 종이 → 어두운 종이로 바꾼 그림과, 처음부터 어두운 종이로 켠 그림이 같다
- [x] 커밋 `종이 색 고르기`

### Task 4: 글꼴

**Files:** Create `Flow/Assets/Fonts/`(글꼴 네 개, `OFL-BlackHanSans.txt`, `OFL-IBMPlexSansKR.txt`); Modify `Flow/App.axaml`(`BodyFont` · `TitleFont`), `Flow/Program.cs`, `Flow/Flow.csproj`(Inter 빼기), 두 창의 `FontFamily`, 판 제목 · 메모 제목

- [x] 기본 글꼴을 `FontManagerOptions.DefaultFamilyName` 으로 정해 메뉴 · 풍선도 같은 글꼴이 되게 한다
- [x] 400 · 500 · 700 이 서로 다른 굵기로 그려지는지, `—` `→` `…` `⌄` 와 한자 · 이모지가 네모로 안 나오는지 찍어 본다
- [x] `dotnet publish -c Release` 로 exe 크기를 앞뒤로 재어 설계 문서 1절에 적는다
- [x] 커밋 `글꼴`

### Task 5: 검토

- [x] 새 사람(동료) 하나가 1단계 전체 차이를 검토한다. 고칠 것을 고치고 다시 시험 · 그림
- [ ] 쓰는 사람에게 앞뒤 그림을 보낸다

**검토에서 나와 뒤로 미룬 것**
- 중요도 낮음(`!3`)의 점선 동그라미: 지금은 중요도 없음과 똑같이 보인다. 2단계에서 줄 모양을 만들 때 넣는다
- `사용법.txt` · `README.md` 의 색 설명(빨강 · 주황 · 초록): 새 버전을 낼 때 함께 고친다

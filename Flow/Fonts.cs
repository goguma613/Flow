using Avalonia.Media;

namespace Flow;

/// <summary>
/// 앱에 넣어 둔 글꼴. 창에 적은 글꼴은 메뉴나 설명 풍선처럼 따로 뜨는 것까지 내려가지 않아
/// 앱 전체의 처음 글꼴로 정한다. 넣어 둔 글꼴에 없는 글자는 맑은 고딕이 받는다.
/// </summary>
internal static class Fonts
{
    public const string Body = "avares://Flow/Assets/Fonts#IBM Plex Sans KR";

    public static FontManagerOptions Options => new()
    {
        DefaultFamilyName = Body,
        FontFallbacks = [new FontFallback { FontFamily = new FontFamily("Malgun Gothic") }]
    };
}

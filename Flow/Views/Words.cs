using System.Text;
using Avalonia;
using Avalonia.Controls;

namespace Flow.Views;

/// <summary>
/// 한글은 글자마다 줄을 바꿀 수 있는 글로 쳐서 "끊겨 / 요"처럼 낱말 가운데가 갈린다.
/// 글자 사이에 폭 없는 이음표(U+2060)를 넣어 띄어쓰기에서만 바뀌게 한다.
/// 한 줄보다 긴 낱말은 그래도 갈린다.
/// </summary>
public static class Words
{
    private const char Joiner = '\u2060';

    public static readonly AttachedProperty<bool> KeepProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("Keep", typeof(Words));

    public static bool GetKeep(TextBlock block) => block.GetValue(KeepProperty);
    public static void SetKeep(TextBlock block, bool value) => block.SetValue(KeepProperty, value);

    static Words()
    {
        KeepProperty.Changed.AddClassHandler<TextBlock>((block, _) => Apply(block));
        TextBlock.TextProperty.Changed.AddClassHandler<TextBlock>((block, _) => Apply(block));
    }

    private static void Apply(TextBlock block)
    {
        if (!GetKeep(block) || block.Text is not { Length: > 1 } text) return;
        var joined = Join(text);
        // SetCurrentValue 는 바인딩을 끊지 않는다. 이미 이은 글이면 같아서 여기서 멈춘다.
        if (joined != text) block.SetCurrentValue(TextBlock.TextProperty, joined);
    }

    public static string Join(string text)
    {
        StringBuilder? result = null;
        for (var i = 1; i < text.Length; i++)
        {
            var glue = Glued(text[i - 1], text[i]);
            if (glue && result is null) result = new StringBuilder(text, 0, i, text.Length * 2);
            if (glue) result!.Append(Joiner);
            result?.Append(text[i]);
        }
        return result?.ToString() ?? text;
    }

    /// <summary>"20개" · "밀림\"처럼"도 한 낱말이다. 한글이 끼고 사이에 띄어쓰기가 없으면 붙인다.</summary>
    private static bool Glued(char a, char b) => (IsHangul(a) || IsHangul(b)) && !IsGap(a) && !IsGap(b);

    private static bool IsGap(char c) => c == Joiner || char.IsWhiteSpace(c);

    private static bool IsHangul(char c) => c is >= '가' and <= '힣';
}

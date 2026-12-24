using System.Collections.Generic;
using System.Linq;
using Flow.Models;

namespace Flow.Services;

/// <summary>절차의 한 단계. Line 은 메모 본문의 줄 번호라 체크할 때 그 줄을 찾는 데 쓴다.</summary>
public sealed record MemoStep(int Line, string Text, bool Done, int Indent);

/// <summary>연결한 메모에서 오늘 화면에 보일 단계를 뽑는다. 단계란 글이 있는 체크 줄이다.</summary>
public static class MemoSteps
{
    public static IReadOnlyList<MemoStep> Of(string body) => MemoFormat.Lines(body)
        .Where(l => l.Kind == MemoLineKind.Check && !string.IsNullOrWhiteSpace(l.Text))
        .Select(l => new MemoStep(l.Index, l.Text.Trim(), l.Checked, l.Indent))
        .ToList();

    /// <summary>"2/4"</summary>
    public static string Count(IReadOnlyList<MemoStep> steps) => $"{steps.Count(s => s.Done)}/{steps.Count}";

    /// <summary>
    /// 화면에 보이던 단계가 지금 메모의 어느 줄인지. 글이 같은 단계가 여럿이면 몇째였는지로 찾고,
    /// 그 수가 달라졌으면 어느 것인지 알 수 없어 null — 짐작으로 다른 단계를 체크하지 않는다.
    /// </summary>
    public static MemoStep? Find(IReadOnlyList<MemoStep> shown, int line, IReadOnlyList<MemoStep> now)
    {
        if (shown.FirstOrDefault(s => s.Line == line) is not { } step) return null;
        var before = shown.Where(s => s.Text == step.Text).ToList();
        var after = now.Where(s => s.Text == step.Text).ToList();
        return before.Count == after.Count ? after[before.IndexOf(step)] : null;
    }

    /// <summary>아직 안 한 첫 단계. 다 했으면 null.</summary>
    public static MemoStep? Next(IReadOnlyList<MemoStep> steps) => steps.FirstOrDefault(s => !s.Done);
}

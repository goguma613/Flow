using System.Linq;
using Flow.Services;

namespace Flow.Tests;

/// <summary>연결한 메모에서 오늘 화면에 보일 단계 뽑기.</summary>
internal static partial class Program
{
    private static void MemoStepsTests()
    {
        var steps = MemoSteps.Of("정산 절차\r\n\r\n## 준비\r\n- [x] 엑셀 받기 \r\n[ ] 단가표 확인\r\n  - [ ] 지난달과 견주기\r\n- [ ] \r\n1. 번호 줄\r\n- 점 줄\r\n- [X] 보내기");
        Check("체크 줄만 순서대로", string.Join("|", steps.Select(s => s.Text)), "엑셀 받기|단가표 확인|지난달과 견주기|보내기");
        Check("줄 번호는 메모의 것", string.Join(",", steps.Select(s => s.Line)), "3,4,5,9");
        Check("큰 X 도 체크", string.Join(",", steps.Select(s => s.Done)), "True,False,False,True");
        Check("들여쓴 단계", steps[2].Indent > steps[1].Indent, true);
        Check("센 것", MemoSteps.Count(steps), "2/4");
        Check("다음 할 것", MemoSteps.Next(steps)?.Text, "단가표 확인");

        var same = MemoSteps.Of("[ ] 확인\n[ ] 저장\n[ ] 확인");
        Check("같은 글은 몇째인지로 찾음", MemoSteps.Find(same, 2, MemoSteps.Of("끼운 줄\n끼운 줄\n[ ] 확인\n[ ] 저장\n[ ] 확인"))?.Line, 4);
        Check("같은 글의 수가 달라지면 모름", MemoSteps.Find(same, 2, MemoSteps.Of("[ ] 확인\n[ ] 저장")) is null, true);
        Check("글이 없어졌으면 모름", MemoSteps.Find(same, 1, MemoSteps.Of("[ ] 확인\n[ ] 확인")) is null, true);

        Check("체크가 없으면 단계가 없다", MemoSteps.Of("거래처 연락처\n\n서린 02-123-4567\n- 점 줄").Count, 0);
        Check("빈 메모", MemoSteps.Of("").Count, 0);
        Check("글이 빈 체크뿐이면 단계가 없다", MemoSteps.Of("- [ ]\n[ ]  \n[]").Count, 0);
        Check("다 했으면 다음이 없다", MemoSteps.Next(MemoSteps.Of("[x] 하나\n[x] 둘")) is null, true);
    }
}

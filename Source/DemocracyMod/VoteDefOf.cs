using RimWorld;
using Verse;

namespace DemocracyMod
{
    /// <summary>
    /// DefOf 정적 클래스 — 게임 시작 후 Def 로드가 완료된 시점에 자동 바인딩됩니다.
    /// static readonly 필드 직접 초기화(DefDatabase.GetNamedSilentFail)는
    /// 타입이 처음 참조될 때 실행되어 Def 로드 전에 null이 될 수 있으므로
    /// 반드시 이 클래스를 통해 접근해야 합니다.
    /// </summary>
    [DefOf]
    public static class VoteDefOf
    {
        // ── Job ───────────────────────────────────────────────────────────────
        public static JobDef DemMod_CastVote;

        // ── Thought ───────────────────────────────────────────────────────────
        public static ThoughtDef DemMod_VotedThought;

        // ── static 생성자: DefOf 헬퍼가 미초기화 필드를 경고하지 않도록 보장 ──
        static VoteDefOf()
        {
            DefOfHelper.EnsureInitializedInCtor(typeof(VoteDefOf));
        }
    }
}

using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace DemocracyMod
{
    // ── JobDef 데이터 ─────────────────────────────────────────────────────────
    // XML: <defName>DemMod_CastVote</defName>
    // VoteDefOf.DemMod_CastVote 로 접근 (DefOf 바인딩, 로드 후 안전)

    /// <summary>
    /// 폰이 투표 테이블로 걸어가서 투표를 수행하는 JobDriver.
    /// 1.6 경로탐색 API 및 toil 기반 잡 시스템을 사용합니다.
    /// </summary>
    public class JobDriver_CastVote : JobDriver
    {
        // ── 잡 대상 추출 ──────────────────────────────────────────────────────
        private Building_VoteTable VoteTable => (Building_VoteTable)job.GetTarget(TargetIndex.A).Thing;

        // ── 잡 유효성 검사 ────────────────────────────────────────────────────
        public override bool TryMakePreToilReservations(bool errorOnFailed)
        {
            // 투표 테이블 예약: 동시에 여러 폰이 접근 가능하도록 maxPawns=10, stackCount=0
            return pawn.Reserve(job.GetTarget(TargetIndex.A), job, 10, 0, null, errorOnFailed);
        }

        // ── Toil 체인 정의 ────────────────────────────────────────────────────
        protected override IEnumerable<Toil> MakeNewToils()
        {
            // 테이블이 파괴되면 실패 (forbidden은 무시 — 투표 중엔 어디든 이동)
            this.FailOnDestroyedOrNull(TargetIndex.A);

            // 1) 투표 테이블로 이동 ────────────────────────────────────────────
            yield return Toils_Goto.GotoThing(TargetIndex.A, PathEndMode.Touch)
                .FailOn(() => VoteTable == null || !VoteTable.IsVoteInProgress);

            // 2) 투표 준비 동작 (생각하는 척) ────────────────────────────────
            var thinkToil = ToilMaker.MakeToil("ThinkBeforeVoting");
            thinkToil.initAction = () =>
            {
                // 투표 숙고 생각 풍선
                FleckMaker.ThrowMetaIcon(pawn.Position, pawn.Map, DefDatabase<FleckDef>.GetNamed("Meditating"));
            };
            thinkToil.tickAction = () =>
            {
                pawn.rotationTracker.FaceTarget(VoteTable);
                PawnUtility.GainComfortFromCellIfPossible(pawn, 1, false);
            };
            // 폰마다 개별적으로 다른 숙고 시간 (120~240틱)
            thinkToil.defaultDuration    = Rand.Range(120, 240);
            thinkToil.defaultCompleteMode = ToilCompleteMode.Delay;
            thinkToil.handlingFacing      = true;
            thinkToil.FailOn(() => VoteTable == null || !VoteTable.IsVoteInProgress);
            yield return thinkToil;

            // 3) 실제 투표 집계 ───────────────────────────────────────────────
            var castToil = ToilMaker.MakeToil("CastVote");
            castToil.initAction = () =>
            {
                var vote = VoteTable?.CurrentVote;
                if (vote == null || vote.isFinished || vote.HasVoted(pawn))
                    return;

                float weight = GetVoteWeight(pawn);
                bool  inFavor = DecideVote(pawn, vote);

                VoteManager.GetFor(pawn.Map).RecordVote(vote, pawn, inFavor, weight);

                // 투표 완료 기억(Thought) 추가
                if (VoteDefOf.DemMod_VotedThought != null)
                    pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(VoteDefOf.DemMod_VotedThought);

                if (Prefs.DevMode)
                    Log.Message($"[DemMod] {pawn.LabelShort} voted {(inFavor ? "FOR" : "AGAINST")} " +
                                $"'{vote.topicLabel}' (weight={weight:F2})");
            };
            castToil.defaultCompleteMode = ToilCompleteMode.Instant;
            yield return castToil;
        }

        // ── 투표 가중치 조회 ──────────────────────────────────────────────────
        private static float GetVoteWeight(Pawn pawn)
        {
            var comp = pawn.TryGetComp<CompVoting>();
            return comp?.GetVoteWeight() ?? 1.0f;
        }

        // ── 투표 방향 결정 (AI) ───────────────────────────────────────────────
        private static bool DecideVote(Pawn pawn, ActiveVote vote)
        {
            var comp = pawn.TryGetComp<CompVoting>();
            float prob = comp?.GetFavorProbability(vote) ?? 0.5f;
            return Rand.Value < prob;
        }

        // ── 잡 설명 문자열 ────────────────────────────────────────────────────
        public override string GetReport()
        {
            var vote = VoteTable?.CurrentVote;
            return vote != null
                ? "DemMod_JobReport_Voting".Translate(vote.topicLabel)
                : "DemMod_JobReport_GoingToVote".Translate();
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // JobGiver: 투표 진행 중일 때 idle 폰에게 자동으로 잡을 부여합니다.
    // Patches/Patch_ThinkTree.xml 에서 ColonistLike 씽크트리에 주입됩니다.
    // ──────────────────────────────────────────────────────────────────────────
    public class JobGiver_CastVote : ThinkNode_JobGiver
    {
        protected override Job TryGiveJob(Pawn pawn)
        {
            // 식민지원만 투표
            if (pawn.Faction != Faction.OfPlayer) return null;
            if (pawn.Downed || pawn.Dead || pawn.InMentalState) return null;

            var map = pawn.Map;
            if (map == null) return null;

            var mgr = VoteManager.GetFor(map);
            if (mgr == null || !mgr.HasActiveVote) return null;

            foreach (var vote in mgr.activeVotes)
            {
                if (vote.isFinished) continue;
                if (!vote.eligibleVoters.Contains(pawn)) continue;
                if (vote.HasVoted(pawn)) continue;
                if (vote.voteTable == null || vote.voteTable.DestroyedOrNull()) continue;

                // 1.6: CanReach 사전 체크로 불필요한 잡 생성 방지
                if (!pawn.CanReach(vote.voteTable, PathEndMode.InteractionCell, Danger.Deadly))
                    continue;

                // VoteDefOf는 Def 로드 완료 후 바인딩 — null 체크 필수
                if (VoteDefOf.DemMod_CastVote == null) return null;

                var job = JobMaker.MakeJob(VoteDefOf.DemMod_CastVote, vote.voteTable);
                job.expiryInterval        = 2500;
                job.checkOverrideOnExpire = true;
                return job;
            }

            return null;
        }
    }
}

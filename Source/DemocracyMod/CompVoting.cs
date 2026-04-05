using System.Text;
using RimWorld;
using UnityEngine;
using Verse;

namespace DemocracyMod
{
    /// <summary>
    /// 폰에 부착하는 투표 가중치 계산 컴포넌트.
    /// 사교 능력, 특성, 관계도를 종합해 투표 무게와 찬성 성향을 결정합니다.
    /// </summary>
    public class CompVoting : ThingComp
    {
        // ── 기본 가중치 상수 ──────────────────────────────────────────────────
        private const float BaseWeight        = 1.0f;
        private const float MaxWeightCap      = 3.0f;
        private const float MinWeightCap      = 0.2f;

        // 스킬 기여 계수
        private const float SocialSkillFactor = 0.04f;  // 사교 1레벨당 +4%
        private const float IntellectFactor   = 0.015f; // 지성 1레벨당 +1.5%

        // 특성 보너스/페널티
        private const float KindBonus         =  0.25f;
        private const float AbrasivePenalty   = -0.20f;
        private const float CharismaBonus     =  0.40f;
        private const float NervousPenalty    = -0.15f;

        // ── 캐시 (퍼포먼스: 매 틱 재계산 방지) ──────────────────────────────
        private float _cachedWeight        = -1f;
        private int   _cacheInvalidateTick = -1;
        private const int CacheDuration    = 600; // 600틱(약 10초)마다 갱신

        public Pawn Pawn => parent as Pawn;

        // ── 투표 가중치 계산 ──────────────────────────────────────────────────
        /// <summary>
        /// 폰의 투표 가중치를 반환합니다. 600틱 캐시를 사용합니다.
        /// </summary>
        public float GetVoteWeight()
        {
            int now = Find.TickManager.TicksGame;
            if (_cachedWeight >= 0 && now - _cacheInvalidateTick < CacheDuration)
                return _cachedWeight;

            _cachedWeight        = CalculateWeight();
            _cacheInvalidateTick = now;
            return _cachedWeight;
        }

        private float CalculateWeight()
        {
            var pawn = Pawn;
            if (pawn == null) return BaseWeight;

            float weight = BaseWeight;

            // 1) 스킬 기여 ─────────────────────────────────────────────────────
            if (pawn.skills != null)
            {
                int social = pawn.skills.GetSkill(SkillDefOf.Social)?.Level ?? 0;
                int intel  = pawn.skills.GetSkill(SkillDefOf.Intellectual)?.Level ?? 0;

                weight += social * SocialSkillFactor;
                weight += intel  * IntellectFactor;
            }

            // 2) 특성 기여 ─────────────────────────────────────────────────────
            if (pawn.story?.traits != null)
            {
                var traits = pawn.story.traits;

                // 친절함 → 설득력 상승
                if (traits.HasTrait(TraitDefOf.Kind))
                    weight += KindBonus;

                // 불쾌함(Abrasive) — TraitDefOf에 없으므로 Named로 안전하게 참조
                var abrasiveDef = DefDatabase<TraitDef>.GetNamed("Abrasive", false);
                if (abrasiveDef != null && traits.HasTrait(abrasiveDef))
                    weight += AbrasivePenalty;

                // 카리스마(Charismatic) — 커스텀 또는 모드 트레이트
                var charismaticDef = DefDatabase<TraitDef>.GetNamed("Charismatic", false);
                if (charismaticDef != null && traits.HasTrait(charismaticDef))
                    weight += CharismaBonus;

                // 신경질적/소심함 → 발언권 약화
                var neuroticDef = DefDatabase<TraitDef>.GetNamed("Neurotic", false);
                if (neuroticDef != null && traits.HasTrait(neuroticDef))
                    weight += NervousPenalty;
            }

            // 3) 이념(Ideology) 역할 기여 ─────────────────────────────────────
            // Ideology DLC 활성화 시 Ideo 역할 보유자에게 가중치 보너스
            if (ModsConfig.IdeologyActive && pawn.Ideo != null)
            {
                var role = pawn.Ideo.GetRole(pawn);
                if (role != null)
                    weight += 0.3f;
            }

            // 4) 연령 효과 ─────────────────────────────────────────────────────
            if (pawn.ageTracker != null)
            {
                float age = pawn.ageTracker.AgeBiologicalYearsFloat;
                if (age >= 40f) weight += 0.15f;  // 중년 이상 경험 보너스
                if (age < 18f)  weight -= 0.20f;  // 미성년자 패널티
            }

            return Mathf.Clamp(weight, MinWeightCap, MaxWeightCap);
        }

        // ── 투표 성향 계산 ────────────────────────────────────────────────────
        /// <summary>
        /// 특정 투표 안건에 대해 찬성할 확률(0~1)을 반환합니다.
        /// 폰의 특성, 무드, 관계도를 고려합니다.
        /// </summary>
        public float GetFavorProbability(ActiveVote vote)
        {
            var pawn = Pawn;
            if (pawn == null) return 0.5f;

            float prob = 0.5f; // 기본 50%

            // 무드 영향: 기분이 좋을수록 긍정적 투표 성향
            if (pawn.needs?.mood != null)
            {
                float moodOffset = (pawn.needs.mood.CurLevel - 0.5f) * 0.4f;
                prob += moodOffset;
            }

            // 안건 유형별 특성 보정
            switch (vote.topicType)
            {
                case VoteTopicType.PrisonerExecution:
                    prob += GetExecutionBias(pawn, vote.targetPawn);
                    break;
                case VoteTopicType.PrisonerRelease:
                    prob += GetReleaseBias(pawn, vote.targetPawn);
                    break;
                case VoteTopicType.PrisonerRecruitment:
                    prob += GetRecruitBias(pawn, vote.targetPawn);
                    break;
            }

            // 식민지 베테랑 보정 (오래된 폰일수록 보수적)
            if (pawn.records != null)
            {
                float yearsInColony = pawn.records.GetValue(RecordDefOf.TimeAsColonistOrColonyAnimal) / 3600000f;
                if (yearsInColony > 2f) prob -= 0.05f;
            }

            return Mathf.Clamp01(prob);
        }

        // ── 처형 성향 ─────────────────────────────────────────────────────────
        private float GetExecutionBias(Pawn voter, Pawn target)
        {
            float bias = 0f;

            if (voter.story?.traits != null)
            {
                // Bloodlust — 처형 강하게 찬성
                var bloodlustDef = DefDatabase<TraitDef>.GetNamed("Bloodlust", false);
                if (bloodlustDef != null && voter.story.traits.HasTrait(bloodlustDef))
                    bias += 0.30f;

                // 친절함 → 처형 반대
                if (voter.story.traits.HasTrait(TraitDefOf.Kind))
                    bias -= 0.30f;

                // Psychopath → 처형 무관심(약한 찬성)
                if (voter.story.traits.HasTrait(TraitDefOf.Psychopath))
                    bias += 0.15f;
            }

            // 대상과의 관계 확인 (호감도 높을수록 처형 반대)
            if (target != null && voter.relations != null)
            {
                int opinion = voter.relations.OpinionOf(target);
                bias += opinion * -0.003f;
            }

            return bias;
        }

        // ── 석방 성향 ─────────────────────────────────────────────────────────
        private float GetReleaseBias(Pawn voter, Pawn target)
        {
            float bias = 0f;

            if (voter.story?.traits != null && voter.story.traits.HasTrait(TraitDefOf.Kind))
                bias += 0.20f;

            if (target != null && voter.relations != null)
            {
                int opinion = voter.relations.OpinionOf(target);
                bias += opinion * 0.002f;
            }

            return bias;
        }

        // ── 영입 성향 ─────────────────────────────────────────────────────────
        private float GetRecruitBias(Pawn voter, Pawn target)
        {
            float bias = 0f;

            // 인구가 적을수록 영입 찬성
            int colonistCount = voter.Map?.mapPawns?.FreeColonistsSpawnedCount ?? 8;
            if (colonistCount < 5)  bias += 0.25f;
            if (colonistCount > 12) bias -= 0.15f;

            if (target != null && voter.relations != null)
            {
                int opinion = voter.relations.OpinionOf(target);
                bias += opinion * 0.002f;
            }

            return bias;
        }

        // ── 인스펙터 표시 ─────────────────────────────────────────────────────
        public override string CompInspectStringExtra()
        {
            return "DemMod_VoteWeight".Translate(GetVoteWeight().ToString("F2"));
        }

        // ── 캐시 무효화 (관계, 특성 변경 시 외부에서 호출 가능) ──────────────
        public void InvalidateCache() => _cachedWeight = -1f;

        // ── 세이브/로드 ───────────────────────────────────────────────────────
        // 가중치는 런타임에 재계산되므로 저장 불필요
        public override void PostExposeData()
        {
            base.PostExposeData();
        }
    }

    // ── CompProperties 정의 (XML에서 참조) ───────────────────────────────────
    public class CompProperties_Voting : CompProperties
    {
        public CompProperties_Voting()
        {
            compClass = typeof(CompVoting);
        }
    }
}

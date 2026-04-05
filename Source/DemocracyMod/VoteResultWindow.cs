using UnityEngine;
using Verse;
using RimWorld;

namespace DemocracyMod
{
    /// <summary>
    /// 투표 결과를 보여주는 팝업 창.
    /// </summary>
    public class VoteResultWindow : Window
    {
        private static readonly Color ColorPassed   = new Color(0.20f, 0.65f, 0.30f);
        private static readonly Color ColorRejected = new Color(0.72f, 0.18f, 0.18f);
        private static readonly Color ColorBg       = new Color(0.08f, 0.08f, 0.10f, 0.97f);
        private static readonly Color ColorDivider  = new Color(0.25f, 0.25f, 0.28f);

        private readonly ActiveVote _vote;

        public override Vector2 InitialSize => new Vector2(480f, 320f);

        public VoteResultWindow(ActiveVote vote)
        {
            _vote                   = vote;
            doCloseButton           = false;
            doCloseX                = true;
            forcePause              = false;
            draggable               = true;
            preventCameraMotion     = false;
            layer                   = WindowLayer.GameUI;
            absorbInputAroundWindow = false;
        }

        public override void DoWindowContents(Rect inRect)
        {
            Widgets.DrawBoxSolid(inRect, ColorBg);

            float y = inRect.y + 14f;
            bool passed = _vote.resultInFavor;

            // ── 결과 배너 ─────────────────────────────────────────────────────
            var bannerRect = new Rect(inRect.x, y, inRect.width, 54f);
            Widgets.DrawBoxSolid(bannerRect, passed ? ColorPassed : ColorRejected);

            Text.Font   = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color   = Color.white;
            Widgets.Label(bannerRect,
                passed ? "DemMod_ResultPassedBig".Translate()
                       : "DemMod_ResultRejectedBig".Translate());
            y += 58f;

            // ── 안건 제목 ─────────────────────────────────────────────────────
            Text.Font   = GameFont.Small;
            Text.Anchor = TextAnchor.UpperCenter;
            GUI.color   = Color.white;
            Widgets.Label(new Rect(inRect.x + 12f, y, inRect.width - 24f, 26f),
                _vote.topicLabel);
            y += 30f;

            // ── 구분선 ────────────────────────────────────────────────────────
            Widgets.DrawBoxSolid(new Rect(inRect.x + 20f, y, inRect.width - 40f, 1f), ColorDivider);
            y += 8f;

            // ── 투표 집계 ─────────────────────────────────────────────────────
            float halfW = (inRect.width - 40f) / 2f;

            // 찬성 박스
            var forRect = new Rect(inRect.x + 20f, y, halfW - 4f, 48f);
            Widgets.DrawBoxSolid(forRect, new Color(0.15f, 0.40f, 0.20f, 0.7f));
            Text.Anchor = TextAnchor.MiddleCenter;
            Text.Font   = GameFont.Medium;
            GUI.color   = new Color(0.4f, 1f, 0.5f);
            Widgets.Label(forRect, "DemMod_For".Translate() + "  " + _vote.VotesFor);

            // 반대 박스
            var againstRect = new Rect(inRect.x + 20f + halfW + 8f, y, halfW - 4f, 48f);
            Widgets.DrawBoxSolid(againstRect, new Color(0.40f, 0.15f, 0.15f, 0.7f));
            GUI.color = new Color(1f, 0.4f, 0.4f);
            Widgets.Label(againstRect, "DemMod_Against".Translate() + "  " + _vote.VotesAgainst);

            GUI.color   = Color.white;
            Text.Font   = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            y += 54f;

            // 투표 참여율
            Text.Anchor = TextAnchor.UpperCenter;
            GUI.color   = Color.gray;
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 20f),
                "DemMod_FinalTally".Translate(
                    _vote.VotesFor, _vote.VotesAgainst,
                    _vote.castedVotes.Count, _vote.eligibleVoters.Count));
            y += 24f;

            // ── 구분선 ────────────────────────────────────────────────────────
            Widgets.DrawBoxSolid(new Rect(inRect.x + 20f, y, inRect.width - 40f, 1f), ColorDivider);
            y += 8f;

            // ── 효과 설명 ─────────────────────────────────────────────────────
            GUI.color   = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
            Text.Font   = GameFont.Tiny;

            string effectDesc = passed
                ? GetPassedEffectDesc(_vote)
                : "DemMod_ResultEffect_Rejected".Translate();

            Widgets.Label(new Rect(inRect.x + 14f, y, inRect.width - 28f, 50f), effectDesc);

            // ── 닫기 버튼 ─────────────────────────────────────────────────────
            GUI.color   = Color.white;
            Text.Font   = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            if (Widgets.ButtonText(
                    new Rect(inRect.center.x - 55f, inRect.yMax - 38f, 110f, 30f),
                    "DemMod_Close".Translate()))
                Close();
        }

        private static string GetPassedEffectDesc(ActiveVote vote)
        {
            switch (vote.topicType)
            {
                case VoteTopicType.PrisonerExecution:
                    return "DemMod_ResultEffect_Execute".Translate(vote.targetPawn?.LabelShort ?? "?");
                case VoteTopicType.PrisonerRelease:
                    return "DemMod_ResultEffect_Release".Translate(vote.targetPawn?.LabelShort ?? "?");
                case VoteTopicType.PrisonerRecruitment:
                    return "DemMod_ResultEffect_Recruit".Translate(vote.targetPawn?.LabelShort ?? "?");
                case VoteTopicType.ColonyPolicy:
                    return GetPolicyEffectDesc(vote.policyId);
                default:
                    return "DemMod_ResultEffect_Generic".Translate();
            }
        }

        private static string GetPolicyEffectDesc(string policyId)
        {
            switch (policyId)
            {
                case "Holiday":        return "DemMod_Effect_Holiday".Translate();
                case "Loan":           return "DemMod_Effect_Loan".Translate();
                case "NutriPaste":     return "DemMod_Effect_NutriPaste".Translate();
                case "EmergencyLabor": return "DemMod_Effect_EmergencyLabor".Translate();
                case "CleaningDay":    return "DemMod_Effect_CleaningDay".Translate();
                case "TaintedClothes": return "DemMod_Effect_TaintedClothes".Translate();
                case "NightSnack":     return "DemMod_Effect_NightSnack".Translate();
                case "TopSettler":     return "DemMod_Effect_TopSettler".Translate();
                case "DrugParty":      return "DemMod_Effect_DrugParty".Translate();
                case "Scapegoat":      return "DemMod_Effect_Scapegoat".Translate();
                case "Gladiator":      return "DemMod_Effect_Gladiator".Translate();
                default:               return "DemMod_ResultEffect_Generic".Translate();
            }
        }

        protected override void SetInitialSizeAndPosition()
        {
            base.SetInitialSizeAndPosition();
            windowRect = new Rect(
                UI.screenWidth / 2f - InitialSize.x / 2f,
                UI.screenHeight / 2f - InitialSize.y / 2f,
                InitialSize.x, InitialSize.y);
        }
    }
}

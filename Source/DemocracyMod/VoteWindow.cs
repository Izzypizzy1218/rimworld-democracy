using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimWorld;

namespace DemocracyMod
{
    /// <summary>
    /// 투표 진행 상황을 실시간으로 보여주는 전용 UI 창.
    /// 투표 완료 시 결과 화면으로 전환됩니다.
    /// </summary>
    public class VoteWindow : Window
    {
        // ── 레이아웃 상수 ─────────────────────────────────────────────────────
        private const float Padding        = 16f;
        private const float RowHeight      = 28f;
        private const float BarHeight      = 22f;
        private const float HeaderHeight   = 48f;
        private const float FooterHeight   = 50f;

        // ── 색상 팔레트 ───────────────────────────────────────────────────────
        private static readonly Color ColorFor     = new Color(0.25f, 0.72f, 0.35f, 0.85f);
        private static readonly Color ColorAgainst = new Color(0.82f, 0.25f, 0.25f, 0.85f);
        private static readonly Color ColorPending = new Color(0.55f, 0.55f, 0.55f, 0.6f);
        private static readonly Color ColorBg      = new Color(0.10f, 0.10f, 0.12f, 0.97f);
        private static readonly Color ColorHeader  = new Color(0.15f, 0.15f, 0.20f, 1.0f);

        // ── 상태 ──────────────────────────────────────────────────────────────
        private ActiveVote _vote;
        private Vector2    _scrollPos;
        private bool       _resultShown;

        public ActiveVote CurrentVote => _vote;

        public override Vector2 InitialSize => new Vector2(520f, 560f);

        // ── 생성자 ────────────────────────────────────────────────────────────
        public VoteWindow(ActiveVote vote)
        {
            _vote             = vote;
            doCloseButton     = false;
            doCloseX          = true;
            draggable         = true;
            resizeable        = true;
            preventCameraMotion = false;
            layer             = WindowLayer.GameUI;
        }

        // ── 투표 완료 알림 (VoteManager에서 호출) ────────────────────────────
        public void Notify_VoteFinished()
        {
            _resultShown = false; // 결과 화면으로 전환
        }

        // ── 메인 그리기 ───────────────────────────────────────────────────────
        public override void DoWindowContents(Rect inRect)
        {
            // 배경
            Widgets.DrawBoxSolid(inRect, ColorBg);

            float y = inRect.y + Padding;

            // ── 헤더 ──────────────────────────────────────────────────────────
            var headerRect = new Rect(inRect.x, y, inRect.width, HeaderHeight);
            Widgets.DrawBoxSolid(headerRect, ColorHeader);
            DrawHeader(headerRect);
            y += HeaderHeight + 8f;

            if (_vote.isFinished)
            {
                DrawResultScreen(inRect, y);
                return;
            }

            // ── 진행 시간 바 ──────────────────────────────────────────────────
            DrawTimerBar(new Rect(inRect.x + Padding, y, inRect.width - Padding * 2, BarHeight));
            y += BarHeight + 10f;

            // ── 집계 바 (찬성/반대) ───────────────────────────────────────────
            DrawTallyBar(new Rect(inRect.x + Padding, y, inRect.width - Padding * 2, BarHeight));
            y += BarHeight + 6f;

            // ── 수치 요약 ─────────────────────────────────────────────────────
            DrawTallySummary(new Rect(inRect.x + Padding, y, inRect.width - Padding * 2, 24f));
            y += 30f;

            // ── 투표자 목록 스크롤 영역 ───────────────────────────────────────
            float listHeight = inRect.yMax - FooterHeight - y;
            var listRect = new Rect(inRect.x + Padding, y, inRect.width - Padding * 2, listHeight);
            DrawVoterList(listRect);
            y += listHeight + 8f;

            // ── 하단 버튼 ─────────────────────────────────────────────────────
            DrawFooter(new Rect(inRect.x + Padding, inRect.yMax - FooterHeight, inRect.width - Padding * 2, FooterHeight - 4f));
        }

        // ── 헤더 (안건 제목/설명) ─────────────────────────────────────────────
        private void DrawHeader(Rect rect)
        {
            float x = rect.x + Padding;
            float w = rect.width - Padding * 2;

            Text.Font   = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(x, rect.y + 2f, w, 26f), _vote.topicLabel);
            Text.Font   = GameFont.Tiny;
            GUI.color   = Color.gray;
            Widgets.Label(new Rect(x, rect.y + 26f, w, 18f), _vote.topicType.ToString());
            GUI.color   = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
        }

        // ── 타이머 바 ─────────────────────────────────────────────────────────
        private void DrawTimerBar(Rect rect)
        {
            float pct = Mathf.Clamp01(_vote.ProgressPct);

            Widgets.DrawBoxSolid(rect, new Color(0.2f, 0.2f, 0.2f));

            Color timerColor = pct < 0.5f
                ? Color.Lerp(new Color(0.2f, 0.8f, 0.2f), new Color(0.9f, 0.9f, 0.1f), pct * 2f)
                : Color.Lerp(new Color(0.9f, 0.9f, 0.1f), new Color(0.9f, 0.2f, 0.2f), (pct - 0.5f) * 2f);

            Widgets.DrawBoxSolid(new Rect(rect.x, rect.y, rect.width * pct, rect.height), timerColor);
            Widgets.DrawBox(rect);

            Text.Font   = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;

            int remaining = (_vote.startTick + _vote.durationTicks) - Find.TickManager.TicksGame;
            string timeStr = remaining > 0
                ? "DemMod_TimeRemaining".Translate(remaining.ToStringTicksToPeriodVerbose())
                : "DemMod_TimeExpired".Translate();
            Widgets.Label(rect, timeStr);

            Text.Anchor = TextAnchor.UpperLeft;
        }

        // ── 집계 바 ───────────────────────────────────────────────────────────
        private void DrawTallyBar(Rect rect)
        {
            float total = _vote.TotalWeight;

            Widgets.DrawBoxSolid(rect, ColorPending);

            if (total > 0f)
            {
                float forPct = _vote.TotalWeightFor / total;
                Widgets.DrawBoxSolid(
                    new Rect(rect.x, rect.y, rect.width * forPct, rect.height),
                    ColorFor);
            }

            Widgets.DrawBox(rect);

            // 중앙선 (50% 기준)
            float midX = rect.x + rect.width * 0.5f;
            Widgets.DrawLineVertical(midX, rect.y, rect.height);
        }

        // ── 수치 요약 ─────────────────────────────────────────────────────────
        private void DrawTallySummary(Rect rect)
        {
            Text.Font = GameFont.Small;

            // 찬성
            GUI.color   = ColorFor;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(rect.x, rect.y, rect.width * 0.4f, rect.height),
                "DemMod_For".Translate() + $": {_vote.VotesFor}");

            // 투표자 수
            GUI.color   = Color.white;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(rect.x + rect.width * 0.35f, rect.y, rect.width * 0.3f, rect.height),
                $"{_vote.castedVotes.Count}/{_vote.eligibleVoters.Count}");

            // 반대
            GUI.color   = ColorAgainst;
            Text.Anchor = TextAnchor.MiddleRight;
            Widgets.Label(new Rect(rect.x + rect.width * 0.6f, rect.y, rect.width * 0.4f, rect.height),
                "DemMod_Against".Translate() + $": {_vote.VotesAgainst}");

            GUI.color   = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;
        }

        // ── 투표자 목록 ───────────────────────────────────────────────────────
        private void DrawVoterList(Rect outerRect)
        {
            Widgets.DrawBoxSolid(outerRect, new Color(0.08f, 0.08f, 0.1f));
            Widgets.DrawBox(outerRect);

            var voters = _vote.eligibleVoters;
            float contentHeight = voters.Count * RowHeight + 4f;

            var viewRect = new Rect(0f, 0f, outerRect.width - 16f, contentHeight);
            Widgets.BeginScrollView(outerRect, ref _scrollPos, viewRect);

            float y = 4f;
            foreach (var pawn in voters)
            {
                DrawVoterRow(new Rect(4f, y, viewRect.width - 4f, RowHeight - 2f), pawn);
                y += RowHeight;
            }

            Widgets.EndScrollView();
        }

        private void DrawVoterRow(Rect rect, Pawn pawn)
        {
            // 배경 강조 (마우스 오버)
            if (Mouse.IsOver(rect))
                Widgets.DrawHighlight(rect);

            // 투표 상태 아이콘
            PawnVoteCast cast = null;
            foreach (var c in _vote.castedVotes)
                if (c.voter == pawn) { cast = c; break; }

            Color stateColor;
            string stateLabel;

            if (cast != null)
            {
                stateColor = cast.inFavor ? ColorFor : ColorAgainst;
                stateLabel = cast.inFavor
                    ? "DemMod_VoteFor".Translate()
                    : "DemMod_VoteAgainst".Translate();
            }
            else
            {
                stateColor = ColorPending;
                stateLabel = "DemMod_VotePending".Translate();
            }

            // 상태 표시 박스
            var statusRect = new Rect(rect.x, rect.y + 3f, 70f, RowHeight - 6f);
            Widgets.DrawBoxSolid(statusRect, stateColor);
            Text.Font   = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color   = Color.white;
            Widgets.Label(statusRect, stateLabel);

            // 폰 이름
            Text.Font   = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(rect.x + 76f, rect.y, 180f, rect.height), pawn.LabelShort);

            // 가중치
            if (cast != null)
            {
                Text.Font   = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleRight;
                GUI.color   = Color.gray;
                Widgets.Label(new Rect(rect.x + 260f, rect.y, rect.width - 260f, rect.height),
                    "DemMod_Weight".Translate(cast.weight.ToString("F2")));
            }

            GUI.color   = Color.white;
            Text.Anchor = TextAnchor.UpperLeft;

            // 폰 클릭 시 정보창 열기
            if (Widgets.ButtonInvisible(rect))
                Find.WindowStack.Add(new Dialog_InfoCard(pawn));
        }

        // ── 결과 화면 ─────────────────────────────────────────────────────────
        private void DrawResultScreen(Rect inRect, float y)
        {
            Text.Font   = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleCenter;

            bool passed = _vote.resultInFavor;
            GUI.color   = passed ? ColorFor : ColorAgainst;

            Widgets.Label(new Rect(inRect.x, y + 20f, inRect.width, 50f),
                passed ? "DemMod_ResultPassedBig".Translate() : "DemMod_ResultRejectedBig".Translate());

            GUI.color   = Color.white;
            Text.Font   = GameFont.Small;

            Widgets.Label(new Rect(inRect.x + Padding, y + 80f, inRect.width - Padding * 2, 25f),
                "DemMod_FinalTally".Translate(
                    _vote.VotesFor,
                    _vote.VotesAgainst,
                    _vote.castedVotes.Count,
                    _vote.eligibleVoters.Count));

            Text.Anchor = TextAnchor.UpperLeft;

            // 닫기 버튼
            if (Widgets.ButtonText(new Rect(inRect.center.x - 80f, inRect.yMax - 50f, 160f, 35f),
                "DemMod_Close".Translate()))
            {
                Close();
            }
        }

        // ── 하단 버튼 ─────────────────────────────────────────────────────────
        private void DrawFooter(Rect rect)
        {
            // 강제 마감 버튼 (Prefs.DevMode 전용)
            if (Prefs.DevMode)
            {
                if (Widgets.ButtonText(new Rect(rect.x, rect.y + 8f, 150f, 32f), "[Dev] Force End"))
                {
                    var mgr = _vote.voteTable != null ? VoteManager.GetFor(_vote.voteTable.Map) : null;
                    mgr?.FinalizeVote(_vote);
                }
            }

            // 닫기 (투표 진행 중에도 닫을 수 있음)
            if (Widgets.ButtonText(new Rect(rect.xMax - 120f, rect.y + 8f, 120f, 32f),
                "DemMod_MinimizeWindow".Translate()))
            {
                Close();
            }
        }

        // ── 창 타이틀 ─────────────────────────────────────────────────────────
        protected override void SetInitialSizeAndPosition()
        {
            base.SetInitialSizeAndPosition();
            // 화면 오른쪽 상단에 기본 배치
            windowRect = new Rect(
                UI.screenWidth - InitialSize.x - 20f,
                60f,
                InitialSize.x,
                InitialSize.y);
        }
    }
}

using UnityEngine;
using Verse;
using RimWorld;

namespace DemocracyMod
{
    /// <summary>
    /// 완료된 투표 기록을 보여주는 창.
    /// </summary>
    public class VoteHistoryWindow : Window
    {
        private const float Padding    = 14f;
        private const float RowHeight  = 58f;

        private static readonly Color ColorPassed   = new Color(0.25f, 0.72f, 0.35f, 0.85f);
        private static readonly Color ColorRejected = new Color(0.82f, 0.25f, 0.25f, 0.85f);
        private static readonly Color ColorBg       = new Color(0.10f, 0.10f, 0.12f, 0.97f);
        private static readonly Color ColorRowEven  = new Color(0.13f, 0.13f, 0.16f, 1f);
        private static readonly Color ColorRowOdd   = new Color(0.10f, 0.10f, 0.12f, 1f);

        private readonly VoteManager _mgr;
        private Vector2 _scrollPos;

        public override Vector2 InitialSize => new Vector2(560f, 500f);

        public VoteHistoryWindow(VoteManager mgr)
        {
            _mgr                    = mgr;
            doCloseButton           = false;
            doCloseX                = true;
            draggable               = true;
            resizeable              = true;
            preventCameraMotion     = false;
            layer                   = WindowLayer.GameUI;
        }

        public override void DoWindowContents(Rect inRect)
        {
            Widgets.DrawBoxSolid(inRect, ColorBg);

            float y = inRect.y + Padding;

            // ── 제목 ──────────────────────────────────────────────────────────
            Text.Font   = GameFont.Medium;
            Text.Anchor = TextAnchor.UpperLeft;
            Widgets.Label(new Rect(inRect.x + Padding, y, inRect.width - Padding * 2, 30f),
                "DemMod_HistoryTitle".Translate());
            y += 36f;
            Text.Font = GameFont.Small;

            var completed = _mgr.completedVotes;

            if (completed.Count == 0)
            {
                Text.Anchor = TextAnchor.MiddleCenter;
                Widgets.Label(new Rect(inRect.x, y, inRect.width, 60f),
                    "DemMod_HistoryEmpty".Translate());
                Text.Anchor = TextAnchor.UpperLeft;
                DrawCloseButton(inRect);
                return;
            }

            // ── 스크롤 목록 ───────────────────────────────────────────────────
            float listH      = inRect.yMax - y - 50f;
            var   outerRect  = new Rect(inRect.x + Padding, y, inRect.width - Padding * 2, listH);
            var   viewRect   = new Rect(0f, 0f, outerRect.width - 16f, completed.Count * RowHeight);

            Widgets.BeginScrollView(outerRect, ref _scrollPos, viewRect);

            // 최신순으로 표시
            for (int i = completed.Count - 1; i >= 0; i--)
            {
                int   displayIdx = completed.Count - 1 - i;
                var   vote       = completed[i];
                var   rowRect    = new Rect(0f, displayIdx * RowHeight, viewRect.width, RowHeight - 2f);

                Widgets.DrawBoxSolid(rowRect, displayIdx % 2 == 0 ? ColorRowEven : ColorRowOdd);

                DrawHistoryRow(rowRect, vote);
            }

            Widgets.EndScrollView();

            DrawCloseButton(inRect);
        }

        private void DrawHistoryRow(Rect rect, ActiveVote vote)
        {
            float x = rect.x + 6f;

            // ── 결과 배지 ────────────────────────────────────────────────────
            var badgeRect = new Rect(x, rect.y + 8f, 60f, 22f);
            Widgets.DrawBoxSolid(badgeRect, vote.resultInFavor ? ColorPassed : ColorRejected);
            Text.Font   = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color   = Color.white;
            Widgets.Label(badgeRect,
                vote.resultInFavor ? "DemMod_ResultPassed".Translate() : "DemMod_ResultRejected".Translate());

            // ── 안건 제목 ────────────────────────────────────────────────────
            Text.Font   = GameFont.Small;
            Text.Anchor = TextAnchor.UpperLeft;
            Widgets.Label(new Rect(x + 68f, rect.y + 6f, rect.width - 68f - 100f, 22f),
                vote.topicLabel);

            // ── 날짜 ─────────────────────────────────────────────────────────
            Text.Font   = GameFont.Tiny;
            Text.Anchor = TextAnchor.UpperRight;
            GUI.color   = Color.gray;
            string dateStr = GenDate.DateFullStringAt(
                vote.startTick + vote.durationTicks,
                Find.WorldGrid.LongLatOf(Find.CurrentMap.Tile));
            Widgets.Label(new Rect(rect.x, rect.y + 6f, rect.width - 4f, 18f), dateStr);

            // ── 투표 수 ──────────────────────────────────────────────────────
            GUI.color   = Color.white;
            Text.Anchor = TextAnchor.LowerLeft;
            Widgets.Label(new Rect(x + 68f, rect.y + 30f, rect.width - 68f, 18f),
                "DemMod_HistoryTally".Translate(
                    vote.VotesFor, vote.VotesAgainst,
                    vote.castedVotes.Count, vote.eligibleVoters.Count));

            Text.Anchor = TextAnchor.UpperLeft;
            GUI.color   = Color.white;
        }

        private void DrawCloseButton(Rect inRect)
        {
            if (Widgets.ButtonText(
                    new Rect(inRect.center.x - 60f, inRect.yMax - 40f, 120f, 32f),
                    "DemMod_Close".Translate()))
                Close();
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

using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace DemocracyMod
{
    [StaticConstructorOnStartup]
    public class Building_VoteTable : Building
    {
        private const int MinVotersRequired = 2;

        private VoteManager VoteMgr => VoteManager.GetFor(Map);

        // VoteManager의 activeVotes를 직접 체크 — 백업 필드 없음
        public ActiveVote CurrentVote => VoteMgr?.GetActiveVoteForTable(this);
        public bool IsVoteInProgress => CurrentVote != null;

        public override void SpawnSetup(Map map, bool respawningAfterLoad)
        {
            base.SpawnSetup(map, respawningAfterLoad);
        }

        // ── 투표 시작 ─────────────────────────────────────────────────────────
        public bool TryStartVote(
            VoteTopicType topicType,
            string label,
            string description,
            int durationTicks = 2500 * 4,
            Pawn targetPawn = null,
            Thing targetThing = null,
            string policyId = "")
        {
            if (IsVoteInProgress)
            {
                Messages.Message("DemMod_VoteAlreadyActive".Translate(), this, MessageTypeDefOf.RejectInput);
                return false;
            }

            var eligible = GetEligibleVoters();
            if (eligible.Count < MinVotersRequired)
            {
                Messages.Message(
                    "DemMod_NotEnoughVoters".Translate(MinVotersRequired),
                    this,
                    MessageTypeDefOf.RejectInput);
                return false;
            }

            VoteMgr.StartVote(topicType, label, description, eligible, this, targetPawn, targetThing, durationTicks, policyId);

            if (CurrentVote != null)
                Find.WindowStack.Add(new VoteWindow(CurrentVote));
            return true;
        }

        // ── 투표 가능한 폰 목록 ───────────────────────────────────────────────
        public List<Pawn> GetEligibleVoters()
        {
            var result = new List<Pawn>();
            foreach (var pawn in Map.mapPawns.FreeColonistsSpawned)
            {
                if (pawn.Downed || pawn.Dead || pawn.InMentalState) continue;
                result.Add(pawn);
            }
            return result;
        }

        // ── 우클릭 메뉴 ───────────────────────────────────────────────────────
        public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn selPawn)
        {
            foreach (var opt in base.GetFloatMenuOptions(selPawn))
                yield return opt;

            if (IsVoteInProgress)
            {
                yield return new FloatMenuOption("DemMod_ViewVote".Translate(), () =>
                {
                    var v = CurrentVote;
                    if (v != null) Find.WindowStack.Add(new VoteWindow(v));
                });
                yield break;
            }

            yield return new FloatMenuOption("DemMod_StartGeneralVote".Translate(), () =>
            {
                Find.WindowStack.Add(new Dialog_StartVote(this));
            });
        }

        // ── Gizmo ─────────────────────────────────────────────────────────────
        public override IEnumerable<Gizmo> GetGizmos()
        {
            foreach (var g in base.GetGizmos())
                yield return g;

            if (IsVoteInProgress)
            {
                yield return new Command_Action
                {
                    defaultLabel = "DemMod_ViewVoteGizmo".Translate(),
                    defaultDesc  = "DemMod_ViewVoteGizmoDesc".Translate(),
                    icon         = ContentFinder<Texture2D>.Get("Things/Building/DemMod/VoteBox", false)
                                   ?? BaseContent.WhiteTex,
                    action       = () =>
                    {
                        var v = CurrentVote;
                        if (v != null) Find.WindowStack.Add(new VoteWindow(v));
                    }
                };
            }
            else
            {
                yield return new Command_Action
                {
                    defaultLabel = "DemMod_StartVoteGizmo".Translate(),
                    defaultDesc  = "DemMod_StartVoteGizmoDesc".Translate(),
                    icon         = ContentFinder<Texture2D>.Get("Things/Building/DemMod/VoteBox", false)
                                   ?? BaseContent.WhiteTex,
                    action       = () => Find.WindowStack.Add(new Dialog_StartVote(this))
                };

                // 히스토리 버튼 (완료된 투표가 있을 때만)
                if (VoteMgr != null && VoteMgr.completedVotes.Count > 0)
                {
                    yield return new Command_Action
                    {
                        defaultLabel = "DemMod_HistoryGizmo".Translate(),
                        defaultDesc  = "DemMod_HistoryGizmoDesc".Translate(VoteMgr.completedVotes.Count),
                        icon         = ContentFinder<Texture2D>.Get("UI/Commands/VoteIcon", false)
                                       ?? BaseContent.WhiteTex,
                        action       = () => Find.WindowStack.Add(new VoteHistoryWindow(VoteMgr))
                    };
                }
            }
        }

        // ── 인스펙터 ──────────────────────────────────────────────────────────
        public override string GetInspectString()
        {
            var sb = new StringBuilder();
            string baseStr = base.GetInspectString();
            if (!baseStr.NullOrEmpty())
                sb.AppendLine(baseStr);

            var vote = CurrentVote;
            if (vote != null)
            {
                sb.AppendLine("DemMod_InspectVoteActive".Translate(vote.topicLabel));
                sb.AppendLine("DemMod_InspectVoteProgress".Translate(
                    vote.castedVotes.Count, vote.eligibleVoters.Count));
                sb.Append("DemMod_InspectVoteScore".Translate(
                    vote.VotesFor, vote.VotesAgainst));
            }
            else
            {
                sb.Append("DemMod_InspectIdle".Translate(GetEligibleVoters().Count));
            }

            return sb.ToString().TrimEnd();
        }

        // ExposeData: _isVoteInProgress 저장 불필요 — 런타임에 VoteManager로 판단
        public override void ExposeData()
        {
            base.ExposeData();
        }
    }

    // ── 투표 시작 다이얼로그 (사전 정의 안건 + 시간 슬라이더) ─────────────────
    public class Dialog_StartVote : Window
    {
        // ── 사전 정의 안건 목록 ───────────────────────────────────────────────
        private static readonly VoteProposal[] Proposals = new[]
        {
            // ── 식민지 정책 ─────────────────────────────────────────────────────
            new VoteProposal { LabelKey="DemMod_Prop_Holiday",        DescKey="DemMod_Prop_HolidayDesc",        TopicType=VoteTopicType.ColonyPolicy,        PolicyId="Holiday",        RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_Loan",           DescKey="DemMod_Prop_LoanDesc",           TopicType=VoteTopicType.ColonyPolicy,        PolicyId="Loan",           RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_NutriPaste",     DescKey="DemMod_Prop_NutriPasteDesc",     TopicType=VoteTopicType.ColonyPolicy,        PolicyId="NutriPaste",     RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_EmergencyLabor", DescKey="DemMod_Prop_EmergencyLaborDesc", TopicType=VoteTopicType.ColonyPolicy,        PolicyId="EmergencyLabor", RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_CleaningDay",    DescKey="DemMod_Prop_CleaningDayDesc",    TopicType=VoteTopicType.ColonyPolicy,        PolicyId="CleaningDay",    RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_TaintedClothes", DescKey="DemMod_Prop_TaintedClothesDesc", TopicType=VoteTopicType.ColonyPolicy,        PolicyId="TaintedClothes", RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_NightSnack",     DescKey="DemMod_Prop_NightSnackDesc",     TopicType=VoteTopicType.ColonyPolicy,        PolicyId="NightSnack",     RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_TopSettler",     DescKey="DemMod_Prop_TopSettlerDesc",     TopicType=VoteTopicType.ColonyPolicy,        PolicyId="TopSettler",     RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_DrugParty",      DescKey="DemMod_Prop_DrugPartyDesc",      TopicType=VoteTopicType.ColonyPolicy,        PolicyId="DrugParty",      RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_Scapegoat",      DescKey="DemMod_Prop_ScapegoatDesc",      TopicType=VoteTopicType.ColonyPolicy,        PolicyId="Scapegoat",      RequiresPrisoner=false, MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_Gladiator",      DescKey="DemMod_Prop_GladiatorDesc",      TopicType=VoteTopicType.ColonyPolicy,        PolicyId="Gladiator",      RequiresPrisoner=false, MinPrisoners=2 },
            // ── 죄수 관련 ──────────────────────────────────────────────────────
            new VoteProposal { LabelKey="DemMod_Prop_Execute",        DescKey="DemMod_Prop_ExecuteDesc",        TopicType=VoteTopicType.PrisonerExecution,   PolicyId="",               RequiresPrisoner=true,  MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_Release",        DescKey="DemMod_Prop_ReleaseDesc",        TopicType=VoteTopicType.PrisonerRelease,     PolicyId="",               RequiresPrisoner=true,  MinPrisoners=0 },
            new VoteProposal { LabelKey="DemMod_Prop_Recruit",        DescKey="DemMod_Prop_RecruitDesc",        TopicType=VoteTopicType.PrisonerRecruitment, PolicyId="",               RequiresPrisoner=true,  MinPrisoners=0 },
        };

        private readonly Building_VoteTable _table;
        private int     _selectedIdx    = 0;
        private int     _durationHours  = 4;
        private Pawn    _selectedPrisoner;
        private Vector2 _scrollPos;

        private const float RowH = 52f;

        public override Vector2 InitialSize => new Vector2(520f, 490f);

        public Dialog_StartVote(Building_VoteTable table)
        {
            _table                  = table;
            doCloseButton           = false;
            doCloseX                = true;
            forcePause              = true;
            absorbInputAroundWindow = true;

            var prisoners = table.Map.mapPawns.PrisonersOfColonySpawned;
            _selectedPrisoner = prisoners.Count > 0 ? prisoners[0] : null;
        }

        public override void DoWindowContents(Rect inRect)
        {
            float y = inRect.y + 2f;

            // ── 제목 ──────────────────────────────────────────────────────────
            Text.Font = GameFont.Medium;
            Widgets.Label(new Rect(inRect.x, y, inRect.width, 30f), "DemMod_StartVoteTitle".Translate());
            y += 34f;
            Text.Font = GameFont.Small;

            // ── 안건 목록 (스크롤) ────────────────────────────────────────────
            float listH   = RowH * Proposals.Length;
            var outerRect = new Rect(inRect.x, y, inRect.width, 260f);
            var viewRect  = new Rect(0f, 0f, inRect.width - 16f, listH);

            var prisoners = _table.Map.mapPawns.PrisonersOfColonySpawned;

            Widgets.BeginScrollView(outerRect, ref _scrollPos, viewRect);
            for (int i = 0; i < Proposals.Length; i++)
            {
                var   prop       = Proposals[i];
                bool  available  = (!prop.RequiresPrisoner || prisoners.Count > 0)
                               && (prop.MinPrisoners == 0 || prisoners.Count >= prop.MinPrisoners);
                var   rowRect    = new Rect(0f, i * RowH, viewRect.width, RowH - 2f);

                // 배경
                if (i == _selectedIdx)
                    Widgets.DrawBoxSolid(rowRect, new Color(0.22f, 0.42f, 0.65f, 0.45f));
                else if (Mouse.IsOver(rowRect) && available)
                    Widgets.DrawHighlight(rowRect);

                GUI.color = available ? Color.white : new Color(0.5f, 0.5f, 0.5f, 0.7f);

                // 안건명
                Text.Anchor = TextAnchor.UpperLeft;
                Text.Font   = GameFont.Small;
                Widgets.Label(new Rect(rowRect.x + 8f, rowRect.y + 5f, rowRect.width - 12f, 22f),
                    prop.LabelKey.Translate());

                // 설명
                Text.Font = GameFont.Tiny;
                GUI.color = available ? Color.gray : new Color(0.45f, 0.45f, 0.45f, 0.6f);
                Widgets.Label(new Rect(rowRect.x + 8f, rowRect.y + 26f, rowRect.width - 12f, 18f),
                    prop.DescKey.Translate());

                GUI.color   = Color.white;
                Text.Font   = GameFont.Small;
                Text.Anchor = TextAnchor.UpperLeft;

                Widgets.DrawLineHorizontal(rowRect.x, rowRect.yMax, rowRect.width);

                if (available && Widgets.ButtonInvisible(rowRect))
                    _selectedIdx = i;
            }
            Widgets.EndScrollView();
            y += 264f;

            // ── 죄수 선택 (죄수 관련 안건일 때만) ────────────────────────────
            var sel = Proposals[_selectedIdx];
            if (sel.RequiresPrisoner)
            {
                Widgets.DrawBoxSolid(new Rect(inRect.x, y, inRect.width, 34f),
                    new Color(0.12f, 0.12f, 0.12f, 0.6f));
                Text.Anchor = TextAnchor.MiddleLeft;
                Widgets.Label(new Rect(inRect.x + 8f, y, 110f, 34f),
                    "DemMod_SelectPrisoner".Translate());

                string priLabel = _selectedPrisoner?.LabelShort
                                  ?? "DemMod_NoPrisoner".Translate();
                if (Widgets.ButtonText(new Rect(inRect.x + 118f, y + 4f, 180f, 26f), priLabel)
                    && prisoners.Count > 0)
                {
                    var opts = new List<FloatMenuOption>();
                    foreach (var p in prisoners)
                    {
                        var cap = p;
                        opts.Add(new FloatMenuOption(p.LabelShort, () => _selectedPrisoner = cap));
                    }
                    Find.WindowStack.Add(new FloatMenu(opts));
                }
                Text.Anchor = TextAnchor.UpperLeft;
                y += 38f;
            }

            // ── 투표 시간 슬라이더 ────────────────────────────────────────────
            y += 6f;
            Widgets.DrawBoxSolid(new Rect(inRect.x, y, inRect.width, 58f),
                new Color(0.12f, 0.12f, 0.12f, 0.6f));

            Text.Anchor = TextAnchor.MiddleLeft;
            Widgets.Label(new Rect(inRect.x + 8f, y + 2f, inRect.width, 22f),
                "DemMod_VoteDuration".Translate(_durationHours));
            Text.Anchor = TextAnchor.UpperLeft;

            float fh = _durationHours;
            fh = Widgets.HorizontalSlider(
                new Rect(inRect.x + 8f, y + 28f, inRect.width - 16f, 22f),
                fh, 1f, 24f, true, roundTo: 1f);
            _durationHours = Mathf.RoundToInt(fh);
            y += 64f;

            // ── 하단 버튼 ─────────────────────────────────────────────────────
            y += 8f;
            bool canStart = (!sel.RequiresPrisoner || _selectedPrisoner != null)
                        && (sel.MinPrisoners == 0 || prisoners.Count >= sel.MinPrisoners);

            if (!canStart) GUI.color = Color.gray;
            if (Widgets.ButtonText(
                    new Rect(inRect.x + inRect.width / 2f - 95f, y, 180f, 34f),
                    "DemMod_ConfirmStartVote".Translate()) && canStart)
            {
                int ticks = _durationHours * 2500;
                _table.TryStartVote(sel.TopicType,
                    sel.LabelKey.Translate(),
                    sel.DescKey.Translate(),
                    ticks,
                    sel.RequiresPrisoner ? _selectedPrisoner : null,
                    policyId: sel.PolicyId);
                Close();
            }
            GUI.color = Color.white;

            if (Widgets.ButtonText(
                    new Rect(inRect.x + inRect.width / 2f + 90f, y, 70f, 34f),
                    "DemMod_Close".Translate()))
                Close();
        }
    }
}

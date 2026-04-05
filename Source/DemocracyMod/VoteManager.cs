using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace DemocracyMod
{
    public class VoteManager : MapComponent
    {
        private const int CheckInterval = 60;

        public List<ActiveVote> activeVotes    = new List<ActiveVote>();
        public List<ActiveVote> completedVotes = new List<ActiveVote>();

        // 시간 제한 정책 플래그: policyId -> 만료 틱
        public Dictionary<string, int> policyEndTicks = new Dictionary<string, int>();

        // 대출 채무 목록
        public List<LoanDebt> pendingLoanDebts = new List<LoanDebt>();

        // 휴일 일정표 복원
        public List<ScheduleRestoreJob> pendingRestores = new List<ScheduleRestoreJob>();

        // 대청소의 날 작업 우선순위 복원
        public List<WorkPriorityRestoreJob> pendingWorkRestores = new List<WorkPriorityRestoreJob>();

        // 검투사 대회
        public GladiatorFight currentGladiatorFight;

        // 희생양 추방 사고 억제 플래그 (일시적)
        public bool suppressBanishThought;
        private int _suppressBanishUntilTick;

        private int _tickCounter;

        public VoteManager(Map map) : base(map) { }

        public static VoteManager GetFor(Map map) => map?.GetComponent<VoteManager>();

        public bool HasActiveVote => activeVotes.Count > 0;

        public bool IsPolicyActive(string policyId)
            => policyEndTicks.TryGetValue(policyId, out int end) && Find.TickManager.TicksGame < end;

        private void SetPolicy(string policyId, int durationTicks)
            => policyEndTicks[policyId] = Find.TickManager.TicksGame + durationTicks;

        public ActiveVote GetActiveVoteForTable(Building_VoteTable table)
        {
            foreach (var v in activeVotes)
                if (v.voteTable == table) return v;
            return null;
        }

        // ── 투표 시작 ─────────────────────────────────────────────────────────
        public ActiveVote StartVote(
            VoteTopicType topicType,
            string label,
            string description,
            List<Pawn> eligibleVoters,
            Building_VoteTable table,
            Pawn targetPawn   = null,
            Thing targetThing = null,
            int durationTicks = 2500,
            string policyId   = "")
        {
            var vote = new ActiveVote
            {
                voteId           = Guid.NewGuid().ToString("N"),
                topicType        = topicType,
                topicLabel       = label,
                topicDescription = description,
                startTick        = Find.TickManager.TicksGame,
                durationTicks    = durationTicks,
                targetPawn       = targetPawn,
                targetThing      = targetThing,
                voteTable        = table,
                policyId         = policyId ?? "",
                eligibleVoters   = eligibleVoters ?? new List<Pawn>()
            };

            activeVotes.Add(vote);

            foreach (var pawn in vote.eligibleVoters)
            {
                if (VoteDefOf.DemMod_CastVote == null) continue;
                if (pawn.DestroyedOrNull() || !pawn.Spawned) continue;
                var voteJob = JobMaker.MakeJob(VoteDefOf.DemMod_CastVote, table);
                voteJob.expiryInterval = 5000;
                pawn.jobs?.StartJob(voteJob, JobCondition.InterruptForced,
                    cancelBusyStances: false, resumeCurJobAfterwards: false);
            }

            Messages.Message("DemMod_VoteStarted".Translate(label), table, MessageTypeDefOf.NeutralEvent);
            return vote;
        }

        public void RecordVote(ActiveVote vote, Pawn voter, bool inFavor, float weight)
        {
            if (vote == null || vote.HasVoted(voter) || vote.isFinished) return;
            vote.castedVotes.Add(new PawnVoteCast(voter, inFavor, weight));
        }

        // ── 틱 업데이트 ───────────────────────────────────────────────────────
        public override void MapComponentTick()
        {
            _tickCounter++;
            if (_tickCounter < CheckInterval) return;
            _tickCounter = 0;

            int now = Find.TickManager.TicksGame;

            // 투표 진행
            for (int i = activeVotes.Count - 1; i >= 0; i--)
            {
                var vote = activeVotes[i];
                if (vote.IsExpired || AllEligibleVoted(vote)) { FinalizeVote(vote); continue; }
                ReassignMissingVoteJobs(vote);
            }

            // 휴일 일정표 복원
            for (int i = pendingRestores.Count - 1; i >= 0; i--)
            {
                var job = pendingRestores[i];
                if (now >= job.restoreTick) { RestoreSchedule(job); pendingRestores.RemoveAt(i); }
            }

            // 대청소 작업 우선순위 복원
            for (int i = pendingWorkRestores.Count - 1; i >= 0; i--)
            {
                var job = pendingWorkRestores[i];
                if (now >= job.restoreTick) { RestoreWorkPriority(job); pendingWorkRestores.RemoveAt(i); }
            }

            // 대출 채무 만기 처리
            for (int i = pendingLoanDebts.Count - 1; i >= 0; i--)
            {
                var debt = pendingLoanDebts[i];
                if (now >= debt.dueTick) { CollectLoanDebt(debt); pendingLoanDebts.RemoveAt(i); }
            }

            // 정책 만료 후처리
            var expired = policyEndTicks.Where(kv => now >= kv.Value).Select(kv => kv.Key).ToList();
            foreach (var pid in expired)
            {
                ApplyPolicyExpiry(pid);
                policyEndTicks.Remove(pid);
            }

            // 희생양 추방 사고 억제 해제
            if (suppressBanishThought && now >= _suppressBanishUntilTick)
                suppressBanishThought = false;

            // 검투사 대회 결과 감시
            if (currentGladiatorFight != null && !currentGladiatorFight.resolved)
                CheckGladiatorFightOutcome();
        }

        private void ReassignMissingVoteJobs(ActiveVote vote)
        {
            if (VoteDefOf.DemMod_CastVote == null) return;
            foreach (var pawn in vote.eligibleVoters)
            {
                if (pawn.DestroyedOrNull() || !pawn.Spawned) continue;
                if (vote.HasVoted(pawn)) continue;
                if (pawn.CurJob?.def == VoteDefOf.DemMod_CastVote) continue;
                var voteJob = JobMaker.MakeJob(VoteDefOf.DemMod_CastVote, vote.voteTable);
                voteJob.expiryInterval = 2500;
                pawn.jobs?.StartJob(voteJob, JobCondition.InterruptForced,
                    cancelBusyStances: false, resumeCurJobAfterwards: false);
            }
        }

        private static bool AllEligibleVoted(ActiveVote vote)
        {
            if (vote.eligibleVoters.Count == 0) return false;
            foreach (var pawn in vote.eligibleVoters)
                if (!pawn.DestroyedOrNull() && pawn.Spawned && !vote.HasVoted(pawn)) return false;
            return true;
        }

        // ── 투표 마무리 ───────────────────────────────────────────────────────
        public void FinalizeVote(ActiveVote vote)
        {
            if (vote.isFinished) return;
            vote.isFinished    = true;
            vote.resultInFavor = vote.VotesFor > vote.VotesAgainst;
            activeVotes.Remove(vote);
            completedVotes.Add(vote);
            ApplyVoteResult(vote);

            if (Find.WindowStack.IsOpen<VoteWindow>())
            {
                var win = Find.WindowStack.WindowOfType<VoteWindow>();
                if (win?.CurrentVote == vote) win.Notify_VoteFinished();
            }

            // 결과 팝업창 표시
            Find.WindowStack.Add(new VoteResultWindow(vote));
        }

        private void ApplyVoteResult(ActiveVote vote)
        {
            string resultStr = vote.resultInFavor
                ? "DemMod_ResultPassed".Translate()
                : "DemMod_ResultRejected".Translate();

            Messages.Message("DemMod_VoteResult".Translate(
                vote.topicLabel, resultStr, vote.VotesFor, vote.VotesAgainst),
                MessageTypeDefOf.NeutralEvent);

            if (!vote.resultInFavor) return;

            switch (vote.topicType)
            {
                case VoteTopicType.PrisonerExecution:   ExecutePrisoner(vote.targetPawn);  break;
                case VoteTopicType.PrisonerRelease:     ReleasePrisoner(vote.targetPawn);  break;
                case VoteTopicType.PrisonerRecruitment: RecruitPrisoner(vote.targetPawn);  break;
                case VoteTopicType.ColonyPolicy:        ApplyColonyPolicy(vote);           break;
            }
        }

        // ── 죄수 처리 ─────────────────────────────────────────────────────────
        private void ExecutePrisoner(Pawn prisoner)
        {
            if (prisoner == null || prisoner.DestroyedOrNull() || !prisoner.IsPrisoner) return;
            Pawn executioner = null; int bestMelee = -1;
            foreach (var p in map.mapPawns.FreeColonistsSpawned)
            {
                if (p.skills == null) continue;
                int lvl = p.skills.GetSkill(SkillDefOf.Melee)?.Level ?? 0;
                if (lvl > bestMelee) { bestMelee = lvl; executioner = p; }
            }
            if (executioner == null)
            {
                Messages.Message("DemMod_ExecutionNoExecutioner".Translate(prisoner.LabelShort),
                    prisoner, MessageTypeDefOf.RejectInput);
                return;
            }
            ExecutionUtility.DoExecutionByCut(executioner, prisoner);
            Messages.Message("DemMod_ExecutionCarriedOut".Translate(prisoner.LabelShort),
                prisoner, MessageTypeDefOf.NegativeEvent);
        }

        private void ReleasePrisoner(Pawn prisoner)
        {
            if (prisoner == null || prisoner.DestroyedOrNull() || !prisoner.IsPrisoner) return;
            prisoner.guest.SetGuestStatus(null);
            prisoner.SetFaction(null);
            if (prisoner.Spawned)
            {
                var exitJob = JobMaker.MakeJob(JobDefOf.Goto, CellFinder.RandomEdgeCell(Rot4.Random, map));
                exitJob.locomotionUrgency = LocomotionUrgency.Walk;
                prisoner.jobs.StartJob(exitJob, JobCondition.InterruptForced);
            }
            Messages.Message("DemMod_PrisonerReleased".Translate(prisoner.LabelShort),
                prisoner, MessageTypeDefOf.NeutralEvent);
        }

        private void RecruitPrisoner(Pawn prisoner)
        {
            if (prisoner == null || prisoner.DestroyedOrNull() || !prisoner.IsPrisoner) return;
            prisoner.guest.SetGuestStatus(null);
            prisoner.SetFaction(Faction.OfPlayer);
            if (ModsConfig.IdeologyActive)
                prisoner.ideo?.SetIdeo(Faction.OfPlayer.ideos?.PrimaryIdeo);
            PawnComponentsUtility.AddAndRemoveDynamicComponents(prisoner, actAsIfSpawned: true);
            Messages.Message("DemMod_PrisonerRecruited".Translate(prisoner.LabelShort),
                prisoner, MessageTypeDefOf.PositiveEvent);
        }

        // ── 정책 적용 분기 ────────────────────────────────────────────────────
        private void ApplyColonyPolicy(ActiveVote vote)
        {
            Messages.Message("DemMod_PolicyApplied".Translate(vote.topicLabel), MessageTypeDefOf.PositiveEvent);
            switch (vote.policyId)
            {
                case "Holiday":        ApplyPolicy_Holiday();        break;
                case "Loan":           ApplyPolicy_Loan();           break;
                case "NutriPaste":     ApplyPolicy_NutriPaste();     break;
                case "EmergencyLabor": ApplyPolicy_EmergencyLabor(); break;
                case "CleaningDay":    ApplyPolicy_CleaningDay();    break;
                case "TaintedClothes": ApplyPolicy_TaintedClothes(); break;
                case "NightSnack":     ApplyPolicy_NightSnack();     break;
                case "TopSettler":     ApplyPolicy_TopSettler();     break;
                case "DrugParty":      ApplyPolicy_DrugParty();      break;
                case "Scapegoat":      ApplyPolicy_Scapegoat();      break;
                case "Gladiator":      ApplyPolicy_Gladiator();      break;
            }
        }

        // ── 정책 만료 후처리 ──────────────────────────────────────────────────
        private void ApplyPolicyExpiry(string policyId)
        {
            switch (policyId)
            {
                case "EmergencyLabor":
                    // 비상 노동력 헤디프 제거 + 극심한 피로 사고 부여
                    var exhDef = DefDatabase<ThoughtDef>.GetNamedSilentFail("DemMod_Policy_Exhaustion");
                    var rushDef = DefDatabase<HediffDef>.GetNamedSilentFail("DemMod_Hediff_RushWork");
                    foreach (var p in map.mapPawns.FreeColonistsSpawned.ToList())
                    {
                        if (rushDef != null) p.health.hediffSet.hediffs.RemoveAll(h => h.def == rushDef);
                        if (exhDef != null) p.needs?.mood?.thoughts?.memories?.TryGainMemory(exhDef);
                    }
                    break;
                case "DrugParty":
                    // 약물 파티 종료 — 숙취 사고 부여
                    var hangoverDef = DefDatabase<ThoughtDef>.GetNamedSilentFail("DemMod_Policy_DrugHangover");
                    if (hangoverDef != null)
                        foreach (var p in map.mapPawns.FreeColonistsSpawned.ToList())
                            p.needs?.mood?.thoughts?.memories?.TryGainMemory(hangoverDef);
                    break;
            }
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 1: 공식 휴일 (+12 기분, 오늘 Joy 일정, 1일 후 복원)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_Holiday()
        {
            var thoughtDef  = DefDatabase<ThoughtDef>.GetNamedSilentFail("DemMod_Policy_Holiday");
            int currentHour = GenLocalDate.HourOfDay(map);
            int restoreTick = Find.TickManager.TicksGame + 60000;

            foreach (var pawn in map.mapPawns.FreeColonistsSpawned.ToList())
            {
                if (thoughtDef != null)
                    pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(thoughtDef);
                if (pawn.timetable == null) continue;

                var restoreJob = new ScheduleRestoreJob { pawn = pawn, restoreTick = restoreTick };
                for (int h = 0; h < 24; h++)
                    restoreJob.assignmentDefNames.Add(pawn.timetable.GetAssignment(h).defName);
                pendingRestores.Add(restoreJob);

                for (int h = currentHour; h < 24; h++)
                    pawn.timetable.SetAssignment(h, TimeAssignmentDefOf.Joy);
            }
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 2: 미래 자원 담보 대출 (은 2000개 드랍, 15일 후 3000개 회수 or 습격)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_Loan()
        {
            const int dropAmount = 2000;
            const int debtAmount = 3000;
            const int durationTicks = 60000 * 15; // 15일

            // 드랍팟으로 은 200개 투하
            var silverDef = ThingDefOf.Silver;
            var silver    = ThingMaker.MakeThing(silverDef);
            silver.stackCount = dropAmount;

            IntVec3 dropCell = DropCellFinder.TradeDropSpot(map);
            DropPodUtility.DropThingsNear(dropCell, map, new List<Thing> { silver },
                openDelay: 110, canInstaDropDuringInit: false, leaveSlag: false, canRoofPunch: true);

            Messages.Message("DemMod_LoanDropped".Translate(dropAmount), MessageTypeDefOf.PositiveEvent);

            // 채무 등록
            pendingLoanDebts.Add(new LoanDebt
            {
                silverOwed = debtAmount,
                dueTick    = Find.TickManager.TicksGame + durationTicks
            });
        }

        private void CollectLoanDebt(LoanDebt debt)
        {
            int remaining = debt.silverOwed;
            var silverDef = ThingDefOf.Silver;

            // 맵에서 은 수거
            foreach (var thing in map.listerThings.ThingsOfDef(silverDef).ToList())
            {
                if (remaining <= 0) break;
                if (thing.IsForbidden(Faction.OfPlayer)) continue;

                int take = Math.Min(remaining, thing.stackCount);
                thing.stackCount -= take;
                remaining        -= take;
                if (thing.stackCount <= 0) thing.Destroy();
            }

            if (remaining <= 0)
            {
                Messages.Message("DemMod_LoanDue".Translate(debt.silverOwed), MessageTypeDefOf.PositiveEvent);
            }
            else
            {
                // 자원 부족 → 습격 발동
                Messages.Message("DemMod_LoanDefault".Translate(remaining), MessageTypeDefOf.ThreatBig);
                var raidDef = DefDatabase<IncidentDef>.GetNamedSilentFail("RaidEnemy");
                if (raidDef != null)
                {
                    var parms = StorytellerUtility.DefaultParmsNow(IncidentCategoryDefOf.ThreatBig, map);
                    parms.points = Math.Max(parms.points, 300f);
                    raidDef.Worker.TryExecute(parms);
                }
            }
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 3: 영양 페이스트 합법화 (5일, Harmony로 사고 억제)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_NutriPaste()
        {
            SetPolicy("NutriPaste", 60000 * 5);
            Messages.Message("DemMod_NutriPasteActive".Translate(), MessageTypeDefOf.NeutralEvent);
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 4: 비상 노동력 착취 (2일 속도 +30% 헤디프, 종료 후 피로)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_EmergencyLabor()
        {
            const int duration = 60000 * 2;
            var hediffDef = DefDatabase<HediffDef>.GetNamedSilentFail("DemMod_Hediff_RushWork");
            foreach (var pawn in map.mapPawns.FreeColonistsSpawned.ToList())
            {
                if (hediffDef != null && pawn.health.hediffSet.GetFirstHediffOfDef(hediffDef) == null)
                    pawn.health.AddHediff(hediffDef);
            }
            SetPolicy("EmergencyLabor", duration);
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 5: 대청소의 날 (1일 청소 우선순위 1 + 이동속도 헤디프, 복원)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_CleaningDay()
        {
            int restoreTick = Find.TickManager.TicksGame + 60000;
            var hediffDef   = DefDatabase<HediffDef>.GetNamedSilentFail("DemMod_Hediff_CleaningDay");
            var cleanDef    = DefDatabase<WorkTypeDef>.GetNamedSilentFail("Cleaning");

            foreach (var pawn in map.mapPawns.FreeColonistsSpawned.ToList())
            {
                // 이동속도 버프 헤디프
                if (hediffDef != null && pawn.health.hediffSet.GetFirstHediffOfDef(hediffDef) == null)
                    pawn.health.AddHediff(hediffDef);

                if (pawn.workSettings == null) continue;

                // 현재 작업 우선순위 저장
                var restoreJob = new WorkPriorityRestoreJob { pawn = pawn, restoreTick = restoreTick };
                foreach (var wt in DefDatabase<WorkTypeDef>.AllDefs)
                {
                    restoreJob.workTypeNames.Add(wt.defName);
                    restoreJob.priorities.Add(pawn.workSettings.GetPriority(wt));
                }
                pendingWorkRestores.Add(restoreJob);

                // 청소 최우선
                if (cleanDef != null && pawn.workSettings.WorkIsActive(cleanDef))
                    pawn.workSettings.SetPriority(cleanDef, 1);
            }
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 6: 해진 옷 착용 합법화 (5일, Harmony 억제 + 거래가 페널티 헤디프)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_TaintedClothes()
        {
            const int duration = 60000 * 5;
            var hediffDef = DefDatabase<HediffDef>.GetNamedSilentFail("DemMod_Hediff_TaintedFashion");
            foreach (var pawn in map.mapPawns.FreeColonistsSpawned.ToList())
                if (hediffDef != null && pawn.health.hediffSet.GetFirstHediffOfDef(hediffDef) == null)
                    pawn.health.AddHediff(hediffDef);

            SetPolicy("TaintedClothes", duration);
            Messages.Message("DemMod_TaintedActive".Translate(), MessageTypeDefOf.NeutralEvent);
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 7: 야식 권장 (+5 기분 7일, 작업속도 -10% 헤디프 7일)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_NightSnack()
        {
            var thoughtDef  = DefDatabase<ThoughtDef>.GetNamedSilentFail("DemMod_Policy_NightSnack");
            var hediffDef   = DefDatabase<HediffDef>.GetNamedSilentFail("DemMod_Hediff_NightSnackTired");
            foreach (var pawn in map.mapPawns.FreeColonistsSpawned.ToList())
            {
                if (thoughtDef != null)
                    pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(thoughtDef);
                if (hediffDef != null && pawn.health.hediffSet.GetFirstHediffOfDef(hediffDef) == null)
                    pawn.health.AddHediff(hediffDef);
            }
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 8: 이달의 우수 정착민 (랜덤 선정 방식, 헤디프 + 기분 + 질투)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_TopSettler()
        {
            var colonists = map.mapPawns.FreeColonistsSpawned.ToList();
            if (colonists.Count == 0) return;

            int method = Rand.RangeInclusive(0, 2);
            Pawn winner;
            string reasonKey;

            if (method == 0)
            {
                // 자산 최고
                winner    = colonists.MaxBy(p => p.MarketValue);
                reasonKey = "DemMod_TopSettler_ByWealth";
            }
            else if (method == 1)
            {
                // 스킬 총합 최고
                winner    = colonists.MaxBy(p => p.skills?.skills?.Sum(s => s.Level) ?? 0);
                reasonKey = "DemMod_TopSettler_BySkill";
            }
            else
            {
                // 완전 랜덤
                winner    = colonists.RandomElement();
                reasonKey = "DemMod_TopSettler_ByLuck";
            }

            var hediffDef   = DefDatabase<HediffDef>.GetNamedSilentFail("DemMod_Hediff_TopSettler");
            var winThought  = DefDatabase<ThoughtDef>.GetNamedSilentFail("DemMod_Policy_TopSettlerMood");
            var loseThought = DefDatabase<ThoughtDef>.GetNamedSilentFail("DemMod_Policy_Jealousy");

            if (hediffDef != null && winner.health.hediffSet.GetFirstHediffOfDef(hediffDef) == null)
                winner.health.AddHediff(hediffDef);
            if (winThought != null)
                winner.needs?.mood?.thoughts?.memories?.TryGainMemory(winThought);

            foreach (var pawn in colonists)
            {
                if (pawn == winner) continue;
                if (loseThought != null)
                    pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(loseThought);
            }

            Messages.Message("DemMod_TopSettlerAwarded".Translate(winner.LabelShort, reasonKey.Translate()),
                winner, MessageTypeDefOf.PositiveEvent);
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 9: 합법적 약물 파티 (1일 정신이상 억제, 종료 후 숙취)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_DrugParty()
        {
            SetPolicy("DrugParty", 60000); // 1일
            Messages.Message("DemMod_DrugPartyActive".Translate(), MessageTypeDefOf.PositiveEvent);
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 10: 희생양 추방 (사회관계 최저 폰 추방, 나머지 +5 기분)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_Scapegoat()
        {
            var colonists = map.mapPawns.FreeColonistsSpawned.ToList();
            if (colonists.Count < 2) return;

            // 사회관계 총합이 가장 낮은 폰 선정
            Pawn scapegoat = colonists.MinBy(p =>
            {
                int sum = 0;
                foreach (var other in colonists)
                    if (other != p) sum += p.relations.OpinionOf(other);
                return sum;
            });

            // 추방 사고 억제 (100틱)
            suppressBanishThought     = true;
            _suppressBanishUntilTick  = Find.TickManager.TicksGame + 100;

            // 추방: 진영 해제 후 맵 퇴장
            scapegoat.SetFaction(null);
            if (scapegoat.Spawned)
            {
                var exitJob = JobMaker.MakeJob(JobDefOf.Goto, CellFinder.RandomEdgeCell(Rot4.Random, map));
                exitJob.locomotionUrgency = LocomotionUrgency.Walk;
                scapegoat.jobs.StartJob(exitJob, JobCondition.InterruptForced);
            }

            Messages.Message("DemMod_ScapegoatBanished".Translate(scapegoat.LabelShort),
                MessageTypeDefOf.NeutralEvent);

            // 나머지에게 안도 사고 부여
            var reliefDef = DefDatabase<ThoughtDef>.GetNamedSilentFail("DemMod_Policy_Relief");
            foreach (var pawn in colonists)
            {
                if (pawn == scapegoat) continue;
                if (reliefDef != null)
                    pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(reliefDef);
            }
        }

        // ════════════════════════════════════════════════════════════════════════
        // 정책 11: 검투사 대회 (죄수 2명 자동 선정, 전투, 관람객 사고)
        // ════════════════════════════════════════════════════════════════════════
        private void ApplyPolicy_Gladiator()
        {
            var prisoners = map.mapPawns.PrisonersOfColonySpawned.ToList();
            if (prisoners.Count < 2) return;

            Pawn f1 = prisoners[Rand.RangeInclusive(0, prisoners.Count - 1)];
            Pawn f2;
            do { f2 = prisoners[Rand.RangeInclusive(0, prisoners.Count - 1)]; } while (f2 == f1);

            // 검투사 상태 설정: 죄수에서 해제, 진영 없음으로 서로 적대
            f1.guest.SetGuestStatus(null); f1.SetFaction(null);
            f2.guest.SetGuestStatus(null); f2.SetFaction(null);

            // 기본 무기 지급
            GiveWeapon(f1); GiveWeapon(f2);

            // 서로 공격 잡 부여
            if (f1.Spawned && f2.Spawned)
            {
                f1.jobs?.StartJob(JobMaker.MakeJob(JobDefOf.AttackMelee, f2), JobCondition.InterruptForced);
                f2.jobs?.StartJob(JobMaker.MakeJob(JobDefOf.AttackMelee, f1), JobCondition.InterruptForced);
            }

            // 대회 추적 등록
            currentGladiatorFight = new GladiatorFight { fighter1 = f1, fighter2 = f2 };

            Messages.Message("DemMod_GladiatorFightBegins".Translate(f1.LabelShort, f2.LabelShort),
                MessageTypeDefOf.NeutralEvent);

            // 관람객에게 즉시 혈전 사고 부여
            var bloodSportDef = DefDatabase<ThoughtDef>.GetNamedSilentFail("DemMod_Policy_BloodSport");
            if (bloodSportDef != null)
                foreach (var pawn in map.mapPawns.FreeColonistsSpawned.ToList())
                    pawn.needs?.mood?.thoughts?.memories?.TryGainMemory(bloodSportDef);
        }

        private void GiveWeapon(Pawn pawn)
        {
            if (!pawn.Spawned) return;
            // 무기 ThingDef 탐색 후 바닥에 스폰 (장착은 게임이 자동으로 처리)
            string[] candidates = { "MeleeWeapon_Knife", "MeleeWeapon_Club", "MeleeWeapon_Spear" };
            foreach (var defName in candidates)
            {
                var def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
                if (def == null) continue;
                var weapon = ThingMaker.MakeThing(def, GenStuff.DefaultStuffFor(def));
                GenSpawn.Spawn(weapon, pawn.Position, map);
                return;
            }
        }

        private void CheckGladiatorFightOutcome()
        {
            var fight = currentGladiatorFight;
            if (fight.fighter1.DestroyedOrNull() || fight.fighter2.DestroyedOrNull())
            {
                fight.resolved = true; return;
            }

            Pawn loser = null;
            Pawn winner = null;

            if (fight.fighter1.Dead || fight.fighter1.Downed)
            { loser = fight.fighter1; winner = fight.fighter2; }
            else if (fight.fighter2.Dead || fight.fighter2.Downed)
            { loser = fight.fighter2; winner = fight.fighter1; }

            if (winner == null) return; // 아직 진행 중

            fight.resolved = true;

            // 승자 석방
            if (winner.Spawned && !winner.Dead)
            {
                var exitJob = JobMaker.MakeJob(JobDefOf.Goto, CellFinder.RandomEdgeCell(Rot4.Random, map));
                exitJob.locomotionUrgency = LocomotionUrgency.Walk;
                winner.jobs.StartJob(exitJob, JobCondition.InterruptForced);
            }

            Messages.Message("DemMod_GladiatorWinner".Translate(winner.LabelShort),
                MessageTypeDefOf.PositiveEvent);
        }

        // ── 일정표 복원 ───────────────────────────────────────────────────────
        private void RestoreSchedule(ScheduleRestoreJob job)
        {
            if (job.pawn.DestroyedOrNull() || !job.pawn.Spawned || job.pawn.timetable == null) return;
            if (job.assignmentDefNames.Count != 24) return;
            for (int h = 0; h < 24; h++)
            {
                var def = DefDatabase<TimeAssignmentDef>.GetNamedSilentFail(job.assignmentDefNames[h]);
                if (def != null) job.pawn.timetable.SetAssignment(h, def);
            }
        }

        // ── 작업 우선순위 복원 ────────────────────────────────────────────────
        private void RestoreWorkPriority(WorkPriorityRestoreJob job)
        {
            if (job.pawn.DestroyedOrNull() || !job.pawn.Spawned || job.pawn.workSettings == null) return;

            // 헤디프 제거
            var hediffDef = DefDatabase<HediffDef>.GetNamedSilentFail("DemMod_Hediff_CleaningDay");
            if (hediffDef != null) job.pawn.health.hediffSet.hediffs.RemoveAll(h => h.def == hediffDef);

            for (int i = 0; i < job.workTypeNames.Count && i < job.priorities.Count; i++)
            {
                var wt = DefDatabase<WorkTypeDef>.GetNamedSilentFail(job.workTypeNames[i]);
                if (wt != null && job.pawn.workSettings.WorkIsActive(wt))
                    job.pawn.workSettings.SetPriority(wt, job.priorities[i]);
            }
        }

        // ── 세이브/로드 ───────────────────────────────────────────────────────
        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref activeVotes,         "activeVotes",         LookMode.Deep);
            Scribe_Collections.Look(ref completedVotes,      "completedVotes",      LookMode.Deep);
            Scribe_Collections.Look(ref pendingRestores,     "pendingRestores",     LookMode.Deep);
            Scribe_Collections.Look(ref pendingWorkRestores, "pendingWorkRestores", LookMode.Deep);
            Scribe_Collections.Look(ref pendingLoanDebts,    "pendingLoanDebts",    LookMode.Deep);
            Scribe_Collections.Look(ref policyEndTicks,      "policyEndTicks",      LookMode.Value, LookMode.Value);
            Scribe_Deep.Look(ref currentGladiatorFight,      "currentGladiatorFight");
            Scribe_Values.Look(ref suppressBanishThought,    "suppressBanishThought");
            Scribe_Values.Look(ref _suppressBanishUntilTick, "suppressBanishUntilTick");

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                activeVotes         ??= new List<ActiveVote>();
                completedVotes      ??= new List<ActiveVote>();
                pendingRestores     ??= new List<ScheduleRestoreJob>();
                pendingWorkRestores ??= new List<WorkPriorityRestoreJob>();
                pendingLoanDebts    ??= new List<LoanDebt>();
                policyEndTicks      ??= new Dictionary<string, int>();
            }
        }
    }
}

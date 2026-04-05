using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace DemocracyMod
{
    /// <summary>
    /// Harmony 패치 모음.
    /// 1) 죄수 폰 우클릭 메뉴에 '투표 상정' 옵션 추가
    /// 2) 폰 스폰 시 CompVoting 자동 부착 (XML 누락 대비 안전망)
    /// 3) 투표 진행 중 화면 상단 Alert 표시
    /// </summary>
    [StaticConstructorOnStartup]
    public static class HarmonyPatches
    {
        private static readonly Harmony Harm = new Harmony("rimworld.democracymod");

        static HarmonyPatches()
        {
            Harm.PatchAll();
            Log.Message("[DemocracyMod] Harmony patches applied.");
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Patch 1: Pawn.GetFloatMenuOptions — 죄수 우클릭 시 투표 상정 메뉴 추가
    //
    // ITab_Pawn_Prisoner.FillTab 패치 대신 이 방식을 사용하는 이유:
    //   - FillTab은 GUI.BeginGroup 내부에서 실행되어 버튼 좌표 충돌 위험
    //   - 탭 크기를 함께 수정하지 않으면 버튼이 클리핑됨
    //   - FloatMenuOptions 패치는 버전 변경에 훨씬 강건함
    // ──────────────────────────────────────────────────────────────────────────
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.GetFloatMenuOptions))]
    public static class Patch_Pawn_GetFloatMenuOptions
    {
        [HarmonyPostfix]
        public static void Postfix(
            Pawn __instance,
            Pawn selPawn,
            ref IEnumerable<FloatMenuOption> __result)
        {
            // 대상이 죄수가 아니거나, 선택된 폰이 식민지원이 아닌 경우 무시
            if (!__instance.IsPrisoner) return;
            if (selPawn == null || selPawn.Faction != Faction.OfPlayer) return;

            var map = __instance.Map;
            if (map == null) return;

            // 맵에 투표 테이블이 있어야 투표 가능
            Building_VoteTable table = FindVoteTable(map);
            if (table == null) return;

            var mgr = VoteManager.GetFor(map);
            bool hasActiveVote = mgr?.HasActiveVote ?? false;

            // 기존 결과에 옵션 추가
            var list = new List<FloatMenuOption>(__result);

            // ── 처형 투표 ──────────────────────────────────────────────────────
            list.Add(MakeVoteOption(
                label: "DemMod_ProposeExecution".Translate(__instance.LabelShort),
                disabled: hasActiveVote,
                disabledReason: "DemMod_VoteAlreadyActive".Translate(),
                onClick: () => table.TryStartVote(
                    VoteTopicType.PrisonerExecution,
                    "DemMod_ExecuteLabel".Translate(__instance.LabelShort),
                    "DemMod_ExecuteDesc".Translate(__instance.LabelShort),
                    targetPawn: __instance)));

            // ── 석방 투표 ──────────────────────────────────────────────────────
            list.Add(MakeVoteOption(
                label: "DemMod_ProposeRelease".Translate(__instance.LabelShort),
                disabled: hasActiveVote,
                disabledReason: "DemMod_VoteAlreadyActive".Translate(),
                onClick: () => table.TryStartVote(
                    VoteTopicType.PrisonerRelease,
                    "DemMod_ReleaseLabel".Translate(__instance.LabelShort),
                    "DemMod_ReleaseDesc".Translate(__instance.LabelShort),
                    targetPawn: __instance)));

            // ── 영입 투표 ──────────────────────────────────────────────────────
            list.Add(MakeVoteOption(
                label: "DemMod_ProposeRecruitment".Translate(__instance.LabelShort),
                disabled: hasActiveVote,
                disabledReason: "DemMod_VoteAlreadyActive".Translate(),
                onClick: () => table.TryStartVote(
                    VoteTopicType.PrisonerRecruitment,
                    "DemMod_RecruitLabel".Translate(__instance.LabelShort),
                    "DemMod_RecruitDesc".Translate(__instance.LabelShort),
                    targetPawn: __instance)));

            __result = list;
        }

        private static FloatMenuOption MakeVoteOption(
            string label, bool disabled, string disabledReason, System.Action onClick)
        {
            if (disabled)
                return new FloatMenuOption(label + " (" + disabledReason + ")", null);

            return new FloatMenuOption(label, onClick);
        }

        private static Building_VoteTable FindVoteTable(Map map)
        {
            var def = DefDatabase<ThingDef>.GetNamedSilentFail("DemMod_VoteTable");
            if (def == null) return null;

            foreach (var thing in map.listerThings.ThingsOfDef(def))
                if (thing is Building_VoteTable t) return t;

            return null;
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Patch 2: Pawn.SpawnSetup — CompVoting 자동 부착
    //
    // XML의 <comps> 에 CompProperties_Voting을 추가하는 것이 정석이지만,
    // 이 패치가 안전망으로 동작합니다.
    // ThingWithComps.comps는 protected이므로 HarmonyLib Traverse로 접근합니다.
    // ──────────────────────────────────────────────────────────────────────────
    [HarmonyPatch(typeof(Pawn), nameof(Pawn.SpawnSetup))]
    public static class Patch_Pawn_SpawnSetup
    {
        [HarmonyPostfix]
        public static void Postfix(Pawn __instance)
        {
            if (__instance.RaceProps?.Humanlike != true) return;
            if (__instance.TryGetComp<CompVoting>() != null) return;

            // protected 필드 접근: HarmonyLib Traverse 사용
            var compList = Traverse.Create(__instance)
                .Field<List<ThingComp>>("comps")
                .Value;

            if (compList == null) return;

            var comp = new CompVoting();
            comp.parent = __instance;
            compList.Add(comp);
            comp.Initialize(new CompProperties_Voting());
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Patch 3: MemoryThoughtHandler.TryGainMemory — 정책 중 특정 사고 억제
    //
    // 억제 조건:
    //   - NutriPaste 정책 활성: 영양 페이스트 관련 ThoughtDef 차단
    //   - TaintedClothes 정책 활성: 오염/낡은 옷 관련 ThoughtDef 차단
    //   - suppressBanishThought 플래그: 추방 관련 ThoughtDef 차단
    // ──────────────────────────────────────────────────────────────────────────
    [HarmonyPatch]
    public static class Patch_TryGainMemory_Suppress
    {
        // 런타임에 올바른 오버로드를 탐색
        static System.Reflection.MethodBase TargetMethod()
        {
            // ThoughtDef + Pawn 오버로드 시도
            var m = AccessTools.Method(typeof(MemoryThoughtHandler), "TryGainMemory",
                new Type[] { typeof(ThoughtDef), typeof(Pawn) });
            if (m != null) return m;
            // ThoughtDef 단독 오버로드 시도
            m = AccessTools.Method(typeof(MemoryThoughtHandler), "TryGainMemory",
                new Type[] { typeof(ThoughtDef) });
            if (m != null) return m;
            // 첫 번째 오버로드 반환
            return AccessTools.Method(typeof(MemoryThoughtHandler), "TryGainMemory");
        }

        [HarmonyPrefix]
        public static bool Prefix(MemoryThoughtHandler __instance, object[] __args)
        {
            // 첫 번째 인자가 ThoughtDef
            var def = __args.Length > 0 ? __args[0] as ThoughtDef : null;
            if (def == null) return true;

            var pawn = __instance.pawn;
            if (pawn?.Map == null) return true;

            var mgr = VoteManager.GetFor(pawn.Map);
            if (mgr == null) return true;

            if (mgr.IsPolicyActive("NutriPaste") && def.defName.Contains("NutrientPaste"))
                return false;

            if (mgr.IsPolicyActive("TaintedClothes") &&
                (def.defName.Contains("Tainted") || def.defName.Contains("CorpseApparel") ||
                 def.defName == "WoreCorpseApparel" || def.defName == "WornApparelTainted"))
                return false;

            if (mgr.suppressBanishThought &&
                (def.defName.Contains("Banish") || def.defName.Contains("ColonistLeft")))
                return false;

            return true;
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Patch 4: Pawn_MindState.TryStartMentalState — 약물 파티 중 정신이상 억제
    // ──────────────────────────────────────────────────────────────────────────
    [HarmonyPatch]
    public static class Patch_MentalState_DrugParty
    {
        static System.Reflection.MethodBase TargetMethod()
            => AccessTools.Method(typeof(Pawn_MindState), "TryStartMentalState");

        [HarmonyPrefix]
        public static bool Prefix(Pawn_MindState __instance, ref bool __result)
        {
            var pawn = __instance.pawn;
            if (pawn?.Map == null) return true;

            var mgr = VoteManager.GetFor(pawn.Map);
            if (mgr != null && mgr.IsPolicyActive("DrugParty"))
            {
                __result = false;
                return false;
            }
            return true;
        }
    }

    // ──────────────────────────────────────────────────────────────────────────
    // Alert: 투표 진행 중임을 화면 상단에 알립니다.
    // ──────────────────────────────────────────────────────────────────────────
    public class Alert_VoteInProgress : Alert
    {
        public Alert_VoteInProgress()
        {
            defaultLabel    = "DemMod_AlertVoteLabel".Translate();
            defaultPriority = AlertPriority.Medium;
        }

        public override AlertReport GetReport()
        {
            foreach (var map in Find.Maps)
            {
                var mgr = VoteManager.GetFor(map);
                if (mgr != null && mgr.HasActiveVote)
                {
                    var tbl = mgr.activeVotes[0].voteTable;
                    return tbl != null && !tbl.DestroyedOrNull()
                        ? AlertReport.CulpritIs(tbl)
                        : AlertReport.Active;
                }
            }
            return AlertReport.Inactive;
        }

        public override TaggedString GetExplanation()
        {
            foreach (var map in Find.Maps)
            {
                var mgr = VoteManager.GetFor(map);
                if (mgr != null && mgr.HasActiveVote)
                {
                    var vote = mgr.activeVotes[0];
                    return "DemMod_AlertVoteDesc".Translate(
                        vote.topicLabel,
                        vote.castedVotes.Count,
                        vote.eligibleVoters.Count);
                }
            }
            return string.Empty;
        }
    }
}

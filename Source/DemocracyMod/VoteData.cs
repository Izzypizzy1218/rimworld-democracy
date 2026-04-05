using System.Collections.Generic;
using RimWorld;
using Verse;

namespace DemocracyMod
{
    /// <summary>
    /// 휴일 정책 후 원래 일정표를 복원하기 위한 저장 데이터.
    /// </summary>
    public class ScheduleRestoreJob : IExposable
    {
        public Pawn pawn;
        public List<string> assignmentDefNames = new List<string>(24); // 24시간치 defName
        public int restoreTick;

        public ScheduleRestoreJob() { }

        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref restoreTick, "restoreTick");
            Scribe_Collections.Look(ref assignmentDefNames, "assignments", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
                assignmentDefNames ??= new List<string>(24);
        }
    }


    /// <summary>
    /// 사전 정의된 투표 안건 항목.
    /// </summary>
    public struct VoteProposal
    {
        public string LabelKey;
        public string DescKey;
        public VoteTopicType TopicType;
        public bool RequiresPrisoner;
        public string PolicyId;    // ColonyPolicy 구분용 ID
        public int MinPrisoners;   // 0=없어도 됨, 2=죄수 2명 이상 필요 (검투사 등)
    }

    /// <summary>자원 담보 대출 채무 데이터.</summary>
    public class LoanDebt : IExposable
    {
        public int silverOwed;
        public int dueTick;

        public LoanDebt() { }

        public void ExposeData()
        {
            Scribe_Values.Look(ref silverOwed, "silverOwed");
            Scribe_Values.Look(ref dueTick, "dueTick");
        }
    }

    /// <summary>대청소의 날 종료 후 작업 우선순위 복원 데이터.</summary>
    public class WorkPriorityRestoreJob : IExposable
    {
        public Pawn pawn;
        public List<string> workTypeNames = new List<string>();
        public List<int> priorities      = new List<int>();
        public int restoreTick;

        public WorkPriorityRestoreJob() { }

        public void ExposeData()
        {
            Scribe_References.Look(ref pawn, "pawn");
            Scribe_Values.Look(ref restoreTick, "restoreTick");
            Scribe_Collections.Look(ref workTypeNames, "workTypeNames", LookMode.Value);
            Scribe_Collections.Look(ref priorities, "priorities", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                workTypeNames ??= new List<string>();
                priorities    ??= new List<int>();
            }
        }
    }

    /// <summary>검투사 대회 진행 상태 추적 데이터.</summary>
    public class GladiatorFight : IExposable
    {
        public Pawn fighter1;
        public Pawn fighter2;
        public bool resolved;

        public GladiatorFight() { }

        public void ExposeData()
        {
            Scribe_References.Look(ref fighter1, "fighter1");
            Scribe_References.Look(ref fighter2, "fighter2");
            Scribe_Values.Look(ref resolved, "resolved");
        }
    }

    /// <summary>
    /// 투표 안건의 종류를 정의합니다.
    /// </summary>
    public enum VoteTopicType
    {
        PrisonerExecution,      // 죄수 처형
        PrisonerRelease,        // 죄수 석방
        PrisonerRecruitment,    // 죄수 영입
        ColonyPolicy,           // 식민지 정책
        ResourceAllocation,     // 자원 배분
        Custom                  // 커스텀 안건
    }

    /// <summary>
    /// 개별 투표 행위를 나타냅니다. ExposeData로 세이브/로드 지원.
    /// </summary>
    public class PawnVoteCast : IExposable
    {
        public Pawn voter;
        public bool inFavor;
        public float weight;

        public PawnVoteCast() { }

        public PawnVoteCast(Pawn voter, bool inFavor, float weight)
        {
            this.voter = voter;
            this.inFavor = inFavor;
            this.weight = weight;
        }

        public void ExposeData()
        {
            Scribe_References.Look(ref voter, "voter");
            Scribe_Values.Look(ref inFavor, "inFavor");
            Scribe_Values.Look(ref weight, "weight");
        }
    }

    /// <summary>
    /// 진행 중이거나 완료된 투표의 전체 데이터를 보관합니다.
    /// </summary>
    public class ActiveVote : IExposable
    {
        public string voteId;
        public VoteTopicType topicType;
        public string topicLabel;
        public string topicDescription;

        // 투표 대상 (죄수 처리 등에서 사용)
        public Pawn targetPawn;
        public Thing targetThing;

        public int startTick;
        public int durationTicks;   // 기본 2500 틱 (약 1 게임 시간)

        public List<Pawn> eligibleVoters = new List<Pawn>();
        public List<PawnVoteCast> castedVotes = new List<PawnVoteCast>();

        public bool isFinished;
        public bool resultInFavor;

        // 정책 안건 구분 ID (ColonyPolicy 타입일 때만 사용)
        public string policyId;

        // 투표 테이블 참조
        public Building_VoteTable voteTable;

        public bool IsExpired => Find.TickManager.TicksGame >= startTick + durationTicks;

        public float TotalWeightFor
        {
            get
            {
                float total = 0f;
                foreach (var cast in castedVotes)
                    if (cast.inFavor) total += cast.weight;
                return total;
            }
        }

        public float TotalWeightAgainst
        {
            get
            {
                float total = 0f;
                foreach (var cast in castedVotes)
                    if (!cast.inFavor) total += cast.weight;
                return total;
            }
        }

        public float TotalWeight => TotalWeightFor + TotalWeightAgainst;

        // 가중치 없는 단순 인원수
        public int VotesFor
        {
            get { int n = 0; foreach (var c in castedVotes) if (c.inFavor) n++; return n; }
        }
        public int VotesAgainst
        {
            get { int n = 0; foreach (var c in castedVotes) if (!c.inFavor) n++; return n; }
        }

        public float ProgressPct
        {
            get
            {
                int elapsed = Find.TickManager.TicksGame - startTick;
                return (float)elapsed / durationTicks;
            }
        }

        public bool HasVoted(Pawn pawn)
        {
            foreach (var cast in castedVotes)
                if (cast.voter == pawn) return true;
            return false;
        }

        public void ExposeData()
        {
            Scribe_Values.Look(ref voteId, "voteId");
            Scribe_Values.Look(ref topicType, "topicType");
            Scribe_Values.Look(ref topicLabel, "topicLabel");
            Scribe_Values.Look(ref topicDescription, "topicDescription");
            Scribe_References.Look(ref targetPawn, "targetPawn");
            Scribe_References.Look(ref targetThing, "targetThing");
            Scribe_Values.Look(ref startTick, "startTick");
            Scribe_Values.Look(ref durationTicks, "durationTicks", 2500);
            Scribe_Collections.Look(ref eligibleVoters, "eligibleVoters", LookMode.Reference);
            Scribe_Collections.Look(ref castedVotes, "castedVotes", LookMode.Deep);
            Scribe_Values.Look(ref isFinished, "isFinished");
            Scribe_Values.Look(ref resultInFavor, "resultInFavor");
            Scribe_Values.Look(ref policyId, "policyId", "");
            Scribe_References.Look(ref voteTable, "voteTable");

            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                eligibleVoters ??= new List<Pawn>();
                castedVotes ??= new List<PawnVoteCast>();
            }
        }
    }
}

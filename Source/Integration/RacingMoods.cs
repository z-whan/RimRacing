using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

// V2: motorsport mood bonuses through vanilla thoughts. All of them follow one global setting;
// memories already gained stay in the save but weigh nothing and hide while it is off.
public static class RacingMoods
{
    internal static bool Enabled=>RimRacingMod.Audio?.RacingMoods??true;
    static readonly string[] hostDefs={"RR_HostedClub","RR_HostedOpen","RR_HostedGrandPrix"};

    // Cached colony track state: -1 none, 0 certified track, 1 Grade 1. Re-read every 2500 ticks from
    // the gates' own certification flags; no recertification or map scan per pawn.
    static int trackStage=-1,trackCheckedAt=-99999;
    static Game trackGame;
    internal static int TrackStage{
        get{
            int now=Find.TickManager.TicksGame;
            if(trackGame!=Current.Game || now-trackCheckedAt>=2500 || now<trackCheckedAt){trackGame=Current.Game;trackCheckedAt=now;trackStage=ReadTrackStage();}
            return trackStage;
        }
    }
    internal static void InvalidateTracks()=>trackCheckedAt=-99999;
    static int ReadTrackStage(){
        int best=-1;
        foreach(var map in Find.Maps){
            if(!map.IsPlayerHome)continue;
            foreach(var g in map.listerBuildings.allBuildingsColonist.OfType<StartGate>()){
                if(g.Faction!=Faction.OfPlayer || !g.Registered || g.Track==null || g.Dirty)continue;
                best=System.Math.Max(best,g.GradeOne?1:0);
                if(best==1)return 1;
            }
        }
        return best;
    }

    static IEnumerable<Pawn> Colonists()=>PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Where(p=>p.needs?.mood!=null);

    static void Gain(Pawn pawn,string defName){
        var def=DefDatabase<ThoughtDef>.GetNamedSilentFail(defName);
        var memories=pawn?.needs?.mood?.thoughts?.memories;
        if(def==null || memories==null)return;
        // A repeated event renews the same memory; it never stacks.
        var existing=memories.GetFirstMemoryOfDef(def);
        if(existing!=null)existing.Renew();else memories.TryGainMemory(def);
    }

    // A colony-hosted official meet that finished normally. Only the highest host memory is kept.
    internal static void Hosted(MeetingType meeting){
        if(!Enabled)return;
        int level=meeting switch{MeetingType.Club=>0,MeetingType.Open=>1,MeetingType.FraGrandPrix=>2,_=>-1};
        if(level<0)return;
        foreach(var p in Colonists()){
            var memories=p.needs.mood.thoughts.memories;
            bool higher=false;
            for(int i=level+1;i<hostDefs.Length;i++)if(Def(hostDefs[i]) is ThoughtDef h && memories.GetFirstMemoryOfDef(h)!=null)higher=true;
            if(higher)continue;
            for(int i=0;i<level;i++)if(Def(hostDefs[i]) is ThoughtDef l)memories.RemoveMemoriesOfDef(l);
            Gain(p,hostDefs[level]);
        }
    }
    static ThoughtDef Def(string name)=>DefDatabase<ThoughtDef>.GetNamedSilentFail(name);

    // Called once per stored classification (the archive keeps one entry per event ID, so a reload never repeats it).
    internal static void Classified(RaceWeekend w,IEnumerable<FinishRow> rows){
        if(w?.Data.Phase==WeekendPhase.Complete)Classified(w.Data.Meeting,rows);
    }
    internal static void Classified(MeetingType meeting,IEnumerable<FinishRow> rows){
        if(!Enabled || meeting is not (MeetingType.Club or MeetingType.Open or MeetingType.FraGrandPrix))return;
        var top=rows.Where(r=>r.Rank is >=1 and <=3 && r.CompetitorKey!=null && r.Status is EntryStatus.Finished or EntryStatus.Lapped).ToArray();
        if(top.Length==0)return;
        foreach(var p in Colonists()){
            var key=ColonyDrivers.Key(p);
            var row=top.FirstOrDefault(r=>r.CompetitorKey==key);
            if(row==null)continue;
            // The winner gets the win memory instead of the podium memory.
            if(row.Rank==1){if(Def("RR_RacePodium") is ThoughtDef pod)p.needs.mood.thoughts.memories.RemoveMemoriesOfDef(pod);Gain(p,"RR_RaceWin");}
            else Gain(p,"RR_RacePodium");
        }
    }

    internal static void Champions(AnnualResult final,string colonyTeam){
        if(!Enabled || final==null)return;
        var drivers=final.Drivers==null?new HashSet<string>():AnnualResult.Champions(final.Drivers).Select(s=>s.Id).ToHashSet();
        bool team=final.Teams!=null && AnnualResult.Champions(final.Teams).Any(s=>s.Id==colonyTeam || s.Id==ColonyTeam.Id);
        foreach(var p in Colonists()){
            if(drivers.Contains(ColonyDrivers.Key(p)))Gain(p,"RR_WorldDriverChampion");
            if(team)Gain(p,"RR_WorldTeamChampion");
        }
    }
}

// Track ownership: one thought with two stages, so a Grade 1 track replaces the ordinary one and several tracks never stack.
public sealed class ThoughtWorker_RacingTrack : ThoughtWorker
{
    protected override ThoughtState CurrentStateInternal(Pawn p){
        if(!RacingMoods.Enabled || !p.IsFreeColonist)return ThoughtState.Inactive;
        int stage=RacingMoods.TrackStage;
        return stage<0?ThoughtState.Inactive:ThoughtState.ActiveAtStage(stage);
    }
}

// Event memories weigh nothing and hide while the setting is off.
public class Thought_RacingMemory : Thought_Memory
{
    public override float MoodOffset()=>RacingMoods.Enabled?base.MoodOffset():0f;
    public override bool VisibleInNeedsTab=>RacingMoods.Enabled && base.VisibleInNeedsTab;
}

// World titles are read from the final standings once; years already final when this component
// first loads (an old save) are marked as seen so nothing is granted after the fact.
public sealed class RacingMoodTracker : GameComponent
{
    HashSet<int> finals=new();
    bool initialized;
    public RacingMoodTracker(Game game){}
    public override void StartedNewGame(){Seed();}
    public override void LoadedGame(){if(!initialized)Seed();RacingMoods.InvalidateTracks();}
    void Seed(){
        initialized=true;
        var office=FraOffice.Current;
        if(office!=null)foreach(var (year,season) in office.Championships)if(season.Final!=null)finals.Add(year);
    }
    public override void GameComponentTick(){
        if(Find.TickManager.TicksGame%2500!=2100)return;
        if(!initialized)Seed();
        var office=FraOffice.Current;if(office==null)return;
        foreach(var (year,season) in office.Championships){
            if(season.Final==null || !finals.Add(year))continue;
            RacingMoods.Champions(season.Final,season.Admission?.Application.Team);
        }
    }
    public override void ExposeData(){
        Scribe_Values.Look(ref initialized,"rrMoodsInitialized");
        Scribe_Collections.Look(ref finals,"rrMoodFinals",LookMode.Value);finals??=new();
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimRacing.Integration;

public sealed partial class FraOffice {
    internal Motorsport Sport=new();
    internal ResearchProgramme Research=>Sport.Research;
    internal Pawn Engineer=>Research.Engineer<0?null:PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists
        .FirstOrDefault(p=>p.thingIDNumber==Research.Engineer);
    internal static int Competence(Pawn p){
        if(p?.skills==null || p.Dead || p.Downed || !p.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation))return 0;
        var health=p.health.capacities;
        double condition=Math.Min(health.GetLevel(PawnCapacityDefOf.Consciousness),health.GetLevel(PawnCapacityDefOf.Manipulation));
        return Engineering.Grade(p.skills.GetSkill(SkillDefOf.Intellectual).Level,p.skills.GetSkill(SkillDefOf.Crafting).Level,condition);
    }
    internal int Crew=>Competence(Engineer);
}

public sealed partial class GarageCar {
    internal static readonly string[] Conversions={"RR_FitSuspension","RR_FitBrakes","RR_FitTransmission"};
    int spring,brakes,gearbox;
    double wearDelta;
    internal SetupSheet Sheet;
    // For Grands Prix only: the entry gets the recommended setup, the car keeps its own.
    internal bool AutoTune=true;
    internal SetupSheet Recommended(CircuitTraits traits,int grade)=>
        Engineering.Recommend(traits,Chassis.Spec,Hardware,grade,Condition);
    internal int PowerLimit=>FraOffice.Current?.Research.UnitLimit??3;
    internal int[] Hardware {
        get {
            var research=FraOffice.Current?.Research.Levels;
            return [research?[0]??0,research?[1]??0,0,spring,brakes,gearbox];
        }
    }
    internal void Drive(double distance,int grade){
        Metres+=distance;
        wearDelta+=distance*(Engineering.WearFactor(grade)-1);
    }
    internal static int Conversion(string key)=>Array.IndexOf(Conversions,key);
    internal static int PartsNeeded(string key)=>Conversion(key) switch {0=>2,1=>3,2=>4,_=>1};
    internal static int WorkshopTime(string key)=>Conversion(key) switch {0=>1400,1=>1600,2=>2000,_=>FitTicks};
    internal bool CanConvert(int index)=>index is >=0 and <=2 && Hardware[3+index]<FraOffice.Current.Research.Levels[3+index];
    internal CarSpec EngineerSpec(CarSpec basis,int level,int front,int rear,bool legacy,SetupSheet? requested=null){
        bool gp=basis.Version>=SimulationVersion.GrandPrix;
        var car=CarDevelopment.Compose(basis,level,front,rear,legacy,gp?WingSetup.Balanced:Setup,Condition);
        return gp?Engineering.Apply(car,FraOffice.Current?.Crew??0,Hardware,requested??Sheet):car;
    }
    void ExposeEngineering(){
        Scribe_Values.Look(ref AutoTune,"rrAutoTune",true);
        Scribe_Values.Look(ref spring,"rrSpring");Scribe_Values.Look(ref brakes,"rrBrakes");Scribe_Values.Look(ref gearbox,"rrGearbox");
        long bits=BitConverter.DoubleToInt64Bits(wearDelta);
        Scribe_Values.Look(ref bits,"rrEngineWear");
        // rrTrim4 always keeps the old sign. Missing rrHalfBrake is a
        // full step, including on cars with a nonzero pre-upgrade setup.
        bool halfBrake=Sheet.HalfBrake;
        Scribe_Values.Look(ref halfBrake,"rrHalfBrake");
        for(int i=0;i<6;i++){
            if(i==2)continue;
            int value=i==4?Sheet.Brakes:Sheet.Get(i);
            Scribe_Values.Look(ref value,"rrTrim"+i);
            if(Scribe.mode==LoadSaveMode.LoadingVars){
                if(i==4)value=Math.Sign(value)*(halfBrake?1:2);
                Sheet=Sheet.Set(i,Math.Clamp(value,-2,2));
            }
        }
        if(Scribe.mode==LoadSaveMode.LoadingVars)wearDelta=BitConverter.Int64BitsToDouble(bits);
    }
}

// Vanilla Research priority and normal pawn reservations, interruption and pathing.
// The project and the cooldown commit together only after the final work toil.
public sealed class WorkGiver_RaceDevelopment : WorkGiver_Scanner {
    public override PathEndMode PathEndMode=>PathEndMode.Touch;
    public override ThingRequest PotentialWorkThingRequest=>ThingRequest.ForGroup(ThingRequestGroup.BuildingArtificial);
    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)=>RacingGarage.On(pawn.Map).Where(g=>g.Workshop);
    internal static DevelopmentArea? Project(Pawn pawn){
        var research=FraOffice.Current.Research;
        if(!research.Automatic || research.Engineer!=pawn.thingIDNumber || !pawn.IsFreeColonist || pawn.Downed ||
            Find.TickManager.TicksGame<research.Ready || pawn.Map==null || pawn.Map.GetComponent<RaceManager>().OnDuty(pawn) ||
            !RacingGarage.Researched(RacingGarage.PartsTech))return null;
        return research.Next(FraOffice.Competence(pawn));
    }
    public override bool ShouldSkip(Pawn pawn,bool forced=false)=>Project(pawn)==null;
    public override bool HasJobOnThing(Pawn pawn,Thing t,bool forced=false)=>t is RacingGarage {Workshop:true,Available:true} &&
        t.Faction==Faction.OfPlayer && !t.IsForbidden(pawn) && Project(pawn)!=null && pawn.CanReserveAndReach(t,PathEndMode.Touch,Danger.Some);
    public override Job JobOnThing(Pawn pawn,Thing t,bool forced=false){
        if(!HasJobOnThing(pawn,t,forced))return null;
        var job=JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RR_RaceDevelopment"),t);
        job.count=(int)Project(pawn).Value+1;
        return job;
    }
}
public sealed class RaceDevelopmentJob : JobDriver {
    public override bool TryMakePreToilReservations(bool error)=>pawn.Reserve(job.targetA,job,1,-1,null,error);
    protected override IEnumerable<Toil> MakeNewToils(){
        var area=(DevelopmentArea)(job.count-1);
        this.FailOnDestroyedNullOrForbidden(TargetIndex.A);
        this.FailOn(()=>job.targetA.Thing is not RacingGarage {Workshop:true,Available:true} ||
            job.targetA.Thing.Faction!=Faction.OfPlayer || WorkGiver_RaceDevelopment.Project(pawn)!=area);
        yield return Toils_Goto.GotoThing(TargetIndex.A,PathEndMode.Touch);
        yield return Toils_General.Wait(ResearchProgramme.Work,TargetIndex.A)
            .WithProgressBarToilDelay(TargetIndex.A).FailOnCannotTouch(TargetIndex.A,PathEndMode.Touch);
        var finish=ToilMaker.MakeToil();
        finish.initAction=()=>{
            var office=FraOffice.Current;
            if(!office.Research.Finish(pawn.thingIDNumber,FraOffice.Competence(pawn),Find.TickManager.TicksGame,area)){
                EndJobWith(JobCondition.Incompletable);return;
            }
            pawn.skills?.Learn(SkillDefOf.Intellectual,45f);
            Messages.Message("RR9_Developed".Translate(("RR9_"+area).Translate(),office.Research.Levels[(int)area]),job.targetA.Thing,MessageTypeDefOf.PositiveEvent,false);
        };
        yield return finish;
    }
}

using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimRacing.Integration;

// Retain both old spectating toil indices. Vanilla now walks every cell.
public sealed class PassageJob : JobDriver {
    bool LegacyCrossing=>job.def.defName=="RR_UseUnderpass";
    bool Guest=>job.def.defName=="RR_Spectate";
    public override bool TryMakePreToilReservations(bool error)=>LegacyCrossing || pawn.Reserve(job.targetA,job,1,-1,null,error);
    protected override IEnumerable<Toil> MakeNewToils(){
        this.FailOn(()=>{
            var manager=pawn.Map?.GetComponent<RaceManager>();
            if(manager==null)return true;
            if(LegacyCrossing)return manager.Closure==null || job.targetB.Thing is not Underpass a || a.Other!=job.targetC.Thing;
            return !manager.MayWatch(pawn,job.targetA.Cell,Guest);
        });
        var travel=Toils_Goto.GotoCell(TargetIndex.A,PathEndMode.OnCell);
        if(LegacyCrossing || Guest){
            // Scribe restores the old toil index without rerunning initAction. A timer-based
            // journey can therefore load stationary or walking towards the former staging cell.
            travel.AddPreTickIntervalAction(_=>{
                if(pawn.Position==job.targetA.Cell){ReadyForNextToil();return;}
                if(!pawn.pather.Moving || pawn.pather.Destination.Cell!=job.targetA.Cell)
                    pawn.pather.StartPath(job.targetA,PathEndMode.OnCell);
            });
        }
        yield return travel;
        if(LegacyCrossing)yield break;
        var watch=ToilMaker.MakeToil();
        watch.defaultCompleteMode=Guest?ToilCompleteMode.Never:ToilCompleteMode.Delay;
        if(!Guest){
            watch.defaultDuration=job.def.joyDuration;
            watch.tickIntervalAction=ticks=>JoyUtility.JoyTickCheckEnd(pawn,ticks);
        }
        yield return watch;
    }
}

public sealed class JoyGiver_WatchRace : JoyGiver {
    public override float GetChance(Pawn pawn){
        var manager=pawn.Map?.GetComponent<RaceManager>();
        return manager?.Weekend?.Active==true?base.GetChance(pawn)*manager.ViewerWeight(pawn):0;
    }
    public override Job TryGiveJob(Pawn pawn)=>pawn.Map?.GetComponent<RaceManager>()?.WatchJob(pawn,def.jobDef);
}

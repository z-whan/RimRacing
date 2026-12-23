using RimRacing.Core;
using RimWorld;
using Verse;
namespace RimRacing.Integration;

// The game finds alerts by itself and shows them at the right edge, like the countdown of a quest's shuttle.
public sealed class Alert_FraShuttle : Alert {
    AwayVenue venue;int left;bool home;
    public Alert_FraShuttle(){defaultPriority=AlertPriority.High;}
    public override AlertReport GetReport(){
        venue=null;
        if(RacingCareer.Current==null)return false;
        var all=Find.WorldObjects.AllWorldObjects;
        for(int i=0;i<all.Count;i++)if(all[i] is AwayVenue v && v.LeavesIn(out home) is >=0 and var ticks){venue=v;left=ticks;return AlertReport.CulpritIs(v.Ship);}
        return false;
    }
    public override string GetLabel()=>venue==null?"":home && left==0?"RR_AlertReturnLate".Translate():(home?"RR_AlertReturn":"RR_AlertShuttle").Translate(left.ToStringTicksToPeriod());
    public override TaggedString GetExplanation()=>venue==null?"":home?"RR_AlertReturnHelp".Translate(venue.Label):
        "RR_AlertShuttleHelp".Translate(venue.Label,venue.BoardingRoster());
}

public sealed class Alert_AwayGrid : Alert {
    AwayVenue venue;int rest,gather;
    public Alert_AwayGrid(){defaultPriority=AlertPriority.High;}
    public override AlertReport GetReport(){
        venue=null;
        if(RacingCareer.Current==null)return false;
        var all=Find.WorldObjects.AllWorldObjects;
        for(int i=0;i<all.Count;i++){
            if(all[i] is not AwayVenue {HasMap:true,Race:{Active:false} race} v || race.Data.Phase is not (WeekendPhase.QualifyingResults or WeekendPhase.Grid))continue;
            var manager=v.Map.GetComponent<RaceManager>();
            rest=manager.RestLeft;gather=manager.GatherLeft;
            venue=v;return AlertReport.CulpritIs(v.Ship is {Spawned:true} ship?ship:v);
        }
        return false;
    }
    public override string GetLabel()=>venue==null?"":rest>0?"RR_AlertRest".Translate(rest.ToStringTicksToPeriod()):"RR_AlertGrid".Translate();
    public override TaggedString GetExplanation()=>venue==null?"":
        "RR_AlertGridHelp".Translate(venue.Label)+(rest>0?"\n\n"+"RR_AlertRestNow".Translate(rest.ToStringTicksToPeriod()):
            gather>0?"\n\n"+"RR_AlertGridNow".Translate(gather.ToStringTicksToPeriod()):"");
}

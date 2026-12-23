using System;
using System.Linq;
using System.Collections.Generic;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class PitStrategy(RaceManager manager,RaceWeekend weekend,WeekendSeat sandboxSeat=null) {
    FloatMenu strategyMenu;
    int strategyCar;
    internal bool IsOpen(RaceEntry c)=>strategyCar==c.Id && strategyMenu?.IsOpen==true;
    internal bool OwnSeat(WeekendSeat s){
        if(s==null)return false;
        if(weekend.Data.Meeting==MeetingType.Legacy && s==sandboxSeat)return true;
        if(s.TeamId!=ColonyTeam.Id)return false;
        if(weekend.Data.Meeting!=MeetingType.FraGrandPrix)return true;
        var invite=FraOffice.Current.Entries.Invitations.GetValueOrDefault(weekend.Data.EventId);
        return invite is {Closed:true,Reply:RoundReply.Confirmed} && invite.EventId==weekend.Data.EventId &&
            invite.Arrived?.Contains(s.CompetitorKey)==true && invite.Seats?.Any(e=>e!=null && e.Driver==s.CompetitorKey && e.Vehicle==s.VehicleId)==true;
    }
    internal bool CanCommand(RaceEntry c)=>manager.map==Find.CurrentMap && weekend!=null && manager.Weekend==weekend &&
        weekend.Data.Phase==WeekendPhase.Race && manager.Pack==weekend.Run && c?.Tyre!=null && !c.Inactive && (uint)c.Id<weekend.Run.Cars.Length &&
        weekend.Run.Cars[c.Id]==c && OwnSeat(weekend.Data.Seats[c.Id]);
    internal bool OrderPit(RaceEntry c,Compound? tyre)=>CanCommand(c) && (tyre.HasValue || c.Pit==PitPhase.Requested) && weekend.OverridePit(c.Id,tyre);
    internal void SetAutomatic(RaceEntry c,bool automatic){
        if(!CanCommand(c))return;
        if(!automatic && c.Pit==PitPhase.Requested)weekend.OverridePit(c.Id,null);
        else weekend.Data.Seats[c.Id].Automatic=automatic;
    }
    // Why this car cannot be called in now, or null.
    internal string Blocked(RaceEntry c)=>weekend.Run.Course.Pit==null?manager.ActivePitStatus??"RR_PitAbsent".Translate().ToString():
        (weekend.Run.ModernPits?weekend.Run.VisitRoute(c).Fault:null)??(c.Pit>PitPhase.Requested?"RR_PitCommitted".Translate().ToString():null);
    internal void StrategyMenu(RaceEntry c){
        if(!CanCommand(c))return;
        var s=weekend.Data.Seats[c.Id];
        var options=new System.Collections.Generic.List<FloatMenuOption>();
        string blocked=Blocked(c);
        void Option(string label,string reason,Action action){
            options.Add(new FloatMenuOption(reason==null?label:label+" ("+reason+")",reason==null?action:null));
        }
        foreach(var tyre in Enum.GetValues<Compound>())
            Option("BOX · "+("RR_"+tyre).Translate(),blocked,()=>OrderPit(c,tyre));
        Option("Cancel".Translate(),blocked ?? (c.Pit!=PitPhase.Requested?"RR_PitNoOrder".Translate().ToString():null),()=>OrderPit(c,null));
        bool automatic=!s.Automatic;
        options.Add(new FloatMenuOption((automatic?"RR_AutoStrategy":"RR_ManualStrategy").Translate(),()=>SetAutomatic(c,automatic)));
        strategyMenu=new FloatMenu(options);strategyCar=c.Id;
        Find.WindowStack.Add(strategyMenu);
    }
}

using System.Linq;
using RimWorld;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class DriverRecord {
    Pawn subject;
    int revision=-1;
    internal FinishRow[] Rows;
    internal System.Collections.Generic.Dictionary<string,double> Best;
    internal CareerTotals Totals;
    internal void Refresh(Pawn pawn){
        var archive=Current.Game.GetComponent<RaceArchive>();
        if(subject==pawn && revision==archive.EventCount)return;
        subject=pawn;revision=archive.EventCount;
        var all=archive.History().ToArray();
        Rows=all.Where(r=>r.CompetitorKey==ColonyDrivers.Key(pawn)).Reverse().OrderByDescending(r=>r.Day).ToArray();
        Totals=CareerTotals.Calculate(all,Rows);
        Best=all.Where(r=>r.Best.HasValue).GroupBy(r=>r.EventId).ToDictionary(g=>g.Key,g=>g.Min(r=>r.Best.Value));
    }
}
public sealed class ITab_Pawn_Driver:ITab {
    readonly DriverRecord record=new();
    public ITab_Pawn_Driver(){labelKey="RR_TabDriver";size=new(360,236);}
    public override bool IsVisible=>SelPawn?.RaceProps.Humanlike==true && RacingCareer.Local;
    protected override void FillTab(){
        var p=SelPawn;var r=new Rect(10,8,size.x-20,size.y-16);
        RaceUI.Label(new(r.x,r.y,124,27),p.LabelShortCap.ToString().Truncate(120),RaceUI.Ink);
        if(!ColonyDrivers.OfAge(p)){
            RaceUI.Label(new(12,52,336,108),ColonyDrivers.AgeNotice,RaceUI.Muted,TextAnchor.MiddleCenter,GameFont.Small,true);
            return;
        }
        record.Refresh(p);
        DriverCard.Badges(p,new(137,11,208,21),false);
        DriverCard.Skills(p,new(10,44,340,112),true,out _);
        RaceUI.Tiny(new(10,165,340,24),"RR_DriverSummary".Translate(record.Totals.Starts,record.Totals.Wins,record.Totals.Podiums),RaceUI.Muted);
        if(RaceUI.Button(new(10,196,340,30),"RR_OpenDriverCard".Translate(),RaceUI.Style.Primary))RaceWindows.OpenDriver(p);
    }
}

using System;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal abstract class WeekendReport:PitWallWindow {
    protected readonly RaceManager manager;
    protected readonly RaceWeekend weekend;
    protected readonly RaceEntry[] order;
    protected readonly TimedLap[] times;
    protected readonly int fastest;
    readonly WeekendPhase phase;
    Vector2 tableScroll;
    protected WeekendReport(RaceManager manager,WeekendPhase phase){
        this.manager=manager;this.phase=phase;weekend=manager.Weekend;order=weekend.Order().ToArray();
        times=weekend.Data.Seats.Select(s=>s.Best(phase==WeekendPhase.QualifyingResults)).ToArray();
        fastest=order.Where(c=>times[c.Id]!=null).OrderBy(c=>times[c.Id].Seconds).ThenBy(c=>times[c.Id].End).Select(c=>c.Id).DefaultIfEmpty(-1).First();
        draggable=true;forcePause=false;absorbInputAroundWindow=false;preventCameraMotion=false;closeOnClickedOutside=false;layer=WindowLayer.GameUI;
    }
    public override Vector2 InitialSize=>new(Mathf.Min(940,RaceControlBar.ReportArea.width),Mathf.Min(phase==WeekendPhase.Complete?640:620,RaceControlBar.ReportArea.height));
    protected override void SetInitialSizeAndPosition(){
        var size=InitialSize;
        var area=RaceControlBar.ReportArea;float x=area.center.x-size.x/2;
        var tower=Find.WindowStack.WindowOfType<StandingsWindow>();
        if(tower!=null && tower.windowRect.xMax+8+size.x<=area.xMax)x=tower.windowRect.xMax+8;
        float y=area.center.y-size.y/2;
        windowRect=new(x,y,size.x,size.y);
    }
    protected static string T(string key)=>RaceUI.T(key);
    internal static string Meeting(RaceWeekend w)=>"RR_MeetingInfo".Translate(HistoryWindow.TypeName(w.Data.Meeting),w.Data.Seats.Length,w.Data.RaceLaps);
    protected WeekendSeat Seat(RaceEntry c)=>weekend.Data.Seats[c.Id];
    protected string Name(RaceEntry c)=>manager.DriverName(Seat(c).Driver.Id);
    protected bool Home(RaceEntry c)=>Seat(c).TeamId==ColonyTeam.Id;
    protected Color Tint(RaceEntry c)=>StandingsWindow.TeamColor(weekend.Run,c,weekend);
    protected string TimeFor(RaceEntry c)=>times[c.Id]?.Seconds.ToString("F3")??"—";
    protected bool Valid()=>manager.map==Find.CurrentMap && manager.Weekend==weekend && weekend.Data.Phase==phase;
    protected string FinishGap(int n){
        var c=order[n];var s=Seat(c);var first=Seat(order[0]);
        if(s.Flag<0 || first.Flag<0)return "—";
        if(n==0)return ((int)s.Flag/60)+":"+TimeSpan.FromSeconds(s.Flag).ToString(@"ss\.fff");
        if(s.Status==EntryStatus.Lapped)return "+"+Math.Max(1,order[0].Laps-c.Laps)+"L";
        return $"+{Math.Max(0,s.Flag-first.Flag):F3}";
    }
    protected void Table(Rect r,bool grid){
        string[] keys=grid?new[]{"Pos","Team","Driver","Best","Gap","Attempt"}:new[]{"Pos","Team","Driver","Change","Gap","Best","TyresStops","State"};
        float[] widths=grid?new float[]{28,51,0,74,70,46}:new float[]{28,52,0,58,84,74,110,83};
        var view=new Rect(r.x,r.y+22,r.width,r.height-22);
        float w=RaceUI.ContentWidth(view,order.Length*26);
        widths[2]=w-widths.Sum()-12-(keys.Length-1)*5;
        // V1.1: a driver column wider than needed leaves the numbers stranded on the right;
        // cap it and hand the rest to the data columns.
        const float driverCap=230;
        if(widths[2]>driverCap){
            float extra=widths[2]-driverCap,share=widths.Sum()-widths[0]-widths[2];
            for(int i=1;i<widths.Length;i++)if(i!=2)widths[i]+=extra*widths[i]/share;
            widths[2]=driverCap;
        }
        var xs=new float[keys.Length];xs[0]=6;for(int i=1;i<keys.Length;i++)xs[i]=xs[i-1]+widths[i-1]+5;
        RaceUI.Fill(new(r.x,r.y,r.width,22),RaceUI.Stripe);
        for(int i=0;i<keys.Length;i++)RaceUI.Tiny(new(r.x+xs[i],r.y,widths[i],22),T(keys[i]),RaceUI.Muted);
        RaceUI.BeginScroll(view,ref tableScroll,order.Length*26);
        try{for(int n=0;n<order.Length;n++){
            var c=order[n];var s=Seat(c);float y=n*26;
            RaceUI.RowBackground(new(0,y,w,25),n,Home(c),false);
            void Cell(int col,string value,Color ink)=>RaceUI.Label(new(xs[col],y,widths[col],25),value,ink);
            Cell(0,(n+1).ToString(),RaceUI.Ink);RaceUI.Fill(new(xs[1],y+5,3,15),Tint(c));
            RaceUI.Tiny(new(xs[1]+7,y,widths[1]-7,25),s.TeamCode,Home(c)?RaceUI.Accent:RaceUI.TeamInk);
            if(!grid && Home(c) && RaceWindows.Driver(s.CompetitorKey) is {} pawn){
                if(RaceWindows.Link(new(xs[2],y,widths[2],25),Name(c)))RaceWindows.OpenDriver(pawn);
            }else Cell(2,Name(c).Truncate(widths[2]),RaceUI.Ink);
            if(grid){
                Cell(3,TimeFor(c),fastest==c.Id?RaceUI.Purple:RaceUI.Ink);
                Cell(4,n>0 && times[c.Id]!=null && times[order[0].Id]!=null?$"+{times[c.Id].Seconds-times[order[0].Id].Seconds:F3}":"—",RaceUI.Ink);
                Cell(5,$"{Math.Min(2,Math.Max(0,c.Laps-1))}/2",RaceUI.Muted);
            }else{
                int gain=s.Grid-n-1;Cell(3,gain>0?"▲"+gain:gain<0?"▼"+(-gain):"—",gain>0?RaceUI.Good:gain<0?RaceUI.Bad:RaceUI.Muted);
                Cell(4,FinishGap(n),RaceUI.Ink);Cell(5,TimeFor(c),fastest==c.Id?RaceUI.Purple:RaceUI.Ink);
                float x=xs[6];if(c.Stints!=null){
                    int limit=(int)((widths[6]-26)/18);
                    foreach(var tyre in c.Stints.Take(limit)){RaceUI.TyreRing(new(x,y+5,16,16),tyre);x+=18;}
                    string detail=string.Join(" › ",c.Stints.Select(t=>("RR_"+t).Translate().ToString()));
                    if(c.PitHistory!=null)foreach(var stop in c.PitHistory){
                        string measured=stop.LossToPreviousPass?.ToString("F2")??"—";
                        detail+="\n"+"RR_PitStopDetail".Translate((stop.Service/60d).ToString("F2"),(stop.Queue/60d).ToString("F2"),(stop.Transit/60d).ToString("F2"),measured);
                    }
                    TooltipHandler.TipRegion(new(xs[6],y,widths[6],25),detail);
                }
                RaceUI.Tiny(new(x+2,y,24,25),c.PitStops.ToString(),RaceUI.Muted);
                Cell(7,s.Status==EntryStatus.DNS?"RR_HistDNS".Translate().ToString():T(s.Status.ToString()),s.Status is EntryStatus.Finished or EntryStatus.Lapped?RaceUI.Muted:RaceUI.Bad);
            }
        }}finally{RaceUI.EndScroll(ref tableScroll);}
    }
}

internal sealed class GridWindow:WeekendReport {
    Vector2 gridScroll;
    internal GridWindow(RaceManager manager):base(manager,WeekendPhase.QualifyingResults){}
    public override void DoWindowContents(Rect r){
        if(!Valid()){Close(false);return;}
        RaceUI.Fill(r,RaceUI.Panel);RaceUI.WindowHeader(new(0,0,r.width,40),"RR_W_QualifyingResults".Translate());
        var pole=order[0];
        if(times[pole.Id]!=null)RaceUI.Label(new(330,0,r.width-365,40),T("Pole")+" · "+Name(pole)+" · "+Seat(pole).TeamCode+"   "+TimeFor(pole),RaceUI.Purple);
        float side=Mathf.Min(360,r.width*.4f),left=r.width-side;
        Table(new(0,40,left,r.height-88),true);
        var pane=new Rect(left,40,side,r.height-88);RaceUI.Fill(pane,RaceUI.Sidebar);RaceUI.SectionBar(new(left,40,side,22),T("StartingGrid"),T("TurnOne"));
        var outer=new Rect(left,62,side,pane.height-22);
        float height=32+((order.Length+1)/2)*44,w=RaceUI.BeginScroll(outer,ref gridScroll,height);
        try{for(int n=0;n<order.Length;n++){
            var c=order[n];var s=Seat(c);int pos=s.Grid>0?s.Grid:n+1,i=pos-1;float cw=(w-42)/2;
            var b=new Rect(12+i%2*(cw+18),8+i/2*44+i%2*22,cw,38);
            RaceUI.Fill(b,Home(c)?RaceUI.Home:RaceUI.Surface);RaceUI.Border(b,Home(c)?RaceUI.Accent:RaceUI.Rule);
            RaceUI.Fill(new(b.x,b.y,cw,2),Home(c)?RaceUI.Accent:RaceUI.Disabled);RaceUI.Fill(new(b.x+29,b.y+6,4,27),Tint(c));
            RaceUI.Tiny(new(b.x+4,b.y,26,38),"P"+pos,RaceUI.Muted);
            RaceUI.Label(new(b.x+39,b.y+1,cw-43,20),Name(c).Truncate(cw-43),RaceUI.Ink);
            RaceUI.Tiny(new(b.x+39,b.y+19,cw-43,18),s.TeamCode,Home(c)?RaceUI.Accent:RaceUI.Muted);
        }}finally{RaceUI.EndScroll(ref gridScroll);}
        float y=r.height-48;RaceUI.Fill(new(0,y,r.width,48),RaceUI.TitleBar);
        RaceUI.Tiny(new(8,y,65,48),T("OurCars"),RaceUI.Accent);float x=78;
        bool guide=weekend.StrategyAvailable;
        if(guide && TyreStrategyWindow.Link(new(r.width-267,y+9,118,30)))TyreStrategyWindow.Open(manager);
        float space=Math.Min(224,(r.width-x-(guide?270:146))/Math.Max(1,order.Count(Home)));
        foreach(var c in order.Where(Home)){
            var s=Seat(c);
            if(!guide || s.Prescribed)RaceUI.TyreRing(new(x,y+16,16,16),s.StartingTyre);
            else RaceUI.Tiny(new(x,y,18,48),"A",RaceUI.Accent,TextAnchor.MiddleCenter);
            RaceUI.FitLabel(new(x+22,y,space-25,48),$"P{Array.IndexOf(order,c)+1}  {Name(c)} · {T(s.Automatic?"Auto":"Manual")}",RaceUI.Ink);x+=space;
        }
        bool away=manager.map.Parent is AwayVenue;
        if(RaceUI.Button(new(r.width-143,y+9,135,30),away?"Confirm".Translate():T("RaceControl"),RaceUI.Style.Primary)){
            Close(false);
            if(away){if(Find.TickManager.CurTimeSpeed==TimeSpeed.Paused)Find.TickManager.TogglePaused();}
            else{
                var bar=Find.WindowStack.WindowOfType<RaceControlBar>();
                if(bar==null){bar=new RaceControlBar(manager);Find.WindowStack.Add(bar);}
                bar.Locate();
            }
        }
        if(Widgets.CloseButtonFor(r))Close();
    }
}

internal sealed class ResultsWindow:WeekendReport {
    readonly Pawn[] podium;
    readonly string fastestService;
    internal Rect StewardsButton {get;private set;}
    internal ResultsWindow(RaceManager manager):base(manager,WeekendPhase.Complete){
        var bestStop=order.Where(c=>c.PitHistory?.Count>0).OrderBy(c=>c.PitHistory.Min(p=>p.Service)).FirstOrDefault();
        if(bestStop!=null)fastestService="RR_PitFastest".Translate(Name(bestStop),(bestStop.PitHistory.Min(p=>p.Service)/60d).ToString("F2"));
        podium=order.Take(3).Select(c=>Find.Maps.SelectMany(m=>m.mapPawns.AllPawnsSpawned).FirstOrDefault(p=>ColonyDrivers.Key(p)==Seat(c).CompetitorKey)).ToArray();
    }
    public override void DoWindowContents(Rect r){
        if(!Valid()){Close(false);return;}
        RaceUI.FitWindowHeight(this,Mathf.Min(InitialSize.y,124+22+order.Length*26+8+48),300);
        RaceUI.Fill(r,RaceUI.Panel);RaceUI.WindowHeader(new(0,0,r.width,40),"RR_W_Complete".Translate());
        RaceUI.Label(new(290,0,r.width-326,40),fastestService??Meeting(weekend),RaceUI.Muted);
        float width=r.width/podium.Length;
        for(int i=0;i<podium.Length;i++){
            var c=order[i];var s=Seat(c);float x=(podium.Length>=2 && i<2?1-i:i)*width;
            RaceUI.Fill(new(x,40,width-1,84),Home(c)?RaceUI.Home:RaceUI.Surface);
            RaceUI.BigNumber(new(x+3,45,43,68),(i+1).ToString(),RaceUI.Ink,40);
            var pic=new Rect(x+48,53,56,56);RaceUI.Fill(pic,RaceUI.Control);
            string name=Name(c);var pawn=podium[i];
            if(pawn!=null)GUI.DrawTexture(pic,PortraitsCache.Get(pawn,pic.size,Rot4.South));
            else{
                var parts=name.Split(' ',StringSplitOptions.RemoveEmptyEntries);
                RaceUI.Label(pic,string.Concat(parts.Take(2).Select(p=>p[0])),RaceUI.Ink,TextAnchor.MiddleCenter,GameFont.Medium);
            }
            RaceUI.Border(pic,pawn==null?RaceUI.Rule:RaceUI.Accent);RaceUI.Fill(new(pic.x,pic.yMax-3,56,3),Tint(c));
            float text=x+112,space=width-120;
            RaceUI.Label(new(text,44,space,27),"<b>"+name.Truncate(space)+"</b>",RaceUI.Ink);
            RaceUI.Tiny(new(text,72,space,18),s.TeamName+" · "+s.TeamCode,RaceUI.Muted);
            RaceUI.Label(new(text,91,space,25),FinishGap(i),RaceUI.Ink);
            RaceUI.Tiny(new(text,91,space,25),"RR_StartPos".Translate(s.Grid),RaceUI.Muted,TextAnchor.MiddleRight);
        }
        Table(new(0,124,r.width,r.height-172),false);
        float y=r.height-48;RaceUI.Fill(new(0,y,r.width,48),RaceUI.TitleBar);
        if(fastest>=0){var car=weekend.Run.Cars[fastest];RaceUI.Label(new(12,y,r.width-(StewardsWindow.Has(weekend)?447:307),48),T("Fastest")+" · "+Name(car)+" · "+Seat(car).TeamCode+"   "+TimeFor(car),RaceUI.Purple);}
        if(StewardsWindow.Has(weekend) && RaceUI.Button(StewardsButton=new(r.width-417,y+9,134,30),"RR_StewardsOpen".Translate(weekend.Data.Stewards.Cases.Count),RaceUI.Style.Default,"RR_StewardsNote".Translate()))StewardsWindow.Open(manager);
        if(RaceUI.Button(new(r.width-277,y+9,132,30),"RR_History".Translate()))Find.WindowStack.Add(new HistoryWindow(eventId:weekend.Data.EventId));
        if(RaceUI.Button(new(r.width-139,y+9,130,30),manager.WeekendGate==null?"Close".Translate(): "RR_CloseWeekend".Translate(),RaceUI.Style.Primary)){
            if(manager.WeekendGate is {} gate)manager.Cancel(gate);Close(false);
        }
        if(Widgets.CloseButtonFor(r))Close();
    }
}

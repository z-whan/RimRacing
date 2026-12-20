using System;
using System.Linq;
using System.Threading.Tasks;
using RimRacing.Core;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

// One Pit Wall view for the entry desk, the grid and the live race.
// The entry desk owns its short-lived task, never a reference to a live map.
internal sealed partial class TyreStrategyWindow:PitWallWindow {
    internal sealed class Reference {
        internal readonly CalendarRound Round;
        internal readonly HostGeometry Geometry;
        internal readonly Task<(StrategyGuide Guide,double Length)> Calculation;
        internal Reference(CalendarRound round,HostGeometry geometry){
            Round=round;Geometry=geometry;
            var car=DefDatabase<RacingCarDef>.GetNamed("RR_B").ForVersion(round.Rules.Value);
            Calculation=Task.Run(()=>{
                // Rebuild from the frozen primitives, including the actual
                // pit lane. Never touch the gate or its mutable line caches.
                var course=round.Home?geometry?.Build():ChampionshipTracks.Build(round.Track);
                if(course==null)return default;
                var race=new PackRace(course,[car],2,round.Laps,42);
                var sample=new WeekendSeat{Driver=new(0,.75,.75,.75,.5){TrainedTyreManagement=.65}};
                return (race.Planner(sample).Guide(0,round.Laps),course.Track.Length);
            });
        }
    }

    static string G(string name)=>("RR_Guide"+name).Translate();
    static string TyreName(Compound c)=>("RR_"+c).Translate();
    readonly Reference standard;
    readonly RaceManager manager;
    readonly RaceWeekend weekend;
    readonly PitStrategy controls;
    readonly WeekendSeat[] drivers;
    readonly bool spectator;
    int selected;
    Vector2 scroll;
    StrategyGuide guide;
    StintRoute[] rows;
    double length;
    bool failed;
    int nextSample;
    (WeekendPhase phase,bool pre,int id,int laps,PitPhase visit,Compound target,int misses,bool inactive,StintPace? held,int surface,bool over,EntryForecast window) stamp;
    static readonly Compound[] Dry={Compound.Hard,Compound.Medium,Compound.Soft};
    static readonly StintPace[] Modes={StintPace.Conserve,StintPace.Normal,StintPace.Push};

    internal static bool Link(Rect r){
        bool click=Button(r,G("Link"),Style.Default,G("Title"));
        for(int i=0;i<3;i++)Fill(new(r.x+i*r.width/3,r.yMax-2,r.width/3,2),Rubber(Dry[i]));
        return click;
    }
    internal static void Open(RaceManager manager,WeekendSeat initial=null){
        if(manager?.Weekend?.StrategyAvailable!=true || manager.map!=Find.CurrentMap)return;
        var old=Find.WindowStack.WindowOfType<TyreStrategyWindow>();
        if(old!=null)old.Close(false);
        Find.WindowStack.Add(new TyreStrategyWindow(manager,initial));
    }
    TyreStrategyWindow(){
        draggable=true;doCloseX=false;preventCameraMotion=false;
        absorbInputAroundWindow=false;closeOnClickedOutside=false;
    }
    internal TyreStrategyWindow(Reference reference):this(){standard=reference;forcePause=true;}
    TyreStrategyWindow(RaceManager manager,WeekendSeat initial):this(){
        layer=WindowLayer.GameUI;forcePause=false;
        this.manager=manager;weekend=manager.Weekend;controls=new(manager,weekend);
        drivers=weekend.Data.Seats.Where(controls.OwnSeat).OrderBy(s=>s.Driver.Id).ToArray();
        spectator=drivers.Length==0;
        if(spectator)drivers=weekend.Data.Seats.ToArray();
        selected=Math.Max(0,Array.IndexOf(drivers,initial));
        length=weekend.Run.Course.Track.Length;
    }
    int CommandHeight=>standard!=null?0:UI.screenHeight<600?48:64;
    public override Vector2 InitialSize=>new(Math.Min(844,UI.screenWidth-16),Math.Min(82+CommandHeight+ChartHeight(3),UI.screenHeight-24));

    void Show(StrategyGuide forecast){
        guide=forecast;
        // Reserve one comparison for a competitive alternative stop count.
        var routes=guide?.Routes;
        if(routes==null || routes.Length<=3){rows=routes;return;}
        var other=routes.FirstOrDefault(x=>x.Stints.Length!=routes[0].Stints.Length);
        var second=routes[1];
        var third=other==null || other==second?routes[2]:other;
        if(guide.TeamStart is {} planned && planned!=routes[0] && planned!=second && planned!=third){
            if(third==other && planned.Stints.Length==routes[0].Stints.Length)second=other;
            third=planned;
            if(third.Seconds<second.Seconds)(second,third)=(third,second);
        }
        rows=new[]{routes[0],second,third};
    }
    void Sample(int slot,RaceEntry c){
        var window=weekend.ForecastWindow(c,out _);
        var now=(weekend.Data.Phase,weekend.BeforeStart,slot,c.Laps,c.Pit,c.TargetTyre,c.MissedPitEntries,
            c.Inactive,c.HoldPace?(StintPace?)c.PaceMode:null,weekend.Run.SurfaceBand,c.Tyre?.Used>=1000000000,window);
        if(now==stamp && weekend.Run.Ticks<nextSample)return;
        stamp=now;nextSample=weekend.Run.Ticks+(window==EntryForecast.Traffic?60:120);
        Show(weekend.Preview(slot));
    }

    public override void DoWindowContents(Rect r){
        if(standard==null && (manager.map!=Find.CurrentMap || manager.Weekend!=weekend || !weekend.StrategyAvailable)){
            Close(false);return;
        }
        Fill(r,Field);
        float title=WindowHeader(new(0,0,r.width,40),null,standard!=null || weekend.Data.Meeting==MeetingType.FraGrandPrix);
        var heading=new Rect(title,0,r.width-title-157,40);
        bool damp=weekend?.Data.Water>0;
        FitLabel(heading,G("Title")+(damp?"   /   "+"RR9_Damp".Translate((weekend.Data.Water/6d).ToString("F0")):""),Ink,GameFont.Medium);
        if(damp)TooltipHandler.TipRegion(heading,"RR9_Surface".Translate());
        string status=standard!=null?"Reference":spectator?"Spectator":weekend.BeforeStart?"Reference":"Live";
        FitLabel(new(r.width-148,0,108,40),G(status),Accent,GameFont.Tiny,true,TextAnchor.MiddleRight);
        if(Widgets.CloseButtonFor(r)){Close();return;}
        Fill(new(0,40,r.width,42),TitleBar);
        WeekendSeat seat=null;
        RaceEntry car=null;
        if(standard!=null){
            FitLabel(new(16,40,r.width-192,42),FraWindow.RoundName(standard.Round)+" GP   /   "+G("Model"),Ink,GameFont.Small,true);
            if(guide==null && !failed && standard.Calculation.IsCompleted){
                if(standard.Calculation.IsFaulted){
                    Log.Warning("[RimRacing] Strategy preview "+standard.Calculation.Exception.GetBaseException().Message);
                    failed=true;
                }else{
                    var result=standard.Calculation.Result;
                    length=result.Length;Show(result.Guide);failed=guide==null;
                }
            }
        }else{
            ChooseDriver(r.width);
            seat=drivers[selected];int slot=Array.IndexOf(weekend.Data.Seats,seat);
            if(slot<0){Close(false);return;}
            car=weekend.Run.Cars[slot];Sample(slot,car);
            if(!weekend.BeforeStart && car.Tyre!=null)CurrentTyre(r.width,car);
        }
        if(length>0){
            int laps=standard?.Round.Laps??weekend.Data.RaceLaps;
            FitLabel(new(r.width-176,40,160,42),"RR_GuideLayout".Translate(laps,(length*laps/1000).ToString("F2")),
                TeamInk,GameFont.Small,false,TextAnchor.MiddleRight);
        }
        Rect body=new(0,82+CommandHeight,r.width,r.height-82-CommandHeight);
        if(guide==null)
            FitLabel(body,G(failed?"Unavailable":standard==null?"UnavailableDriver":"Preparing"),Muted,GameFont.Small,false,TextAnchor.MiddleCenter);
        else Board(body,car);
        if(standard==null)Commands(new(0,82,r.width,CommandHeight),seat,car);
    }

    void ChooseDriver(float width){
        float w=Math.Min(396,width-192-(weekend.BeforeStart?0:190));
        if(drivers.Length>2){
            if(Button(new(9,46,30,30),"◀",Style.Default,G("Previous")))selected=(selected+drivers.Length-1)%drivers.Length;
            FitLabel(new(43,42,w-72,38),manager.DriverName(drivers[selected].Driver.Id),Ink,GameFont.Small,true,TextAnchor.MiddleCenter);
            if(Button(new(w-24,46,30,30),"▶",Style.Default,G("Next")))selected=(selected+1)%drivers.Length;
            return;
        }
        float step=w/drivers.Length;
        for(int i=0;i<drivers.Length;i++)
            if(Button(new(8+i*step,45,step-4,32),manager.DriverName(drivers[i].Driver.Id),selected==i))selected=i;
    }
    internal static string Life(TyreSet tyre)=>tyre.Used>=1000000000?
        "+"+Math.Ceiling((tyre.Used-1000000000)/1e7)+"%":Math.Ceiling(tyre.Remaining*100)+"%";
    internal static string Condition(TyreSet tyre,PackRace race){
        string life=tyre.Used<1000000000?"RR9_Life".Translate(Life(tyre)).ToString():
            "RR9_Over".Translate(((tyre.Used-1000000000)/1e7).ToString("F1")).ToString();
        double grip=TyreSet.GripAt(tyre.Compound,tyre.Used/1e9,tyre.Endurance,race.Water);
        return life+"\n"+"RR9_Grip".Translate(grip.ToString("P1"),(race.Water/6d).ToString("F0"));
    }
    void CurrentTyre(float w,RaceEntry car){
        var set=car.Tyre;float x=w-362;
        TyreRing(new(x,50,22,22),set.Compound);
        var usage=new Rect(x+29,43,82,19);
        Tiny(usage,set.Used>=1000000000?"RR9_Extra".Translate(Life(set)):"RR9_ShortLife".Translate(Life(set)),set.Remaining<.2?Warn:Ink);
        Tiny(new(x+105,43,71,19),G(car.PaceMode.ToString()),Muted,TextAnchor.MiddleRight);
        if(set.Used>=1000000000){
            double grip=TyreSet.GripAt(set.Compound,set.Used/1e9,set.Endurance,weekend.Run.Water);
            Tiny(new(x+29,60,146,19),"RR9_GripNow".Translate(grip.ToString("P1")),Warn);
        }else Meter(new(x+29,67,146,4),set.Remaining,set.Remaining<.2?Warn:Rubber(set.Compound));
        TooltipHandler.TipRegion(new(x,41,180,38),Condition(set,weekend.Run)+"\n"+G("Tread"));
    }

    void Commands(Rect r,WeekendSeat seat,RaceEntry c){
        Fill(r,TitleBar);Fill(new(0,r.y,r.width,1),Rule);
        bool pre=weekend.BeforeStart;
        if(spectator || !controls.OwnSeat(seat) || seat.Withdrawn || (weekend.Data.RaceSession && c.Inactive)){
            FitLabel(r,G("ReadOnly"),Muted,GameFont.Small,false,TextAnchor.MiddleCenter);return;
        }
        float name=Math.Min(r.width*.19f,143);
        float right=Math.Min(r.width*.22f,172);
        var header=new Rect(14,r.y,name-18,r.height);
        FitLabel(header,G(pre?"Select":"Pace"),Ink,GameFont.Small,true);
        TooltipHandler.TipRegion(header,G(pre?"SelectTip":"PaceTip"));
        float step=(r.width-name-right-12)/4;
        for(int i=0;i<4;i++){
            var option=new Rect(name+step*i,r.center.y-18,step-5,37);
            bool auto=i==0;
            bool on=pre?auto?!seat.Prescribed:seat.Prescribed && seat.StartingTyre==Dry[i-1]:
                auto?!c.HoldPace:c.HoldPace && c.PaceMode==Modes[i-1];
            string title=auto?G("Auto"):pre?TyreName(Dry[i-1]):G(Modes[i-1].ToString());
            if(Button(option,title,on?Style.On:Style.Default,G(pre?"SelectTip":"PaceTip"),
                    !auto && pre?Rubber(Dry[i-1]):null) && !on){
                if(pre)weekend.SelectStart(c.Id,auto?null:Dry[i-1]);
                else if(controls.CanCommand(c))weekend.SelectPace(c.Id,auto?null:Modes[i-1]);
                nextSample=0;
            }
        }
        var pit=new Rect(r.width-right,r.center.y-18,right-12,37);
        string label=G(seat.Automatic?"AutoPit":"ManualPit");
        if(pre)FitLabel(pit,label,Muted,GameFont.Tiny,false,TextAnchor.MiddleCenter);
        else if(Button(pit,label+" ▾",controls.IsOpen(c)))controls.StrategyMenu(c);
    }
}

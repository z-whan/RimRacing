using System;
using System.Linq;
using UnityEngine;
using Verse;
using RimRacing.Core;
namespace RimRacing.Integration;

internal sealed class DriverDashboard:PitWallWindow {
    internal override bool IsHud=>true;
    internal override float HeaderStripeHeight=>34;
    readonly RaceManager manager;
    readonly PitStrategy strategy;
    readonly RaceWeekend weekend;
    readonly PackRace initialRace;
    readonly bool spectator;
    int selected,rank,rankTick=-100;
    bool following,fastest;
    TimedLap last,best;
    PackRace rankedRace;
    Vector3 cameraTarget;
    internal static string T(string key)=>("RR_Dash"+key).Translate();
    internal DriverDashboard(RaceManager manager){
        this.manager=manager;weekend=manager.Weekend;initialRace=manager.Pack;strategy=new(manager,weekend);
        spectator=weekend!=null && !weekend.Data.Seats.Any(strategy.OwnSeat);
        selected=Identity(Choices()[0]);draggable=true;doCloseX=false;forcePause=false;
        absorbInputAroundWindow=false;preventCameraMotion=false;layer=WindowLayer.GameUI;
    }
    public override Vector2 InitialSize=>new(380,350);
    internal bool Displays(RaceManager m)=>manager==m && manager.Weekend==weekend && (weekend!=null || initialRace==m.Pack);
    protected override void SetInitialSizeAndPosition(){
        var area=RaceControlBar.ReportArea;
        windowRect=new Rect(Math.Max(2,area.xMax-InitialSize.x-2),Math.Clamp(area.yMax-InitialSize.y,4,100),InitialSize.x,InitialSize.y);
    }
    internal static int Identity(RaceEntry c)=>c.Driver?.Profile.Id??c.Id;
    RaceEntry[] Choices(){
        var all=manager.Pack.Cars;
        if(spectator)return all;
        var home=all.Where(c=>weekend?.Data.Seats[c.Id].TeamId==ColonyTeam.Id).ToArray();
        return home.Length==0?all:home;
    }
    internal int Selected=>selected;
    internal void Next(){var choices=Choices();Select(choices[(Array.FindIndex(choices,c=>Identity(c)==selected)+1)%choices.Length]);}
    internal void Select(RaceEntry c){selected=Identity(c);rankTick=-100;if(following)Locate();}
    RaceEntry Subject=>manager.Pack?.Cars.FirstOrDefault(c=>Identity(c)==selected);
    Vector3 WorldPosition(RaceEntry car){
        var p=manager.RenderPose(car).P;
        return new(manager.RaceOrigin.x+(float)p.X,0,manager.RaceOrigin.z+(float)p.Z);
    }
    internal void Locate(){
        if(manager.map!=Find.CurrentMap || Subject is not {} car)return;
        cameraTarget=WorldPosition(car);
        Find.CameraDriver.JumpToCurrentMapLoc(cameraTarget);
    }
    internal void ToggleFollow(){following=!following;if(following)Locate();}
    public override void WindowUpdate(){
        base.WindowUpdate();
        if(manager.map!=Find.CurrentMap || manager.Pack==null || manager.Weekend!=weekend || weekend==null && manager.Pack!=initialRace){Close();return;}
        if(following && Subject is {} car){
            // Follow the rendered car between map cells, preserving the player's zoom.
            float blend=1f-Mathf.Exp(-24f*Time.unscaledDeltaTime);
            cameraTarget=Vector3.Lerp(cameraTarget,WorldPosition(car),blend);
            Find.CameraDriver.JumpToCurrentMapLoc(cameraTarget);
        }
    }
    public override void DoWindowContents(Rect r){
        var race=manager.Pack;var c=Subject;
        if(c==null || !manager.TryTelemetry(c.Id,out var v))return;
        var seat=weekend?.Data.Seats[c.Id];var tyre=c.Tyre;
        if(rankedRace!=race || rankTick>race.Ticks || race.Ticks-rankTick>=10){
            rankTick=race.Ticks;rankedRace=race;
            rank=Array.FindIndex((weekend?.Order()??race.Order()).ToArray(),a=>a.Id==c.Id)+1;
            bool qualifying=weekend?.IsQualifying==true;
            last=(qualifying?seat?.Qualifying:seat?.Race)?.LastOrDefault();best=seat?.Best(qualifying);
            fastest=best!=null && weekend.Data.Seats.All(s=>!(s.Best(qualifying)?.Seconds<best.Seconds));
        }
        string name=c.Driver==null?"#"+(c.Id+1):manager.DriverName(selected);
        var spec=race.Models[c.Model];var model=DefDatabase<RacingCarDef>.GetNamedSilentFail(spec.Id);
        RaceUI.Fill(r,RaceUI.Panel);RaceUI.Fill(new(0,0,r.width,34),RaceUI.TitleBar);
        RaceUI.Fill(new(0,0,4,34),StandingsWindow.TeamColor(race,c,weekend));
        RaceUI.Label(new(10,0,106,34),"<b>"+name.Truncate(104)+"</b>",RaceUI.Ink);
        string info=$"{seat?.TeamCode??spec.Id} · {model?.LabelCap.ToString()??spec.Id} · {RaceUI.T("Lap")} {Math.Min(c.Laps+1,race.Laps)}/{race.Laps}";
        RaceUI.Tiny(new(117,0,184,34),info,RaceUI.Muted);RaceUI.Label(new(300,0,49,34),"P"+rank,RaceUI.Ink,TextAnchor.MiddleRight,GameFont.Medium);
        for(int i=0;i<15;i++)RaceUI.Fill(new(10+i*24.2f,42,21,9),v.Rpm/v.Redline>=.40+i*.039?(i<6?RaceUI.Accent:i<11?RaceUI.Yellow:RaceUI.Red):RaceUI.Track);
        void Pedal(float x,double demand,Color color){
            var b=new Rect(x,59,13,108);RaceUI.Fill(b,RaceUI.Field);
            float h=(float)demand*106;RaceUI.Fill(new(x+1,b.yMax-h-1,11,h),color);RaceUI.Border(b,RaceUI.Rule);
        }
        Pedal(10,v.Inputs.Throttle,RaceUI.Accent);Pedal(27,v.Inputs.Brake,RaceUI.Red);
        RaceUI.Fill(new(49,59,1,108),RaceUI.Rule);RaceUI.Fill(new(248,59,1,108),RaceUI.Rule);
        RaceUI.Tiny(new(52,62,77,21),T("Gear"),RaceUI.Muted,TextAnchor.MiddleCenter);
        RaceUI.BigNumber(new(52,82,77,72),v.Gear<0?"R":v.Gear==0?"N":v.Gear.ToString(),RaceUI.Accent,62);
        RaceUI.BigNumber(new(128,62,110,55),$"{RimRacingMod.SpeedKmh(v.Speed):F0}",RaceUI.Ink,44,TextAnchor.MiddleRight);
        RaceUI.Tiny(new(128,116,110,18),"km/h",RaceUI.Muted,TextAnchor.MiddleRight);
        RaceUI.Label(new(128,140,110,22),$"{v.Rpm:N0} RPM",RaceUI.Muted,TextAnchor.MiddleRight);
        RaceUI.Tiny(new(255,55,115,18),T("Throttle")+"  "+v.Inputs.Throttle.ToString("P0"),RaceUI.Accent);
        RaceUI.Tiny(new(255,72,115,18),T("Brake")+"  "+v.Inputs.Brake.ToString("P0"),RaceUI.Red);
        double k=v.Inputs.Curvature;
        RaceUI.Tiny(new(255,91,115,22),RaceUI.T("Steering")+" "+(Math.Abs(k)<.003?"—":(k>0?"◀":"▶")+$" {Math.Abs(k):F2} /m"),RaceUI.Muted);
        RaceUI.Fill(new(255,116,115,8),RaceUI.Track);float span=(float)Math.Min(1,Math.Abs(k)/.06)*57;
        RaceUI.Fill(new(k>0?312-span:312,116,span,8),RaceUI.Accent);RaceUI.Fill(new(312,114,1,12),RaceUI.Ink);
        if(tyre!=null){
            RaceUI.TyreRing(new(255,138,16,16),tyre.Compound);
            RaceUI.Tiny(new(275,133,52,25),("RR_"+tyre.Compound).Translate(),RaceUI.Ink);
            var ink=tyre.Remaining<.35?RaceUI.Warn:RaceUI.Rubber(tyre.Compound);
            RaceUI.Tiny(new(319,133,51,25),TyreStrategyWindow.Life(tyre),ink,TextAnchor.MiddleRight);
            TooltipHandler.TipRegion(new(255,133,115,34),TyreStrategyWindow.Condition(tyre,race));
            RaceUI.Meter(new(255,163,115,4),tyre.Remaining,ink);
        }
        double? delta=last?.Valid==true && best!=null?last.Seconds-best.Seconds:null;
        void TimeCell(int i,string title,string value,Color ink){
            float x=10+120*i;if(i>0)RaceUI.Fill(new(x,178,1,36),RaceUI.Rule);
            RaceUI.Tiny(new(x+6,174,112,18),title,RaceUI.Muted);
            RaceUI.Label(new(x+6,191,112,24),"<b>"+value+"</b>",ink);
        }
        RaceUI.Fill(new(10,173,360,1),RaceUI.Rule);RaceUI.Fill(new(10,218,360,1),RaceUI.Rule);
        TimeCell(0,RaceUI.T("Last"),last?.Seconds.ToString("F3")??"—",last?.Valid==false?RaceUI.Bad:RaceUI.Ink);
        TimeCell(1,RaceUI.T("Best"),best?.Seconds.ToString("F3")??"—",fastest?RaceUI.Purple:RaceUI.Ink);
        TimeCell(2,"Δ",delta?.ToString("+0.000;-0.000;0.000")??"—",delta==null?RaceUI.Muted:delta<=0?RaceUI.Good:RaceUI.Bad);
        TooltipHandler.TipRegion(new Rect(250,174,120,44),T("LapDelta"));
        RaceUI.Fill(new(10,229,8,8),RaceUI.FlagColor(weekend));
        RaceUI.Tiny(new(24,219,248,26),(weekend==null?"":StandingsWindow.FlagText(weekend).Split('·',':','：')[0].Trim()+" · ")+T(v.State.ToString()),RaceUI.Ink);
        if(c.BlueFor!=0)RaceUI.Tag(new(273,222,98,20),"BLUE",new Color(.32f,.64f,1f));
        else if(c.Pit!=PitPhase.Track)RaceUI.Tag(new(273,222,98,20),T(c.Pit.ToString()),RaceUI.Warn);
        if(RaceUI.Button(new(10,252,117,28),T("Switch")))Next();
        if(RaceUI.Button(new(131,252,117,28),T("Locate")))Locate();
        if(RaceUI.Button(new(252,252,118,28),T("Follow"),following))ToggleFollow();
        bool eligible=strategy.CanCommand(c);
        string reason=eligible?null:weekend?.Data.Phase!=WeekendPhase.Race?"RR_PitRaceOnly".Translate().ToString():
            seat==null || !strategy.OwnSeat(seat)?"RR_PitNotEntrant".Translate().ToString():"RR_PitCarUnavailable".Translate().ToString();
        string pitLabel="RR_DashPitButton".Translate();
        if(eligible && c.Pit!=PitPhase.Track)pitLabel+=" · "+T(c.Pit.ToString())+" → "+("RR_"+c.TargetTyre).Translate();
        bool guide=weekend?.StrategyAvailable==true && (spectator || strategy.OwnSeat(seat));
        if(guide && TyreStrategyWindow.Link(new(10,286,111,28)))TyreStrategyWindow.Open(manager,seat);
        if(RaceUI.Button(guide?new Rect(125,286,245,28):new Rect(10,286,360,28),pitLabel,!eligible?RaceUI.Style.Disabled:
            c.Pit!=PitPhase.Track || strategy.IsOpen(c)?RaceUI.Style.On:RaceUI.Style.Default,reason))strategy.StrategyMenu(c);
        string age=tyre!=null && race.Version>=SimulationVersion.GrandPrix?"RR9_Age".Translate(Math.Max(0,c.Laps-tyre.FittedLap)).ToString():"";
        RaceUI.TinyFit(new(10,317,360,24),string.Join(" · ",new[]{seat?.TeamName,age,"RR9_Stops".Translate(c.PitStops).ToString()}.Where(s=>!string.IsNullOrEmpty(s))),RaceUI.Muted);
        TooltipHandler.TipRegion(new Rect(10,0,270,34),name+" · "+(seat?.TeamName??spec.Id));
        if(Widgets.CloseButtonFor(r))Close();
    }
}

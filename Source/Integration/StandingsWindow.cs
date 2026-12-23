using System;
using System.Linq;
using System.Collections.Generic;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed class StandingsWindow : PitWallWindow
{
    internal override bool IsHud=>true;
    internal override float HeaderStripeHeight=>34;
    private readonly RaceManager manager;
    private PackRace race;
    bool DeferredVisit(RaceEntry c)=>race.Version>=SimulationVersion.GrandPrix
        ? c.Visit?.Deferred==true : c.MissedPitEntries>0;
    private readonly RaceWeekend weekend;
    private readonly PitStrategy strategy;
    private RaceEntry[] order;
    string[] codes,fullNames;
    string ShortName(RaceEntry c){
        codes??=DriverText.Codes(race.Cars.OrderBy(x=>x.Id).Select(x=>{
            var seat=weekend?.Data.Seats[x.Id];
            var pro=FraOffice.Current?.ProfessionalOf(seat?.CompetitorKey);
            string label=seat?.DriverLabel??Name(x);
            bool pinyin=pro?.ChineseName!=null && pro.Name==label;
            if(!pinyin)label=Name(x);
            if(label.StartsWith(RaceUI.T("LoanDriver")+" ",StringComparison.Ordinal))label="#"+(x.Id+1);
            return (label,pinyin);
        }));
        return codes[c.Id];
    }
    private TimedLap[] best;
    private int fastest=-1,refreshed=-12;
    private WeekendPhase? shownPhase;
    private Vector2 scroll;
    private const float Row=22;
    bool Full=>weekend!=null && manager.FullTower;
    bool intervals;
    int page {get=>manager.TowerPage;set=>manager.TowerPage=value;}
    float since;
    static readonly string[] RacePages={"Gap","Interval","Tyre","PitStops","Best"},QualPages={"Best","Gap"};
    bool HasStrategy=>Full && weekend?.Data.Phase==WeekendPhase.Race && weekend.Data.Seats.Any(strategy.OwnSeat);
    bool HasRotation=>!Full && weekend!=null && weekend.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted);
    public override Vector2 InitialSize=>new(Math.Min(UI.screenWidth-10,Full?600:300),Math.Min(UI.screenHeight-70,100+(HasStrategy?42:HasRotation?24:0)+race.Cars.Length*Row));
    // Only explicit local sandbox callers supply a seat. Official sessions
    // always require the frozen championship invitation, including in dev mode.
    internal StandingsWindow(RaceManager manager,WeekendSeat sandboxSeat):this(manager){
        if(manager.map.Parent is not AwayVenue && weekend?.Data.Meeting==MeetingType.Legacy)strategy=new(manager,weekend,sandboxSeat);
    }
    internal void ToggleMode(){
        if(weekend==null)return;
        manager.FullTower=!Full;
        var size=InitialSize;windowRect.width=size.x;windowRect.height=size.y;
        windowRect.x=Mathf.Clamp(windowRect.x,0,UI.screenWidth-size.x);
        windowRect.y=Mathf.Clamp(windowRect.y,0,UI.screenHeight-size.y);
    }
    internal static Color TeamColor(PackRace race,RaceEntry c,RaceWeekend weekend){
        var seat=weekend?.Data.Seats[c.Id];
        return seat?.TeamColor is int rgb?TeamRegistry.Tint(rgb):seat?.TeamId==ColonyTeam.Id?ColonyTeam.Paint(0):Color.HSVToRGB(((seat?.TeamOrder??c.Model)*.618034f)%1,.58f,.95f);
    }
    public StandingsWindow(RaceManager manager){
        this.manager=manager;manager.RememberTower();race=manager.Pack;weekend=manager.Weekend;strategy=new(manager,weekend);
        doCloseX=false;draggable=true;forcePause=false;absorbInputAroundWindow=false;
        preventCameraMotion=false;closeOnClickedOutside=false;layer=WindowLayer.GameUI;
    }
    protected override void SetInitialSizeAndPosition(){
        var size=InitialSize;windowRect=new Rect(10,weekend==null?40:74,size.x,size.y);
    }
    internal void Focus(RaceEntry c)=>CameraJumper.TryJump(manager.RaceOrigin+new IntVec3((int)c.Pose.P.X,0,(int)c.Pose.P.Z),manager.map);
    internal DriverDashboard OpenDashboard(){
        var previous=Find.WindowStack.WindowOfType<DriverDashboard>();previous?.Close();
        var panel=new DriverDashboard(manager);Find.WindowStack.Add(panel);return panel;
    }
    // A seated colonist is held by the cockpit and is absent from FreeColonistsSpawned.
    Pawn Pilot(WeekendSeat seat)=>manager.Members.FirstOrDefault(m=>m.Driver && m.Id==seat.Driver.Id)?.Pawn
        ??RaceWindows.Driver(seat.CompetitorKey);
    string Name(RaceEntry c){
        fullNames??=race.Cars.OrderBy(x=>x.Id).Select(x=>{
            var seat=weekend?.Data.Seats[x.Id];
            if(seat?.TeamId==ColonyTeam.Id && Pilot(seat)?.Name?.ToStringFull is string full)
                return full;
            return x.Driver==null?$"#{x.Id+1}":manager.DriverName(x.Driver.Profile.Id);
        }).ToArray();
        return fullNames[c.Id];
    }
    static string Seconds(TimedLap lap)=>lap?.Seconds.ToString("F3")??"—";
    internal static string FlagText(RaceWeekend w){
        var c=w.Data.Control;
        if(!w.Active && w.Flag!=MarshalFlag.Finished)return ("RR_W_"+w.Data.Phase).Translate();
        if(c.Red)return (c.Occupied?"RR_FlagOccupied":c.ClearanceCar>=0?"RR_FlagClearance":"RR_FlagSafe").Translate();
        if(c.Restart>0 && w.Active)return "RR_FlagRestart".Translate();
        if(w.Flag==MarshalFlag.Yellow)return "RR_FlagYellow".Translate(string.Join(", ",Enumerable.Range(0,3).Where(i=>c.SectorHold[i]>0).Select(i=>i+1)));
        return (w.Flag==MarshalFlag.Finished?"RR_FlagFinished":"RR_FlagGreen").Translate();
    }
    static string Status(EntryStatus s)=>s==EntryStatus.DNS?"RR_HistDNS".Translate().ToString():RaceUI.T(s.ToString());
    internal bool OrderPit(RaceEntry c,Compound? tyre)=>strategy.OrderPit(c,tyre);
    internal void SetAutomatic(RaceEntry c,bool automatic)=>strategy.SetAutomatic(c,automatic);
    internal void StrategyMenu(RaceEntry c)=>strategy.StrategyMenu(c);
    public override void DoWindowContents(Rect rect){
        if(manager.map!=Find.CurrentMap){manager.LeaveTower((object)weekend??race);Close();return;}
        if(weekend!=manager.Weekend || manager.Pack==null || weekend==null && race!=manager.Pack){Close();return;}
        if(race!=manager.Pack){race=manager.Pack;codes=fullNames=null;order=null;scroll=Vector2.zero;}
        var phase=weekend?.Data.Phase;
        bool q=weekend?.IsQualifying==true, final=phase==WeekendPhase.Complete;
        if(phase!=shownPhase || order==null){
            if(manager.TowerPagePhase!=phase){page=0;manager.TowerPagePhase=phase;}
            since=Time.realtimeSinceStartup;windowRect.height=InitialSize.y;
        }
        if(order==null || phase!=shownPhase || race.Ticks-refreshed>=12 || race.Finished && race.Ticks!=refreshed){
            order=(weekend?.Order()??race.Order()).ToArray();refreshed=race.Ticks;shownPhase=phase;
            if(weekend!=null){
                best=weekend.Data.Seats.Select(s=>s.Best(q)).ToArray();
                fastest=order.Where(c=>best[c.Id]!=null).OrderBy(c=>best[c.Id].Seconds).ThenBy(c=>best[c.Id].End).Select(c=>c.Id).DefaultIfEmpty(-1).First();
            }
        }
        var leader=order[0];
        var dash=Find.WindowStack.WindowOfType<DriverDashboard>();
        bool controls=phase==WeekendPhase.Race && weekend.Data.Seats.Any(strategy.OwnSeat);
        bool rotating=HasRotation;
        RaceUI.Fill(rect,RaceUI.Panel);
        string title=phase.HasValue?("RR_W_"+phase).Translate().ToString():RaceUI.T("Race");
        float titleX=RaceUI.WindowHeader(new(0,0,rect.width,34),null,compact:!Full);
        float right=rect.width-28;
        if(Full){
            right-=84;if(RaceUI.Button(new(right,5,80,24),DriverDashboard.T("Open"),dash!=null)){
                if(dash!=null)dash.Close();else OpenDashboard();
            }
            if(weekend.StrategyAvailable){
                right-=80;
                if(TyreStrategyWindow.Link(new(right,5,76,24)))TyreStrategyWindow.Open(manager);
            }
        }
        if(weekend!=null){
            right-=70;
            if(RaceUI.Button(new(right,5,67,24),RaceUI.T(Full?"Collapse":"DataMode"))){
                ToggleMode();return;
            }
        }
        string counter=q?TimeSpan.FromSeconds(weekend.Remaining/60d).ToString(@"mm\:ss"):$"{Math.Min(leader.Laps+1,race.Laps)} / {race.Laps}";
        if(Full && !q)counter=final?$"{race.Laps} · {RaceUI.T("Finished")}":RaceUI.T("Lap")+" "+counter;
        // Keep long translated phase names out of the counter and controls.
        float counterWidth=Full?145:63;
        var tr=new Rect(titleX,0,right-counterWidth-titleX,34);
        RaceUI.Label(tr,title.Truncate(tr.width),RaceUI.Ink);TooltipHandler.TipRegion(tr,title);
        RaceUI.Label(new(right-counterWidth,0,counterWidth-4,34),counter,RaceUI.Ink,TextAnchor.MiddleRight,Full?GameFont.Medium:GameFont.Small);
        string pit=race.Course.Pit!=null?"RR_PitReady".Translate().ToString():manager.ActivePitStatus??"RR_PitAbsent".Translate().ToString();
        RaceUI.FlagBand(new(0,34,rect.width,22),weekend,Full || weekend==null?pit:null);
        float y=56;
        var pages=q?QualPages:RacePages;
        if(rotating){
            float now=Time.realtimeSinceStartup;
            float duration=page==0?(q?10:14):6;
            if(!manager.PinTower && now-since>=duration){page=(page+1)%pages.Length;since=now;duration=page==0?(q?10:14):6;}
            RaceUI.Tiny(new(8,y,69,22),RaceUI.T(pages[page]),RaceUI.Ink);
            for(int i=0;i<pages.Length;i++){
                var dot=new Rect(81+i*19,y,18,22);RaceUI.Fill(new(dot.x,y+10,14,3),i==page?RaceUI.Accent:RaceUI.Rule);
                if(Widgets.ButtonInvisible(dot)){page=i;since=now;}
            }
            var pin=new Rect(rect.width-81,y+2,74,18);
            RaceUI.Tag(pin,RaceUI.T(manager.PinTower?"Pinned":"AutoRotate"),manager.PinTower?RaceUI.Accent:RaceUI.Muted);
            if(Widgets.ButtonInvisible(pin)){manager.PinTower=!manager.PinTower;since=now;}
            RaceUI.Meter(new(0,y+22,rect.width,2),manager.PinTower?1:1-(now-since)/duration,manager.PinTower?RaceUI.Disabled:RaceUI.Accent);y+=24;
        }
        RaceUI.Fill(new(8,y+7,8,8),RaceUI.Purple);RaceUI.Tiny(new(23,y,65,22),RaceUI.T("Fastest"),RaceUI.Purple);
        if(fastest>=0){
            RaceUI.Label(new(85,y,rect.width-160,22),(Name(race.Cars[fastest])+" · "+weekend.Data.Seats[fastest].TeamCode).Truncate(rect.width-160),RaceUI.Ink);
            RaceUI.Label(new(rect.width-75,y,67,22),Seconds(best[fastest]),RaceUI.Purple,TextAnchor.MiddleRight);
        }
        y+=22;
        string rotatingKey=rotating?pages[page]:"Gap";
        string[] keys=Full?(q?new[]{"Pos","Team","Driver","Best","Last","Gap","State","Attempt"}:
            final?new[]{"Pos","Team","Driver","Change","Gap","Best","Stops","State"}:
            new[]{"Pos","Team","Driver",intervals?"Interval":"Gap","Tyre","Stops","Best","State"}):
            weekend!=null && !q && !final?new[]{"Pos","Team","Driver",rotatingKey,"Ring"}:new[]{"Pos","Team","Driver",rotatingKey};
        var outer=new Rect(0,y+22,rect.width,rect.height-y-22-(controls && Full?42:0));
        float width=RaceUI.ContentWidth(outer,order.Length*Row);
        float[] widths=Full?(q?new float[]{26,50,0,74,74,64,62,44}:final?new float[]{26,50,0,44,66,74,40,64}:new float[]{26,50,0,64,76,40,74,66}):
            keys.Length==5?new float[]{24,46,0,74,16}:new float[]{24,46,0,86};
        widths[2]=width-16-widths.Sum()-4*(keys.Length-1);
        var edges=new float[widths.Length];edges[0]=8;
        for(int i=1;i<edges.Length;i++)edges[i]=edges[i-1]+widths[i-1]+4;
        Rect Cell(int i,float top)=>new(edges[i],top,widths[i],Row);
        RaceUI.Fill(new(0,y,rect.width,22),RaceUI.Stripe);
        for(int i=0;i<keys.Length;i++){
            var cell=Cell(i,y);bool toggle=Full && !q && !final && i==3;
            RaceUI.Tiny(cell,keys[i]=="Ring"?"":RaceUI.T(keys[i])+(toggle?" ↔":""),RaceUI.Muted);
            if(toggle && Widgets.ButtonInvisible(cell))intervals=!intervals;
        }
        RaceUI.BeginScroll(outer,ref scroll,order.Length*Row);
        try{
            for(int n=0;n<order.Length;n++){
                var c=order[n];var seat=weekend?.Data.Seats[c.Id];var row=new Rect(0,n*Row,width,Row);
                bool home=seat!=null && strategy.OwnSeat(seat);
                RaceUI.RowBackground(row,n,home,dash?.Selected==DriverDashboard.Identity(c));
                for(int i=0;i<keys.Length;i++){
                    var cell=Cell(i,row.y);string key=keys[i],val="—";var ink=RaceUI.Ink;
                    bool tag=false,tiny=false;
                    switch(key){
                        case "Pos":
                            if(c.BlueFor>0 && !q){val=(n+1)+" ⚑";ink=new Color(.32f,.64f,1f);break;}
                            val=n<3?"<b>"+(n+1)+"</b>":(n+1).ToString();break;
                        case "Team":
                            RaceUI.Fill(new(cell.x,cell.y+4,3,14),TeamColor(race,c,weekend));cell.xMin+=7;
                            val=seat?.TeamCode??race.Models[c.Model].Id;tiny=true;ink=home?RaceUI.Accent:RaceUI.TeamInk;break;
                        case "Driver":
                            if(Full && seat?.TeamId==ColonyTeam.Id && Pilot(seat) is {} pawn){
                                if(RaceWindows.Link(cell,Name(c)))RaceWindows.OpenDriver(pawn);
                                continue;
                            }
                            val=(Full?Name(c):ShortName(c)).Truncate(cell.width);break;
                        case "Gap":case "Interval":
                            if(n==0){val=Full?"—":RaceUI.T(q?"Pole":"Leader");tiny=true;ink=RaceUI.Muted;}
                            else if(q){if(best[c.Id]!=null && best[leader.Id]!=null)val=$"+{best[c.Id].Seconds-best[leader.Id].Seconds:F3}";}
                            else val=Gap(race,c,key=="Interval"?order[n-1]:leader,seat?.Status==EntryStatus.Lapped && key=="Gap");
                            break;
                        case "Best":val=Seconds(best?[c.Id]);if(c.Id==fastest)ink=RaceUI.Purple;break;
                        case "Last":var last=seat.Qualifying.LastOrDefault(l=>l.Number>1);val=last?.Valid==false?RaceUI.T("Invalid"):Seconds(last);if(last?.Valid==false)ink=RaceUI.Bad;break;
                        case "Attempt":val=$"{(c.Inactive?Math.Max(0,c.Laps-1):Math.Min(c.Laps,2))}/2";break;
                        case "Stops":val=c.PitStops.ToString();break;
                        case "PitStops":val=(c.Pit==PitPhase.Track?"":("RR_Pit"+c.Pit).Translate()+" ")+string.Join("›",c.Stints?.Select(t=>t.ToString()[0])??Enumerable.Empty<char>())+" · "+c.PitStops;tiny=true;if(c.Pit!=PitPhase.Track)ink=RaceUI.Warn;break;
                        case "Change":int gain=seat.Grid-n-1;val=gain>0?"▲"+gain:gain<0?"▼"+(-gain):"—";ink=gain>0?RaceUI.Good:gain<0?RaceUI.Bad:RaceUI.Muted;break;
                        case "Tyre":case "Ring":
                            if(c.Tyre!=null && (key=="Tyre" || rotatingKey!="Tyre")){
                                const float d=16;RaceUI.TyreRing(new(cell.x,cell.center.y-d/2,d,d),c.Tyre.Compound);
                                TooltipHandler.TipRegion(cell,TyreStrategyWindow.Condition(c.Tyre,race));
                                cell.xMin+=19;val=TyreStrategyWindow.Life(c.Tyre);if(c.Tyre.Remaining<.35)ink=RaceUI.Warn;
                            }
                            if(key=="Ring")continue;break;
                        case "State":
                            ink=RaceUI.Muted;tiny=true;
                            if(!q && c.Pit!=PitPhase.Track){tag=true;val=(c.Pit==PitPhase.Requested && DeferredVisit(c)?"RR_PitNextLap":"RR_Pit"+c.Pit).Translate();ink=c.Pit==PitPhase.Requested?RaceUI.Warn:RaceUI.Accent;}
                            else if(!q && c.BlueFor!=0){val="BLUE";tag=true;ink=new Color(.32f,.64f,1f);}
                            else if(seat.Status!=EntryStatus.Running)val=Status(seat.Status);
                            else if(q){tag=c.Laps>0 && !seat.Dirty;val=RaceUI.T(c.Laps==0?(race.Ticks<c.Launch?"Waiting":"Out"):seat.Dirty?"Invalid":"Flying");if(tag)ink=RaceUI.Accent;}
                            else val="L"+Math.Min(c.Laps+1,race.Laps);
                            break;
                    }
                    if(tag)RaceUI.Tag(new(cell.x,cell.y+2,cell.width,18),val,ink);
                    else if(tiny)RaceUI.Tiny(cell,val,ink);else RaceUI.Label(cell,val,ink);
                }
                string pitDetail="";
                if(c.Pit==PitPhase.Requested)pitDetail="\n"+(DeferredVisit(c)?"RR_PitMissed":"RR_PitCall").Translate()+" · "+("RR_"+c.TargetTyre).Translate();
                if(Prefs.DevMode && race.PitEstimates.TryGetValue(c.Id,out var estimate))
                    pitDetail+="\n"+"RR_PlannerStrategy".Translate(("RR_"+estimate.Tyre).Translate(),estimate.Ahead.ToString("F0"),
                        estimate.Laps.ToString("F1"),estimate.NoStop.ToString("F1"),estimate.Stay.ToString("F1"),
                        estimate.Box.ToString("F1"),estimate.Loss.ToString("F1"),estimate.Queue.ToString("F1"));
                TooltipHandler.TipRegion(row,Name(c)+pitDetail+(seat!=null && !q?"  ·  "+RaceUI.T(seat.Automatic?"Auto":"Manual"):""));
                if(controls && home && !c.Inactive && Event.current.type==EventType.MouseDown && Event.current.button==1 && Mouse.IsOver(row)){
                    Event.current.Use();StrategyMenu(c);
                }else if(Widgets.ButtonInvisible(row)){Focus(c);(dash??OpenDashboard()).Select(c);}
            }
        }finally{RaceUI.EndScroll(ref scroll);}
        if(Full && controls){
            var homeCars=race.Cars.Where(c=>strategy.OwnSeat(weekend.Data.Seats[c.Id])).ToArray();
            for(int i=0;i<homeCars.Length;i++){
                var c=homeCars[i];var seat=weekend.Data.Seats[c.Id];float bw=(rect.width-12)/homeCars.Length;
                var box=new Rect(8+i*bw,rect.height-35,bw-4,28);
                if(RaceUI.Button(box,Name(c)+" · "+RaceUI.T(seat.Automatic?"Auto":"Manual")+(c.Pit==PitPhase.Requested?" · BOX → "+c.TargetTyre.ToString()[0]:"")+" ▾",c.Inactive?RaceUI.Style.Disabled:strategy.IsOpen(c)?RaceUI.Style.On:RaceUI.Style.Default,c.Inactive?Status(seat.Status):null))StrategyMenu(c);
                RaceUI.Fill(new(box.x+3,box.y+6,3,16),TeamColor(race,c,weekend));
            }
        }
        if(Widgets.CloseButtonFor(rect))Close();
    }
    internal static string Gap(PackRace race,RaceEntry c,RaceEntry ahead,bool classifiedLapped){
        double distance=ahead.S-c.S;
        if(distance>=race.Course.Track.Length || classifiedLapped)return "+"+Math.Max(1,(int)(distance/race.Course.Track.Length))+"L";
        int gate=c.NextGate-1;
        if(gate<0 || ahead.NextGate<=gate || c.GateTimes==null || ahead.GateTimes==null || gate>=c.GateTimes.Length || gate>=ahead.GateTimes.Length)return "—";
        return $"+{Math.Max(0,c.GateTimes[gate]-ahead.GateTimes[gate]):F2}";
    }
}

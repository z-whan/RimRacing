using System;
using System.Linq;
using System.Collections.Generic;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

public sealed class RacingMainButton : MainButtonWorker {
    internal static Rect LastRect;
    // The settings remain personal preferences; the save's career stage decides whether each half exists.
    internal static bool Fr=>(RimRacingMod.Audio?.mainButtonFr??true) && RacingCareer.Professional;
    internal static bool Fra=>(RimRacingMod.Audio?.mainButtonFra??true) && RacingCareer.Local;
    internal static void ApplyVisibility(){
        var button=DefDatabase<MainButtonDef>.GetNamedSilentFail("RR_Fra");
        if(button!=null)button.buttonVisible=Fr || Fra;
    }
    public override bool Visible=>Fr || Fra;
    public override void Activate()=>Open(false);
    internal static void Open(bool right){
        if(Fr && (right || !Fra)){FormulaRimHub.Toggle();return;}
        if(!Fra)return;
        OpenAuthority();
    }
    internal static void OpenAuthority(){
        Find.WindowStack.WindowOfType<FormulaRimHub>()?.Close(false);
        var window=Find.WindowStack.WindowOfType<FraWindow>();
        if(window==null)Find.WindowStack.Add(new FraWindow());else Find.WindowStack.Notify_ClickedInsideWindow(window);
    }
    public override void DoButton(Rect rect){
        LastRect=rect;if(!Fr && !Fra)return;
        bool both=Fr && Fra;
        var ev=Event.current;
        if(Mouse.IsOver(rect) && ev.button==1 && ev.type is EventType.MouseDown or EventType.MouseUp){
            bool activate=ev.type==EventType.MouseDown;ev.Use();if(activate && !Disabled)Open(true);
        }
        if(Widgets.ButtonTextSubtle(rect,"",0,ButtonBarPercent) && !Disabled){
            if(both && ev.mousePosition.x>=rect.center.x)Open(true);
            else InterfaceTryActivate();
        }
        float half=rect.width/2;
        void Logo(Rect box,Texture2D texture){
            GUI.DrawTexture(new Rect(box.x+2,box.y+5,box.width-4,box.height-10),texture,ScaleMode.ScaleToFit);
        }
        if(both){
            Logo(new(rect.x,rect.y,half,rect.height),RaceUI.FRA);
            Logo(new(rect.x+half,rect.y,half,rect.height),RaceUI.FR);
            Fill(new(rect.x+half,rect.y+5,1,rect.height-10),Rule);
        }else Logo(rect,Fr?RaceUI.FR:RaceUI.FRA);
        TooltipHandler.TipRegion(rect,"Formula Rim · FRA\n"+(both?"RR_HubTipBoth".Translate().ToString():"RR_HubTipSingle".Translate(Fr?"Formula Rim":"FRA").ToString()));
    }
}

internal sealed class FormulaRimHub : PitWallWindow {
    readonly StartGate source;
    readonly FraOffice office=FraOffice.Current;
    readonly List<(string label,string target,Color color,Action open)> alerts=new();
    GarageCar[] cars;
    StartGate[] gates;
    Pawn[] drivers;
    MarketDriver[] contracted=Array.Empty<MarketDriver>();
    CalendarRound next;
    string entryState,roundState;
    int service,certified,pending,archiveCount=-1,rank;
    FinishRow[] history;
    int? lastDay;
    internal Rect PressButton {get;private set;}
    float refreshAfter;
    Vector2 scroll;
    static int dismissedFrame=-1;
    static string R(string key)=>("RR_"+key).Translate();
    internal static void Toggle(StartGate source=null){
        var open=Find.WindowStack.WindowOfType<FormulaRimHub>();
        if(open!=null){open.Close(false);return;}
        if(dismissedFrame==Time.frameCount || !RacingCareer.Professional)return;
        Find.WindowStack.Add(new FormulaRimHub(source));
    }
    FormulaRimHub(StartGate source){
        this.source=source;draggable=false;doCloseX=false;closeOnClickedOutside=true;
        absorbInputAroundWindow=false;preventCameraMotion=false;layer=WindowLayer.GameUI;
    }
    public override void Notify_ClickOutsideWindow(){dismissedFrame=Time.frameCount;base.Notify_ClickOutsideWindow();}
    public override Vector2 InitialSize=>new(Math.Min(440,UI.screenWidth-8),Math.Min(580,UI.screenHeight-43));
    protected override void SetInitialSizeAndPosition(){
        var size=InitialSize;float right=RacingMainButton.Fr && RacingMainButton.LastRect.width>0?RacingMainButton.LastRect.xMax:UI.screenWidth-8;
        windowRect=new(Mathf.Clamp(right-size.x,0,UI.screenWidth-size.x),UI.screenHeight-35-size.y,size.x,size.y);
    }
    void FitHub(float desired){
        if(Event.current.type!=EventType.Layout)return;
        float height=Mathf.Round(Mathf.Clamp(desired,160,UI.screenHeight-43));
        if(Mathf.Abs(windowRect.height-height)<1)return;
        windowRect=new Rect(windowRect.x,UI.screenHeight-35-height,windowRect.width,height);
    }
    Map Map=>source?.Map??Find.CurrentMap??Find.Maps.FirstOrDefault(m=>m.IsPlayerHome);
    void Refresh(){
        refreshAfter=Time.realtimeSinceStartup+1;
        var archive=Current.Game.GetComponent<RaceArchive>();
        if(archiveCount!=archive.EventCount){
            archiveCount=archive.EventCount;history=archive.History().ToArray();lastDay=history.Select(r=>r.Day).Max();
        }
        int year=FraOffice.Year,day=FraOffice.Day;
        var season=office.Championships.GetValueOrDefault(year);var rounds=office.Calendar(year);
        var remaining=rounds.Where(r=>r.Day>=day && (season==null || r.Day>=season.FirstDay && !season.Decisions.ContainsKey(r.Id))).ToArray();
        next=remaining.FirstOrDefault();
        rank=0;
        if(season?.Admission!=null){
            var ids=rounds.Select(r=>r.Id).ToHashSet();
            rank=Array.FindIndex(season.Final?.Teams??season.Table(history.Where(r=>ids.Contains(r.EventId) && r.Meeting==MeetingType.FraGrandPrix),true),s=>s.Id==ColonyTeam.Id)+1;
        }
        entryState=!office.Book.Teams.Contains(ColonyTeam.Id)?R("HubUnregistered"):season?.Admission!=null?"RR_FraOurSeason".Translate(rank).ToString():
            FraWindow.T(office.Entries.Applications.ContainsKey(year+1)?"FiledEntry":"Unentered");
        roundState=rounds.Length==0?office.PlanningLabel:next==null?R("HubSeasonOver"):FraWindow.RoundName(next)+" GP · "+FraWindow.T(office.Entries.Invitations.TryGetValue(next.Id,out var invitation)?invitation.Reply.ToString():"Scheduled");
        cars=GarageList.OwnedCars();service=cars.Count(c=>c.Condition<=VehicleCare.ServiceThreshold);
        gates=Find.Maps.Where(m=>m.IsPlayerHome).SelectMany(m=>m.listerBuildings.allBuildingsColonist.OfType<StartGate>()).ToArray();
        foreach(var gate in gates)gate.RestoreRegistration();
        certified=gates.Count(g=>g.CurrentRegistration);
        var candidates=FraOffice.Candidates();var seats=TeamRegistry.Current.Pilots;
        var regular=seats.Select(id=>candidates.FirstOrDefault(p=>p.thingIDNumber==id)).OfType<Pawn>().Distinct().ToArray();
        const int maxDrivers=6;
        contracted=office.Market.For(year).Select(c=>c.Driver).Take(maxDrivers).ToArray();
        drivers=regular.Concat(candidates.Where(p=>!regular.Contains(p) && office.Book.Licences.ContainsKey(ColonyDrivers.Key(p))))
            .Take(maxDrivers-contracted.Length).ToArray();
        alerts.Clear();pending=0;
        void Add(string label,string target,Color color,Action open){if(alerts.Count<4)alerts.Add((label,target,color,open));}
        foreach(var r in remaining){
            if(RacingCareer.Team && r.Day>day && office.Entries.Invitations.TryGetValue(r.Id,out var inv) && !inv.Closed && inv.Reply==RoundReply.Invited){
                pending++;Add("RR_HubInvite".Translate(FraWindow.RoundName(r)),FraWindow.T("ChampionshipEntry"),Warn,()=>Find.WindowStack.Add(new ChampionshipDesk(r.Id)));
            }
            if(r.Home && r.Day-day<=3 && season?.OnSite.ContainsKey(r.Id)!=true && office.HostStatus(r)!="Ready")
                Add("RR_HubHost".Translate(r.Name),FraWindow.T("OpenHost"),Warn,()=>Find.WindowStack.Add(new HostDesk(year,r.Id)));
        }
        foreach(var p in regular.Where(p=>!office.Book.Licences.ContainsKey(ColonyDrivers.Key(p)))){
            var v=office.Check(p);
            int needFinishes=RacePlaySettings.Finishes;long needMetres=RacePlaySettings.Metres;
            string need="RR_HubDeficit".Translate(Math.Max(0,needFinishes-v.classified),(Math.Max(0,needMetres-v.metres)/1000d).ToString("0.###"));
            string message=v.classified>=needFinishes && v.metres>=needMetres?p.LabelShortCap+" · "+(v.fit?R("ApplyLicence"):RaceUI.T("Unfit")):"RR_HubLicence".Translate(p.LabelShortCap,need).ToString();
            Add(message,RaceUI.T("DriverCard"),Warn,()=>RaceWindows.OpenDriver(p));
        }
        foreach(var c in cars.Where(c=>c.Condition<=VehicleCare.ServiceThreshold))
            Add("RR_HubCar".Translate(c.LabelCap,c.Condition.ToString("P0")),R("HubGarage"),Bad,()=>GarageList.Locate(c));
    }
    internal static void OpenHistory()=>Find.WindowStack.Add(new HistoryWindow());
    void Go(Action action){Close(false);action();}
    static void Choose<T>(T[] items,Func<T,string> name,Action<T> open){
        if(items.Length==1)open(items[0]);
        else if(items.Length>1)Find.WindowStack.Add(new FloatMenu(items.Select(t=>new FloatMenuOption(name(t),()=>open(t))).ToList()));
    }
    public override void DoWindowContents(Rect r){
        if(!RacingCareer.Professional){Close(false);return;}
        if(cars==null || Time.realtimeSinceStartup>=refreshAfter)Refresh();
        Fill(r,Surface);float x=WindowHeader(new(0,0,r.width,40),null,fixedLogoSlot:true);
        Label(new(x,0,165,25),"Formula Rim",Ink,TextAnchor.MiddleLeft,GameFont.Medium);
        Tiny(new(x,23,180,16),R("HubSub"),Muted);
        Tiny(new(r.width-133,0,125,40),FraOffice.Year+" · "+FraWindow.DayLabel(FraOffice.Day),Muted,TextAnchor.MiddleRight);
        float height=40+24+Math.Max(1,alerts.Count)*30+24+4*56+36+24+(drivers.Length+contracted.Length)*30+6;
        var body=new Rect(0,40,r.width,r.height-66);
        // V1.1: the hub hugs its content and stays anchored above the main button bar.
        FitHub(40+height+26);
        float w=RaceUI.BeginScroll(body,ref scroll,height);
        try{
            float y=0;
            Rect Row(float h){var b=new Rect(0,y,w,h);y+=h;return b;}
            void Summary(string key,string value,string right,Color ink){
                var b=Row(20);Tiny(new(6,b.y,50,20),R(key),Muted);
                FitLabel(new(58,b.y,w-206,20),value,Ink,GameFont.Small,true);
                FitLabel(new(w-144,b.y,138,20),right,ink,GameFont.Tiny,false,TextAnchor.MiddleRight);
            }
            Summary("HubNext",next==null?R("HubSeasonOver"):FraWindow.RoundName(next)+" GP · "+FraWindow.DayLabel(next.Day),next==null?"":"RR_HubInDays".Translate(next.Day-FraOffice.Day).ToString(),Accent);
            Summary("HubTeam",ColonyTeam.Name+" · "+ColonyTeam.Code,entryState,rank>0?Accent:Warn);
            SectionBar(Row(24),R("HubAttention"));
            if(alerts.Count==0)Tiny(Row(30).ContractedBy(4),R("HubNothing"),Muted);
            foreach(var a in alerts){
                var b=Row(30);Widgets.DrawHighlightIfMouseover(b);Fill(new(7,b.y+12,7,7),a.color);
                FitLabel(new(20,b.y,w-126,30),a.label,Ink);
                FitLabel(new(w-101,b.y,95,30),a.target+" ›",Muted,GameFont.Tiny,false,TextAnchor.MiddleRight);
                if(Widgets.ButtonInvisible(b))Go(a.open);
            }
            SectionBar(Row(24),R("HubOpen"));
            int cell=0;
            void Tile(string icon,string title,string sub,Action open,int badge=0){
                float half=w/2;var b=new Rect(cell%2*half+2,y+2,half-4,52);
                Fill(b,open==null?Panel:Mouse.IsOver(b)?Hover:Control);
                var image=new Rect(b.x+4,b.y+10,32,32);Fill(image,Panel);Border(image,Rule);
                var texture=icon switch{"FRA"=>RaceUI.FRA,"Team"=>Icon("Team"),"Monza"=>Icon("Monza"),"G"=>Icon("BayUpgrade"),"H"=>Icon("History"),"E"=>Icon("Grid"),_=>null};
                if(texture!=null)GUI.DrawTexture(image.ContractedBy(2),texture,ScaleMode.ScaleToFit);
                else Label(image,icon,Accent,TextAnchor.MiddleCenter);
                float tx=image.xMax+5;
                FitLabel(new(tx,b.y+3,b.xMax-tx-(badge>0?23:3),23),title,open==null?Disabled:Ink,GameFont.Small,true);
                var subtitle=new Rect(tx,b.y+21,b.xMax-tx-3,31);
                var oldFont=Text.Font;bool wrap=Text.WordWrap;var oldColor=GUI.color;
                try{Text.Font=GameFont.Tiny;Text.WordWrap=true;GUI.color=Muted;Widgets.Label(subtitle,sub);}
                finally{Text.Font=oldFont;Text.WordWrap=wrap;GUI.color=oldColor;}
                if(badge>0){var tag=new Rect(b.xMax-19,b.y+4,16,16);Fill(tag,Warn);Tiny(tag,badge.ToString(),Field,TextAnchor.MiddleCenter);}
                if(open!=null && Widgets.ButtonInvisible(b))Go(open);
                if(++cell%2==0)y+=56;
            }
            Tile("FRA",R("HubAuthority"),R("HubAuthoritySub"),()=>RacingMainButton.OpenAuthority());
            Tile("Team",RaceUI.T("TeamOffice"),R("HubTeamSub"),Map==null?null:()=>Find.WindowStack.Add(new TeamOffice(Map.GetComponent<RaceManager>())));
            Tile("G",R("HubGarage"),"RR_HubGarageSub".Translate(cars.Length,service),()=>Find.WindowStack.Add(new GarageList()),service);
            Tile("Monza",R("CircuitDesk"),"RR_HubCircuitSub".Translate(gates.Length,certified),gates.Length==0?null:()=>Choose(gates,g=>g.LabelCap+" · "+g.Map.Parent.LabelCap+" "+g.Position,g=>{
                if(g.Map!=Find.CurrentMap)CameraJumper.TryJump(g.Position,g.Map);
                CircuitDesk.Open(g,g.Track==null?CircuitDesk.Page.Cert:g.LastPage);
            }));
            Tile("H",R("History"),"RR_HubHistorySub".Translate(archiveCount,lastDay?.ToString()??"—"),OpenHistory);
            if(RacingCareer.Team)Tile("E",FraWindow.T("ChampionshipEntry"),roundState,()=>Find.WindowStack.Add(new ChampionshipDesk(next?.Id)),pending);
            else Tile("E",FraWindow.T("ChampionshipEntry"),RacingCareer.Locked(CareerStage.Team),null);
            Tile("R", "RR9_Research".Translate(),"RR9_HubTech".Translate(office.Research.Done),()=>Find.WindowStack.Add(new MotorsportWindow()));
            Tile("M", "RR9_Market".Translate(),"RR9_HubMarket".Translate(contracted.Length),()=>Find.WindowStack.Add(new MotorsportWindow(1)));
            var press=Row(36).ContractedBy(2);
            PressButton=press;
            var paper=Current.Game.GetComponent<RaceArchive>();
            Fill(press,Mouse.IsOver(press)?Hover:Home);
            Fill(new(press.x,press.y,4,press.height),Accent);
            FitLabel(new(press.x+10,press.y,press.width-35,press.height),paper.LastNotice??PressText.L("Bulletin"),Accent,GameFont.Small,true);
            Tiny(new(press.xMax-22,press.y,20,press.height),"›",Accent);
            if(Widgets.ButtonInvisible(press))Go(()=>PressWindow.Open(paper.LastNotice==null?null:paper.FeaturedYear,paper.FeaturedEvent));
            SectionBar(Row(24),R("HubDrivers"));
            foreach(var driver in contracted){
                var b=Row(30);Widgets.DrawHighlightIfMouseover(b);Fill(new(3,b.y+3,3,24),Accent);
                int slot=Array.IndexOf(TeamRegistry.Current.Pilots,driver.Token);
                FitLabel(new(9,b.y,w-123,30),FraOffice.DriverName(driver)+" · FR "+FraOffice.Year,Ink);
                FitLabel(new(w-112,b.y,106,30),(slot<0?R("HubReserve"):"RR_RegularSeat".Translate(slot+1).ToString())+" ›",Muted,GameFont.Tiny,false,TextAnchor.MiddleRight);
                if(Widgets.ButtonInvisible(b))Go(()=>RaceWindows.Career(driver.Key,FraOffice.DriverName(driver)));
            }
            foreach(var p in drivers){
                var b=Row(30);Widgets.DrawHighlightIfMouseover(b);Fill(new(3,b.y+3,3,24),Accent);
                FitLabel(new(9,b.y,84,30),p.LabelShortCap,Ink);
                DriverCard.Badges(p,new(98,b.y+3,w-210,24),false);
                int slot=Array.IndexOf(TeamRegistry.Current.Pilots,p.thingIDNumber);
                FitLabel(new(w-112,b.y,106,30),(slot<0?R("HubReserve"):"RR_RegularSeat".Translate(slot+1).ToString())+" ›",Muted,GameFont.Tiny,false,TextAnchor.MiddleRight);
                if(Widgets.ButtonInvisible(b))Go(()=>RaceWindows.OpenDriver(p));
            }
        }finally{RaceUI.EndScroll(ref scroll);}
        FitLabel(new(6,r.height-26,r.width-12,26),R(RacingMainButton.Fr && RacingMainButton.Fra?"HubFoot":"HubFootSingle"),Muted,GameFont.Tiny);
    }
}

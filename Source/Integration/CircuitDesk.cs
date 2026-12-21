using System;
using System.Linq;
using System.Collections.Generic;
using RimRacing.Core;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

internal sealed class CircuitDesk : PitWallWindow {
    internal enum Page { Cert, Analysis, Pit, Decor }
    readonly StartGate gate;
    internal Page CurrentPage {get;private set;}
    Vector2 scroll;
    float contentHeight;
    Func<Cell?> lastSearch;
    bool searched;
    Cell? suggestion;
    internal static string D(string key)=>("RR_Desk"+key).Translate();
    static string R(string key)=>("RR_"+key).Translate();
    public override Vector2 InitialSize=>new(470,Mathf.Min(812,UI.screenHeight-94));
    protected override void SetInitialSizeAndPosition()=>windowRect=new(14,16,InitialSize.x,InitialSize.y);
    CircuitDesk(StartGate gate){
        this.gate=gate;draggable=true;doCloseX=false;absorbInputAroundWindow=false;
        preventCameraMotion=false;closeOnClickedOutside=false;layer=WindowLayer.GameUI;
    }
    internal static bool Shows(StartGate target)=>Find.WindowStack.WindowOfType<CircuitDesk>()?.gate==target;
    internal static CircuitDesk Open(StartGate gate,Page page){
        var desk=Find.WindowStack.WindowOfType<CircuitDesk>();
        if(desk?.gate!=gate){desk?.Close(false);desk=new(gate);Find.WindowStack.Add(desk);}
        else Find.WindowStack.Notify_ManuallySetFocus(desk);
        // The stock inspect pane draws over GameUI windows at the lower left.
        if(Find.Selector.IsSelected(gate))Find.Selector.Deselect(gate);
        desk.Select(page);
        return desk;
    }
    void Select(Page page){
        if(page==Page.Analysis && gate.Track==null)page=Page.Cert;
        if(CurrentPage!=page){scroll=Vector2.zero;contentHeight=0;}
        CurrentPage=gate.LastPage=page;
        if(page==Page.Decor)gate.PaintPreview??=gate.PaintMask;
        else gate.PaintPreview=null;
        if(page==Page.Analysis)gate.EnsureAnalysis();
    }
    public override void PostClose(){gate.PaintPreview=null;base.PostClose();}
    void UpdateSearch(){
        if(lastSearch==gate.SuggestBox)return;
        lastSearch=gate.SuggestBox;searched=false;suggestion=null;
    }
    public override void WindowUpdate(){
        base.WindowUpdate();
        if(!gate.Spawned || gate.Map!=Find.CurrentMap){Close(false);return;}
        gate.Refresh();
        gate.AnalysisPanel?.Advance();
        switch(CurrentPage){
            case Page.Cert:
                gate.DrawGeometry();
                foreach(var cell in gate.DesignFaults)Mark(cell,Warn);
                if(gate.Error!=null)Mark(gate.Error.At,Bad);
                break;
            case Page.Analysis:
                if(gate.Track==null){Select(Page.Cert);break;}
                gate.EnsureAnalysis();gate.AnalysisPanel?.DrawMap();break;
            case Page.Pit:
                UpdateSearch();
                if(gate.PitFaultCell is Cell fault && gate.Track!=null)Mark(fault,Bad);
                if(suggestion is Cell box && gate.Track!=null)Mark(box,Accent);
                break;
        }
    }
    static void Mark(Cell cell,Color color){
        var center=GravelConstruction.Pos(cell).ToVector3Shifted();
        center.y=AltitudeLayer.MetaOverlays.AltitudeFor();
        var material=SolidColorMaterials.SimpleSolidColorMaterial(color,false);
        Vector3 Point(int i){
            float angle=i*(Mathf.PI/8);
            return center+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*.85f;
        }
        for(int i=0;i<16;i++)GenDraw.DrawLineBetween(Point(i),Point(i+1),material,.11f);
    }
    void Locate(Cell cell)=>CameraJumper.TryJump(GravelConstruction.Pos(cell),gate.Map);
    internal static (string,Color) GradeStatus(StartGate gate){
        if(!gate.Registered)return ("StatusNone",Muted);
        if(gate.Dirty)return ("StatusDirty",Yellow);
        if(gate.CurrentRegistration)return ("StatusCertified",Good);
        if(gate.GradeOne)return ("StatusEligible",Good);
        return ("FraNone",Pending);
    }
    public override void DoWindowContents(Rect r){
        if(!gate.Spawned || gate.Map!=Find.CurrentMap)return;
        FraOffice.Current.Book.Circuits.TryGetValue(gate.FraId,out var registration);
        var (status,color)=GradeStatus(gate);
        Fill(r,Surface);
        float x=WindowHeader(new(0,0,r.width,40),null,CurrentPage==Page.Cert,fixedLogoSlot:true);
        Label(new(x,0,r.width-x-145,25),R("CircuitDesk"),Ink,TextAnchor.MiddleLeft,GameFont.Medium);
        FitLabel(new(x,22,r.width-x-135,17),gate.LabelCap+" · "+(registration?.Name??D("Unregistered")),Muted,GameFont.Tiny);
        Tag(new(r.width-139,10,114,20),D(status),color);
        if(Widgets.CloseButtonFor(r)){Close();return;}
        for(int i=0;i<4;i++){
            var page=(Page)i;var tab=new Rect(i*r.width/4,40,r.width/4,36);
            bool disabled=page==Page.Analysis && gate.Track==null;
            Color? dot=page switch{Page.Cert=>color,Page.Pit when gate.Traffic?.Pit!=null=>Good,
                Page.Pit when gate.Track!=null && gate.PitFaultCell.HasValue=>Bad,
                Page.Decor when gate.PaintPreview.HasValue && gate.PaintPreview!=gate.PaintMask=>Accent,_=>null};
            if(dot.HasValue)Fill(new(tab.x+6,55,6,6),dot.Value);
            Label(tab,D(page.ToString()),disabled?Disabled:page==CurrentPage?Ink:Muted,TextAnchor.MiddleCenter);
            if(page==CurrentPage)Fill(new(tab.x,74,tab.width,2),Accent);
            if(disabled)TooltipHandler.TipRegion(tab,D("VerifyFirst"));
            else if(Widgets.ButtonInvisible(tab))Select(page);
        }
        var area=new Rect(0,78,r.width,r.height-78);
        // V1.1: the desk shrinks to its page instead of leaving a tall empty panel; long pages still scroll.
        if(contentHeight>0)RaceUI.FitWindowHeight(this,78+contentHeight,300);
        var body=new Rect(0,0,RaceUI.BeginScroll(area,ref scroll,contentHeight),Math.Max(contentHeight,area.height));
        try{
            var rows=new Rows(body.width);
            switch(CurrentPage){
                case Page.Cert:Cert(rows);break;
                case Page.Analysis:gate.AnalysisPanel?.Draw(rows);break;
                case Page.Pit:Pit(rows);break;
                case Page.Decor:Decor(rows);break;
            }
            contentHeight=rows.Y+8;
        }finally{RaceUI.EndScroll(ref scroll);}
    }
    internal sealed class Rows(float width){
        internal float Width=>width-16;
        internal float Y=4;
        internal Rect Next(float h){var r=new Rect(8,Y,Width,h);Y+=h;return r;}
        internal void Section(string text)=>SectionBar(Next(24),text);
        internal void Note(string text,Color? color=null,GameFont size=GameFont.Tiny){
            var font=Text.Font;bool wrap=Text.WordWrap;var ink=GUI.color;
            try{Text.Font=size;Text.WordWrap=true;GUI.color=color??Muted;
                Widgets.Label(Next(Math.Max(21,Text.CalcHeight(text,width-16)+4)),text);
            }finally{Text.Font=font;Text.WordWrap=wrap;GUI.color=ink;}
        }
    }
    internal static Rect Part(Rect r,int index,int count)=>new(r.x+index*r.width/count,r.y+1,r.width/count-3,r.height-2);
    void Cert(Rows rows){
        rows.Section(D("Verify"));
        var field=rows.Next(25);
        Label(new(field.x,field.y,95,field.height),"RR_CircuitName".Translate(),Ink);
        string old=gate.CircuitName;
        var renamed=Widgets.TextField(new(field.x+96,field.y,field.width-96,field.height),old,48);
        if(renamed!=old)gate.CircuitName=renamed;
        if(gate.AmbiguousGravel is Cell sand)rows.Note(R("Fault_SharedSafety")+" "+sand,Warn);
        if(gate.DesignStatus!=null)rows.Note(gate.DesignStatus);
        if(gate.DesignAwaitingReview)rows.Note(R("SketchRegister"),Warn);
        var error=gate.Error;
        bool ready=gate.Track!=null;
        void Check(string name,bool? ok,string value="",string note=null,bool locate=false,bool pit=false,Color? tint=null){
            var r=rows.Next(22);
            if(ok.HasValue && tint==null)CheckMark(new(r.x+2,r.y+4,14,14),ok.Value);
            else Label(new(r.x,r.y,18,r.height),tint.HasValue?"●":"—",tint??Disabled);
            bool action=locate || pit;
            FitLabel(new(r.x+23,r.y,148,r.height),D("Chk"+name),Ink);
            var valueRect=new Rect(r.x+172,r.y,r.width-175-(action?87:0),r.height);
            FitLabel(valueRect,value,tint??Muted,GameFont.Tiny,false,TextAnchor.MiddleRight);
            if(action && Button(new(r.xMax-85,r.y+1,85,r.height-2),D(pit?"ToPit":"Locate"))){
                if(pit)Select(Page.Pit);else Locate(error.At);
            }
            if(note!=null)rows.Note(note,tint??Muted);
        }
        string failed=error?.Fault switch{null=>null,TrackFault.BodyClearance=>"Clearance",
            TrackFault.FinishCount or TrackFault.StartStraight or TrackFault.GateOnBend or TrackFault.GateDirection=>"Gate",_=>"Loop"};
        foreach(string name in new[]{"Gate","Loop","Clearance"}){
            bool bad=failed==name;
            Check(name,bad?false:ready?true:null,note:bad?R("Fault_"+error.Fault):null,locate:bad);
        }
        int slots=gate.Traffic?.Slots.Count??0;
        Check("Grid",ready?slots>=20:null,ready?$"{slots} · {D("Recommended")} {gate.Traffic.Recommended}":"",
            ready && slots<20?D("GridNote"):null,tint:ready && slots<20?Pending:null);
        Check("Pit",ready?gate.Traffic.Pit!=null:null,ready?gate.PitStatus:"",pit:true);
        var fra=rows.Next(38);
        var (status,ink)=GradeStatus(gate);
        if(gate.GradeOne && !gate.Dirty)CheckMark(new(fra.x+2,fra.y+8,14,14),true);
        else Label(new(fra.x+2,fra.y+1,18,20),"○",ink,TextAnchor.MiddleLeft,GameFont.Tiny);
        Label(new(fra.x+22,fra.y,fra.width-133,20),D("ChkFra"),Ink);
        Label(new(fra.x+22,fra.y+19,fra.width-133,18),D(status),ink,TextAnchor.MiddleLeft,GameFont.Tiny);
        if(Button(new(fra.xMax-104,fra.y+2,104,26),D("Details")))GradeWindow.Open(this,gate);
        rows.Note(D("FraNoneNote"));
        var actions=rows.Next(32);
        if(Button(Part(actions,0,3),R("Register"),Style.Primary))gate.Register();
        bool show=gate.ShowGeometry;Widgets.CheckboxLabeled(Part(actions,1,3),R("Overlay"),ref show);gate.ShowGeometry=show;
        if(Button(Part(actions,2,3),"FRA ›"))Find.WindowStack.Add(new FraWindow(gate));
        Trial(rows);
    }
    void Trial(Rows rows){
        rows.Section(D("Trial"));
        if(gate.Track==null){rows.Note(D("VerifyFirst"));return;}
        var manager=gate.Manager;
        if(manager.OwnsPack(gate) || manager.ActivityBusy && !manager.Owns(gate)){rows.Note(D("TrialBusy"));return;}
        if(manager.Owns(gate)){
            var t=manager.Trial;var r=rows.Next(40);Fill(r,Panel);Border(r,Rule);
            BigNumber(Part(r,0,3),$"{R("Lap")} {Math.Min(3,t.Splits.Count/3+1)}/3",Ink,18);
            BigNumber(Part(r,1,3),$"{RimRacingMod.SpeedKmh(t.Speed):F0} km/h",Ink,18);BigNumber(Part(r,2,3),$"{t.Elapsed:F3} s",Ink,18);
            foreach(var line in gate.GetInspectString().Split('\n').Skip(1))rows.Note(line,t is TrackedTrial drive && drive.Blocked?Warn:Muted);
            if(Button(rows.Next(30),R("StopTrial"),Style.Default,null,Bad))manager.Cancel(gate);
            return;
        }
        var cars=DefDatabase<RacingCarDef>.AllDefsListForReading;var car=gate.SelectedCar;
        Rect Choice(string title){var row=rows.Next(30);Label(new(row.x,row.y,56,30),D(title),Muted);row.xMin+=60;return row;}
        var c=Choice("Car");
        if(cars.Count>4){
            if(Button(c,car.LabelCap))Find.WindowStack.Add(new FloatMenu(cars.Select(v=>new FloatMenuOption(v.LabelCap,()=>gate.chosenCar=v)).ToList()));
        }else for(int i=0;i<cars.Count;i++)if(Button(Part(c,i,cars.Count),cars[i].label.Split(' ','\u00A0').Last(),cars[i]==car))gate.chosenCar=cars[i];
        var lines=Choice("Line");
        for(int i=0;i<3;i++){var mode=(LineMode)i;if(Button(Part(lines,i,3),R("Line"+mode),gate.chosenLine==mode))gate.chosenLine=mode;}
        rows.Note(R("LineLegend"));
        var driver=Choice("Driver");
        if(Button(driver,gate.driverId<0?R("IdealDriver"):TeamGrid.Drivers[gate.driverId]))
            Find.WindowStack.Add(new FloatMenu(Enumerable.Range(-1,TeamGrid.Drivers.Length+1).Select(id=>{
                string name=R("IdealDriver");
                if(id>=0){var p=DriverProfile.ForSeat(id);name=$"{TeamGrid.Drivers[id]}   P {p.Pace:P0}   C {p.Consistency:P0}";}
                return new FloatMenuOption(name,()=>gate.driverId=id);
            }).ToList()));
        if(Button(rows.Next(30),D("StartTrial"),Style.Primary))gate.BeginTrial();
    }
    static void PitIcon(Rect r,string kind,ThingDef def){
        Fill(r,Control);
        if(kind is "Box" or "Bay"){GUI.DrawTexture(r,def.uiIcon,ScaleMode.ScaleToFit);return;}
        var color=kind=="Entry"?Accent:kind=="Exit"?Warn:Purple;
        void Line(float x,float y,float endX,float endY)=>
            Widgets.DrawLine(new(r.x+x,r.y+y),new(r.x+endX,r.y+endY),color,2);
        if(kind=="Guide"){
            Line(15,5,23,15);Line(23,15,15,25);Line(15,25,7,15);Line(7,15,15,5);
        }else if(kind=="Entry"){
            Line(6,7,6,15);Line(6,15,22,15);Line(16,9,22,15);Line(22,15,16,21);
        }else{
            Line(6,23,11,23);Line(11,23,23,9);Line(14,9,23,9);Line(23,9,23,18);
        }
    }
    void Pit(Rows rows){
        UpdateSearch();
        if(gate.Track==null){
            rows.Note(gate.GetInspectString());
            if(Button(rows.Next(30),R("Register"),Style.Primary))gate.Register();
            return;
        }
        var lane=gate.Traffic.Pit;
        var status=rows.Next(34);Fill(status,Panel);
        FitLabel(status,lane!=null?"RR_DeskPitReady".Translate(lane.Length.ToString("F0")).ToString():gate.PitStatus,
            lane!=null?Good:gate.PitFaultCell.HasValue?Bad:Muted);
        if(lane?.Modular==true){
            foreach(var issue in lane.BayFaults)
                if(issue.Location is Cell at && Button(rows.Next(28),("RR_PitFault"+issue.Code).Translate()+" "+at))Locate(at);
            var meeting=gate.Manager.OwnsPack(gate)?gate.Manager.Weekend:null;
            if(meeting?.Data.Phase==WeekendPhase.Preparation && Button(rows.Next(28),R("BayAssignments")))
                Find.WindowStack.Add(new BayAssignmentWindow(meeting));
            for(int i=0;i<lane.Bays.Count;i++){
                var bay=lane.Bays[i];
                string label="RR_CertifiedBay".Translate(i+1,bay.Module.Parking.ToString());
                if(meeting?.Run.BayStatus(bay.Id) is {Vehicle:int car,Occupied:var occupied})
                    label+=" · "+(occupied?"RR_BayOccupied":"RR_BayReserved").Translate(car+1);
                if(Button(rows.Next(26),label))Locate(bay.Module.Parking);
            }
        }
        // V2: pit service bays are the normal layout whether or not the pit certified. The legacy shared box
        // list appears only when such a box actually stands on this circuit.
        bool legacy=gate.Map.listerThings.ThingsOfDef(ThingDef.Named("RR_PitBox")).Any(gate.OwnsFacility);
        foreach(string kind in legacy?new[]{"Entry","Box","Exit","Guide"}:new[]{"Entry","Exit","Bay","Guide"}){
            var def=ThingDef.Named(kind=="Bay"?"RR_ServiceBay":"RR_Pit"+kind);var list=gate.Map.listerThings.ThingsOfDef(def).Where(gate.OwnsFacility).ToList();
            const float textOffset=37,countWidth=70;
            string help=R("PitHelp"+kind);
            float textWidth=rows.Width-textOffset-countWidth;
            var font=Text.Font;bool wrap=Text.WordWrap;var ink=GUI.color;
            Rect r;
            try{
                Text.Font=GameFont.Tiny;Text.WordWrap=true;GUI.color=Muted;
                float helpHeight=Text.CalcHeight(help,textWidth)+2;
                r=rows.Next(Mathf.Max(52,22+helpHeight+4));
                Widgets.Label(new(r.x+textOffset,r.y+22,textWidth,helpHeight),help);
            }finally{Text.Font=font;Text.WordWrap=wrap;GUI.color=ink;}
            PitIcon(new(r.x,r.center.y-15,30,30),kind,def);
            Label(new(r.x+textOffset,r.y,textWidth,23),def.LabelCap,Ink);
            Tiny(new(r.xMax-67,r.y,36,24),"× "+list.Count,Muted,TextAnchor.MiddleRight);
            if(kind!="Guide")CheckMark(new(r.xMax-20,r.y+5,14,14),kind=="Bay"?list.Count>=1:list.Count==1);
            if((list.Count==1 || kind=="Bay" && list.Count>0) && Widgets.ButtonInvisible(r))CameraJumper.TryJump(list[0].Position,gate.Map);
        }
        rows.Note(R("PitHelpPave"));
        if(gate.PitFaultCell is Cell fault && Button(rows.Next(28),R("PitLocate")))Locate(fault);
        if(!legacy){}
        else if(!searched && Button(rows.Next(28),R("PitSearchBox"),lastSearch!=null?Style.Default:Style.Disabled)){suggestion=lastSearch();searched=true;}
        else if(searched){
            if(suggestion is Cell box){if(Button(rows.Next(28),"RR_DeskTryBox".Translate(box.ToString())))Locate(box);}
            else rows.Note(R("PitNoBox"));
        }
    }
    void Decor(Rows rows){
        rows.Note(D("DecorHint"));
        for(int i=0;i<4;i++){
            int bit=1<<i,mask=gate.PaintPreview??gate.PaintMask;bool on=(mask&bit)!=0;
            Widgets.CheckboxLabeled(rows.Next(40),R("Paint"+i),ref on);gate.PaintPreview=on?mask|bit:mask&~bit;
        }
        var buttons=rows.Next(32);
        if(Button(Part(buttons,0,2),D("Apply"),gate.PaintPreview!=gate.PaintMask?Style.Primary:Style.Disabled)){
            gate.PaintMask=gate.PaintPreview.Value;gate.ClearPaint();
        }
        if(Button(Part(buttons,1,2),R("ClearPaint"))){gate.PaintMask=0;gate.PaintPreview=0;gate.ClearPaint();}
        rows.Note(D("DecorNote"));
    }
}

internal sealed class GradeWindow : PitWallWindow {
    readonly CircuitDesk desk;
    readonly StartGate gate;
    TrafficCourse course;
    List<PlanCheck> checks;
    float contentHeight;
    Vector2 scroll;
    public override Vector2 InitialSize=>new(Mathf.Min(380,UI.screenWidth-20),Mathf.Min(560,UI.screenHeight-60));
    GradeWindow(CircuitDesk desk,StartGate gate){
        this.desk=desk;this.gate=gate;draggable=true;doCloseX=false;
        absorbInputAroundWindow=false;layer=WindowLayer.GameUI;
    }
    protected override void SetInitialSizeAndPosition(){
        var r=desk.windowRect;var size=InitialSize;
        windowRect=new(Mathf.Clamp(r.xMax+4,0,UI.screenWidth-size.x),Mathf.Clamp(r.y,0,UI.screenHeight-size.y),size.x,size.y);
    }
    internal static void Open(CircuitDesk desk,StartGate gate){
        var prior=Find.WindowStack.WindowOfType<GradeWindow>();
        if(prior?.desk==desk){Find.WindowStack.Notify_ManuallySetFocus(prior);return;}
        prior?.Close(false);Find.WindowStack.Add(new GradeWindow(desk,gate));
    }
    public override void WindowUpdate(){
        base.WindowUpdate();
        if(!CircuitDesk.Shows(gate) || !gate.Spawned || gate.Map!=Find.CurrentMap)Close(false);
    }
    public override void DoWindowContents(Rect r){
        Fill(r,Surface);
        Title(new(6,0,r.width-34,40),CircuitDesk.D("ChkFra"));
        if(Widgets.CloseButtonFor(r)){Close();return;}
        var current=gate.Registered && !gate.Dirty?gate.Traffic:null;
        if(current!=course){course=current;checks=FormulaStandard.GradeOneReport(course);}
        var area=new Rect(4,42,r.width-8,r.height-46);
        if(contentHeight>0)RaceUI.FitWindowHeight(this,46+contentHeight,200);
        var body=new Rect(0,0,RaceUI.BeginScroll(area,ref scroll,contentHeight),Mathf.Max(area.height,contentHeight));
        try{
            var rows=new CircuitDesk.Rows(body.width);
            if(current==null)rows.Note(CircuitDesk.D(CircuitDesk.GradeStatus(gate).Item1));
            else if(!gate.FraTimingReady)rows.Note(CircuitDesk.D("LegacyTiming"),Yellow);
            foreach(string code in CircuitReport.GradeItems){
                var check=checks?.FirstOrDefault(c=>c.Code==code);
                var detail=CircuitReport.GradeDetail(code,check,CircuitExchange.Zh);
                rows.Note((check==null?"—":check.Status==PlanStatus.Pass?"✓":"○")+"  "+detail.requirement,
                    check==null?Muted:check.Status==PlanStatus.Pass?Good:Pending,GameFont.Small);
                rows.Note(CircuitDesk.D("Measured")+"  "+detail.actual);
                if(detail.repair.Length>0)rows.Note(detail.repair,Pending);
                rows.Y+=5;
            }
            contentHeight=rows.Y+4;
        }finally{RaceUI.EndScroll(ref scroll);}
    }
}

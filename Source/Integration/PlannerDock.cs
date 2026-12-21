using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

// Circuit Planner 2.0 dock: one design, staged from route to test run. Full
// facility planning runs once per committed edit, never while a point is dragged.
public sealed partial class SketchBrush {
    internal enum Phase { Route, Timing, Pit, Check, Build, Verify, Decor, Test }
    internal Phase phase;
    TrackDesign planned;
    internal SolvedDesign Solved {get;private set;}
    CircuitPlan geometryPlan;
    internal CircuitPlan Plan {get;private set;}
    internal CircuitSet PlanSet {get;private set;}
    internal CircuitConstruction.Preflight Preflight {get;private set;}
    internal CircuitReport.Result Report {get;private set;}
    bool preflightDirty=true;
    int preflightFrame=-999;
    TrackAnalysis detail;
    CircuitPlan detailFor;
    bool detailQueued;
    Vector2 scroll;
    float bodyHeight=400;
    static bool Zh=>CircuitExchange.Zh;
    static string P(string key)=>("RR_Planner"+key).Translate();
    static string P(string key,params NamedArgument[] args)=>("RR_Planner"+key).Translate(args);
    TrackDesign Current=>store?.Draft??store?.Layout;
    bool KeepPit=>Current?.Pit is {Enabled:false} && store?.Layout!=null;

    void ForgetPlan(){planned=null;geometryPlan=null;Solved=null;Plan=null;PlanSet=null;Preflight=null;Report=null;detail=null;detailFor=null;preflightDirty=true;}

    // Refreshes the plan for the committed design. Called from GUI and update, not per mouse move.
    internal void RefreshPlan(){
        if(store==null || sizeDragging)return;
        var d=Current;
        if(d!=planned){
            planned=d;Solved=null;geometryPlan=null;Plan=null;PlanSet=null;detail=null;
            if(d!=null){
                Solved=DesignSolver.Solve(d);
                if(d.Closed && Solved.Valid){
                    geometryPlan=Plan=CircuitPlanner.Plan(Solved);
                    PlanSet=CircuitSet.From(Plan,store.Selected.Label);
                }
            }
            preflightDirty=true;preflightFrame=-999;
        }
        if(preflightDirty && Time.frameCount-preflightFrame>=30){
            preflightDirty=false;preflightFrame=Time.frameCount;
            if(Plan!=geometryPlan){Plan=geometryPlan;PlanSet=CircuitSet.From(Plan,store.Selected.Label);}
            if(Plan?.Course!=null && (Current.Pit?.Enabled??true) && Plan.MaxBays>0){
                var candidate=PlanOnMap(Solved,geometryPlan.Timing);
                Plan=candidate;PlanSet=CircuitSet.From(candidate,store.Selected.Label);
            }
            Preflight=PlanSet==null?null:CircuitConstruction.Check(Map,store,PlanSet,Placement.Identity,store.Selected,KeepPit);
            Report=Solved==null?null:CircuitReport.Build(null,Solved,Plan,Zh,(0,0),MapChecks());
        }
    }
    CircuitPlan PlanOnMap(SolvedDesign solved,TimingSpec resolvedTiming=null){
        var own=store.Selected.Layout==null?new HashSet<Cell>():CircuitConstruction.Existing(Map,store.Selected.Layout);
        var cache=new Dictionary<Cell,bool>();
        var pit=TerrainDef.Named("RR_PitAsphalt");
        bool Clear(Cell c){
            if(cache.TryGetValue(c,out var open))return open;
            var loc=GravelConstruction.Pos(c);
            return cache[c]=loc.InBounds(Map) && !loc.Fogged(Map) &&
                (own.Contains(c)?!loc.GetThingList(Map).Any(t=>t is Building or Blueprint or RimWorld.Frame &&
                    !CircuitConstruction.CircuitObject(t)):GravelConstruction.Free(Map,loc)) &&
                (solved.Ribbon.Cells.Contains(c) || loc.GetTerrain(Map)==pit || pit.terrainAffordanceNeeded==null || loc.GetTerrain(Map).affordances.Contains(pit.terrainAffordanceNeeded));
        }
        return CircuitPlanner.Plan(solved,Clear,resolvedTiming);
    }
    void OtherPitStraights(){
        var options=new List<FloatMenuOption>();
        foreach(var straight in Plan.Straights.Where(s=>s.Axis && s.Segment!=Plan.Timing.Segment).OrderByDescending(s=>s.Length).Take(4)){
            var design=Current with {Timing=new TimingSpec(straight.Segment,22),Pit=Unpin(Current.Pit)};
            var result=PlanOnMap(DesignSolver.Solve(design));
            if(result.Buildable && result.Bays>0 && CircuitConstruction.Check(Map,store,CircuitSet.From(result,store.Selected.Label),Placement.Identity,store.Selected,KeepPit).Ok)
                options.Add(new FloatMenuOption(P("OtherStraight",straight.Segment,result.Bays),()=>Edit(design)));
        }
        if(options.Count==0)Messages.Message(P("NoOtherStraight"),MessageTypeDefOf.RejectInput,false);
        else Find.WindowStack.Add(new FloatMenu(options));
    }
    IEnumerable<PlanCheck> MapChecks(){
        var p=Preflight;
        if(p==null || p.Ok)yield break;
        yield return new(p.Reason,PlanStatus.Fail,At:p.Blocked.Count>0?new Cell(p.Blocked[0].x,p.Blocked[0].z):null){Detail=CircuitConstruction.Describe(p)};
    }

    void DrawPlan(){
        if(phase==Phase.Route && Plan==null)return;
        RefreshPlan();
        if(PlanSet==null)return;
        var pit=PlanSet.Tiles.Where(t=>t.terrain.defName=="RR_PitAsphalt").Select(t=>GravelConstruction.Pos(t.cell)).Where(c=>c.InBounds(Map)).ToList();
        if(pit.Count>0)GenDraw.DrawFieldEdges(pit,Color.cyan);
        var gravel=PlanSet.Tiles.Where(t=>t.terrain.defName=="RR_Gravel").Select(t=>GravelConstruction.Pos(t.cell)).Where(c=>c.InBounds(Map)).ToList();
        if(gravel.Count>0)GenDraw.DrawFieldEdges(gravel,new Color(1f,.6f,.2f));
        var view=PlanSet.Viewing.Select(GravelConstruction.Pos).Where(c=>c.InBounds(Map)).ToList();
        if(view.Count>0)GenDraw.DrawFieldEdges(view,Color.green);
        foreach(var group in PlanSet.Facilities.GroupBy(f=>f.def.defName is "RR_StartGate" or "RR_FinishStripe")){
            var cells=group.Select(f=>GravelConstruction.Pos(f.cell)).Where(c=>c.InBounds(Map)).ToList();
            GenDraw.DrawFieldEdges(cells,group.Key?Color.magenta:Color.cyan);
        }
        if(PlanSet.Gate is {} g){
            var f=g.rot.FacingCell;var tip=GravelConstruction.Pos(g.cell).ToVector3ShiftedWithAltitude(AltitudeLayer.MetaOverlays)+new Vector3(f.x*3,0,f.z*3);
            var side=new Vector3(-f.z,0,f.x);var back=new Vector3(f.x,0,f.z)*2;
            GenDraw.DrawLineBetween(tip,tip-back+side,SimpleColor.Yellow,.3f);GenDraw.DrawLineBetween(tip,tip-back-side,SimpleColor.Yellow,.3f);
        }
        if(Preflight is {Ok:false} && Preflight.Blocked.Count>0)GenDraw.DrawFieldEdges(Preflight.Blocked.Where(c=>c.InBounds(Map)).Distinct().Take(400).ToList(),Color.red);
    }

    void DrawDock(float leftX,float bottomY){
        const float width=372;
        if(bottomY<400){
            leftX=Mathf.Clamp(leftX+205,0,UI.screenWidth-width);
            bottomY=Mathf.Max(185,UI.screenHeight-210);
        }
        float height=Mathf.Min(680,bottomY-12);
        var rect=new Rect(Math.Max(0,leftX),Math.Max(0,bottomY-height-4),width,height);
        dockRect=rect;
        Find.WindowStack.ImmediateWindow(187391945,rect,WindowLayer.GameUI,()=>{
            if(store==null)return;
            if(sizeDragging && Event.current.type==EventType.Repaint && !Input.GetMouseButton(0))sizeDragging=false;
            RefreshPlan();
            var r=new Rect(0,0,width,height);
            Fill(r,Surface);
            var header=new Rect(0,0,width,30);
            Fill(header,TitleBar);Fill(new(0,0,4,30),Accent);
            RaceUI.Label(new(10,0,150,30),P("Title"),Ink);
            if(RaceUI.Button(new(width-205,4,24,22),"i"))PlannerDialog(new Dialog_MessageBox(P("Manual")));
            if(RaceUI.Button(new(width-176,4,74,22),P("Simple"),Simple)){Simple=true;dirty=true;}
            if(RaceUI.Button(new(width-98,4,92,22),P("Pro"),!Simple)){Simple=false;dirty=true;}
            float y=34;
            DrawCircuitRow(new(6,y,width-12,24));y+=28;
            var phases=(Phase[])Enum.GetValues(typeof(Phase));
            float tab=(width-12)/4f;
            for(int i=0;i<phases.Length;i++){
                var t=new Rect(6+tab*(i%4),y+(i/4)*22,tab,22);
                if(RaceUI.Button(t,P("Phase"+phases[i]),phase==phases[i])){phase=phases[i];scroll=Vector2.zero;}
            }
            y+=48;
            var body=new Rect(6,y,width-12,height-y-34);
            var view=new Rect(0,0,RaceUI.BeginScroll(body,ref scroll,bodyHeight),Mathf.Max(bodyHeight,body.height));
            float used=0;
            try{
                used=phase switch {
                    Phase.Route=>DrawRoute(view.width),Phase.Timing=>DrawTiming(view.width),Phase.Pit=>DrawPit(view.width),
                    Phase.Check=>DrawCheck(view.width),Phase.Build=>DrawBuild(view.width),Phase.Verify=>DrawVerify(view.width),
                    Phase.Decor=>DrawDecor(view.width),_=>DrawTest(view.width)
                };
            }finally{RaceUI.EndScroll(ref scroll);}
            bodyHeight=used+8;
            DrawFooter(new(6,height-30,width-12,24));
        },absorbInputAroundWindow:false);
    }

    void DrawCircuitRow(Rect r){
        void Switch(TrackSketches.DesignSlot slot){
            store.Select(slot);history.Clear();redo.Clear();moving=selectedPoint=-1;sizeDragging=false;dirty=true;error=null;fault=null;ForgetPlan();
        }
        if(RaceUI.Button(new(r.x,r.y,150,r.height),store.Selected.Label)){
            var options=store.Designs.Where(s=>s.Layout!=null || s.Draft!=null)
                .Select(s=>new FloatMenuOption(s.Label,()=>Switch(s))).ToList();
            options.Add(new FloatMenuOption("RR_NewCircuit".Translate(),()=>Switch(new())));
            Find.WindowStack.Add(new FloatMenu(options));
        }
        if(nameFocused && Event.current.type==EventType.KeyDown && Event.current.keyCode is KeyCode.Escape or KeyCode.Return or KeyCode.KeypadEnter){
            BlurName();Event.current.Use();
        }
        if(blurRequested){GUI.FocusControl(null);blurRequested=false;}
        GUI.SetNextControlName("RR_CircuitName");
        var field=new Rect(r.x+154,r.y,r.width-154,r.height);
        store.Selected.Name=Widgets.TextField(field,store.Selected.Name??"",48);
        nameFocused=GUI.GetNameOfFocusedControl()=="RR_CircuitName";
        if(!nameFocused && string.IsNullOrEmpty(store.Selected.Name))RaceUI.Label(field.ContractedBy(3),P("NameHint"),Muted);
        if(nameFocused && Event.current.rawType==EventType.MouseDown && !field.Contains(Event.current.mousePosition))BlurName();
    }

    // Lays out wrapped text and returns the height used.
    static float Wrap(float x,float y,float w,string text,Color ink,GameFont font=GameFont.Tiny){
        float h=RaceUI.WrappedHeight(text,w,font);
        RaceUI.Label(new(x,y,w,h),text,ink,TextAnchor.UpperLeft,font,true);
        return h;
    }
    bool Btn(float x,float y,float w,string label,bool enabled=true,bool on=false,string hint=null)=>
        RaceUI.Button(new(x,y,w,22),label,enabled?(on?RaceUI.Style.On:RaceUI.Style.Default):RaceUI.Style.Disabled,hint);

    void EditCurrent(Func<TrackDesign,TrackDesign> change){
        var d=Current;if(d==null)return;
        Edit(change(d),store.Extend);
    }

    float DrawRoute(float w){
        float y=0;
        var d=Current;
        y+=Wrap(0,y,w,Simple?P("SimpleHelp"):P("ProHelp"),Muted)+4;
        if(!Simple && d is not {Closed:true}){
            if(Btn(0,y,w,P("Snap45"),true,snap45)){snap45=!snap45;dirty=true;}
            y+=26;
        }
        // Width applies to the selected control, or to new points.
        RaceUI.Label(new(0,y,110,22),selectedPoint>=0?P("LocalWidth",width):"RR_SketchWidth".Translate(width).ToString(),Ink);
        void SetWidth(int value){
            width=Mathf.Clamp(value,3,13);dirty=true;
            if(d==null)return;
            if(selectedPoint>=0){UpdatePoint();return;}
            if(Simple)EditCurrent(x=>x with {Points=x.Points.Select(p=>p.Auto?p with {Width=width}:p).ToArray()});
        }
        int selected=selectedPoint;
        if(Btn(112,y,28,"−",width>3))SetWidth(width-2);
        if(Btn(144,y,28,"+",width<13))SetWidth(width+2);
        y+=26;
        RaceUI.Label(new(0,y,110,22),P("Style"),Ink);
        var style=d?.Style??CornerStyle.Balanced;
        float bx=112,styleWidth=(w-bx-8)/3;
        foreach(var s in (CornerStyle[])Enum.GetValues(typeof(CornerStyle))){
            if(Btn(bx,y,styleWidth,P("Style"+s),d!=null,style==s,P("Tip"+s)))EditCurrent(x=>x with {Style=s});
            bx+=styleWidth+4;
        }
        y+=26;
        if(selected>=0 && d!=null && selected<d.Points.Length){
            var p=d.Points[selected];
            RaceUI.Section(new(0,y,w,18),P("Point",selected));y+=20;
            if(!Simple){
                if(Btn(0,y,90,P("Auto"),true,autoPoint)){autoPoint=true;UpdatePoint();}
                if(Btn(94,y,90,P("Locked"),true,!autoPoint)){autoPoint=false;UpdatePoint();}
                if(Btn(188,y,w-188,("RR_Sketch"+shape).Translate()+" "+size,!autoPoint)){shape=(CornerShape)(((int)shape+1)%3);UpdatePoint();}
                y+=26;
                if(Btn(0,y,40,"−",!autoPoint && size>2)){size--;UpdatePoint();}
                if(Btn(44,y,40,"+",!autoPoint && size<sizeSliderMax)){size++;UpdatePoint();}
                if(!autoPoint){
                    RaceUI.Label(new(90,y,76,22),P("CornerSize",size),Ink);
                    var slider=new Rect(168,y+3,w-172,18);
                    if(Event.current.type==EventType.MouseDown && Event.current.button==0 && slider.Contains(Event.current.mousePosition)){
                        sizeDragging=true;sliderRecorded=false;
                    }
                    int value=Mathf.RoundToInt(Widgets.HorizontalSlider(slider,size,2,sizeSliderMax,roundTo:1));
                    if(value!=size){
                        size=value;
                        if(UpdatePoint(!sizeDragging || !sliderRecorded))sliderRecorded=true;
                    }
                }
                y+=26;
            }
            if(Btn(0,y,(w-4)/2,P("InsertAfter"))){
                var next=d.Points[(selected+1)%d.Points.Length].Position;
                if(d.Closed || selected<d.Points.Length-1)Insert(selected,(p.Position+next)*.5);
            }
            if(Btn((w+4)/2,y,(w-4)/2,P("DeletePoint")))Delete(selected);
            y+=26;
        }
        RaceUI.Section(new(0,y,w,18),P("Status"));y+=20;
        if(d==null){y+=Wrap(0,y,w,P("Empty"),Muted)+4;return y;}
        string status=P("StatusLine",d.Points.Length,d.Closed?P("Closed"):P("Open"),Solved!=null?Solved.Length.ToString("0"):"-");
        if(Plan?.Course!=null)status+="\n"+P("Summary",Plan.Course.Track.Length.ToString("0"),Plan.Slots,Plan.Course.Recommended,Plan.GradeOne?P("GradeOne"):P("Local"));
        y+=Wrap(0,y,w,status,Ink)+6;
        y=DrawIssues(w,y,item=>item.Issue!=null || item.Check?.Code is "Route" or "Timing" or "Pit");
        return y;
    }

    float DrawIssues(float w,float y,Func<(CircuitReport.Line Line,DesignIssue Issue,PlanCheck Check),bool> filter){
        if(Report==null)return y;
        var items=Report.Items.Where(filter).ToList();
        if(items.Count==0){y+=Wrap(0,y,w,P("NoProblems"),Good)+4;return y;}
        foreach(var item in items){
            var ink=item.Line.Level=="E"?Bad:Warn;
            float h=Wrap(0,y,w-112,item.Line.Text,ink);
            Cell? at=item.Issue!=null?item.Issue.At.Cell:item.Check?.At;
            if(at is Cell c && Btn(w-108,y,52,P("Locate")))Find.CameraDriver.JumpToCurrentMapLoc(GravelConstruction.Pos(c));
            var fix=Fix(item.Issue,item.Check);
            if(fix!=null && Btn(w-52,y,52,P("Fix")))Edit(fix,store.Extend);
            y+=Mathf.Max(h,24)+4;
        }
        return y;
    }
    TrackDesign Fix(DesignIssue issue,PlanCheck check){
        var d=Current;if(d==null)return null;
        if(issue!=null)return DesignSolver.Repair(d,issue);
        if(check?.Code=="Timing" && check.Detail=="NoAxis" && Plan?.Timing!=null)return CircuitPlanner.Straighten(d,Plan.Timing.Segment);
        if(check?.Code=="Pit" && check.Detail is "Contact" && d.Pit is var pit)return d with {Pit=(pit??new PitSpec(0,0)) with {Side=-(Plan?.PitSide??0)}};
        return null;
    }

    float DrawTiming(float w){
        float y=0;var d=Current;
        if(Plan==null || Solved==null){y+=Wrap(0,y,w,P("CloseFirst"),Muted);return y;}
        y+=Wrap(0,y,w,P("TimingHelp"),Muted)+4;
        int chosen=Plan.Timing?.Segment??-1;
        foreach(var s in Plan.Straights.Where(s=>s.Length>=12).OrderByDescending(s=>s.Length).Take(8)){
            string label=P("Straight",s.Segment,s.Length.ToString("0"))+(s.Axis?"":" · "+P("NotAxis"));
            if(Btn(0,y,w-90,label,s.Axis,s.Segment==chosen))EditCurrent(x=>x with {Timing=new TimingSpec(s.Segment,Plan.Timing?.Segment==s.Segment?Plan.Timing.FinishFromEnd:22)});
            if(!s.Axis && Btn(w-86,y,86,P("Straighten")))Edit(CircuitPlanner.Straighten(d,s.Segment),store.Extend);
            y+=26;
        }
        if(Plan.Timing!=null){
            RaceUI.Label(new(0,y,w,22),P("FinishFromEnd",Plan.Timing.FinishFromEnd.ToString("0")),Ink);y+=22;
            float bx=0;
            foreach(int delta in new[]{-10,-1,1,10}){
                if(Btn(bx,y,60,(delta>0?"+":"")+delta)){
                    var t=Plan.Timing;EditCurrent(x=>x with {Timing=new TimingSpec(t.Segment,Math.Max(0,t.FinishFromEnd+delta))});
                }
                bx+=64;
            }
            y+=26;
        }
        if(Btn(0,y,(w-4)/2,P("TimingAuto"),d.Timing!=null))EditCurrent(x=>x with {Timing=null});
        if(Btn((w+4)/2,y,(w-4)/2,P("Reverse"),true,d.Reverse))EditCurrent(x=>x with {Reverse=!x.Reverse});
        y+=28;
        y=DrawGrade(w,y);
        y=DrawIssues(w,y,item=>item.Check?.Code=="Timing");
        return y;
    }
    // Warnings that only withhold Grade 1 (grid below 20, no pit lane) are shown as pending qualification.
    static bool GradeOnly(CircuitReport.Line line)=>line.Code is "SLOTS" or "PIT_DISABLED";
    float DrawGrade(float w,float y){
        if(Report==null || Plan?.Course==null)return y;
        RaceUI.Section(new(0,y,w,18),Plan.GradeOne?P("GradeOneMet"):P("GradeOneMissing"));y+=20;
        y+=Wrap(0,y,w,P("LocalOk",Plan.Slots),Plan.Slots>=2?Good:Bad)+2;
        foreach(var g in Report.Grade)y+=Wrap(0,y,w,(g.Level=="ok"?"✓ ":"○ ")+g.Text,g.Level=="ok"?Good:RaceUI.Pending)+2;
        return y+4;
    }

    float DrawPit(float w){
        float y=0;var d=Current;
        if(Plan==null){y+=Wrap(0,y,w,P("CloseFirst"),Muted);return y;}
        var pit=d.Pit??new PitSpec(0,0);
        if(Btn(0,y,w,P("PitEnabled"),true,pit.Enabled))EditCurrent(x=>x with {Pit=pit with {Enabled=!pit.Enabled}});
        y+=26;
        if(!pit.Enabled && store.Layout!=null)y+=Wrap(0,y,w,P("PitKept"),Muted)+4;
        if(pit.Enabled){
            RaceUI.Label(new(0,y,80,22),P("PitSide"),Ink);
            float bx=82;
            foreach(var (side,key) in new[]{(0,"Auto"),(1,"Left"),(-1,"Right")}){
                if(Btn(bx,y,84,P(key),true,pit.Side==side))EditCurrent(x=>x with {Pit=pit with {Side=side}});
                bx+=88;
            }
            y+=26;
            y+=Wrap(0,y,w,P("Boxes",Plan.Bays,Plan.RecommendedBays,Plan.MaxBays,Plan.TheoreticalBays,geometryPlan.MaxBays),Ink)+4;
            if(pit.Boxes>0 && pit.Boxes!=Plan.Bays)y+=Wrap(0,y,w,P("RequestedBoxes",pit.Boxes,Plan.RecommendedBays),Warn)+4;
            if(Btn(0,y,70,P("Auto"),true,pit.Boxes==0))EditCurrent(x=>x with {Pit=pit with {Boxes=0}});
            if(Btn(74,y,40,"−",pit.Boxes!=1))EditCurrent(x=>x with {Pit=pit with {Boxes=Math.Max(1,(pit.Boxes==0?Plan.Bays:pit.Boxes)-1)}});
            if(Btn(118,y,40,"+",(pit.Boxes==0?Plan.Bays:pit.Boxes)<Math.Max(1,Plan.MaxBays)))EditCurrent(x=>x with {Pit=pit with {Boxes=Math.Min(CircuitPlanner.MaxPitBays,(pit.Boxes==0?Plan.Bays:pit.Boxes)+1)}});
            y+=26;
            if(Plan.Bays==0 && Plan.Timing!=null){if(Btn(0,y,w,P("OtherPit")))OtherPitStraights();y+=26;}
            if(pit.EntryBeforeFinish.HasValue || pit.ExitAfterFinish.HasValue){
                if(Btn(0,y,w,P("PitResetPlacement")))EditCurrent(x=>x with {Pit=pit with {EntryBeforeFinish=null,ExitAfterFinish=null}});
                y+=26;
            }
        }
        RaceUI.Section(new(0,y,w,18),P("Extras"));y+=20;
        if(Btn(0,y,(w-4)/2,P("Gravel"),true,d.Gravel))EditCurrent(x=>x with {Gravel=!x.Gravel});
        if(Btn((w+4)/2,y,(w-4)/2,P("Viewing"),true,!d.NoViewing))EditCurrent(x=>x with {NoViewing=!x.NoViewing});
        y+=28;
        y=DrawIssues(w,y,item=>item.Check?.Code=="Pit");
        return y;
    }

    float DrawCheck(float w){
        float y=0;
        if(Report==null){y+=Wrap(0,y,w,P("Empty"),Muted);return y;}
        var verdict=Report.GradeOne?P("VerdictGradeOne"):Report.Buildable?P("VerdictLocal"):P("VerdictFail");
        y+=Wrap(0,y,w,verdict,Report.Buildable?Good:Bad,GameFont.Small)+4;
        if(PlanSet!=null){
            y+=Wrap(0,y,w,P("Stats",PlanSet.Length.ToString("0"),PlanSet.SizeX,PlanSet.SizeZ,PlanSet.Slots,PlanSet.Recommended,PlanSet.Bays,PlanSet.Steel.ToString("N0"),(PlanSet.Work/1000f).ToString("0.0")),Ink)+4;
        }
        RaceUI.Section(new(0,y,w,20),P("Conditions"));y+=24;
        foreach(var line in Report.Errors)y+=Wrap(0,y,w,"✗ "+line.Text,Bad)+2;
        foreach(var line in Report.Warnings)y+=GradeOnly(line)?Wrap(0,y,w,"○ "+line.Text,RaceUI.Pending)+2:Wrap(0,y,w,"! "+line.Text,Warn)+2;
        foreach(var line in Report.Passed.Where(l=>l.Code!="SUMMARY"))y+=Wrap(0,y,w,"✓ "+line.Text,Good)+2;
        y=DrawGrade(w,y+4);
        RaceUI.Section(new(0,y,w,18),P("Detail"));y+=20;
        if(detail!=null && detailFor==Plan){
            var names=new[]{"Sprint","Apex","Launch"};
            for(int i=0;i<detail.Flying.Length;i++)
                y+=Wrap(0,y,w,P("LapTime",names[i],detail.Flying[i] is double t?t.ToString("0.0"):"-"),Ink)+2;
            y+=Wrap(0,y,w,P("Speeds",RimRacingMod.SpeedKmh(detail.MinimumSpeed??0).ToString("0"),RimRacingMod.SpeedKmh(detail.MaximumSpeed??0).ToString("0")),Ink)+2;
            y+=Wrap(0,y,w,P("Zones",Regions(AnalysisLayer.Braking),Regions(AnalysisLayer.Bottleneck),Regions(AnalysisLayer.Passing)),Ink)+4;
        }else if(Btn(0,y,w,detailQueued?P("Running"):P("RunDetail"),Plan?.Course!=null && !detailQueued)){
            var course=Plan.Course;var forPlan=Plan;detailQueued=true;
            LongEventHandler.QueueLongEvent(()=>{
                try{
                    var models=new[]{"RR_A","RR_B","RR_C"}.Select(id=>DefDatabase<RacingCarDef>.GetNamed(id).Spec).ToArray();
                    var result=new TrackAnalysis(course,models);
                    if(Plan==forPlan){detail=result;detailFor=forPlan;}
                }finally{detailQueued=false;}
            },"LoadingLongEvent",false,null);
        }
        y+=28;
        if(Btn(0,y,w,P("CopyReport"),Report!=null)){GUIUtility.systemCopyBuffer=Report.Text;Messages.Message(P("Copied"),MessageTypeDefOf.SilentInput,false);}
        return y+28;
    }
    int Regions(AnalysisLayer layer)=>detail.Regions.Length>(int)layer?detail.Regions[(int)layer].Length:0;

    float DrawBuild(float w){
        float y=0;
        var slot=store.Selected;
        if(slot.Total>0 || slot.autoVerify){
            int done=store.Done(slot);
            RaceUI.Label(new(0,y,w,22),P("Progress",done,slot.Total),Ink);y+=22;
            Meter(new(0,y,w,8),slot.Total==0?0:done/(double)slot.Total,Accent);y+=14;
            if((done<slot.Total || slot.autoVerify) && Btn(0,y,w,P("CancelOrders"))){
                int n=store.CancelOrders(slot);Messages.Message(P("Cancelled",n),MessageTypeDefOf.SilentInput,false);
            }
            y+=28;
        }
        if(PlanSet==null || Preflight==null){y+=Wrap(0,y,w,P("CloseFirst"),Muted);return y;}
        var p=Preflight;
        string diff=P("Diff",p.Orders.Count,p.NewFacilities.Count,p.Kept,p.Obsolete.Count,p.ObsoleteRoad.Count,p.Waiting.Count);
        y+=Wrap(0,y,w,diff,Ink)+4;
        if(p.Waiting.Count>0)y+=Wrap(0,y,w,P("WaitingHelp"),Warn)+4;
        if(!p.Ok)y+=Wrap(0,y,w,CircuitConstruction.Describe(p),Bad)+4;
        if(Plan!=null && !Plan.Buildable)y+=Wrap(0,y,w,P("FixFirst"),Bad)+4;
        y+=Wrap(0,y,w,DebugSettings.godMode?P("GodBuild"):P("NormalBuild"),Muted)+4;
        bool ready=p.Ok && Plan!=null && Plan.Buildable && (p.Orders.Count+p.NewFacilities.Count+p.Obsolete.Count+p.ObsoleteRoad.Count+p.Waiting.Count>0);
        if(RaceUI.Button(new(0,y,w,26),P("Build"),ready?RaceUI.Style.Primary:RaceUI.Style.Disabled))Build();
        return y+30;
    }
    bool ProtectRace(){
        var gate=Gate();if(gate==null)return false;
        var manager=gate.Manager;
        if(!manager.ConstructionLocked(gate))return false;
        Messages.Message(P("ActiveRace"),gate,MessageTypeDefOf.RejectInput,false);return true;
    }
    internal bool Build(bool confirmed=false){
        Connect();if(ProtectRace())return false;
        preflightDirty=true;preflightFrame=-999;RefreshPlan();
        if(PlanSet==null || Plan==null || !Plan.Buildable){Messages.Message(P("FixFirst"),MessageTypeDefOf.RejectInput,false);return false;}
        var p=Preflight;
        if(p==null || !p.Ok){Messages.Message(p==null?P("CloseFirst"):CircuitConstruction.Describe(p),MessageTypeDefOf.RejectInput,false);return false;}
        if(p.Orders.Count+p.NewFacilities.Count+p.Obsolete.Count+p.ObsoleteRoad.Count+p.Waiting.Count==0)return false;
        if(p.ChangesExisting && !confirmed){
            var map=Map;var target=store.Selected;var expected=Current;
            PlannerDialog(Dialog_MessageBox.CreateConfirmation(P("ConfirmChanges",p.Obsolete.Count,p.ObsoleteRoad.Count,p.Orders.Count,p.NewFacilities.Count),()=>{
                if(Find.CurrentMap!=map || map.GetComponent<TrackSketches>().Selected!=target || (target.Draft??target.Layout)!=expected)return;
                Connect();Build(true);
            }));
            return false;
        }
        var slot=store.Selected;var old=store.Layout;var design=Plan.Design;var set=PlanSet;
        bool direct=DebugSettings.godMode;
        bool ok=CircuitConstruction.Execute(Map,store,set,Placement.Identity,p,direct,(area,orders)=>{
            store.PublishPlanner(slot,design with {Id=old?.Id??design.Id,Revision=(old?.Revision??0)+1},area,orders,p,direct);
        });
        if(!ok)return false;
        history.Clear();redo.Clear();moving=selectedPoint=-1;sizeDragging=false;dirty=true;ForgetPlan();
        phase=Phase.Verify;
        Messages.Message(direct?"RR_LibraryBuilt".Translate():"RR_LibraryPlaced".Translate(p.Orders.Count+p.NewFacilities.Count),MessageTypeDefOf.TaskCompletion,false);
        return true;
    }
    StartGate Gate(){
        var cells=store.Selected.Cells(false);
        if(cells==null)return null;
        return Map.listerBuildings.allBuildingsColonist.OfType<StartGate>().FirstOrDefault(g=>cells.Contains(new Cell(g.Position.x,g.Position.z)));
    }
    float DrawVerify(float w){
        float y=0;
        y+=Wrap(0,y,w,P("VerifyHelp"),Muted)+4;
        var gate=Gate();
        if(gate==null){y+=Wrap(0,y,w,store.Selected.Total>0?P("VerifyPending"):P("NoGate"),Ink);return y+4;}
        if(!gate.Registered)y+=Wrap(0,y,w,P("NotVerified"),Warn)+4;
        else if(gate.Track!=null && gate.Error==null)
            y+=Wrap(0,y,w,P("Verified",gate.Track.Length.ToString("0"),gate.Traffic.Slots.Count,gate.GradeOne?P("GradeOne"):P("Local")),Good)+4;
        else if(gate.Error!=null)y+=Wrap(0,y,w,("RR_Fault_"+gate.Error.Fault).Translate()+$" ({gate.Error.At.X}, {gate.Error.At.Z})",Bad)+4;
        if(Btn(0,y,(w-4)/2,P("Reverify")))gate.Register();
        if(Btn((w+4)/2,y,(w-4)/2,"RR_CircuitDesk".Translate()))CircuitDesk.Open(gate,CircuitDesk.Page.Cert);
        return y+28;
    }
    float DrawDecor(float w){
        float y=0;var gate=Gate();
        y+=Wrap(0,y,w,P("DecorHelp"),Muted)+4;
        if(Btn(0,y,w,P("OpenDecor"),gate?.Track!=null))CircuitDesk.Open(gate,CircuitDesk.Page.Decor);
        y+=26;
        if(Btn(0,y,w,P("OpenSafety"),gate?.Track!=null))CircuitDesk.Open(gate,CircuitDesk.Page.Analysis);
        return y+28;
    }
    float DrawTest(float w){
        float y=0;var gate=Gate();
        y+=Wrap(0,y,w,P("TestHelp"),Muted)+4;
        bool can=gate?.Track!=null && RacingCareer.Local && !gate.Manager.ActivityBusy;
        if(Btn(0,y,w,"RR_FreePractice".Translate(),can,false,RacingCareer.Local?null:"RR_PlannerNeedsLocal".Translate()))gate.Manager.PracticeMenu(gate);
        return y+28;
    }

    void DrawFooter(Rect r){
        float w=(r.width-12)/4f;
        if(Btn(r.x,r.y,w,"RR_SketchUndo".Translate(),history.Count>0 || store.Draft!=null))Undo();
        if(Btn(r.x+w+4,r.y,w,P("Redo"),redo.Count>0))Redo();
        if(Btn(r.x+2*(w+4),r.y,w,"RR_SketchDiscard".Translate(),store.Draft!=null))ConfirmDiscard();
        if(Btn(r.x+3*(w+4),r.y,w,P("More")))Find.WindowStack.Add(new FloatMenu(MoreOptions()));
    }
    List<FloatMenuOption> MoreOptions(){
        var map=Map;var d=Current;
        var list=new List<FloatMenuOption>();
        void Add(string key,Action action,bool enabled=true){
            var o=new FloatMenuOption(P(key),action);
            if(!enabled)o.Disabled=true;
            list.Add(o);
        }
        string name=store.Selected.Label;
        Add("ExportDesign",()=>CircuitExchange.Copy(CircuitFile.Write(d,name)),d!=null && d.Points.Length>=3);
        Add("ExportBuild",()=>CircuitExchange.Copy(CircuitFile.Write(Plan.Design,name,null,true,Plan)),Plan?.Course!=null);
        Add("SaveTemplate",()=>CircuitExchange.SaveTemplate(name,Plan?.Course!=null?CircuitFile.Write(Plan.Design,name,null,true,Plan):CircuitFile.Write(d,name)),d!=null && d.Points.Length>=3);
        Add("Import",()=>Find.WindowStack.Add(new CircuitImportWindow(map)));
        Add("AiAssist",()=>Find.WindowStack.Add(new CircuitPromptWindow(map)));
        Add("OpenLibrary",()=>Find.WindowStack.Add(new CircuitLibraryWindow(map)));
        if(store.Draft==null && store.Layout!=null)
            list.Add(new FloatMenuOption("RR_SketchRedraw".Translate(),()=>Edit(store.Layout with {Closed=false,Points=Array.Empty<DesignPoint>()})));
        if(store.Draft?.Points.Length>=2)
            list.Add(new FloatMenuOption(P("RoadOnly"),()=>Confirm()));
        return list;
    }
}

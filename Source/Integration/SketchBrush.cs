using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using HarmonyLib;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed partial class TrackSketches(Map map) : MapComponent(map) {
    internal static void Look(ref TrackDesign value,string key){
        string data=Scribe.mode==LoadSaveMode.Saving && value!=null?JsonSerializer.Serialize(value):null;
        Scribe_Values.Look(ref data,key);
        if(Scribe.mode==LoadSaveMode.LoadingVars)value=data==null?null:JsonSerializer.Deserialize<TrackDesign>(data);
    }

}

[StaticConstructorOnStartup]
internal static class SketchArchitectCancel {
    static SketchArchitectCancel(){
        var harmony=new Harmony("deltag.rimracing.sketch");
        harmony.Patch(AccessTools.Method(typeof(Blueprint),nameof(Blueprint.TryReplaceWithSolidThing)),
            prefix:new HarmonyMethod(typeof(SketchArchitectCancel),nameof(BeforeFrame)),
            postfix:new HarmonyMethod(typeof(SketchArchitectCancel),nameof(AfterFrame)));
        harmony.Patch(AccessTools.Method(typeof(DesignatorManager),nameof(DesignatorManager.ProcessInputEvents)),
            prefix:new HarmonyMethod(typeof(SketchArchitectCancel),nameof(BeforeInput)));
        harmony.Patch(
            AccessTools.Method(typeof(MainTabWindow_Architect),nameof(MainTabWindow_Architect.OnCancelKeyPressed)),
            prefix:new HarmonyMethod(typeof(SketchArchitectCancel),nameof(BeforeCancel)));
    }

    static void BeforeFrame(Blueprint __instance,out Map __state)=>__state=__instance.Map;
    static void AfterFrame(Blueprint __instance,Map __state,Thing createdThing,bool __result){
        if(__result && createdThing is Frame && __state!=null && __instance.def.entityDefToBuild?.defName.StartsWith("RR_",StringComparison.Ordinal)==true)
            __state.GetComponent<TrackSketches>().ReplaceOwnedOrder(__instance,createdThing);
    }
    internal static bool DialogOpen=>Find.WindowStack.Windows.Any(w=>w.layer>=WindowLayer.Dialog && w is not ImmediateWindow && (w.absorbInputAroundWindow || w is FloatMenu));
    static bool BeforeInput()=>Find.DesignatorManager.SelectedDesignator is not SketchBrush brush || (!DialogOpen && brush.BeforeMapInput(Event.current));
    static bool BeforeCancel(){
        var ev=Event.current;
        if(ev is not {type:EventType.KeyDown,keyCode:KeyCode.Escape} ||
            Find.DesignatorManager.SelectedDesignator is not SketchBrush brush)
            return true;

        if(DialogOpen)return false;
        // Architect can receive Cancel before the designator manager. Leave its menu open for the next sketch.
        brush.Escape();
        ev.Use();
        return false;
    }
}

public sealed partial class SketchBrush : Designator {
    private enum Tile { Built, Pending, New, Blocked }
    private sealed record Overlay(HashSet<Cell> Cells,List<IntVec3>[] Groups,Vector3[] Line,Cell? Outside);
    private readonly Dictionary<(DesignPoint,DesignPoint,DesignPoint,DesignPoint),Overlay> edges=new();
    private readonly Stack<(TrackDesign draft,bool extend)> history=new();
    private Map workingMap;
    private TrackSketches store;
    private TerrainDef asphalt;
    private Designator_Build build;
    private int width=7,size=9,sizeSliderMax=60,moving=-1,selectedPoint=-1;
    bool snap45,sizeDragging,sliderRecorded,lastHover;
    // Circuit Planner 2.0: simple mode rounds every corner automatically; professional mode can lock sizes.
    internal static bool Simple=true;
    private bool autoPoint=true;
    private readonly Stack<(TrackDesign draft,bool extend)> redo=new();
    private CornerShape shape=CornerShape.Smooth;
    private TrackDesign shownSource;
    private readonly List<IntVec3> handles=new();
    private IntVec3 lastMouse=IntVec3.Invalid;
    private bool lastShift,dirty=true;
    private string error;
    private Cell? fault;
    internal string Problem=>error+" "+fault;
    private readonly HashSet<Overlay> visible=new();
    // Edges share caps. Keep one colour boundary per cell and update only
    // cells owned by changed edges when the mouse moves.
    private readonly List<IntVec3>[] tiles=Enumerable.Range(0,4).Select(_=>new List<IntVec3>()).ToArray();
    private readonly Dictionary<(int,IntVec3),(int Owners,int Index)> indices=new();
    private static readonly Color[] colors={Color.green,Color.cyan,Color.white,Color.red};
    public override bool Visible=>base.Visible && (DebugSettings.godMode || RacingGarage.Researched(RacingGarage.BasicTech));
    public SketchBrush(){
        defaultLabel="RR_Sketch".Translate();defaultDesc="RR_SketchHelp".Translate();
        icon=ContentFinder<Texture2D>.Get("RimRacing/UI/Designators/Planner");
    }
    private void Connect(){
        if(workingMap==Map && store!=null)return;
        Disconnect();
        workingMap=Map;store=Map.GetComponent<TrackSketches>();
        asphalt=TerrainDef.Named("RR_Asphalt");build=new Designator_Build(asphalt);
        workingMap.events.TerrainChanged+=Changed;workingMap.events.ThingSpawned+=ThingChanged;
        workingMap.events.ThingDespawned+=ThingChanged;workingMap.events.CellFogChanged+=FogChanged;
        ForgetPlan();
    }
    private void Disconnect(){
        if(workingMap?.events!=null){
            workingMap.events.TerrainChanged-=Changed;workingMap.events.ThingSpawned-=ThingChanged;
            workingMap.events.ThingDespawned-=ThingChanged;workingMap.events.CellFogChanged-=FogChanged;
        }
        store=null;workingMap=null;edges.Clear();visible.Clear();indices.Clear();
        foreach(var group in tiles)group.Clear();
        history.Clear();redo.Clear();moving=selectedPoint=-1;sizeDragging=false;dirty=true;
        handles.Clear();shownSource=null;error=null;fault=null;ForgetPlan();
    }
    public override void Deselected(){
        nameFocused=false;
        Disconnect();
        base.Deselected();
    }
    bool nameFocused,blurRequested;
    Rect dockRect;
    bool OverWindow=>dockRect.Contains(UI.MousePositionOnUIInverted) || Find.WindowStack.GetWindowAt(UI.MousePositionOnUIInverted)!=null;
    void BlurName(){GUI.FocusControl(null);nameFocused=false;blurRequested=true;}
    // Vanilla Dialog.PreOpen deselects the active designator. Keep the draft tool
    // selected beneath its own modal, including when the player goes back.
    static void PlannerDialog(Dialog_MessageBox window){
        window.layer=WindowLayer.SubSuper;
        Find.WindowStack.Add(window);
    }
    void ConfirmDiscard(bool exit=false){
        var slot=store.Selected;
        PlannerDialog(Dialog_MessageBox.CreateConfirmation(P("ConfirmDiscard"),()=>{
            slot.Draft=null;slot.Extend=false;
            if(store?.Selected==slot){history.Clear();redo.Clear();moving=selectedPoint=-1;sizeDragging=false;dirty=true;if(exit)Find.DesignatorManager.Deselect();}
        },true));
    }
    internal void Escape(){
        if(nameFocused){BlurName();return;}
        Connect();
        if(store.Draft==null){Find.DesignatorManager.Deselect();return;}
        Find.WindowStack.Add(new FloatMenu(new List<FloatMenuOption>{
            new(P("Continue"),()=>{}),new(P("KeepExit"),()=>Find.DesignatorManager.Deselect()),
            new(P("DiscardExit"),()=>ConfirmDiscard(true))
        }));
    }
    internal bool BeforeMapInput(Event ev){
        if(ev.type==EventType.KeyDown){
            if(ev.keyCode==KeyCode.Escape){Escape();ev.Use();return false;}
            if(nameFocused){
                if(ev.keyCode is KeyCode.Return or KeyCode.KeypadEnter){BlurName();ev.Use();}
                return false;
            }
        }
        if(ev.type!=EventType.MouseDown)return true;
        if(OverWindow)return false;
        if(nameFocused)BlurName();
        if(ev.button!=1)return true;
        Connect();
        if(moving>=0){moving=-1;dirty=true;}
        else{
            var mouse=UI.MouseMapPosition();int i=Hit(Current,new V(mouse.x,mouse.z));
            if(i<0)return true;
            Find.WindowStack.Add(new FloatMenu(new List<FloatMenuOption>{new(P("EditPoint"),()=>{moving=-1;FocusPoint(i);}),new(P("MovePoint"),()=>SelectPoint(i)),new(P("DeletePoint"),()=>Delete(i))}));
        }
        ev.Use();return false;
    }
    private void FogChanged(IntVec3 c,bool fogged)=>Changed(c);
    private void ThingChanged(Thing t){
        if(t is Building or Blueprint or Frame)foreach(var cell in t.OccupiedRect())Changed(cell);
    }
    private void Changed(IntVec3 loc){
        preflightDirty=true;
        var cell=new Cell(loc.x,loc.z);
        foreach(var key in edges.Where(e=>e.Value.Cells.Contains(cell)).Select(e=>e.Key).ToArray()){
            edges.Remove(key);dirty=true;
        }
    }
    public override AcceptanceReport CanDesignateCell(IntVec3 c)=>c.InBounds(Map);
    private static int Hit(TrackDesign d,V p)=>d==null?-1:Array.FindIndex(d.Points,k=>(k.Position-p).Norm<=1.25);
    // Automatic corners are stored with their solved sizes, so every ribbon built
    // from a saved design matches what was previewed and ordered.
    internal static TrackDesign Normalize(TrackDesign d)=>d==null || !d.Points.Any(p=>p.Auto)?d:DesignSolver.Solve(d).Design;
    private void Edit(TrackDesign draft,bool extend=false){
        history.Push((store.Draft,store.Extend));redo.Clear();store.Draft=Normalize(draft);store.Extend=extend;
        moving=selectedPoint=-1;sizeDragging=false;dirty=true;error=null;fault=null;
    }
    void RestoreEdit((TrackDesign draft,bool extend) state){
        int count=Current?.Points.Length??0;
        store.Draft=state.draft;store.Extend=state.extend;
        moving=-1;sizeDragging=false;dirty=true;
        if(selectedPoint>=0 && Current?.Points.Length==count && selectedPoint<count)FocusPoint(selectedPoint);
        else selectedPoint=-1;
    }
    internal void Redo(){
        Connect();
        if(!redo.TryPop(out var next))return;
        history.Push((store.Draft,store.Extend));RestoreEdit(next);
    }
    internal void Undo(){
        Connect();
        if(history.TryPop(out var old)){redo.Push((store.Draft,store.Extend));RestoreEdit(old);return;}
        if(store.Draft is {} d){
            store.Draft=d.Closed?d with {Closed=false}:d.Points.Length<=1?null:d with {Points=d.Points[..^1]};
            store.Extend=false;moving=selectedPoint=-1;sizeDragging=false;dirty=true;
        }
    }
    internal void CancelSketch(){Connect();store.Draft=null;store.Extend=false;history.Clear();redo.Clear();moving=selectedPoint=-1;sizeDragging=false;dirty=true;}
    private DesignPoint Make(V p)=>new(p.X,p.Z,width,size,shape){Auto=Simple || autoPoint};
    // Inserting or deleting a point keeps the chosen timing straight attached to the same segment.
    private static TimingSpec Shift(TimingSpec t,int at,int delta)=>t==null || t.Segment<at?t:t with {Segment=Math.Max(0,t.Segment+delta)};
    internal void Insert(int segment,V at){
        var d=store.Draft??store.Layout;if(d==null || segment<0)return;
        var pts=d.Points.ToList();pts.Insert(segment+1,Make(at));
        bool split=d.Timing?.Segment==segment;
        Edit(d with {Points=pts.ToArray(),Timing=split?null:Shift(d.Timing,segment+1,1),
            Pit=split?Unpin(d.Pit):d.Pit});
    }
    static PitSpec Unpin(PitSpec p)=>p==null?null:p with {EntryBeforeFinish=null,ExitAfterFinish=null};
    internal void Delete(int index){
        var d=store.Draft??store.Layout;if(d==null || index<0 || index>=d.Points.Length)return;
        var pts=d.Points.ToList();pts.RemoveAt(index);
        var timing=d.Timing;
        if(timing!=null && (timing.Segment==index || timing.Segment==(index+pts.Count)%(pts.Count+1)))timing=null;
        else timing=Shift(timing,index,-1);
        Edit(d with {Points=pts.ToArray(),Closed=d.Closed && pts.Count>=3,Timing=timing,Pit=timing==null && d.Timing!=null?Unpin(d.Pit):d.Pit});
    }
    private static V Center(IntVec3 c)=>new Cell(c.x,c.z).Center;
    private TrackDesign Proposed(IntVec3 c,bool shift){
        var draft=moving>=0?Current:store.Draft;
        var p=Center(c);
        if(draft==null)return null;
        var points=draft.Points;
        if(points.Length==0)return draft with {Points=new[]{Make(p)}};
        if(moving>=0){
            var changed=(DesignPoint[])points.Clone();
            changed[moving]=changed[moving] with {X=p.X,Z=p.Z};
            return draft with {Points=changed};
        }
        if(draft.Closed)return draft;
        if(points.Length>=3 && Hit(draft,p)==0 && !store.Extend)return draft with {Closed=true};
        var end=points[^1].Position;
        if(store.Extend && points.Length>=2){
            var tangent=(end-points[^2].Position).Unit;
            double length=(p-end).Dot(tangent);
            if(length<1)return draft;
            p=end+tangent*length;
        }else if(shift || snap45){
            var delta=p-end;
            double angle=Math.Round(Math.Atan2(delta.Z,delta.X)/(Math.PI/4))*Math.PI/4;
            var dir=new V(Math.Cos(angle),Math.Sin(angle));p=end+dir*delta.Dot(dir);
        }
        if((p-end).Norm<.8)return draft;
        return draft with {Points=points.Append(Make(p)).ToArray()};
    }
    public override void DesignateSingleCell(IntVec3 c){
        if(!Visible || !CanDesignateCell(c))return;
        Connect();
        var p=Center(c);var d=store.Draft;var saved=store.Layout;
        bool click=Event.current?.type==EventType.MouseDown;
        var mouse=click?UI.MouseMapPosition():default;
        var cursor=click?new V(mouse.x,mouse.z):p;
        var current=d??saved;
        if(moving<0 && current?.Points.Length>=2 && (Event.current?.alt==true || current.Closed && Hit(current,cursor)<0)){
            int hit=SegmentAt(current,cursor);
            if(Event.current?.alt==true){Insert(hit>=0?hit:DesignSolver.NearestSegment(current.Points,current.Closed,cursor),cursor);return;}
            if(hit>=0){Find.WindowStack.Add(new FloatMenu(new List<FloatMenuOption>{new(P("InsertPoint"),()=>Insert(hit,cursor))}));return;}
        }
        if(moving>=0){
            int movedIndex=moving;
            if(Current.Points[movedIndex].Position.Cell!=new Cell(c.x,c.z))Edit(Proposed(c,false));
            moving=-1;FocusPoint(movedIndex);return;
        }
        if(d==null){
            int hit=Hit(saved,cursor);
            if(hit>=0){
                if(!saved.Closed && (hit==0 || hit==saved.Points.Length-1)){
                    var pts=hit==0?saved.Points.Reverse().ToArray():saved.Points;
                    Edit(saved with {Points=pts},true);Settings(pts[^1]);return;
                }
                SelectPoint(hit);return;
            }
            if(saved!=null){Messages.Message("RR_SketchChoose".Translate(),MessageTypeDefOf.RejectInput,false);return;}
            Edit(new(Guid.NewGuid().ToString("N"),0,false,new[]{Make(p)}));return;
        }
        int index=Hit(d,cursor);
        if(index>=0 && moving<0 && (d.Closed || index!=0 || d.Points.Length<3 || Event.current?.control==true)){
            SelectPoint(index);return;
        }
        if(d.Closed && moving<0)return;
        var proposed=Proposed(c,Event.current?.shift==true);
        if(proposed==d)return;
        Edit(proposed);
    }
    private void Settings(DesignPoint point){
        width=point.Width;size=point.Size;shape=point.Shape;autoPoint=point.Auto;
        if(!sizeDragging)sizeSliderMax=Math.Max(60,size);
        dirty=true;
    }
    void FocusPoint(int index){selectedPoint=index;Settings(Current.Points[index]);}
    private void SelectPoint(int index){moving=index;FocusPoint(index);}
    bool UpdatePoint(bool remember=true){
        var d=Current;
        if(selectedPoint<0 || d==null || selectedPoint>=d.Points.Length)return false;
        var prior=d.Points[selectedPoint];
        var updated=prior with {Width=width,Size=size,Shape=shape,Auto=autoPoint,FixedShape=!autoPoint};
        if(updated==prior)return false;
        if(remember){history.Push((store.Draft,store.Extend));redo.Clear();}
        var points=d.Points.ToArray();points[selectedPoint]=updated;
        store.Draft=Normalize(d with {Points=points});
        Settings(store.Draft.Points[selectedPoint]);error=null;fault=null;
        return true;
    }
    int SegmentAt(TrackDesign d,V cursor){
        double best=1.35;int hit=-1;
        void Test(V a,V b,int i){
            var v=b-a;double t=Math.Clamp((cursor-a).Dot(v)/Math.Max(1e-12,v.Dot(v)),0,1);
            double dist=(cursor-a-v*t).Norm;
            if(dist<=best){best=dist;hit=i;}
        }
        for(int i=0;i<(d.Closed?d.Points.Length:d.Points.Length-1);i++){
            Test(d.Points[i].Position,d.Points[(i+1)%d.Points.Length].Position,i);
            if(!edges.TryGetValue(DesignRibbon.Neighbours(d.Points,d.Closed,i),out var edge))continue;
            for(int j=1;j<edge.Line.Length;j++){
                var a=edge.Line[j-1];var b=edge.Line[j];Test(new(a.x,a.z),new(b.x,b.z),i);
            }
        }
        return hit;
    }
    private Tile State(IntVec3 c){
        if(!c.InBounds(Map) || c.Fogged(Map))return Tile.Blocked;
        var edifice=c.GetEdifice(Map);
        if(edifice?.def.passability==Traversability.Impassable && edifice.def.entityDefToBuild!=asphalt)return Tile.Blocked;
        if(c.GetThingList(Map).Any(t=>t is Blueprint or Frame && t.def.entityDefToBuild!=asphalt))return Tile.Blocked;
        if(c.GetTerrain(Map)==asphalt)return Tile.Built;
        if(c.GetTerrain(Map).defName=="RR_PitAsphalt")return Tile.Blocked;
        if(c.GetThingList(Map).Any(t=>t.def.entityDefToBuild==asphalt))return Tile.Pending;
        return build.CanDesignateCell(c)?Tile.New:Tile.Blocked;
    }
    private void Include(Overlay overlay,bool add){
        for(int i=0;i<tiles.Length;i++){
            var group=tiles[i];
            foreach(var c in overlay.Groups[i]){
                indices.TryGetValue((i,c),out var old);
                if(add){
                    if(old.Owners==0){indices[(i,c)]=(1,group.Count);group.Add(c);}
                    else indices[(i,c)]=(old.Owners+1,old.Index);
                }else if(old.Owners>1)indices[(i,c)]=(old.Owners-1,old.Index);
                else{
                    var last=group[^1];group[old.Index]=last;
                    indices[(i,last)]=(indices[(i,last)].Owners,old.Index);
                    group.RemoveAt(group.Count-1);indices.Remove((i,c));
                }
            }
        }
    }
    private void Rebuild(TrackDesign d){
        if(d!=null && d!=store.Draft && d!=store.Layout)d=Normalize(d);
        var updated=new HashSet<Overlay>();fault=null;error=null;
        handles.Clear();
        if(d!=null)foreach(var p in d.Points){
            var cell=GravelConstruction.Pos(p.Position.Cell);
            if(cell.InBounds(Map))handles.Add(cell);
        }
        var keep=new HashSet<(DesignPoint,DesignPoint,DesignPoint,DesignPoint)>();
        int n=d==null?0:d.Closed?d.Points.Length:d.Points.Length-1;
        for(int i=0;i<n;i++){
            var key=DesignRibbon.Neighbours(d.Points,d.Closed,i);keep.Add(key);
            if(!edges.TryGetValue(key,out var overlay)){
                try{
                    var edge=new DesignEdge(key.before,key.a,key.b,key.after);
                    var groups=colors.Select(_=>new List<IntVec3>()).ToArray();
                    Cell? outside=null;
                    foreach(var cell in edge.Cells){
                        var c=GravelConstruction.Pos(cell);var state=State(c);
                        if(c.InBounds(Map))groups[(int)state].Add(c);
                        else outside=cell;
                    }
                    float y=AltitudeLayer.MetaOverlays.AltitudeFor();
                    var line=edge.Samples.Select(s=>new Vector3((float)s.P.X,y,(float)s.P.Z)).ToArray();
                    edges[key]=overlay=new(edge.Cells,groups,line,outside);
                }catch(SketchError e){fault=e.At;error=e.Message;continue;}
            }
            if(overlay.Outside.HasValue){fault=overlay.Outside;error="Blocked";}
            updated.Add(overlay);
        }
        foreach(var old in visible.Except(updated).ToArray()){Include(old,false);visible.Remove(old);}
        foreach(var fresh in updated.Except(visible).ToArray()){Include(fresh,true);visible.Add(fresh);}
        foreach(var key in edges.Keys.Where(k=>!keep.Contains(k)).ToArray())edges.Remove(key);
    }
    public override void SelectedUpdate(){
        Connect();var c=UI.MouseCell();bool shift=Event.current?.shift==true;
        var source=store.Draft??store.Layout;
        bool hover=!OverWindow && (moving>=0 || store.Draft is {Closed:false});
        if(dirty || shownSource!=source || lastHover!=hover || hover && (lastMouse!=c || shift!=lastShift)){
            Rebuild(hover && c.InBounds(Map)?Proposed(c,shift)??source:source);
            lastHover=hover;lastMouse=c;lastShift=shift;shownSource=source;dirty=false;
        }
        for(int i=0;i<tiles.Length;i++)
            if(tiles[i].Count>0)GenDraw.DrawFieldEdges(tiles[i],colors[i]);
        foreach(var edge in visible){
            for(int i=1;i<edge.Line.Length;i++)
                GenDraw.DrawLineBetween(edge.Line[i-1],edge.Line[i],SimpleColor.Yellow,.22f);
        }
        if(handles.Count!=0)GenDraw.DrawFieldEdges(handles,Color.yellow);
        if(selectedPoint>=0 && source!=null && selectedPoint<source.Points.Length){
            var selectedCell=GravelConstruction.Pos(source.Points[selectedPoint].Position.Cell);
            if(selectedCell.InBounds(Map))GenDraw.DrawFieldEdges(new List<IntVec3>{selectedCell},Color.white);
        }
        if(fault is Cell at && GravelConstruction.Pos(at).InBounds(Map))GenDraw.DrawFieldEdges(new(){GravelConstruction.Pos(at)},Color.red);
        if(moving<0 && !hover)DrawPlan();
    }
    internal bool Confirm(){
        if(!Visible)return false;
        Connect();var d=store.Draft;if(d==null || ProtectRace())return false;
        try{
            var ribbon=new DesignRibbon(d);
            var order=new List<IntVec3>();
            foreach(var cell in ribbon.Cells){
                var c=GravelConstruction.Pos(cell);
                var state=State(c);
                if(state==Tile.Blocked)throw new SketchError("Blocked",cell);
                if(state==Tile.New)order.Add(c);
            }
            // Include pre-existing asphalt and outstanding orders when checking
            // for accidental connections; only completed asphalt is used by races.
            bool Planned(Cell cell){
                if(ribbon.Cells.Contains(cell))return true;
                var at=GravelConstruction.Pos(cell);
                return at.InBounds(Map) && (at.GetTerrain(Map)==asphalt || at.GetThingList(Map).Any(t=>t.def.entityDefToBuild==asphalt));
            }
            var combined=TrackBuilder.Connected(ribbon.Controls[0].Cell,Planned);
            var racingGate=Map.listerBuildings.allBuildingsColonist.OfType<StartGate>().FirstOrDefault(g=>
                g.Manager.ConstructionLocked(g) && combined.Contains(new Cell(g.Position.x,g.Position.z)));
            if(racingGate!=null){Messages.Message(P("ActiveRace"),racingGate,MessageTypeDefOf.RejectInput,false);return false;}
            if(store.Designs.Any(s=>s!=store.Selected && (s.Cells(false)?.Overlaps(combined)==true || s.Cells(true)?.Overlaps(combined)==true)))
                throw new SketchError("Merge",ribbon.Controls[0].Cell);
            if(d.Closed){
                var path=ribbon.Controls;
                try{TrackBuilder.Build(combined,path[0].Cell,(path[1]-path[^1]).Unit,1,3,path);}
                catch(TrackError e){throw new SketchError("Fault_"+e.Fault,e.At);}
            }else{
                foreach(var c in ribbon.Cells){
                    if(!GenAdj.CardinalDirections.Any(v=>combined.Contains(c.Shift(v.x,v.z)) && !ribbon.Cells.Contains(c.Shift(v.x,v.z))))continue;
                    if(new[]{d.Points[0],d.Points[^1]}.All(p=>(c.Center-p.Position).Norm>p.Width*.5+1.5))
                        throw new SketchError("Merge",c);
                }
            }
            foreach(var c in order){
                build.DesignateSingleCell(c);
                if(State(c) is not (Tile.Built or Tile.Pending))throw new SketchError("Blocked",new(c.x,c.z));
            }
            var previous=store.Layout;
            if(previous==null || previous.Id!=d.Id || previous.Closed!=d.Closed || !previous.Points.SequenceEqual(d.Points))
                store.Layout=d with {Revision=d.Revision+1};
            CancelSketch();
            Messages.Message("RR_SketchPlaced".Translate(order.Count),MessageTypeDefOf.TaskCompletion,false);
            return true;
        }catch(SketchError e){
            fault=e.At;error=e.Message;
            Messages.Message(Reason(error)+$" ({e.At.X}, {e.At.Z})",MessageTypeDefOf.RejectInput,false);
            return false;
        }
    }
    private static string Reason(string reason)=>(reason.StartsWith("Fault_")?"RR_"+reason:"RR_Sketch"+reason).Translate();
    public override void SelectedProcessInput(Event ev){
        if(SketchArchitectCancel.DialogOpen)return;
        if(ev.type!=EventType.KeyDown){base.SelectedProcessInput(ev);return;}
        Connect();
        if(nameFocused){if(ev.keyCode is KeyCode.Return or KeyCode.KeypadEnter or KeyCode.Escape){BlurName();ev.Use();}return;}
        switch(ev.keyCode){
            case KeyCode.Return:case KeyCode.KeypadEnter:if(Current?.Closed==true)Build();else Confirm();break;
            case KeyCode.Backspace:if(ev.shift)Redo();else Undo();break;
            case KeyCode.Delete:if(selectedPoint>=0)Delete(selectedPoint);break;
            case KeyCode.Escape:Escape();break;
            case KeyCode.Q:width=Math.Max(3,width-2);break;
            case KeyCode.E:width=Math.Min(13,width+2);break;
            case KeyCode.R:shape=(CornerShape)(((int)shape+1)%3);break;
            default:base.SelectedProcessInput(ev);return;
        }
        if(selectedPoint>=0 && ev.keyCode is KeyCode.Q or KeyCode.E or KeyCode.R)UpdatePoint();
        dirty=true;ev.Use();
    }
    public override void DoExtraGuiControls(float leftX,float bottomY){
        Connect();
        DrawDock(leftX,bottomY);
    }
    public override void DrawMouseAttachments(){
        if(OverWindow || Find.WindowStack.WindowOfType<FloatMenu>()!=null)return;
        string hint=store?.Draft==null || store.Draft.Points.Length==0?"Start":moving>=0?"Move":store.Extend?"Extend":store.Draft.Closed?"Finish":"Add";
        GenUI.DrawMouseAttachment(icon,("RR_Sketch"+hint).Translate()+"\n"+"RR_SketchSettings".Translate(width,
            ("RR_Sketch"+shape).Translate(),size)+(error==null?"":"\n"+Reason(error)));
    }
}

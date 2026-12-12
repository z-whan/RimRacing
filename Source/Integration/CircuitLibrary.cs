using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed class CircuitLibrary : Designator_Place {
    CircuitTemplate selected;
    CircuitSet set;
    readonly bool debugPlacement;
    static bool CyclePresets=>RimRacingMod.Audio?.CycleCircuitPresets??true;
    public override BuildableDef PlacingDef=>ThingDef.Named("RR_StartGate");
    public override ThingDef StuffDef=>null;
    public override ThingStyleDef ThingStyleDefForPreview=>null;
    int rotation=>placingRot.AsInt;
    bool mirror;
    Placement At(IntVec3 center)=>new(center,rotation,mirror);
    public override bool Visible=>base.Visible && (debugPlacement || DebugSettings.godMode || RacingGarage.Researched(RacingGarage.BasicTech));
    public CircuitLibrary():this(false){}
    internal CircuitLibrary(bool debugPlacement){
        this.debugPlacement=debugPlacement;
        defaultLabel="RR_Library".Translate();defaultDesc="RR_LibraryHelp".Translate();
        icon=ContentFinder<Texture2D>.Get("RimRacing/UI/Designators/Library");
    }
    internal static string TemplateLabel(CircuitTemplate t)=>("RR_Template_"+t.Id.Replace('-','_')).Translate();
    public override void ProcessInput(Event ev){
        var options=new List<FloatMenuOption>{new("RR_LibraryOpen".Translate(),()=>Find.WindowStack.Add(new CircuitLibraryWindow(Map)))};
        options.AddRange(CircuitTemplates.Library.Select(t=>new FloatMenuOption(TemplateLabel(t)+" · "+
            ("RR_Use_"+t.Id.Replace('-','_')).Translate(t.PreviewMetres)+" · "+"RR_LibraryGrid".Translate(t.RatedGrid,t.Cars),()=>{Choose(t);Find.DesignatorManager.Select(this);})));
        Find.WindowStack.Add(new FloatMenu(options));
    }
    internal void Choose(CircuitTemplate t,bool legacy=false){
        placingRot=Rot4.North;mirror=false;selected=t;set=CircuitSet.From(t,legacy);
    }
    // Planner designs, saved player templates and imported files use the same placement.
    // V2: the mouse holds the centre of the whole circuit and its facilities, not the file's origin.
    internal void Choose(CircuitSet custom){placingRot=Rot4.North;mirror=false;selected=null;set=custom?.Centered();}
    internal static IEnumerable<(IntVec3,BuildableDef)> LegacyOrders(TrackDesign design){
        if(design is not {Closed:true,Revision:1} || design.Points.Length==0)return null;
        foreach(var template in CircuitTemplates.Library.Where(t=>t.Corners.Length==design.Points.Length)){
            for(int turns=0;turns<4;turns++)foreach(bool flip in new[]{false,true}){
                var local=new Placement(IntVec3.Zero,turns,flip);
                var first=local.Map(template.Corners[0]);
                var center=GravelConstruction.Pos(design.Points[0].Position.Cell)-first;
                var at=new Placement(center,turns,flip);
                if(!template.Design(c=>at.At(c)).Points.SequenceEqual(design.Points))continue;
                var legacy=CircuitSet.From(template,true);
                return legacy.Tiles.Select(f=>(at.Map(f.cell),(BuildableDef)f.terrain))
                    .Concat(legacy.Facilities.Select(f=>(at.Map(f.cell),(BuildableDef)f.def)));
            }
        }
        return null;
    }
    public override AcceptanceReport CanDesignateCell(IntVec3 c)=>c.InBounds(Map);
    public override void SelectedProcessInput(Event ev){
        if(ev.type is EventType.MouseDown or EventType.MouseUp && ev.button==2){
            base.SelectedProcessInput(ev);return;
        }
        if(ev.type!=EventType.KeyDown || set==null)return;
        if(!CyclePresets && (KeyBindingDefOf.Designator_RotateLeft.KeyDownEvent || KeyBindingDefOf.Designator_RotateRight.KeyDownEvent)){
            base.SelectedProcessInput(ev);return;
        }
        if(ev.keyCode==KeyCode.M){mirror=!mirror;ev.Use();return;}
        if(!CyclePresets || selected==null || ev.keyCode is not (KeyCode.Q or KeyCode.E))return;
        var library=CircuitTemplates.Library;
        int index=Array.IndexOf(library,selected);
        if(index<0)return;
        var next=library[(index+library.Length+(ev.keyCode==KeyCode.E?1:-1))%library.Length];
        selected=next;set=CircuitSet.From(next);
        ev.Use();
    }
    // Vanilla's on-screen rotation arrows advertise Q/E. Those keys select presets here.
    public override void DoExtraGuiControls(float leftX,float bottomY){
        if(!CyclePresets || selected==null)base.DoExtraGuiControls(leftX,bottomY);
    }
    public override void Selected(){placingRot=Rot4.North;}
    IntVec3 lastCenter=IntVec3.Invalid;int lastRotation=-1;bool lastMirror;CircuitSet lastSet;
    List<IntVec3> blocked;
    public override void SelectedUpdate(){
        if(set==null)return;
        var center=UI.MouseCell();
        // Map checks for custom sets run only when the placement changes.
        if(selected==null && (center!=lastCenter || rotation!=lastRotation || mirror!=lastMirror || set!=lastSet)){
            lastCenter=center;lastRotation=rotation;lastMirror=mirror;lastSet=set;
            var check=CircuitConstruction.Check(Map,Map.GetComponent<TrackSketches>(),set,At(center));
            blocked=check.Ok?null:check.Blocked;
        }
        set.Draw(At(center),Map,selected==null?blocked:null);
    }
    public override void DrawMouseAttachments(){
        if(set==null || Find.WindowStack.GetWindowAt(UI.MousePositionOnUIInverted)!=null)return;
        string hint=selected==null?"RR_CustomPlacementKeys".Translate():CyclePresets
            ?(Array.IndexOf(CircuitTemplates.Library,selected)>=0?"RR_LibraryKeys":"RR_OfficialPlacementKeys").Translate()
            :"RR_NativePlacementKeys".Translate(KeyBindingDefOf.Designator_RotateLeft.MainKeyLabel,KeyBindingDefOf.Designator_RotateRight.MainKeyLabel);
        GenUI.DrawMouseAttachment(icon,set.Label+"\n"+hint);
    }
    internal static void PlaceOrder(Map map,BuildableDef def,IntVec3 at,Rot4 rot,List<Thing> placed){
        try{
            placed.Add(GenConstruct.PlaceBlueprintForBuild(def,at,map,rot,Faction.OfPlayer,null) ??
                throw new InvalidOperationException(def.defName+" "+at));
        }catch{
            // Preflight requires a clear cell. A hook can fail after spawning the order.
            placed.AddRange(at.GetThingList(map).OfType<Blueprint>().Where(b=>b.def.entityDefToBuild==def));
            throw;
        }
    }
    internal static bool PlacementConflict(Map map,TrackSketches store,HashSet<Cell> footprint,HashSet<Cell> contact,
        out List<TrackSketches.DesignSlot> conflicts){
        bool Occupied(Cell c){
            var at=GravelConstruction.Pos(c);
            return at.InBounds(map) && (at.GetTerrain(map).defName is "RR_Asphalt" or "RR_PitAsphalt" ||
                footprint.Contains(c) && (at.GetTerrain(map).defName=="RR_Gravel" ||
                    at.GetThingList(map).Any(t=>t is Building or Blueprint or Frame)) ||
                at.GetThingList(map).Any(t=>t.def.entityDefToBuild?.defName is "RR_Asphalt" or "RR_PitAsphalt"));
        }
        bool CoversViewing(int id)=>ViewingArea.Resolve(map,id) is {} area &&
            footprint.Select(GravelConstruction.Pos).Any(c=>c.InBounds(map) && area[c]);
        bool occupied=contact.Any(Occupied) || map.listerBuildings.allBuildingsColonist.OfType<StartGate>()
            .Any(g=>CoversViewing(g.ViewingId));
        conflicts=store.Designs.Where(s=>s.Cells(false)?.Overlaps(contact)==true || s.Cells(true)?.Overlaps(contact)==true ||
            CoversViewing(s.BlueprintViewingArea)).ToList();
        return occupied;
    }
    public override void DesignateSingleCell(IntVec3 center)=>Place(center,null);
    void Place(IntVec3 center,TrackSketches.DesignSlot replace){
        if(!Visible || set==null)return;
        var store=Map.GetComponent<TrackSketches>();
        store.ReconcileLibrary();
        var at=At(center);
        var check=CircuitConstruction.Check(Map,store,set,at);
        var conflicts=check.Conflicts;
        bool emptyLegacy=conflicts.Count==1 && store.EmptyLegacyTemplate(conflicts[0]);
        if(emptyLegacy && replace==null && !check.Occupied){
            var old=conflicts[0];var map=Map;var preset=set;var orientation=placingRot;bool flipped=mirror;
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("RR_ReplaceEmptyTemplate".Translate(),()=>{
                if(Map==map && set==preset && placingRot==orientation && mirror==flipped)Place(center,old);
            }));
            return;
        }
        if(check.Occupied || conflicts.Count>0 && !(emptyLegacy && conflicts[0]==replace)){
            Messages.Message("RR_LayoutConflict".Translate(),MessageTypeDefOf.RejectInput,false);return;
        }
        if(check.Reason is "Blocked" or "Bounds"){
            Messages.Message(check.Reason=="Bounds"?"RR_PlannerOutside".Translate():"RR_LibraryBlocked".Translate(check.At.x,check.At.z),MessageTypeDefOf.RejectInput,false);return;
        }
        bool direct=debugPlacement || DebugSettings.godMode;
        var placedSet=set;
        bool ok=CircuitConstruction.Execute(Map,store,set,at,check,direct,(area,orders)=>{
            var design=selected!=null?selected.Design(cell=>at.At(cell)):CircuitFile.Place(placedSet.Design,center.x,center.z,rotation,mirror);
            store.PublishLibrary(design with {Id=Guid.NewGuid().ToString("N"),Revision=1},area,orders,planner:selected==null);
            store.Selected.Name=placedSet.Label;
            if(replace!=null)store.ForgetEmpty(replace);
        });
        if(ok)Messages.Message(direct?"RR_LibraryBuilt".Translate():"RR_LibraryPlaced".Translate(check.Orders.Count+check.NewFacilities.Count),MessageTypeDefOf.TaskCompletion,false);
    }
}

using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;
using UnityEngine;

namespace RimRacing.Integration;

public sealed partial class TrackSketches {
    // A packed map index and a stable def index describe an order through blueprint, frame and completion.
    static readonly string[] defs={"RR_Asphalt","RR_PitAsphalt","RR_Gravel","RR_StartGate","RR_FinishStripe","RR_PitEntry","RR_PitBox","RR_PitExit","RR_PitGuide","RR_ServiceBay"};
    internal sealed class DesignSlot : IExposable {
        internal TrackDesign Layout,Draft;
        internal bool Extend;
        internal int BlueprintViewingArea=-1;
        internal string Name,layoutId,areaName;
        internal List<int> orders,areaCells;
        internal Color areaColor;
        internal HashSet<int> footprint;
        internal bool dirty=true,inspectLegacy;
        // Circuit Planner 2.0: planner and imported designs survive cancelled orders as drafts,
        // and are verified automatically once every order is complete.
        internal bool planner,autoVerify;
        internal TrackDesign previous;
        internal int nextFollowUp,removalCount;
        internal string removalOwner;
        internal List<int> waiting,waitingRot;
        internal Dictionary<int,int> ownedOrders;
        internal bool HasPendingRemoval(Map map)=>removalOwner!=null && map.designationManager.AllDesignations.OfType<CircuitRemoval>().Any(d=>d.Owner==removalOwner);
        internal int Total=>orders?.Count??0;
        TrackDesign cachedLayout,cachedDraft;
        HashSet<Cell> layoutCells,draftCells;
        internal HashSet<Cell> Cells(bool draft){
            var design=draft?Draft:Layout;
            if(design==null)return null;
            ref var cached=ref (draft?ref cachedDraft:ref cachedLayout);
            ref var cells=ref (draft?ref draftCells:ref layoutCells);
            if(cached!=design){
                cached=design;
                try{cells=new DesignRibbon(design).Cells;}
                catch(SketchError){cells=design.Points.Select(p=>p.Position.Cell).ToHashSet();}
            }
            return cells;
        }
        internal string Label=>!string.IsNullOrWhiteSpace(Name)?Name:(Layout??Draft)?.Points.FirstOrDefault()?.Position.Cell.ToString()??"RR_NewCircuit".Translate().ToString();
        public void ExposeData(){
            Scribe_Values.Look(ref Name,"rrDesignName");
            Look(ref Layout,"rrTrackDesign");Look(ref Draft,"rrTrackDraft");
            Scribe_Values.Look(ref Extend,"rrExtendTangent");
            Scribe_Values.Look(ref BlueprintViewingArea,"rrLibraryViewingArea",-1);
            Scribe_Values.Look(ref layoutId,"rrLibraryLayout");
            Scribe_Collections.Look(ref orders,"rrLibraryOrders",LookMode.Value);
            Scribe_Collections.Look(ref areaCells,"rrLibraryAreaCells",LookMode.Value);
            Scribe_Values.Look(ref areaName,"rrLibraryAreaName");
            Scribe_Values.Look(ref areaColor,"rrLibraryAreaColor");
            Scribe_Values.Look(ref planner,"rrPlannerSlot");
            Scribe_Values.Look(ref autoVerify,"rrPlannerVerify");
            Scribe_Collections.Look(ref ownedOrders,"rrOwnedOrders",LookMode.Value,LookMode.Value);
            Scribe_Values.Look(ref removalCount,"rrRemovalCount");
            Scribe_Values.Look(ref removalOwner,"rrRemovalOwner");
            Scribe_Collections.Look(ref waiting,"rrWaiting",LookMode.Value);
            Scribe_Collections.Look(ref waitingRot,"rrWaitingRot",LookMode.Value);
            Look(ref previous,"rrPlannerPrevious");
        }
    }
    internal DesignSlot Selected=new();
    List<DesignSlot> others=new();
    internal IEnumerable<DesignSlot> Designs=>others.Append(Selected);
    internal TrackDesign Layout{get=>Selected.Layout;set=>Selected.Layout=value;}
    internal TrackDesign Draft{get=>Selected.Draft;set=>Selected.Draft=value;}
    internal bool Extend{get=>Selected.Extend;set=>Selected.Extend=value;}
    internal int BlueprintViewingArea=>Selected.BlueprintViewingArea;
    internal void Select(DesignSlot next){
        if(next==Selected)return;
        others.Remove(next);
        if(Layout!=null || Draft!=null || Selected.orders!=null)others.Add(Selected);
        Selected=next;
    }
    internal DesignSlot Match(HashSet<Cell> road){
        DesignSlot match=null;
        foreach(var slot in Designs){
            if(slot.Layout==null || !slot.Layout.Points.Any(p=>road.Contains(p.Position.Cell)) && slot.Cells(false)?.Overlaps(road)!=true)continue;
            if(match!=null)throw new TrackError(TrackFault.DesignConflict,slot.Cells(false).FirstOrDefault(road.Contains,road.First()));
            match=slot;
        }
        return match;
    }
    public override void ExposeData(){
        // Keep the selected design in the original fields, including in single-design saves.
        Selected.ExposeData();
        Scribe_Collections.Look(ref others,"rrOtherCircuitDesigns",LookMode.Deep);
        if(Scribe.mode==LoadSaveMode.LoadingVars)others??=new();
    }
    List<int> Encode(IEnumerable<(IntVec3 at,BuildableDef def)> batch)=>batch.Select(o=>
        PackOrder(map.cellIndices.CellToIndex(o.at),System.Array.IndexOf(defs,o.def.defName))).ToList();
    // Positive entries keep the original 3-bit def index. New facilities
    // use the previously unused negative range.
    static int PackOrder(int cell,int kind)=>kind switch {
        >=0 and <8=>cell*8+kind,8 or 9=>~(cell*2+kind-8),_=>throw new System.ArgumentException("Unknown construction order")
    };
    static int OrderCell(int order)=>order>=0?order/8:(~order)/2;
    static int OrderKind(int order)=>order>=0?order%8:8+((~order)%2);
    internal void PublishLibrary(TrackDesign design,Area_Allowed area,IEnumerable<(IntVec3,BuildableDef)> batch,bool planner=false){
        var entries=Encode(batch);
        var cells=area?.ActiveCells.Select(c=>map.cellIndices.CellToIndex(c)).ToList();
        Select(new DesignSlot{Layout=design,layoutId=planner?Key(design):design.Id,orders=entries,planner=planner,autoVerify=planner,
            ownedOrders=entries.Distinct().ToDictionary(code=>code,PendingId),BlueprintViewingArea=area?.ID??-1,areaName=area?.Label,areaColor=area?.Color??default,areaCells=cells});
    }
    int PendingId(int code){
        var pos=map.cellIndices.IndexToCell(OrderCell(code));string def=defs[OrderKind(code)];
        return pos.GetThingList(map).FirstOrDefault(t=>t is Blueprint or Frame && t.def.entityDefToBuild?.defName==def)?.thingIDNumber??-1;
    }
    internal void ReplaceOwnedOrder(Thing blueprint,Thing frame){
        int kind=System.Array.IndexOf(defs,frame.def.entityDefToBuild.defName);if(kind<0)return;
        int code=PackOrder(map.cellIndices.CellToIndex(frame.Position),kind);
        foreach(var slot in Designs)if(slot.ownedOrders?.GetValueOrDefault(code)==blueprint.thingIDNumber)slot.ownedOrders[code]=frame.thingIDNumber;
    }
    static string Key(TrackDesign d)=>d.Id+"#"+d.Revision;
    // A planner revision of the selected design: the slot keeps its name and identity.
    internal void PublishPlanner(DesignSlot slot,TrackDesign design,Area_Allowed area,IEnumerable<(IntVec3,BuildableDef)> batch,CircuitConstruction.Preflight changes=null,bool direct=false){
        var entries=Encode(batch);
        var owned=entries.Distinct().ToDictionary(code=>code,PendingId);
        var waiting=changes==null || direct?new List<int>():Encode(changes.Waiting.Select(f=>(f.at,(BuildableDef)f.def)));
        var rotations=changes==null || direct?new List<int>():changes.Waiting.Select(f=>f.rot.AsInt).ToList();
        if(slot.BlueprintViewingArea<0 && area!=null){
            var cells=area.ActiveCells.Select(c=>map.cellIndices.CellToIndex(c)).ToList();
            slot.BlueprintViewingArea=area.ID;slot.areaName=area.Label;slot.areaColor=area.Color;
            slot.areaCells=cells;
        }else if(area!=null)area.Delete();
        slot.ownedOrders=owned;
        slot.removalOwner=changes?.Owner;slot.removalCount=changes?.RemovalCount??0;
        slot.waiting=waiting;
        slot.waitingRot=rotations;
        slot.previous=slot.Layout;
        slot.Layout=design;slot.Draft=null;slot.Extend=false;
        slot.layoutId=Key(design);slot.orders=entries;slot.footprint=null;
        slot.planner=true;slot.autoVerify=true;slot.dirty=true;
    }
    internal int Done(DesignSlot slot)=>slot.orders?.Count(o=>Built(map.cellIndices.IndexToCell(OrderCell(o)),defs[OrderKind(o)]))??0;
    bool Built(IntVec3 c,string def)=>c.InBounds(map) && (c.GetTerrain(map).defName==def || c.GetThingList(map).Any(t=>t.def.defName==def));
    // Cancels this design's outstanding blueprints and frames; completed work stays.
    internal int CancelOrders(DesignSlot slot){
        int cancelled=0;
        if(slot.orders==null)return 0;
        var removals=map.designationManager.AllDesignations.OfType<CircuitRemoval>().Where(d=>d.Owner==slot.removalOwner).ToList();
        bool partial=Done(slot)>0 || removals.Count<slot.removalCount;
        bool legacyOrders=slot.ownedOrders==null && slot.orders.Any(o=>PendingId(o)>=0);
        if(legacyOrders){
            partial=true;
            Messages.Message("RR_PlannerLegacyOrders".Translate(),MessageTypeDefOf.CautionInput,false);
        }
        foreach(var d in removals){d.Delete();cancelled++;}
        foreach(var o in slot.orders){
            var c=map.cellIndices.IndexToCell(OrderCell(o));
            foreach(var t in c.GetThingList(map).ToArray())
                if(t is Blueprint or Frame && t.def.entityDefToBuild?.defName==defs[OrderKind(o)] && slot.ownedOrders?.GetValueOrDefault(o)==t.thingIDNumber){t.Destroy(DestroyMode.Cancel);cancelled++;}
        }
        if(slot.planner){
            slot.autoVerify=false;slot.Draft??=slot.Layout;
            if(!partial)slot.Layout=slot.previous;
            else Messages.Message("RR_PlannerPartial".Translate(),MessageTypeDefOf.CautionInput,false);
            slot.orders=null;slot.waiting=null;slot.waitingRot=null;slot.removalOwner=null;slot.removalCount=0;
            slot.previous=null;slot.layoutId=null;slot.footprint=null;
        }
        slot.dirty=true;
        return cancelled;
    }
    public override void FinalizeInit(){
        base.FinalizeInit();
        foreach(var slot in Designs){
            slot.inspectLegacy=!slot.planner && slot.layoutId==null && slot.BlueprintViewingArea>=0;
            slot.dirty=true;
        }
        map.events.ThingDespawned+=Despawned;
        map.events.TerrainChanged+=TerrainChanged;
    }
    public override void MapRemoved(){
        map.events.ThingDespawned-=Despawned;
        map.events.TerrainChanged-=TerrainChanged;
        base.MapRemoved();
    }
    void Despawned(Thing t){
        if(t is Blueprint or Frame or Building)TerrainChanged(t.Position);
    }
    void TerrainChanged(IntVec3 c){
        int index=map.cellIndices.CellToIndex(c);
        foreach(var slot in Designs)
            if(slot.orders!=null && !slot.dirty && slot.footprint?.Contains(index)!=false)slot.dirty=true;
    }
    internal bool EmptyLegacyTemplate(DesignSlot slot)=>slot.layoutId==null && slot.BlueprintViewingArea<0 && slot.Draft==null &&
        CircuitLibrary.LegacyOrders(slot.Layout) is {} orders && !orders.Any(o=>Exists(o.Item1,o.Item2.defName));
    internal void ForgetEmpty(DesignSlot slot)=>others.Remove(slot);
    bool Exists(IntVec3 c,string def)=>c.InBounds(map) && (c.GetTerrain(map).defName==def ||
        c.GetThingList(map).Any(t=>t.def.defName==def || t.def.entityDefToBuild?.defName==def));
    // A revision may place facilities on cells that an old facility still occupies. Once the removals are done,
    // those facilities are ordered as well; certification waits for them. Checked at most once a second.
    bool FollowUp(DesignSlot slot){
        if(Time.frameCount<slot.nextFollowUp)return true;
        slot.nextFollowUp=Time.frameCount+60;
        if(slot.HasPendingRemoval(map))return true;
        if(slot.waiting!=null){
            for(int i=slot.waiting.Count-1;i>=0;i--){
                int code=slot.waiting[i];var pos=map.cellIndices.IndexToCell(OrderCell(code));
                var def=ThingDef.Named(defs[OrderKind(code)]);var rot=new Rot4(slot.waitingRot[i]);
                if(!Built(pos,def.defName)){
                    if(Exists(pos,def.defName))continue;
                    if(!GenConstruct.CanPlaceBlueprintAt(def,pos,rot,map,true))continue;
                    var created=new List<Thing>();
                    try{CircuitLibrary.PlaceOrder(map,def,pos,rot,created);}
                    catch(System.Exception ex){
                        foreach(var t in created)if(t.Spawned)t.Destroy();
                        Log.WarningOnce("[RimRacing] Planner follow-up: "+ex.Message,code);continue;
                    }
                    slot.orders.Add(code);if(slot.ownedOrders!=null)slot.ownedOrders[code]=PendingId(code);slot.footprint=null;
                }
                slot.waiting.RemoveAt(i);slot.waitingRot.RemoveAt(i);
            }
            return slot.waiting.Count>0 || Done(slot)<slot.Total;
        }
        var cells=slot.Cells(false);
        if(cells==null)return false;
        bool Own(IntVec3 c)=>cells.Contains(new Cell(c.x,c.z));
        if(map.designationManager.AllDesignations.Any(d=>d.def==DesignationDefOf.RemoveFloor && Own(d.target.Cell) ||
            d.def==DesignationDefOf.Deconstruct && d.target.Thing is {Spawned:true} t && Own(t.Position)))return true;
        CircuitConstruction.Preflight check;
        try{
            var plan=CircuitPlanner.Plan(DesignSolver.Solve(slot.Layout));
            if(!plan.Buildable)return false;
            check=CircuitConstruction.Check(map,this,CircuitSet.From(plan,slot.Label),Placement.Identity,slot,true);
        }catch(System.Exception ex){Log.Warning("[RimRacing] Planner follow-up: "+ex.Message);return false;}
        if(!check.Ok || check.NewFacilities.Count==0)return false;
        var placed=new List<Thing>();
        try{
            foreach(var (p,def,rot) in check.NewFacilities)CircuitLibrary.PlaceOrder(map,def,p,rot,placed);
        }catch(System.Exception ex){
            foreach(var t in placed)if(t.Spawned)t.Destroy();
            Log.Warning("[RimRacing] Planner follow-up: "+ex.Message);return false;
        }
        slot.orders.AddRange(Encode(check.NewFacilities.Select(f=>(f.at,(BuildableDef)f.def))));
        slot.footprint=null;
        return true;
    }
    // Technical certification only; FRA registration remains a separate player action.
    void Verify(DesignSlot slot){
        var cells=slot.Cells(false);
        var gate=map.listerBuildings.allBuildingsColonist.OfType<StartGate>().FirstOrDefault(g=>cells?.Contains(new Cell(g.Position.x,g.Position.z))==true);
        if(gate==null)return;
        gate.Register();
        if(gate.Track!=null && gate.Error==null)
            Messages.Message("RR_PlannerVerified".Translate(gate.Track.Length.ToString("F0"),gate.Traffic.Slots.Count,slot.Label),new LookTargets(gate),MessageTypeDefOf.PositiveEvent,false);
        else Messages.Message("RR_PlannerVerifyFailed".Translate(slot.Label,gate.Error!=null?("RR_Fault_"+gate.Error.Fault).Translate().ToString():"?"),new LookTargets(gate),MessageTypeDefOf.NegativeEvent,false);
    }
    public override void MapComponentUpdate(){
        if(Selected.dirty || others.Exists(s=>s.dirty))ReconcileLibrary();
    }
    internal void ReconcileLibrary(){
        foreach(var slot in Designs.Where(s=>s.dirty).ToArray()){
            if(slot.inspectLegacy){
                slot.inspectLegacy=false;
                if(CircuitLibrary.LegacyOrders(slot.Layout) is {} old){slot.layoutId=slot.Layout.Id;slot.orders=Encode(old);}
            }
            slot.dirty=false;
            if(slot.orders==null)continue;
            slot.footprint??=slot.orders.Select(OrderCell).ToHashSet();
            if(slot.planner && slot.Layout!=null && Key(slot.Layout)==slot.layoutId){
                if(!slot.autoVerify)continue;
                if(slot.HasPendingRemoval(map) || slot.waiting?.Count>0 || slot.orders.Count==0 && slot.autoVerify || slot.orders.Any(o=>Exists(map.cellIndices.IndexToCell(OrderCell(o)),defs[OrderKind(o)]))){
                    if(slot.autoVerify && slot.orders.All(o=>Built(map.cellIndices.IndexToCell(OrderCell(o)),defs[OrderKind(o)]))){
                        if(FollowUp(slot)){slot.dirty=true;continue;}
                        slot.autoVerify=false;Verify(slot);
                    }
                    continue;
                }
                // Every order was cancelled: keep the design as a draft and restore the earlier layout.
                slot.Draft??=slot.Layout;slot.Layout=slot.previous;slot.previous=null;slot.autoVerify=false;
                slot.layoutId=null;slot.orders=null;slot.footprint=null;
                continue;
            }
            if(slot.Layout is {Revision:1} && slot.Layout.Id==slot.layoutId){
                if(slot.orders.Any(o=>Exists(map.cellIndices.IndexToCell(OrderCell(o)),defs[OrderKind(o)])))continue;
                slot.Layout=null;
                var area=ViewingArea.Resolve(map,slot.BlueprintViewingArea);
                if(area!=null && slot.areaCells!=null && area.Label==slot.areaName && area.Color==slot.areaColor &&
                    area.TrueCount==slot.areaCells.Count && slot.areaCells.All(i=>area[map.cellIndices.IndexToCell(i)]) &&
                    !map.mapPawns.AllPawnsSpawned.Any(p=>p.playerSettings?.AreaRestrictionInPawnCurrentMap==area) &&
                    !map.listerBuildings.allBuildingsColonist.OfType<StartGate>().Any(g=>g.ViewingId==area.ID))area.Delete();
            }
            slot.BlueprintViewingArea=-1;slot.layoutId=null;slot.orders=null;slot.areaName=null;slot.areaCells=null;slot.footprint=null;
            if(slot.Layout==null && slot.Draft==null)others.Remove(slot);
        }
    }
}

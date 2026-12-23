using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed class RacingGarage : Building
{
    public override CellRect? CustomRectForSelector=>Footprint(Position);

    // The game clears plants under a building's own cells only, one column of the three here.
    public override void SpawnSetup(Map map,bool respawningAfterLoad){
        base.SpawnSetup(map,respawningAfterLoad);
        // Wait until the map's plants and growing zones have been restored.
        if(respawningAfterLoad)LongEventHandler.ExecuteWhenFinished(ClearPlants);else ClearPlants();
    }
    void ClearPlants(){
        if(!Spawned)return;
        foreach(var cell in Footprint(Position))
            if(cell.InBounds(Map) && cell.GetPlant(Map) is {} plant && !Protected(plant))plant.Destroy();
    }
    // A sown plant can outlive the growing zone that made it a crop.
    internal static bool Protected(Plant plant)=>plant!=null && (plant.sown || plant.IsCrop);

    public override void Print(SectionLayer layer){
        if(!Workshop){base.Print(layer);return;}
        var center=Anchor.ToVector3Shifted();
        center.y=def.altitudeLayer.AltitudeFor();
        Printer_Plane.PrintPlane(layer,center,new Vector2(3f,3f),GarageArt.Floor.MatSingle);
        center.z+=def.graphicData.drawOffset.z;
        center.y=AltitudeLayer.BuildingOnTop.AltitudeFor();
        Printer_Plane.PrintPlane(layer,center,def.graphicData.drawSize,GarageArt.Gantry.MatSingle);
    }

    internal const string BasicTech="RR_BasicEngineering",WorkshopTech="RR_DevelopLaunch",PartsTech="RR_AdvancedParts";
    internal static bool Researched(string id)=>DefDatabase<ResearchProjectDef>.GetNamed(id).IsFinished;
    internal bool Workshop=>def.defName=="RR_RacingWorkshop";
    internal bool Available=>Spawned && Faction==Faction.OfPlayer && !this.IsForbidden(Faction.OfPlayer);
    internal IntVec3 Anchor=>Position+IntVec3.East;
    private GarageCar assigned;
    // A packed (uninstalled) car no longer holds its bay.
    internal GarageCar Car=>assigned is {Destroyed:false} && assigned.ParentHolder is not MinifiedThing?assigned:null;
    internal static IEnumerable<RacingGarage> On(Map map)=>map.listerBuildings.allBuildingsColonist.OfType<RacingGarage>();
    internal static RacingGarage At(Map map,IntVec3 anchor)=>(anchor+IntVec3.West).InBounds(map)?(anchor+IntVec3.West).GetThingList(map).OfType<RacingGarage>().FirstOrDefault(b=>b.Anchor==anchor):null;
    internal static RacingGarage Home(GarageCar car)=>Find.Maps.SelectMany(On).FirstOrDefault(b=>b.Car==car);
    internal static bool TeamEdit=>Researched(WorkshopTech) && Find.Maps.Any(m=>m.IsPlayerHome && On(m).Any(b=>b.Workshop && b.Available));
    internal static bool CanEngineer(GarageCar car)=>car.Spawned && car.Faction==Faction.OfPlayer && !car.Locked &&
        Researched(WorkshopTech) && At(car.Map,car.Position) is {Workshop:true,Available:true} b && b.Car==car;
    internal static CellRect Footprint(IntVec3 west)=>CellRect.CenteredOn(west+IntVec3.East,1);

    // ThingGrid registers the west strip for finished buildings, blueprints and frames.
    internal static bool Reserved(Map map,IntVec3 cell,Thing ignore){
        for(int dx=0;dx<3;dx++){
            var strip=cell+IntVec3.West*dx;
            if(!strip.InBounds(map))continue;
            foreach(var t in strip.GetThingList(map))
                if(t!=ignore && (t is RacingGarage || t.def.entityDefToBuild is ThingDef plan && plan.thingClass==typeof(RacingGarage)))return true;
        }
        return false;
    }
    internal static IEnumerable<IntVec3> Parking(IntVec3 anchor)=>GenAdj.OccupiedRect(anchor,Rot4.North,new IntVec2(1,3)).Cells;
    internal static bool Clear(Map map,IntVec3 anchor,Thing except=null)=>Parking(anchor).All(c=>c.InBounds(map) && (c.Standable(map) || except is GarageCar car && car.Spawned && car.OccupiedRect().Contains(c) && c.GetTerrain(map).passability!=Traversability.Impassable) &&
        !Protected(c.GetPlant(map)) && !c.GetThingList(map).Any(t=>t!=except && t is Building or Blueprint or Frame));
    internal void Receive(GarageCar car){
        if(!Available || Car!=null || car.Faction!=Faction.OfPlayer || !car.Spawned || car.Map!=Map || car.Position!=Anchor)return;
        // A car installed or reinstalled on this bay leaves the bay it was packed from.
        if(Home(car) is {} previous && previous!=this)previous.assigned=null;
        assigned=car;
    }
    internal bool Bind(GarageCar car){
        if(!Available || Car!=null && Car!=car || car==null || !car.Spawned || car.Map!=Map ||
            car.Faction!=Faction.OfPlayer || car.Locked || !Clear(Map,Anchor,car))return false;
        var previous=Home(car);
        if(car.Position!=Anchor){
            if(GenSpawn.WouldWipeAnythingWith(Anchor,Rot4.North,car.def,Map,t=>t!=car))return false;
            car.DeSpawn();GenSpawn.Spawn(car,Anchor,Map,Rot4.North);
        }
        if(previous!=null)previous.assigned=null;
        assigned=car;return true;
    }
    internal bool BuildCar(ThingDef model){
        if(model.thingClass!=typeof(GarageCar) || !(DebugSettings.godMode || model.IsResearchFinished) || !Available || Car!=null || !Clear(Map,Anchor) ||
            !GenConstruct.CanPlaceBlueprintAt(model,Anchor,Rot4.North,Map))return false;
        if(DebugSettings.godMode){
            var vehicle=ThingMaker.MakeThing(model);vehicle.SetFactionDirect(Faction.OfPlayer);
            GenSpawn.Spawn(vehicle,Anchor,Map,Rot4.North);
        }else GenConstruct.PlaceBlueprintForBuild(model,Anchor,Map,Rot4.North,Faction.OfPlayer,null);
        return true;
    }
    // The materials Upgrade() takes: the workshop cost minus whatever this bay already cost.
    internal IEnumerable<(ThingDef thing,int count)> UpgradeCost(){
        foreach(var cost in ThingDef.Named("RR_RacingWorkshop").costList){
            int left=cost.count-(def.costList?.FirstOrDefault(c=>c.thingDef==cost.thingDef)?.count??0);
            if(left>0)yield return (cost.thingDef,left);
        }
    }
    string UpgradeCostText()=>string.Join("\n",UpgradeCost().Select(c=>"· "+c.thing.LabelCap+" ×"+c.count));
    internal bool Upgrade(){
        if(!Available || Workshop || !(DebugSettings.godMode || Researched(WorkshopTech)))return false;
        var target=ThingDef.Named("RR_RacingWorkshop");
        if(!new PlaceGarage().AllowsPlacing(target,Position,Rot4.North,Map,this))return false;
        var payment=new List<(Thing stack,int count)>();
        if(!DebugSettings.godMode)foreach(var cost in target.costList){
            int left=cost.count-(def.costList?.FirstOrDefault(c=>c.thingDef==cost.thingDef)?.count??0);
            foreach(var stack in Map.listerThings.ThingsOfDef(cost.thingDef).Where(t=>!t.IsForbidden(Faction.OfPlayer) && Map.areaManager.Home[t.Position])){
                int n=System.Math.Min(left,stack.stackCount);
                if(n>0){payment.Add((stack,n));left-=n;}
                if(left<=0)break;
            }
            if(left>0)return false;
        }
        var map=Map;var pos=Position;var vehicle=Car;
        var workshop=(RacingGarage)ThingMaker.MakeThing(target);workshop.SetFaction(Faction.OfPlayer);
        foreach(var part in payment)part.stack.SplitOff(part.count).Destroy();
        Destroy(DestroyMode.Vanish);GenSpawn.Spawn(workshop,pos,map);workshop.assigned=vehicle;
        Find.Selector.Select(workshop);return true;
    }
    public override void ExposeData(){
        base.ExposeData();
        if(Scribe.mode==LoadSaveMode.Saving && (assigned?.Destroyed==true || assigned?.ParentHolder is MinifiedThing))assigned=null;
        Scribe_References.Look(ref assigned,"rrParkedVehicle");
    }
    public override string GetInspectString()=>string.Join("\n",new[]{base.GetInspectString()?.Trim(),Car==null?"RR_BayEmpty".Translate().ToString():Car.VehicleName+(Car.Spawned && Car.Map==Map && Car.Position==Anchor?"":" · "+"RR_BayAway".Translate())}.Where(s=>!string.IsNullOrEmpty(s)));
    bool CanDebug=>Prefs.DevMode && DebugSettings.godMode && Spawned && Faction==Faction.OfPlayer;
    Command_Action DevelopmentCommand(string key,System.Action<FraOffice> action){
        // Keep Command_Action's vanilla red cross, like the game's refuel gizmos.
        return new Command_Action{
            defaultLabel="DEV: "+("RR9_"+key).Translate(),alsoClickIfOtherInGroupClicked=false,
            defaultDesc=("RR9_"+key+"Help").Translate(),
            action=()=>{if(CanDebug && FraOffice.Current is {} office)action(office);}
        };
    }
    public override IEnumerable<Gizmo> GetGizmos(){
        foreach(var g in base.GetGizmos())yield return g;
        if(CanDebug){
            yield return DevelopmentCommand("DebugNext",o=>o.Research.DebugAdvance(o.Crew,Find.TickManager.TicksGame,false));
            yield return DevelopmentCommand("DebugReady",o=>o.Research.Ready=0);
            yield return DevelopmentCommand("DebugAll",o=>o.Research.DebugAdvance(o.Crew,Find.TickManager.TicksGame,true));
        }
        if(!Available)yield break;
        var icon=Graphic.MatSingle.mainTexture as Texture2D;
        if(Car==null){
            yield return RaceUI.Command("RR_BayBuild".Translate(),icon,()=>{
                var options=new List<FloatMenuOption>();
                foreach(var model in DefDatabase<ThingDef>.AllDefs.Where(d=>d.thingClass==typeof(GarageCar))){
                    options.Add(new FloatMenuOption(model.LabelCap,(DebugSettings.godMode || model.IsResearchFinished)?()=>{if(!BuildCar(model))Reject();}:null));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            });
            yield return RaceUI.Command("RR_BayAssign".Translate(),RaceUI.Icon("BayAssign"),()=>{
                var options=Map.GetComponent<RaceManager>().Entries().Where(c=>!c.Locked).Select(c=>new FloatMenuOption(c.VehicleName,()=>{if(!Bind(c))Reject();})).ToList();
                if(options.Count==0)Reject();else Find.WindowStack.Add(new FloatMenu(options));
            });
        }else if(Car.Spawned && Car.Map==Map){
            var car=Car;
            // V3: same car icon as the car's own vehicle panel command.
            yield return RaceUI.Command(RaceUI.T("CarDetails"),car.Graphic.MatSingle.mainTexture as Texture2D,()=>RaceWindows.OpenCar(car));
            if(car.Position!=Anchor)yield return RaceUI.Command("RR_BayPark".Translate(),icon,()=>{if(!Bind(car))Reject();});
            yield return car.RepairCommand();yield return car.RepaintCommand();
        }
        if(!Workshop && (DebugSettings.godMode || Researched(WorkshopTech))){
            // V3: the label stays short; the material cost moves to the tooltip.
            var upgrade=RaceUI.Command("RR_BayUpgrade".Translate(),RaceUI.Icon("BayUpgrade"),()=>{if(!Upgrade())Reject();});
            upgrade.defaultDesc="RR_BayUpgradeDesc".Translate(UpgradeCostText());
            yield return upgrade;
        }
    }
    static void Reject()=>Messages.Message("RR_BayUnavailable".Translate(),MessageTypeDefOf.RejectInput,false);
}

[StaticConstructorOnStartup]
internal static class GarageArt
{
    internal static readonly Graphic Floor=GraphicDatabase.Get<Graphic_Single>("RimRacing/WorkshopFloor");
    internal static readonly Graphic Gantry=GraphicDatabase.Get<Graphic_Single>("RimRacing/WorkshopGantry");
    static GarageArt(){
        foreach(var def in DefDatabase<ThingDef>.AllDefsListForReading.Where(d=>d.thingClass==typeof(RacingGarage))){
            def.blueprintDef.thingClass=typeof(GarageBlueprint);
            def.blueprintDef.hasCustomRectForSelector=true;
        }
        new Harmony("deltag.rimracing.garage.selection").Patch(AccessTools.Method(typeof(Selector),"SelectableObjectsUnderMouse"),
            postfix:new HarmonyMethod(typeof(GarageArt),nameof(PreferParkedCar)));
    }

    // Keep vanilla ordering and cycling for everything except the garage under a parked car.
    static void PreferParkedCar(ref IEnumerable<object> __result){
        var cell=UI.MouseCell();
        var map=Find.CurrentMap;
        if(map==null || !cell.InBounds(map))return;
        var car=cell.GetThingList(map).OfType<GarageCar>().FirstOrDefault();
        if(car!=null && RacingGarage.At(map,car.Position) is {} garage)
            __result=__result.Where(candidate=>candidate!=garage);
    }
}

public sealed class GarageBlueprint : Blueprint_Build
{
    public override CellRect? CustomRectForSelector=>RacingGarage.Footprint(Position);
}

public sealed class PlaceGarageCar : PlaceWorker
{
    public override AcceptanceReport AllowsPlacing(BuildableDef def,IntVec3 loc,Rot4 rot,Map map,Thing ignore=null,Thing thing=null)=>
        // Installing a car that already exists (a gift or a packed car) needs a free bay but no research.
        RacingGarage.At(map,loc) is {Available:true,Car:null} && (DebugSettings.godMode || def.IsResearchFinished || thing is GarageCar) && RacingGarage.Clear(map,loc,ignore??thing) ?
        AcceptanceReport.WasAccepted : new AcceptanceReport("RR_BayRequired".Translate());
}

public sealed class PlaceGarage : PlaceWorker
{
    public override void DrawGhost(ThingDef def,IntVec3 center,Rot4 rot,Color color,Thing thing=null)=>
        GenDraw.DrawFieldEdges(RacingGarage.Footprint(center).Cells.ToList(),color);
    public override AcceptanceReport AllowsPlacing(BuildableDef def,IntVec3 loc,Rot4 rot,Map map,Thing ignore=null,Thing thing=null){
        var anchor=loc+IntVec3.East;
        var existing=anchor.InBounds(map)?anchor.GetThingList(map).OfType<GarageCar>().FirstOrDefault(c=>c.Position==anchor && c.Faction==Faction.OfPlayer):null;
        foreach(var cell in RacingGarage.Footprint(loc)){
            if(!cell.InBounds(map) || RacingGarage.Reserved(map,cell,ignore))return "RR_BayRequired".Translate();
            if(RacingGarage.Protected(cell.GetPlant(map)))return "RR_BayCrop".Translate();
            if(cell.GetThingList(map).Any(t=>t!=existing && t!=ignore && t is Building or Blueprint or Frame))
                return "RR_BayRequired".Translate();
            if(!cell.Standable(map) && !(existing?.OccupiedRect().Contains(cell)??false))return "RR_BayRequired".Translate();
        }
        foreach(var column in new[]{anchor,loc,anchor+IntVec3.East}){
            foreach(var car in CarDefs)
                if(!GenConstruct.CanBuildOnTerrain(car,column,map,Rot4.North,null,null))
                    return "RR_BayTerrain".Translate(car.terrainAffordanceNeeded?.label??"");
            if(!GenConstruct.CanBuildOnTerrain(def,column,map,Rot4.North,null,null))
                return "RR_BayTerrain".Translate(def.terrainAffordanceNeeded?.label??"");
        }
        return AcceptanceReport.WasAccepted;
    }
    static ThingDef[] carDefs;
    internal static ThingDef[] CarDefs=>carDefs??=DefDatabase<ThingDef>.AllDefsListForReading
        .Where(d=>d.thingClass!=null && typeof(GarageCar).IsAssignableFrom(d.thingClass) && !d.IsBlueprint && !d.IsFrame).ToArray();
}

[StaticConstructorOnStartup]
internal static class GarageConstruction
{
    static GarageConstruction(){
        new Harmony("deltag.rimracing.garage").Patch(AccessTools.Method(typeof(GenConstruct),nameof(GenConstruct.CanPlaceBlueprintAt)),
            postfix:new HarmonyMethod(typeof(GarageConstruction),nameof(CheckReserved)));
        new Harmony("deltag.rimracing.garage").Patch(AccessTools.Method(typeof(Frame),nameof(Frame.CompleteConstruction)),
            prefix:new HarmonyMethod(typeof(GarageConstruction),nameof(Before)));
        new Harmony("deltag.rimracing.garage").Patch(AccessTools.Method(typeof(Designator_Uninstall),nameof(Designator_Uninstall.CanDesignateThing)),
            postfix:new HarmonyMethod(typeof(GarageConstruction),nameof(Uninstall)));
        new Harmony("deltag.rimracing.garage").Patch(AccessTools.Method(typeof(PlantUtility),nameof(PlantUtility.CanEverPlantAt),
                new[]{typeof(ThingDef),typeof(IntVec3),typeof(Map),typeof(Thing).MakeByRefType(),typeof(bool),typeof(bool),typeof(bool)}),
            postfix:new HarmonyMethod(typeof(GarageConstruction),nameof(KeepClear)));
    }
    static void CheckReserved(BuildableDef entDef,IntVec3 center,Rot4 rot,Map map,Thing thingToIgnore,ref AcceptanceReport __result){
        if(!__result.Accepted || entDef is not ThingDef {category:ThingCategory.Building} d ||
            d.thingClass==typeof(GarageCar) || d.thingClass==typeof(RacingGarage))return;
        foreach(var cell in GenAdj.OccupiedRect(center,rot,d.Size))
            if(RacingGarage.Reserved(map,cell,thingToIgnore)){__result="RR_BayRequired".Translate();return;}
    }
    // Nothing grows or is sown on the three columns of a garage, as under any other building.
    static void KeepClear(IntVec3 __1,Map __2,ref AcceptanceReport __result){
        if(__result.Accepted && RacingGarage.Reserved(__2,__1,null))__result=false;
    }
    // A car in a race weekend or practice stays where it is.
    static void Uninstall(Thing __0,ref AcceptanceReport __result){
        if(__result.Accepted && __0 is GarageCar {Locked:true})__result=new AcceptanceReport("RR_CarLocked".Translate());
    }
    static bool Before(Frame __instance){
        if(__instance.def.entityDefToBuild is not ThingDef d || d.thingClass!=typeof(GarageCar))return true;
        var bay=RacingGarage.At(__instance.Map,__instance.Position);
        return bay is {Available:true,Car:null} && d.IsResearchFinished;
    }
}

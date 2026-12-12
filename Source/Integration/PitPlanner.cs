using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed class PitPlanner : Designator {
    StartGate gate;
    Cell entry;
    Cell? exit,cachedCell;
    Circuit cachedTrack;
    PitPlan plan;
    string fault;
    public override bool Visible=>base.Visible && (DebugSettings.godMode || RacingGarage.Researched(RacingGarage.BasicTech));
    public PitPlanner(){
        defaultLabel="RR_PitPlanner".Translate();defaultDesc="RR_PitPlanHelp".Translate();
        icon=ContentFinder<Texture2D>.Get("RimRacing/UI/Designators/PitPlanner");
    }
    public override void Deselected(){base.Deselected();Reset();}
    void Reset(){gate=null;exit=null;cachedCell=null;cachedTrack=null;plan=null;fault=null;}
    StartGate GateAt(Cell c)=>Map.listerBuildings.allBuildingsColonist.OfType<StartGate>().FirstOrDefault(g=>g.Track?.Surface.Contains(c)==true);
    public override AcceptanceReport CanDesignateCell(IntVec3 c){
        if(!Visible || !c.InBounds(Map) || c.Fogged(Map))return false;
        var p=new Cell(c.x,c.z);
        if(gate==null)return GateAt(p)!=null?(AcceptanceReport)true:"RR_PitPlanGate".Translate();
        if(!gate.Spawned || gate.Map!=Map || gate.Track==null)return false;
        if(exit==null)return gate.Track.Surface.Contains(p) && p!=entry;
        Preview(p);
        return plan!=null?(AcceptanceReport)true:fault;
    }
    void Preview(Cell c){
        if(cachedCell==c && cachedTrack==gate.Track)return;
        cachedCell=c;cachedTrack=gate.Track;plan=null;fault=null;
        try{
            plan=PitPlan.Create(gate.Track,entry,exit.Value,c);
            if(gate.InspectPitRoute(plan.Lane).Fault is string reason){fault=reason;plan=null;}
        }
        catch(PitLayoutError e){fault=("RR_PitFault"+e.Code).Translate();}
    }
    public override void SelectedUpdate(){
        if(gate!=null && (!gate.Spawned || gate.Map!=Map || gate.Track==null)){Reset();return;}
        var mouse=UI.MouseCell();if(!mouse.InBounds(Map))return;
        if(exit==null){GenDraw.DrawFieldEdges(new List<IntVec3>{mouse});return;}
        Preview(new(mouse.x,mouse.z));
        if(plan==null)return;
        GenDraw.DrawFieldEdges(plan.Pavement.Select(GravelConstruction.Pos).Where(p=>p.InBounds(Map)).ToList(),Color.cyan);
        var lane=gate.InspectPitRoute(plan.Lane);
        Vector3 Point(double s){var p=lane.At(s).P;return new((float)p.X,AltitudeLayer.MetaOverlays.AltitudeFor(),(float)p.Z);}
        for(double s=lane.Start;s<lane.End;s++)GenDraw.DrawLineBetween(Point(s),Point(Math.Min(s+1,lane.End)),SimpleColor.Yellow,.12f);
    }
    public override void DrawMouseAttachments()=>GenUI.DrawMouseAttachment(icon,(gate==null?"RR_PlanEntry":exit==null?"RR_PlanExit":"RR_PlanOffset").Translate());
    public override void DesignateSingleCell(IntVec3 c){
        if(!CanDesignateCell(c))return;
        var cell=new Cell(c.x,c.z);
        if(gate==null){gate=GateAt(cell);entry=cell;return;}
        if(exit==null){exit=cell;return;}
        if(Commit())Reset();
    }
    bool Commit(){
        var floor=TerrainDef.Named("RR_PitAsphalt");var build=new Designator_Build(floor);
        var marks=plan.Guides.Select(p=>(p,"RR_PitGuide")).Append((plan.Entry,"RR_PitEntry")).Append((plan.Exit,"RR_PitExit")).ToArray();
        var tiles=plan.Pavement.Select(GravelConstruction.Pos).ToArray();
        bool Free(IntVec3 p)=>p.InBounds(Map) && !p.Fogged(Map) && !p.GetThingList(Map).Any(t=>t is Building or Blueprint or Frame);
        Rot4 Facing(V f)=>f.X>.5?Rot4.East:f.X<-.5?Rot4.West:f.Z>.5?Rot4.North:Rot4.South;
        bool extraTrack=tiles.Any(p=>GenAdj.CardinalDirections.Any(d=>(p+d).InBounds(Map) && (p+d).GetTerrain(Map).defName=="RR_Asphalt" &&
            !gate.Track.Surface.Contains(new(p.x+d.x,p.z+d.z))));
        if(extraTrack || Map.listerBuildings.allBuildingsColonist.Any(b=>HostGeometry.PitMarker(b) && gate.OwnsFacility(b)) ||
            tiles.Any(p=>!Free(p) || p.GetTerrain(Map)!=floor && !build.CanDesignateCell(p)) ||
            marks.Any(m=>!Free(GravelConstruction.Pos(m.Item1.P.Cell)) ||
                !GenConstruct.CanPlaceBlueprintAt(ThingDef.Named(m.Item2),GravelConstruction.Pos(m.Item1.P.Cell),Facing(m.Item1.F),Map,true))){
            Messages.Message("RR_LayoutConflict".Translate(),MessageTypeDefOf.RejectInput,false);return false;
        }
        var placed=new List<Thing>();var previous=new List<(IntVec3,TerrainDef)>();
        try{
            foreach(var p in tiles.Where(p=>p.GetTerrain(Map)!=floor)){
                if(DebugSettings.godMode){
                    previous.Add((p,p.GetTerrain(Map)));build.DesignateSingleCell(p);
                    if(p.GetTerrain(Map)!=floor)throw new InvalidOperationException("Missing pit asphalt at "+p);
                }
                else CircuitLibrary.PlaceOrder(Map,floor,p,Rot4.North,placed);
            }
            foreach(var (pose,name) in marks){
                var def=ThingDef.Named(name);var at=GravelConstruction.Pos(pose.P.Cell);var rot=Facing(pose.F);
                if(!DebugSettings.godMode){CircuitLibrary.PlaceOrder(Map,def,at,rot,placed);continue;}
                var thing=ThingMaker.MakeThing(def);thing.SetFactionDirect(Faction.OfPlayer);placed.Add(thing);GenSpawn.Spawn(thing,at,Map,rot);
            }
            return true;
        }catch(Exception e){
            foreach(var thing in placed)if(thing.Spawned)thing.Destroy();
            foreach(var (at,terrain) in previous)Map.terrainGrid.SetTerrain(at,terrain);
            Log.Error("[RimRacing] Pit planner: "+e);return false;
        }
    }
}

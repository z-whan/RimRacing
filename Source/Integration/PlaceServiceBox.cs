using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed class PlaceServiceBox : PlaceWorker
{
    public override void DrawGhost(ThingDef def,IntVec3 center,Rot4 rot,Color ghostCol,Thing thing=null){
        var forward=rot.FacingCell;
        GenDraw.DrawFieldEdges(new List<IntVec3>{center-forward,center,center+forward});
        // Reference stations for the minimum entry and exit separation on a straight.
        foreach(int sign in new[]{-1,1}){
            var cell=center+forward*(8*sign);
            if(cell.InBounds(Find.CurrentMap))GenDraw.DrawFieldEdges(new List<IntVec3>{cell},Color.yellow);
        }
    }
    public override AcceptanceReport AllowsPlacing(BuildableDef def,IntVec3 loc,Rot4 rot,Map map,Thing ignore=null,Thing thing=null){
        for(int i=-1;i<=1;i++){
            var c=loc+rot.FacingCell*i;
            if(!c.InBounds(map) || c.GetTerrain(map).defName!="RR_PitAsphalt" || c.GetEdifice(map)?.def.passability==Traversability.Impassable)
                return "RR_BoxClearance".Translate();
        }
        return true;
    }
}

public sealed class PlaceServiceBay : PlaceWorker {
    internal static BayModule Module(IntVec3 root,Rot4 rotation){
        var f=rotation.FacingCell;var direction=new V(f.x,f.z);
        var cells=GenAdj.OccupiedRect(root,rotation,new IntVec2(2,5)).Cells;
        var outer=cells.OrderBy(c=>c.x*direction.Left.X+c.z*direction.Left.Z).Take(5)
            .OrderBy(c=>c.x*f.x+c.z*f.z).ElementAt(2);
        return new(new(outer.x,outer.z),direction);
    }
    internal static IntVec3 Root(IntVec3 parking,Rot4 rotation)=>parking-GravelConstruction.Pos(Module(IntVec3.Zero,rotation).Parking);
    public override void DrawGhost(ThingDef def,IntVec3 center,Rot4 rot,Color ghostCol,Thing thing=null){
        var module=Module(center,rot);
        var buffer=module.Parking.Center+module.Facing.Left;
        GenDraw.DrawFieldEdges(Enumerable.Range(-2,5).Select(i=>GravelConstruction.Pos((buffer+module.Facing*i).Cell)).ToList(),Color.cyan);
        GenDraw.DrawFieldEdges(Enumerable.Range(-1,3).Select(i=>GravelConstruction.Pos((module.Parking.Center+module.Facing*i).Cell)).ToList(),Color.yellow);
    }
    public override AcceptanceReport AllowsPlacing(BuildableDef def,IntVec3 loc,Rot4 rot,Map map,Thing ignore=null,Thing thing=null){
        foreach(var c in GenAdj.OccupiedRect(loc,rot,def.Size)){
            if(!c.InBounds(map) || c.GetTerrain(map).defName!="RR_PitAsphalt" || c.GetEdifice(map)?.def.passability==Traversability.Impassable)
                return "RR_ModularFloor".Translate();
        }
        var module=Module(loc,rot);
        foreach(var gate in map.listerBuildings.allBuildingsColonist.OfType<StartGate>()){
            if(gate.ContainsPit(module.Parking) && gate.CertifiedGeometry?.PitVersion==2 && gate.Traffic?.Pit is {Modular:true} lane && !lane.Adjoins(module))
                return "RR_PitFaultBay".Translate();
        }
        return true;
    }
}

// V2: the pit service bay texture sits on the authoritative parking anchor from PlaceServiceBay.Module
// in every rotation, for blueprints, ghosts and built bays alike, instead of a fixed draw offset.
public sealed class Graphic_ServiceBay : Graphic_Single {
    internal static Vector3 Offset(Rot4 rot,IntVec2 size){
        var anchor=PlaceServiceBay.Module(IntVec3.Zero,rot).Parking.Center;
        var center=GenThing.TrueCenter(IntVec3.Zero,rot,size,0);
        return new((float)anchor.X-center.x,0,(float)anchor.Z-center.z);
    }
    static IntVec2 Size(ThingDef def)=>def?.Size??new IntVec2(2,5);
    public override void DrawWorker(Vector3 loc,Rot4 rot,ThingDef thingDef,Thing thing,float extraRotation){
        loc+=Offset(rot,Size(thing?.def??thingDef));
        var quat=Quaternion.AngleAxis(rot.AsAngle+extraRotation,Vector3.up);
        Graphics.DrawMesh(MeshPool.GridPlane(drawSize),loc,quat,MatAt(rot,thing),0);
    }
    public override void Print(SectionLayer layer,Thing thing,float extraRotation){
        var center=thing.TrueCenter()+Offset(thing.Rotation,thing.def.Size);
        Printer_Plane.PrintPlane(layer,center,drawSize,MatAt(thing.Rotation,thing),thing.Rotation.AsAngle+extraRotation,false,null,null,.01f,0);
    }
    public override Graphic GetColoredVersion(Shader newShader,Color newColor,Color newColorTwo)=>
        GraphicDatabase.Get(typeof(Graphic_ServiceBay),path,newShader,drawSize,newColor,newColorTwo,data,null,maskPath);
}

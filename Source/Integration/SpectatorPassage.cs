using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;
using UnityEngine;

namespace RimRacing.Integration;

public sealed class PlaceUnderpass : PlaceWorker {
    public override AcceptanceReport AllowsPlacing(BuildableDef def,IntVec3 loc,Rot4 rot,Map map,Thing ignore=null,Thing thing=null){
        if(!Underpass.Bank(map,loc) || loc.GetThingList(map).Any(t=>t!=ignore && (t is Underpass || t.def.entityDefToBuild==def)))return "RR_TunnelBank".Translate();
        if(!GenAdj.CardinalDirections.Any(d=>(loc+d).InBounds(map) && Underpass.Road(map,loc+d)))return "RR_TunnelBank".Translate();
        return true;
    }
}

public sealed class Underpass : Building {
    Underpass other;
    internal Underpass Other=>other?.Spawned==true && other.Map==Map && other.other==this?other:null;
    internal int Number=>Other==null?0:Math.Min(thingIDNumber,other.thingIDNumber);
    internal static bool Road(Map map,IntVec3 c)=>c.GetTerrain(map).defName is "RR_Asphalt" or "RR_PitAsphalt" or "RR_Gravel";
    static bool Clear(Map map,IntVec3 c)=>c.Walkable(map) && !c.GetThingList(map).Any(t=>t is Building_Door or Building_Trap || t.def.building?.isFence==true || t.def.passability!=Traversability.Standable && t is Building || t.def.passability==Traversability.Impassable);
    internal static bool Bank(Map map,IntVec3 c)=>c.InBounds(map) && !Road(map,c) && Clear(map,c);
    internal bool SpanClear(Underpass b,ClosedCourse zone){
        if(!Spawned || b?.Spawned!=true || b.Map!=Map || b==this || Faction!=Faction.OfPlayer || b.Faction!=Faction.OfPlayer)return false;
        var a=Position;var end=b.Position;var delta=end-a;int length=Math.Abs(delta.x)+Math.Abs(delta.z);
        if(delta.x*delta.z!=0 || length<2 || length>18 || !Bank(Map,a) || !Bank(Map,end))return false;
        if(zone!=null && (zone.Side(a)<0 || zone.Side(end)<0 || zone.Side(a)==zone.Side(end)))return false;
        var dir=new IntVec3(Math.Sign(delta.x),0,Math.Sign(delta.z));bool main=false;
        for(int i=1;i<length;i++){
            var cell=a+dir*i;
            if(!Road(Map,cell) || !Clear(Map,cell) || zone!=null && zone.Side(cell)>=0)return false;
            main|=cell.GetTerrain(Map).defName=="RR_Asphalt";
        }
        return main;
    }
    internal bool CanPair(Underpass b)=>Other==null && b!=null && b.Other==null && SpanClear(b,null);
    internal bool Pair(Underpass b){
        if(!CanPair(b))return false;
        other=b;b.other=this;RefreshCrossing(b);return true;
    }
    void RefreshCrossing(Underpass b){
        var manager=Map?.GetComponent<RaceManager>();
        if(manager?.Closure is {} zone && zone.Side(Position)!=zone.Side(b.Position))manager.RefreshPassages();
    }
    internal void Unpair(){var b=other;other=null;if(b?.other==this){b.other=null;RefreshCrossing(b);}}
    public override void DeSpawn(DestroyMode mode=DestroyMode.Vanish){Unpair();base.DeSpawn(mode);}
    public override void ExposeData(){base.ExposeData();Scribe_References.Look(ref other,"rrPassagePartner");}
    internal static IEnumerable<Underpass> All(Map map)=>map.listerThings.ThingsOfDef(ThingDef.Named("RR_Underpass")).Cast<Underpass>();
    public override string GetInspectString(){
        string text=base.GetInspectString()?.Trim();
        string status=Other==null?"RR_TunnelFree".Translate().ToString():"RR_TunnelLink".Translate(Number,other.Position.ToString()).ToString();
        if(Other!=null && !SpanClear(other,null))status+=" · "+"RR_TunnelBlocked".Translate();
        return string.IsNullOrEmpty(text)?status:text+"\n"+status;
    }
    internal void TargetPartner(){
        bool Valid(LocalTargetInfo t)=>t.Thing is Underpass b && CanPair(b);
        var parms=new TargetingParameters{canTargetBuildings=true,canTargetPawns=false,validator=t=>t.Thing is Underpass b && CanPair(b)};
        Find.Targeter.BeginTargeting(parms,t=>Pair(t.Thing as Underpass),highlightAction:null,targetValidator:Valid,onUpdateAction:t=>{
            if(!Spawned || Find.CurrentMap!=Map)return;
            foreach(var b in All(Map))if(CanPair(b))GenDraw.DrawTargetHighlight(b);
        });
    }
    public override IEnumerable<Gizmo> GetGizmos(){
        foreach(var g in base.GetGizmos())yield return g;
        if(Faction!=Faction.OfPlayer)yield break;
        Command_Action Button(string key,Action act)=>new(){defaultLabel=key.Translate(),icon=def.uiIcon,action=act};
        if(Other==null){yield return Button("RR_TunnelConnect",TargetPartner);yield break;}
        yield return Button("RR_TunnelLocate",()=>{if(Other!=null)CameraJumper.TryJumpAndSelect(other);});
        yield return Button("RR_TunnelUnlink",Unpair);
    }
    // Paired entrances face their partner across the road; unpaired ones face the adjacent road (V2).
    internal Rot4 Facing{get{
        if(Other is {} b){var d=b.Position-Position;return Math.Abs(d.x)>=Math.Abs(d.z)?(d.x>0?Rot4.East:Rot4.West):(d.z>0?Rot4.North:Rot4.South);}
        if(!Spawned)return Rot4.North;
        Rot4? fallback=null;
        foreach(var r in new[]{Rot4.North,Rot4.East,Rot4.South,Rot4.West}){
            var c=Position+r.FacingCell;if(!c.InBounds(Map))continue;
            string t=c.GetTerrain(Map).defName;
            if(t=="RR_Asphalt")return r;
            if(fallback==null && Road(Map,c))fallback=r;
        }
        return fallback??Rot4.North;
    }}
    // V3: the map shows the original entrance texture again (steps and hazard edge, chevron at the top),
    // turned so the chevron points along Facing. Drawn in real time because Facing follows pairing and the
    // road next to it; the static map mesh stays empty so the texture is never printed twice.
    public override void Print(SectionLayer layer){}
    protected override void DrawAt(Vector3 drawLoc,bool flip=false){
        var at=Position.ToVector3Shifted();at.y=def.altitudeLayer.AltitudeFor();
        var size=def.graphicData.drawSize;
        Graphics.DrawMesh(MeshPool.plane10,Matrix4x4.TRS(at,Quaternion.AngleAxis(Facing.AsAngle,Vector3.up),new Vector3(size.x,1f,size.y)),Graphic.MatSingle,0);
    }
    public override void DrawExtraSelectionOverlays(){base.DrawExtraSelectionOverlays();if(Other!=null)GenDraw.DrawLineBetween(DrawPos,other.DrawPos);}
}

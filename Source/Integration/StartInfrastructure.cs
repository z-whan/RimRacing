using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.Sound;

namespace RimRacing.Integration;

public abstract class TimingBuilding : Building
{
    private RoadSpan? cached;
    public override void SpawnSetup(Map map,bool loading){
        base.SpawnSetup(map,loading);cached=null;map.events.TerrainChanged+=OnTerrain;
    }
    public override void DeSpawn(DestroyMode mode=DestroyMode.Vanish){
        Map.events.TerrainChanged-=OnTerrain;base.DeSpawn(mode);
    }
    private void OnTerrain(IntVec3 p){
        if(this is FinishStripe || (Rotation.IsHorizontal?p.x==Position.x:p.z==Position.z))cached=null;
    }
    private static readonly System.Collections.Generic.Dictionary<(string,float,float),Graphic> graphics=new();
    protected override void DrawAt(Vector3 loc,bool flip=false){
        var facing=this is FinishStripe ? FinishStripe.Axis(Map,Position) : Rotation;
        var dir=facing.FacingCell;
        cached??=StartingStraight.Measure(new(Position.x,Position.z),dir.x,dir.z,p=>{
            var at=new IntVec3(p.X,0,p.Z);return at.InBounds(Map) && at.GetTerrain(Map).defName=="RR_Asphalt";
        });
        var span=cached.Value;int width=Math.Max(1,span.Width);
        Vector3 sideways=new(-dir.z,0,dir.x);
        var center=span.Width==0?loc:new Vector3((span.Left.X+span.Right.X+1)*.5f,loc.y,(span.Left.Z+span.Right.Z+1)*.5f);
        if(this is StartGate)center.y=Math.Max(loc.y,AltitudeLayer.Pawn.AltitudeFor()+.12f);
        var rotation=Quaternion.AngleAxis(facing.AsAngle,Vector3.up);
        void Part(string name,float offset,float w,float h,float lift=0){
            var key=(name,w,h);
            if(!graphics.TryGetValue(key,out var g))graphics[key]=g=GraphicDatabase.Get<Graphic_Single>("RimRacing/"+name,ShaderDatabase.Cutout,new Vector2(w,h),Color.white);
            Graphics.DrawMesh(g.MeshAt(Rot4.North),center+sideways*offset+Vector3.up*lift,rotation,g.MatSingle,0);
        }
        if(this is FinishStripe){
            for(int i=0;i<width;i++)Part("FinishStripe",i-(width-1)*.5f,1,.8f);
        }else{
            for(int i=0;i<width;i++)Part("GantryBeam",i-(width-1)*.5f,1,.56f);
            Part("GantryPost",-(width*.5f+.26f),.52f,1.1f);Part("GantryPost",width*.5f+.26f,.52f,1.1f);
            Part("Brand/FR",width*.5f,.95f,.42f,.025f);
            var gate=(StartGate)this;var manager=Map.GetComponent<RaceManager>();
            var weekend=manager.OwnsPack(gate)?manager.Weekend:null;
            bool green=gate.Track!=null && (weekend==null || weekend.IsQualifying);
            int red=weekend?.RedLights??0;
            for(int i=0;i<5;i++)Part(i<red?"LampRed":green?"LampGreen":"LampOff",(i-2)*.57f,.54f,.65f,.04f);
        }
    }
}

// V3: high-contrast preview bars for the start gantry / finish stripe placement ghost.
[StaticConstructorOnStartup]
internal static class GhostLine
{
    internal const float OutlineWidth=.34f,CoreWidth=.2f;
    internal static readonly Material Outline=SolidColorMaterials.NewSolidColorMaterial(new Color(.05f,.05f,.06f,.85f),ShaderDatabase.MetaOverlay);
    internal static readonly Material Core=SolidColorMaterials.NewSolidColorMaterial(new Color(1f,.84f,.16f,1f),ShaderDatabase.MetaOverlay);
    // Same mesh and transform as GenDraw.DrawLineBetween, with square caps so joints meet cleanly.
    internal static void Bar(Vector3 a,Vector3 b,float width,Material mat,int layer){
        var d=b-a;d.y=0;float length=d.magnitude;if(length<.001f)return;
        var dirn=d/length;a-=dirn*width*.5f;b+=dirn*width*.5f;
        var center=(a+b)*.5f;center.y=AltitudeLayer.MetaOverlays.AltitudeFor()+layer*.004f;
        Graphics.DrawMesh(MeshPool.plane10,Matrix4x4.TRS(center,Quaternion.LookRotation(dirn),new Vector3(width,1f,length+width)),mat,0);
    }
}

public sealed class PlaceTimingMarker : PlaceWorker
{
    public override void DrawGhost(ThingDef def,IntVec3 center,Rot4 rot,Color ghostCol,Thing thing=null){
        var map=Find.CurrentMap;if(def.defName=="RR_FinishStripe")rot=FinishStripe.Axis(map,center);var dir=rot.FacingCell;
        var span=StartingStraight.Measure(new(center.x,center.z),dir.x,dir.z,p=>{
            var c=new IntVec3(p.X,0,p.Z);return c.InBounds(map) && c.GetTerrain(map).defName=="RR_Asphalt";
        });
        if(span.Width==0)return;
        Vector3 At(Cell c)=>new(c.X+.5f,0,c.Z+.5f);
        var normal=new Vector3(-dir.z,0,dir.x);var f=new Vector3(dir.x,0,dir.z);
        var mid=(At(span.Left)+At(span.Right))*.5f;var tip=mid+f*1.6f;
        // V3: the vanilla yellow line (GenDraw.DrawLineBetween, ~0.13 cell, translucent texture) vanished on
        // dark asphalt. Draw opaque bars instead: a dark outline under an amber core, on the meta-overlay layer.
        var lines=new List<(Vector3 a,Vector3 b)>{(At(span.Left)+normal*.5f,At(span.Right)-normal*.5f)};
        if(def.defName!="RR_FinishStripe"){
            var back=tip-f*.6f;
            lines.Add((mid,tip));lines.Add((tip+(f-normal)*.06f,back+normal*.42f));lines.Add((tip+(f+normal)*.06f,back-normal*.42f));
        }
        foreach(var (a,b) in lines)GhostLine.Bar(a,b,GhostLine.OutlineWidth,GhostLine.Outline,0);
        foreach(var (a,b) in lines)GhostLine.Bar(a,b,GhostLine.CoreWidth,GhostLine.Core,1);
    }
    public override AcceptanceReport AllowsPlacing(BuildableDef def,IntVec3 loc,Rot4 rot,Map map,Thing ignore=null,Thing thing=null){
        if(def.defName=="RR_FinishStripe")rot=FinishStripe.Axis(map,loc);
        var dir=rot.FacingCell;var at=new Cell(loc.x,loc.z);
        bool Road(Cell p){
            var c=new IntVec3(p.X,0,p.Z);return c.InBounds(map) && c.GetTerrain(map).defName=="RR_Asphalt";
        }
        var mid=StartingStraight.Measure(at,dir.x,dir.z,Road);
        if(mid.Width==0)return "RR_Fault_MissingAsphalt".Translate();
        for(int i=-2;i<=2;i++){
            var row=StartingStraight.Measure(at.Shift(dir.x*i,dir.z*i),dir.x,dir.z,Road);
            if(row.Width<3 || Math.Abs((row.Left.X-mid.Left.X)*dir.z-(row.Left.Z-mid.Left.Z)*dir.x)>1 ||
                Math.Abs((row.Right.X-mid.Right.X)*dir.z-(row.Right.Z-mid.Right.Z)*dir.x)>1)
                return "RR_Fault_StartStraight".Translate();
        }
        return true;
    }
}

public sealed class FinishStripe : TimingBuilding
{
    internal static Rot4 Axis(Map map,IntVec3 p){
        bool Road(Cell c){var at=new IntVec3(c.X,0,c.Z);return at.InBounds(map) && at.GetTerrain(map).defName=="RR_Asphalt";}
        var cell=new Cell(p.x,p.z);
        return StartingStraight.Measure(cell,1,0,Road).Width<StartingStraight.Measure(cell,0,1,Road).Width?Rot4.East:Rot4.North;
    }
    internal static FinishStripe Place(Map map,IntVec3 cell,Rot4 rotation){
        var line=(FinishStripe)ThingMaker.MakeThing(ThingDef.Named("RR_FinishStripe"));
        line.SetFaction(Faction.OfPlayer);return (FinishStripe)GenSpawn.Spawn(line,cell,map,rotation);
    }
}

public partial class StartGate
{
    private bool legacyTiming;
    internal void PlaySignal(bool release){
        float gain=RimRacingMod.Audio?.Master??1;
        if(Map!=Find.CurrentMap || gain<=0)return;
        var info=SoundInfo.InMap(new TargetInfo(Position,Map));
        info.volumeFactor=gain;
        DefDatabase<SoundDef>.GetNamed(release?"RR_LightsOut":"RR_RedLamp").PlayOneShot(info);
    }
    internal CertifiedReference Reference {get;private set;}
    internal string DesignStatus {get;private set;}
    internal readonly List<Cell> DesignFaults=new();
    internal bool DesignAwaitingReview {
        get{
            var latest=designSlot?.Layout;
            return latest?.Closed==true && (latest.Id!=surveyedDesign?.Id || latest.Revision!=surveyedDesign?.Revision);
        }
    }
    private TrackDesign surveyedDesign;
    private DesignRibbon surveyedRibbon;
    private Circuit BuildRoad(Cell timing,V direction){
        var design=surveyedDesign;
        if(design?.Closed==true){
            var ribbon=surveyedRibbon??=new DesignRibbon(design);
            var segments=new List<int>();
            for(int i=0;i<ribbon.Edges.Length;i++){
                foreach(var cell in ribbon.Edges[i]){
                    if(pavement.Contains(cell))continue;
                    segments.Add(i+1);DesignFaults.Add(cell);break;
                }
            }
            if(segments.Count==0){
                try{
                    var track=TrackBuilder.Build(pavement,timing,direction,1,3,ribbon.Controls);
                    Reference=CertifiedReference.Capture(design,track);
                    DesignStatus="RR_SketchCertified".Translate(design.Revision);
                    return track;
                }catch(TrackError error){
                    DesignFaults.Add(error.At);
                    DesignStatus="RR_SketchFallback".Translate(error.At.X,error.At.Z);
                }
            }else DesignStatus="RR_SketchSegments".Translate(string.Join(", ",segments),DesignFaults[0].X,DesignFaults[0].Z);
        }else if(design?.Closed==false)DesignStatus="RR_SketchOpen".Translate();
        return TrackBuilder.Build(pavement,timing,direction);
    }
    private Circuit BuildTimingCircuit(){
        var d=Rotation.FacingCell;var f=new V(d.x,d.z);var gate=new Cell(Position.x,Position.z);
        var marks=Map.listerThings.ThingsOfDef(ThingDef.Named("RR_FinishStripe")).Where(OnRoad).ToList();
        if(marks.Count==0 && legacyTiming)return BuildRoad(gate,f);
        if(marks.Count!=1)throw new TrackError(TrackFault.FinishCount,gate);
        var line=marks[0];var finish=new Cell(line.Position.x,line.Position.z);
        var circuit=BuildRoad(finish,f);
        StartingStraight.Validate(circuit,gate,finish,f,pavement.Contains);
        circuit.GridOrigin=(gate.Center-finish.Center).Dot(f);
        legacyTiming=false;return circuit;
    }
}

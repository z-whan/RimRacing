using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using Verse;

namespace RimRacing.Integration;

public sealed record TrackMark(string Def,int X,int Z,int Rotation){
    internal static TrackMark From(Building b)=>new(b.def.defName,b.Position.x,b.Position.z,b.Rotation.AsInt);
    internal Cell Cell=>new(X,Z);
    internal BodyPose Pose(){
        var delta=new Rot4(Rotation).FacingCell;
        return new(Cell.Center,new(delta.x,delta.z));
    }
}

// Store ordered spline inputs after gate alignment. Rebuild from this snapshot even
// if the author later edits the sketch. Old geometry has no Design property.
public sealed record CertifiedReference(string Id,int Revision,long[] Controls,long[] Timing) {
    internal static CertifiedReference Capture(TrackDesign design,Circuit track)=>new(design.Id,design.Revision,
        track.Controls.SelectMany(v=>new[]{v.X,v.Z}).Select(BitConverter.DoubleToInt64Bits).ToArray(),TimingOf(track));
    static long[] TimingOf(Circuit track)=>track.TimingPlanes.SelectMany((p,i)=>
        new[]{track.Checkpoints[i],p.Point.X,p.Point.Z,p.Normal.X,p.Normal.Z}).Select(BitConverter.DoubleToInt64Bits).ToArray();
    internal Circuit Restore(HashSet<Cell> cells,Cell timing,V direction){
        if(Controls==null || Controls.Length<8 || Controls.Length%2!=0 || Timing?.Length!=15)
            throw new System.IO.InvalidDataException("Incomplete certified reference");
        var road=new RoadSurface(cells);
        var points=new V[Controls.Length/2];
        for(int i=0;i<points.Length;i++){
            points[i]=new(BitConverter.Int64BitsToDouble(Controls[2*i]),BitConverter.Int64BitsToDouble(Controls[2*i+1]));
            if(!double.IsFinite(points[i].X+points[i].Z))throw new System.IO.InvalidDataException("Invalid design coordinate");
        }
        var track=new Circuit(road,road.Boundaries(),points,1,3,timing,direction);
        var rebuilt=TimingOf(track);
        for(int i=0;i<rebuilt.Length;i++)
            if(rebuilt[i]!=Timing[i])throw new System.IO.InvalidDataException($"Certified timing field {i} changed");
        return track;
    }
}

// Only primitives used to build the timing circuit and pit branch are serialized.
public sealed record HostGeometry(int[] Road,int[] Pit,TrackMark Gate,TrackMark Finish,TrackMark[] Service,int[] Gravel=null,double[][] PreviousLines=null,CertifiedReference Design=null,long[][] LineBits=null,int PitVersion=0){
    internal static PitLane ModularLane(Circuit track,IEnumerable<Cell> road,HashSet<Cell> pit,TrackMark[] marks){
        BodyPose One(string def){
            var matches=marks.Where(m=>m.Def==def).ToArray();
            if(matches.Length!=1)throw new PitLayoutError(def=="RR_PitEntry"?"EntryCount":"ExitCount","Expected one arrow");
            return matches[0].Pose();
        }
        return PitLane.BuildModular(track,road,pit,One("RR_PitEntry"),One("RR_PitExit"),
            marks.Where(m=>m.Def=="RR_PitGuide").Select(m=>m.Pose()),
            marks.Where(m=>m.Def=="RR_ServiceBay").Select(m=>PlaceServiceBay.Module(GravelConstruction.Pos(m.Cell),new Rot4(m.Rotation))),inspect:true);
    }
    internal static bool PitMarker(Building b)=>b.def.defName is "RR_PitEntry" or "RR_PitBox" or "RR_PitExit" or "RR_PitGuide" or "RR_ServiceBay";
    internal static int[] Encode(IEnumerable<Cell> cells)=>cells.Select(c=>(c.X<<16)|c.Z).ToArray();
    static IEnumerable<Cell> Decode(int[] cells)=>cells.Select(c=>new Cell(c>>16,c&65535));
    internal IEnumerable<Cell> Footprint()=>Decode(Road).Concat(Decode(Pit)).Concat(Decode(Gravel??System.Array.Empty<int>()));
    internal static HostGeometry Capture(StartGate gate,IEnumerable<Cell> road,IEnumerable<Cell> pit,Building[] markers){
        var finish=gate.Map.listerThings.ThingsOfDef(ThingDef.Named("RR_FinishStripe")).OfType<FinishStripe>().Where(gate.OnRoad).Select(TrackMark.From).SingleOrDefault();
        var lines=gate.Track.PreviousLines;
        var design=gate.Reference;
        return new(Encode(road),Encode(pit),TrackMark.From(gate),finish,markers.Select(TrackMark.From).ToArray(),
            Design:design,LineBits:EncodeLines(lines),PitVersion:markers.Length>0 && !markers.Any(b=>b.def.defName=="RR_PitBox")?2:0);
    }
    internal static long[][] EncodeLines(double[][] lines)=>lines?.Select(line=>line.Select(BitConverter.DoubleToInt64Bits).ToArray()).ToArray();
    internal static double[][] DecodeLines(long[][] lines)=>lines?.Select(line=>line.Select(BitConverter.Int64BitsToDouble).ToArray()).ToArray();
    internal TrafficCourse Build(){
        var f=Gate.Pose().F;
        var timing=Finish?.Cell??Gate.Cell;
        var cells=new HashSet<Cell>(Decode(Road));
        var track=Design?.Restore(cells,timing,f)??TrackBuilder.Build(cells,timing,f);
        track.GridOrigin=(Gate.Cell.Center-timing.Center).Dot(f);
        track.PreviousLines=LineBits==null?PreviousLines:DecodeLines(LineBits);
        var course=new TrafficCourse(track){Gravel=Runoff.Create(track,Decode(Gravel??System.Array.Empty<int>()))};
        if(Service.Length==0)return course;
        if(PitVersion==2){course.Pit=ModularLane(track,cells,Decode(Pit).ToHashSet(),Service);return course;}
        if(PitVersion!=0)throw new System.IO.InvalidDataException("Unknown pit geometry");
        BodyPose Mark(string def)=>Service.Single(m=>m.Def==def).Pose();
        course.Pit=new PitLane(track,Decode(Road).Concat(Decode(Pit)),Mark("RR_PitEntry"),Mark("RR_PitBox"),Mark("RR_PitExit"),
            Service.Where(m=>m.Def=="RR_PitGuide").Select(m=>m.Pose()).ToArray());
        return course;
    }
    internal bool Inspect(Map map,out bool blocked){
        blocked=false;
        foreach(var mark in Service.Append(Gate).Append(Finish).Where(m=>m!=null)){
            var pos=new IntVec3(mark.X,0,mark.Z);
            if(!pos.GetThingList(map).OfType<Building>().Any(b=>b.def.defName==mark.Def && (b is FinishStripe || b.Rotation.AsInt==mark.Rotation)))return false;
        }
        foreach(var surface in new[]{(Road,"RR_Asphalt"),(Pit,"RR_PitAsphalt"),(Gravel??System.Array.Empty<int>(),"RR_Gravel")}){
            foreach(var p in Decode(surface.Item1)){
                var c=new IntVec3(p.X,0,p.Z);
                if(c.GetTerrain(map).defName!=surface.Item2)return false;
                if(c.GetEdifice(map)?.def.passability==Traversability.Impassable)blocked=true;
            }
        }
        return true;
    }
}
public sealed partial class StartGate {
    internal TrafficCourse HistoricalRestoreCourse()=>CertifiedGeometry?.Design==null?Traffic:(CertifiedGeometry with {Design=null}).Build();
    internal Circuit HistoricalRestoreTrack()=>Reference==null?Track:HistoricalRestoreCourse()?.Track;
    internal HostGeometry CertifiedGeometry {get;private set;}
}

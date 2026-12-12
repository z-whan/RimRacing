using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// All three anchors use the main circuit's unwrapped station. This keeps timing
// and classification continuous across the alternate physical path.
public sealed class PitLayoutError(string code,string description,Cell? location=null):ArgumentException(description){
    public string Code {get;}=code;
    public Cell? Location {get;}=location;
}

public sealed partial class PitLane {
    public readonly double Entry,Box,Exit,Length;
    private readonly bool shallowTransitions;
    private readonly Circuit track;
    private readonly RoadSurface road;
    private readonly List<(double S,double Offset)> anchors=new();
    public PitLane(Circuit track,IEnumerable<Cell> surfaces,BodyPose entry,BodyPose box,BodyPose exit,IEnumerable<BodyPose> guides=null){
        this.track=track;road=new(surfaces);
        PitSurface=new(road.Cells.Where(cell=>!track.Surface.Contains(cell)));
        double Locate(BodyPose mark,bool onTrack,string label,double start,double end){
            double nearest=0,best=double.MaxValue;
            for(double s=0;s<track.Length;s+=.2){
                double local=s<start?s+track.Length:s;
                if(local<start || local>end)continue;
                var g=track.Geometry(s);double distance=(g.P-mark.P).Norm;
                if(distance<best){best=distance;nearest=local;}
            }
            if(track.Geometry(nearest).Velocity.Unit.Dot(mark.F)<.82 || onTrack && best>2)
                throw new PitLayoutError("Direction",$"{label} {mark.P.Cell}: check marker direction and position",mark.P.Cell);
            return nearest;
        }
        Entry=Locate(entry,true,"Entry",0,track.Length);Exit=Locate(exit,true,"Exit",0,track.Length);
        if(Exit<Entry)Exit+=track.Length;
        if(Exit-Entry>track.Length*.5)throw new PitLayoutError("Order","Exit must follow entry within half a lap",exit.P.Cell);
        Box=Locate(box,false,"Box",Entry,Exit);
        var g=track.Geometry(Box);double offset=(box.P-g.P).Dot(g.Velocity.Unit.Left);
        if(Box-Entry<8)throw new PitLayoutError("Spacing","Pit entry too close to parking box",box.P.Cell);
        if(Exit-Box<8)throw new PitLayoutError("Spacing","Pit exit too close to parking box",box.P.Cell);
        if(Exit-Entry>track.Length*.5 || Math.Abs(offset)<3 ||
            track.Fits(box.P,box.F))throw new PitLayoutError("BoxOff","Place the service box outside the track between the arrows",box.P.Cell);
        anchors.Add((Entry,0));anchors.Add((Box,offset));anchors.Add((Exit,0));
        if(guides!=null)foreach(var guide in guides){
            double s=Locate(guide,false,"Guide",Entry,Exit);
            if(s<=Entry || s>=Exit)throw new PitLayoutError("Guide","Pit guide outside branch",guide.P.Cell);
            var sample=track.Geometry(s);
            anchors.Add((s,(guide.P-sample.P).Dot(sample.Velocity.Unit.Left)));
        }
        anchors.Sort((a,b)=>a.S.CompareTo(b.S));
        for(int i=1;i<anchors.Count;i++)if(anchors[i].S-anchors[i-1].S<2)
            throw new PitLayoutError("GuidesClose","Pit guides too close together");
        try{Length=Measure();}
        catch(ArgumentException){
            shallowTransitions=true;Length=Measure();
        }
        double Measure(){
            double routeLength=0;
            var last=Frame(Entry);
            for(double sample=Entry+.25;sample<Exit+.25;sample+=.25){
                double s=Math.Min(sample,Exit);var pose=Frame(s);
                routeLength+=(pose.P-last.P).Norm;
                if(!Fits(last,pose))
                    throw new PitLayoutError("Narrow",$"Pit pavement too narrow at {pose.P.Cell}",pose.P.Cell);
                if(pose.F.Dot(track.Geometry(s).Velocity.Unit)<.72)
                    throw new PitLayoutError("Sharp",$"Pit turn too sharp at {pose.P.Cell}",pose.P.Cell);
                last=pose;
            }

            if(routeLength+.1<Exit-Entry)throw new PitLayoutError("Shortcut","Pit route cuts the main course");
            // Both routes must cross the same physical timing plane in the
            // accepted station window, including at the lap boundary.
            for(int i=0;i<track.Checkpoints.Length;i++){
                double s=track.Checkpoints[i];if(s<Entry)s+=track.Length;
                if(s<Entry || s>Exit)continue;
                var plane=track.TimingPlanes[i];
                if((Point(s-2)-plane.Point).Dot(plane.Normal)>=0 || (Point(s+2)-plane.Point).Dot(plane.Normal)<=0)
                    throw new PitLayoutError("Gate","Pit lane misses a timing gate");
            }
            return routeLength;
        }
    }
    // Called on demand by the construction inspector. Each suggested box
    // has to pass the same whole-branch certification as a built box.
    internal static Cell? NearbyBox(Circuit track,HashSet<Cell> main,HashSet<Cell> branch,
        BodyPose entry,BodyPose box,BodyPose exit,BodyPose[] guides){
        var surface=new HashSet<Cell>(main);surface.UnionWith(branch);
        for(int distance=1;distance<=2;distance++)
        foreach(var direction in new[]{box.F.Left,box.F.Left*(-1),box.F,box.F*(-1)}){
            var candidate=box with {P=box.P+direction*distance};
            if(!branch.Contains(candidate.P.Cell) || !branch.Contains((candidate.P+box.F).Cell) ||
                !branch.Contains((candidate.P-box.F).Cell))continue;
            try{_ = new PitLane(track,surface,entry,candidate,exit,guides);return candidate.P.Cell;}
            catch(PitLayoutError){ }
        }
        return null;
    }

    private V Point(double s){
        var g=track.Geometry(s);
        int i=1;while(i<anchors.Count-1 && anchors[i].S<s)i++;
        var a=anchors[i-1];var b=anchors[i];
        double t=Math.Clamp((s-a.S)/(b.S-a.S),0,1);
        double blend=t*t*(3-2*t);
        if(shallowTransitions && Math.Abs(b.Offset-a.Offset)>.55*(b.S-a.S)){
            const double ramp=.16;
            blend=t<ramp?t*t/(2*ramp*(1-ramp)):
                t>1-ramp?1-(1-t)*(1-t)/(2*ramp*(1-ramp)):(t-ramp*.5)/(1-ramp);
        }
        return g.P+g.Velocity.Unit.Left*(a.Offset+(b.Offset-a.Offset)*blend);
    }
    public BodyPose Frame(double s)=>new(Point(s),(Point(s+.025)-Point(s-.025)).Unit);
    internal bool Fits(BodyPose a,BodyPose b){
        var m=BodyPose.Mid(a,b);
        return road.Fits(m.P,m.F,track.BodyWidth,track.BodyLength,BodyContact.Bound(a,b,Math.Sqrt(track.BodyLength*track.BodyLength+track.BodyWidth*track.BodyWidth)/2)) ||
            road.FitsSweep(a,b,track.BodyWidth,track.BodyLength);
    }
}
public enum PitPhase { Track,Requested,Inbound,Service,Outbound }

public sealed partial class PackRace {
    public bool RequestPit(int id,Compound? tyre){
        if(tyre.HasValue && !Enum.IsDefined(tyre.Value))return false;
        if(Qualifying || Course.Pit==null || id<0 || id>=Cars.Length)return false;
        var c=Cars[id];
        if(c.Inactive || c.Tyre==null || c.Pit>PitPhase.Requested)return false;
        if(ModernPits)return RequestVisit(c,tyre);
        if(tyre==null){ReleaseBay(c);c.Pit=PitPhase.Track;return true;}
        if(c.Pit==PitPhase.Track){
            c.MissedPitEntries=0;
            double l=Course.Track.Length;
            c.PitOrigin=l*Math.Ceiling((c.S+Math.Max(4,c.Speed*c.Speed/(2*.65*Math.Min(Models[c.Model].BrakeForce/Models[c.Model].Mass,Models[c.Model].Grip(c.Speed,c.Tyre.Grip)))) -Course.Pit.Entry)/l);
        }
        c.TargetTyre=tyre.Value;c.Pit=PitPhase.Requested;return true;
    }
    private Motion PitMotion(RaceEntry c){
        var lane=Course.Pit;double s=c.S-c.PitOrigin;
        if(ModernPits){
            var next=VisitMotion(c);
            return c.IncidentTicks>=60 && c.Speed<1 && c.Pit!=PitPhase.Service && c.Visit.Blocker<0?PitEscape(c,next):next;
        }
        if(ModularPits)return ModularMotion(c,s);
        // Join from the actual arrival lane. A centreline target right at the
        // mouth would steer two abreast entrants into one another.
        V Line(double at){
            var frame=lane.Frame(at);
            double t=Math.Clamp((at-lane.Entry)/(lane.Box-lane.Entry),0,1);
            return frame.P+frame.F.Left*(c.PitEntryOffset*(1-t*t*(3-2*t)));
        }
        BodyPose Reference(double at)=>new(Line(at),(Line(at+.025)-Line(at-.025)).Unit);
        var target=Reference(s);
        double limit=4;
        double stop=double.PositiveInfinity;
        if(c.Pit==PitPhase.Inbound)stop=lane.Box-s;
        if(c.Pit==PitPhase.Service)return new(c.S,0,c.Pose);
        foreach(var o in Cars){
            if(o==c || o.Inactive)continue;
            double ahead=Delta(o.S-c.S);
            if(o.Pit>=PitPhase.Inbound && (ahead>0 || ahead==0 && o.Id<c.Id))
                stop=Math.Min(stop,ahead-Course.Track.BodyLength-.45);
            if(c.Pit==PitPhase.Outbound && !c.MergeCommitted && o.Pit<PitPhase.Inbound){
                double toExit=lane.Exit-s;
                // Reserve while still at the box, fully clear of the main road.
                // Compare arrival times at the merge, not the two stations now.
                double rear=toExit-ahead;
                if(rear>=-3.5 && rear<Math.Max(4,o.Speed*(toExit/4+1.1)) && (o.Speed>.5 || rear<4))
                    stop=Math.Min(stop,.02);
            }
        }
        if(c.Pit==PitPhase.Outbound && stop>.1)c.MergeCommitted=true;
        if(stop<.055 && c.Speed<.15)return new(c.S,0,c.Pose);
        limit=Math.Min(limit,Math.Max(0,stop)*1.45);
        var move=DriveStep(c.S,c.Speed,c.Pose,c.Handling,target,Reference(s+.16),limit,TimeTrial.StepSeconds);
        return lane.Fits(c.Pose,move.Pose)?move:new(c.S,0,c.Pose);
    }
    private void UpdatePit(RaceEntry c){
        var lane=Course.Pit;if(lane==null || c.Pit==PitPhase.Track)return;
        if(ModernPits){UpdateVisit(c);return;}
        double s=c.S-c.PitOrigin;
        if(ModularPits && c.Pit==PitPhase.Requested && c.BayId==null){
            double remaining=lane.Entry-s;
            var spec=Models[c.Model];
            double brake=.55*Math.Min(spec.BrakeForce/spec.Mass,spec.Grip(c.Speed,c.Tyre.Grip));
            double distance=Math.Max(4,c.Speed*c.Speed/(2*brake)+c.Speed*.5+1);
            if(remaining>distance+6)return;
            bool mouthBusy=EntryConflict(c,false);
            if(remaining<0 || mouthBusy || !ReserveBay(c)){c.PitOrigin+=Course.Track.Length;return;}
        }
        bool occupiedEntry=ModularPits && c.Pit==PitPhase.Requested && s>=lane.Entry && EntryConflict(c,true);
        if(c.Pit==PitPhase.Requested && s>=lane.Entry && (c.Speed>4 || occupiedEntry)){
            ReleaseBay(c);
            c.MissedPitEntries++;c.PitOrigin+=Course.Track.Length;return;
        }
        if(c.Pit==PitPhase.Requested && s>=lane.Entry){c.Pit=PitPhase.Inbound;c.Corner=null;c.Reversing=false;c.PitEntered=Ticks;c.MergeCommitted=false;
            var entry=lane.Frame(s);c.PitEntryOffset=(c.Pose.P-entry.P).Dot(entry.F.Left);}
        if(c.Pit==PitPhase.Inbound && c.Speed==0){
            bool parked=ModularPits?s>=reserved[c.Id].Station-1e-6:s>=lane.Box-.07;
            if(parked){c.Pit=PitPhase.Service;c.ServiceTicks=0;}
        }
        if(c.Pit==PitPhase.Service && ++c.ServiceTicks>180){c.Tyre=new(){Compound=c.TargetTyre};c.Stints?.Add(c.TargetTyre);c.Pit=PitPhase.Outbound;}
        if(c.Pit==PitPhase.Outbound && c.BayId!=null && s>=reserved[c.Id].Station+PitLane.Maneuver)ReleaseBay(c);
        if(c.Pit==PitPhase.Outbound && s>=lane.Exit){
            ReleaseBay(c);
            c.Join=null;c.YieldingTraffic=false;c.Pit=PitPhase.Track;c.PitExited=Ticks;c.PitStops++;c.From=c.To=0;c.FollowingReference=false;c.Begin=c.End=c.S;c.Cooldown=90;c.Recovering=false;c.TrailCount=0;
        }
    }
}

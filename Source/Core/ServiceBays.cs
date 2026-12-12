using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// The anchor is the centre of the outer parking row. Facing selects the
// side of the buffer. The lane supplies the actual direction of travel.
public sealed record BayModule(Cell Parking,V Facing){
    public string Id {get;}=FormattableString.Invariant($"{Parking.X},{Parking.Z}");
    public IEnumerable<Cell> Cells(){
        for(int i=-2;i<=2;i++)for(int j=0;j<2;j++)
            yield return (Parking.Center+Facing*i+Facing.Left*j).Cell;
    }
}
public sealed record ServiceBay(BayModule Module,double Station,BodyPose Parked){
    public string Id=>Module.Id;
}
public sealed partial class PitLane {
    public IReadOnlyList<ServiceBay> Bays {get;private set;}=Array.Empty<ServiceBay>();
    public IReadOnlyList<PitLayoutError> BayFaults {get;private set;}=Array.Empty<PitLayoutError>();
    public bool Modular {get;private set;}
    internal const double Maneuver=5;
    HashSet<Cell> throughCells;
    public bool Adjoins(BayModule module){
        var next=module.Parking.Center+module.Facing.Left*2;
        for(int i=-2;i<=2;i++)if(!throughCells.Contains((next+module.Facing*i).Cell))return false;
        return true;
    }
    public static PitLane BuildModular(Circuit track,IEnumerable<Cell> main,HashSet<Cell> pit,
        BodyPose entry,BodyPose exit,IEnumerable<BodyPose> guides,IEnumerable<BayModule> modules,bool inspect=false){
        var knots=guides.OrderBy(p=>p.P.X).ThenBy(p=>p.P.Z).ToArray();
        if(knots.Length==0)throw new PitLayoutError("Guide","Fast lane requires a guide");
        var lane=new PitLane(track,main.Concat(pit),entry,knots[0],exit,knots.Skip(1)){Modular=true};
        lane.throughCells=new();
        for(double s=lane.Entry;s<=lane.Exit;s+=.2)lane.throughCells.Add(lane.Point(s).Cell);
        var ordered=modules.OrderBy(m=>m.Parking.X).ThenBy(m=>m.Parking.Z).ToArray();
        var overlap=ordered.SelectMany(m=>m.Cells()).GroupBy(c=>c).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var faults=new List<PitLayoutError>();
        var bays=new List<ServiceBay>();
        foreach(var module in ordered){
            try{bays.Add(Locate(module));}
            catch(PitLayoutError error) when(inspect){faults.Add(error);}
        }
        ServiceBay Locate(BayModule module){
            PitLayoutError Fault(string reason)=>new("Bay",reason,module.Parking);
            if(module.Cells().Any(c=>!pit.Contains(c) || overlap.Contains(c)))throw Fault("Incomplete or overlapping 2 x 5 module");
            var desired=module.Parking.Center+module.Facing.Left*2;
            double s=lane.Entry,best=double.PositiveInfinity;
            for(double at=lane.Entry;at<lane.Exit;at+=.2){
                double distance=(lane.Point(at)-desired).Norm;
                if(distance<best){best=distance;s=at;}
            }
            var frame=lane.Frame(s);
            s+=(desired-frame.P).Dot(frame.F);
            frame=lane.Frame(s);
            if(s-Maneuver<lane.Entry || s+Maneuver>lane.Exit ||
                Math.Abs(frame.F.Dot(module.Facing))<.985 ||
                Enumerable.Range(-2,5).Any(i=>(lane.Point(s+i)-(desired+frame.F*i)).Norm>.26))
                throw Fault("Buffer must adjoin a straight fast lane");
            return new(module,s,new(module.Parking.Center,frame.F.Dot(module.Facing)>0?module.Facing:module.Facing*(-1)));
        }
        var certified=new List<ServiceBay>();
        foreach(var bay in bays.OrderBy(b=>b.Station)){
            try{Certify(bay);certified.Add(bay);}
            catch(PitLayoutError error) when(inspect){faults.Add(error);}
        }
        lane.Bays=certified.AsReadOnly();lane.BayFaults=faults.AsReadOnly();
        return lane;
        void Certify(ServiceBay bay){
            var last=lane.BayFrame(bay,bay.Station-Maneuver);
            for(int i=1;i<=100;i++){
                var next=lane.BayFrame(bay,bay.Station-Maneuver+2*Maneuver*i/100);
                if(!lane.Fits(last,next) || bays.Any(other=>other!=bay &&
                    BodyContact.Swept(last,next,other.Parked,other.Parked,track.BodyWidth,track.BodyLength)))
                    throw new PitLayoutError("Bay","Service maneuver lacks swept clearance",bay.Module.Parking);
                last=next;
            }
            foreach(double gate in track.Checkpoints){
                double at=gate<lane.Entry?gate+track.Length:gate;
                if(Math.Abs(at-bay.Station)>Maneuver+2)continue;
                var plane=track.TimingPlanes[Array.IndexOf(track.Checkpoints,gate)];
                if((lane.BayFrame(bay,at-2).P-plane.Point).Dot(plane.Normal)>=0 ||
                    (lane.BayFrame(bay,at+2).P-plane.Point).Dot(plane.Normal)<=0)
                    throw new PitLayoutError("Gate","Service path misses timing plane",bay.Module.Parking);
            }
        }
    }
    internal BodyPose BayFrame(ServiceBay bay,double s){
        if(Math.Abs(s-bay.Station)>=Maneuver)return Frame(s);
        V Position(double at){
            double d=at-bay.Station;
            double t=Math.Clamp(1-Math.Abs(d)/Maneuver,0,1);
            double weight=t*t*(3-2*t);
            var through=Point(at);
            return through+(bay.Parked.P+bay.Parked.F*d-through)*weight;
        }
        return new(Position(s),(Position(s+.01)-Position(s-.01)).Unit);
    }
}

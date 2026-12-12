using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace RimRacing.Core;

public sealed partial class PackRace {
    internal bool ModularPits=>Version>=SimulationVersion.ModularPits && Course.Pit?.Modular==true;
    // A race owns its leases. Courses can be shared by simultaneous simulations.
    readonly Dictionary<int,ServiceBay> reserved=new();
    internal IReadOnlyDictionary<string,string> BayOwners;
    internal string[] PitTeams;
    bool EntryConflict(RaceEntry c,bool atMouth){
        var lane=Course.Pit;
        foreach(var o in Cars){
            if(o==c || o.Inactive || Math.Abs(Delta(o.S-c.S))>=(atMouth?5:4.5))continue;
            if(!atMouth){
                if(o.BayId!=null && o.Pit<=PitPhase.Inbound && Math.Abs(o.PitOrigin-c.PitOrigin)<1)return true;
            }else if(o.Pit==PitPhase.Inbound || o.Pit<PitPhase.Inbound &&
                (o.Pose.P-c.Pose.P).Dot(lane.Frame(lane.Entry+4).P-Course.Track.Geometry(lane.Entry+4).P)>.1)return true;
        }
        return false;
    }
    public (int? Vehicle,bool Occupied) BayStatus(string id){
        if(ModernPits){
            int? next=null;int earliest=int.MaxValue;
            foreach(var (vehicle,allocated) in reserved){
                if(allocated.Id!=id)continue;
                var c=Cars[vehicle];
                if(BodyContact.Swept(c.Pose,c.Pose,allocated.Parked,allocated.Parked,Course.Track.BodyWidth,Course.Track.BodyLength))return(vehicle,true);
                if(c.Visit.Window<earliest){earliest=c.Visit.Window;next=vehicle;}
            }
            var box=Course.Pit.Bays.FirstOrDefault(b=>b.Id==id);
            if(box!=null)foreach(var c in Cars)if(!c.Inactive && BodyContact.Swept(c.Pose,c.Pose,box.Parked,box.Parked,Course.Track.BodyWidth,Course.Track.BodyLength))
                return(c.Id,true);
            return(next,false);
        }
        foreach(var (vehicle,bay) in reserved){
            if(bay.Id!=id)continue;
            var pose=Cars[vehicle].Pose;
            return (vehicle,BodyContact.Swept(pose,pose,bay.Parked,bay.Parked,Course.Track.BodyWidth,Course.Track.BodyLength));
        }
        return (null,false);
    }
    internal bool ReserveBay(RaceEntry c){
        var bays=Course.Pit.Bays;
        var team=PitTeams?[c.Id];
        for(int pass=0;pass<2;pass++)for(int i=bays.Count-1;i>=0;i--){
            var bay=bays[i];
            var owner=BayOwners?.GetValueOrDefault(bay.Id);
            if(pass==0?(owner==null || owner!=team):owner!=null)continue;
            if(reserved.ContainsValue(bay))continue;
            reserved.Add(c.Id,bay);c.BayId=bay.Id;return true;
        }
        return false;
    }
    internal void ReleaseBay(RaceEntry c){
        if(c.BayId==null)return;
        reserved.Remove(c.Id);c.BayId=null;
    }
    void RestoreReservations(RaceEntry[] cars){
        var leases=new Dictionary<int,ServiceBay>();
        foreach(var car in cars){
            if(car.BayId==null){
                if(ModularPits && !car.Inactive && car.Pit is PitPhase.Inbound or PitPhase.Service)
                    throw new InvalidDataException("Missing service bay reservation");
                continue;
            }
            var bay=ModularPits?Course.Pit.Bays.FirstOrDefault(b=>b.Id==car.BayId):null;
            if(bay==null || car.Inactive || car.Pit==PitPhase.Track || !ModernPits && leases.ContainsValue(bay) ||
                BayOwners?.GetValueOrDefault(bay.Id) is string owner && owner!=PitTeams?[car.Id])
                throw new InvalidDataException("Invalid service bay reservation");
            leases.Add(car.Id,bay);
        }
        reserved.Clear();foreach(var pair in leases)reserved.Add(pair.Key,pair.Value);
    }
    Motion ModularMotion(RaceEntry c,double s){
        var lane=Course.Pit;
        if(c.Pit==PitPhase.Service)return new(c.S,0,c.Pose);
        reserved.TryGetValue(c.Id,out var bay);
        BodyPose Path(double at){
            var frame=bay==null?lane.Frame(at):lane.BayFrame(bay,at);
            // Fade the arriving racing-line offset before the first maneuver.
            double t=Math.Clamp((at-lane.Entry)/5,0,1);
            return frame with {P=frame.P+frame.F.Left*(c.PitEntryOffset*(1-t*t*(3-2*t)))};
        }
        double stop=c.Pit==PitPhase.Inbound?bay.Station-s:double.PositiveInfinity;
        var forward=Path(s+.1);
        bool leavingBox=c.Pit==PitPhase.Outbound && bay!=null && s<bay.Station+.01;
        foreach(var other in Cars){
            if(other==c || other.Inactive)continue;
            double gap=Delta(other.S-c.S);
            if(leavingBox && other.Pit>=PitPhase.Inbound && other.Pit!=PitPhase.Service &&
                gap> -11 && gap<4 && Math.Abs((other.Pose.P-lane.Frame(s).P).Dot(bay.Parked.F.Left))<1.3)
                stop=0;
            if(other.Pit>=PitPhase.Inbound && other.Pit!=PitPhase.Service && gap>0 && gap<7 &&
                Math.Abs((other.Pose.P-c.Pose.P).Dot(forward.F.Left))<Course.Track.BodyWidth+.2)
                stop=Math.Min(stop,Math.Max(0,gap-Course.Track.BodyLength-.25));
            if(c.Pit==PitPhase.Outbound && !c.MergeCommitted && other.Pit<PitPhase.Inbound){
                double toExit=lane.Exit-s;
                if(toExit>8)continue;
                double rear=toExit-gap;
                if(rear>=-3.5 && rear<Math.Max(4,other.Speed*(toExit/4+1.1)) && (other.Speed>.5 || rear<4))
                    stop=0;
            }
        }
        if(c.Pit==PitPhase.Outbound && lane.Exit-s<=8 && stop>.1)c.MergeCommitted=true;
        double dt=TimeTrial.StepSeconds;
        double speed=Math.Min(Math.Min(4,c.Speed+2.5*dt),Math.Sqrt(6*Math.Max(0,stop)));
        var here=Path(s);
        double scale=Math.Max(.5,(forward.P-here.P).Norm/.1);
        double advance=Math.Min(Math.Max(0,stop),speed*dt/scale);
        if(advance<=1e-9){Trace?.Invoke(c,stop,s,scale,-1,"pit wait");return new(c.S,0,c.Pose);}
        var target=Path(s+advance);
        // Integrate residual pose error from the actual entry or a truncated
        // traffic step. Limit correction by physical distance traveled.
        double blend=Math.Min(1,advance*1.5);
        var next=new BodyPose(target.P+(c.Pose.P-here.P)*(1-blend),
            (target.F+(c.Pose.F-here.F)*(1-blend)).Unit);
        if(!lane.Fits(c.Pose,next)){Trace?.Invoke(c,stop,s,scale,-1,"pit pavement");return new(c.S,0,c.Pose);}
        return new(c.S+advance,advance>=stop?0:speed,next);
    }
}

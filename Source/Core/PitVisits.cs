using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public enum PitTask { Requested, Preparing, Committed, Lane, Queued, Docked, Leaving, Merging }
public sealed class PitVisit {
    public PitTask Task;
    public int Requested,Arrival,Window,Until,Service,ServiceStart,Queue;
    public double ArrivalOffset,ArrivalSlope,StartS;
    public int Blocker=-1;
    public bool OnLimiter,MergeHold;
}
public sealed record PitStopTime(int Service,int Queue,int Transit,double? EstimatedLoss,double? LossToPreviousPass=null);
public sealed partial class PackRace {
    internal bool ModernPits=>Version>=SimulationVersion.PitLane2 && Course.Pit!=null;
    readonly PitRoute[] pitRoutes;
    internal PitRoute VisitRoute(RaceEntry car)=>pitRoutes[car.Model];
    internal int? FixedServiceTicks,ServiceSeed;
    internal int LastServiceTick {get;private set;}=-1;
    internal const int TypicalService=176, BayClearance=75;
    void PitEvent(RaceEntry c,string kind,int other=-1)=>Diagnostics?.PitEvent?.Invoke(Ticks,c.Id,kind,other);
    internal int DrawService(RaceEntry c){
        if(FixedServiceTicks is int fixedTicks)return Math.Clamp(fixedTicks,144,204);
        // Counter-based stream. The persisted sequence number is the count of
        // completed visits, and an in-flight draw is itself saved in Visit.
        uint x=unchecked((uint)(ServiceSeed??Seed) ^ ((uint)c.Id+1)*0x9e3779b9u ^ ((uint)c.PitStops+1)*0x85ebca6bu);
        x^=x>>16;x*=0x7feb352du;x^=x>>15;x*=0x846ca68bu;x^=x>>16;
        double u=(x+.5)/4294967296d;
        return (int)Math.Round(u<.6?144+Math.Sqrt(u*60*36):204-Math.Sqrt((1-u)*60*24));
    }
    bool RequestVisit(RaceEntry c,Compound? tyre){
        var route=VisitRoute(c);
        if(tyre==null){ReleaseBay(c);c.Visit=null;c.Pit=PitPhase.Track;PitEvent(c,"cancel");return true;}
        if(route.Fault!=null || ModularPits && Course.Pit.Bays.Count==0){PitEvent(c,route.Fault??"no bays");return false;}
        if(c.Visit==null){
            double length=Course.Track.Length;
            double origin=length*Math.Ceiling((c.S+Math.Max(1,.25*c.Speed)-route.Start)/length);
            if(Version>=SimulationVersion.PitMerge && origin+route.Start>=Laps*length){
                // The ordinary approach accepts a car up to two metres past
                // commitment. Use that same window on its last opportunity.
                double previous=origin-length;
                if(c.S>previous+route.Start+2 || previous+route.Start>=Laps*length)return false;
                origin=previous;
            }
            c.PitOrigin=origin;
            bool late=c.PitOrigin+Course.Pit.Entry-c.S>length;
            c.Visit=new(){Requested=Ticks};if(late)c.MissedPitEntries++;PitEvent(c,"request");
            if(late)PitEvent(c,"miss: late command");
        }
        c.TargetTyre=tyre.Value;c.Pit=PitPhase.Requested;return true;
    }
    void DeferVisit(RaceEntry c,string why){
        ReleaseBay(c);c.PitOrigin+=Course.Track.Length;c.MissedPitEntries++;
        c.Visit=new(){Requested=c.Visit.Requested};PitEvent(c,why);
    }
    double BoxStation(RaceEntry c)=>reserved.TryGetValue(c.Id,out var bay)?bay.Station:Course.Pit.Box;
    int ETA(RaceEntry c,double station){
        double s=c.S-c.PitOrigin;
        double approach=Math.Max(0,VisitRoute(c).Start-s);
        return Ticks+(int)Math.Ceiling(60*(approach/Math.Max(4,c.Speed)+Math.Max(0,station-s-approach)/PitRoute.Limit));
    }
    int NextWindow(RaceEntry c,string id,int eta){
        // Insert in the first sufficiently large gap; the bounded field holds
        // at most twenty windows, including the box currently in service.
        int start=eta;
        for(int pass=0;pass<Cars.Length;pass++){
            int next=start;
            foreach(var o in Cars)if(o!=c && !o.Inactive && o.Visit is {Until:>0} v && o.BayId==id &&
                start<v.Until && start+TypicalService+BayClearance>v.Window)next=Math.Max(next,v.Until);
            if(next==start)break;start=next;
        }
        return start;
    }
    bool Schedule(RaceEntry c){
        int best=int.MaxValue,arrival=0,window=0;ServiceBay chosen=null;
        var team=PitTeams?[c.Id];
        void Consider(ServiceBay bay){
            string owner=bay==null?null:BayOwners?.GetValueOrDefault(bay.Id);
            if(owner!=null && owner!=team)return;
            int eta=ETA(c,bay?.Station??Course.Pit.Box),start=NextWindow(c,bay?.Id,eta);
            // Compare delay added to the complete pass; a downstream box also has a shorter exit.
            int score=start-eta+(owner==null && team!=null?15:0);
            if(score>=best)return;best=score;chosen=bay;arrival=eta;window=start;
        }
        if(ModularPits){for(int i=Course.Pit.Bays.Count-1;i>=0;i--)Consider(Course.Pit.Bays[i]);}else Consider(null);
        if(best==int.MaxValue)return false;
        if(chosen!=null){reserved[c.Id]=chosen;c.BayId=chosen.Id;}
        var v=c.Visit;v.Arrival=arrival;v.Window=window;v.Until=window+TypicalService+BayClearance;
        PitEvent(c,"reserve");return true;
    }
    void RefreshWindows(){
        // Resolve committed cars in physical order before forecast arrivals.
        // Never move a physically occupied box behind an approaching car.
        var visits=Cars.Where(o=>!o.Inactive && o.Visit is {Until:>0})
            .OrderByDescending(o=>o.Pit>=PitPhase.Service).ThenByDescending(o=>o.Pit==PitPhase.Inbound)
            .ThenBy(o=>BoxStation(o)-(o.S-o.PitOrigin)).ThenBy(o=>o.Id).ToArray();
        foreach(var o in visits)o.Visit.Until=0;
        foreach(var o in visits){
            var v=o.Visit;int old=v.Window;
            v.Arrival=ETA(o,BoxStation(o));
            v.Window=o.Pit>=PitPhase.Service?Ticks:NextWindow(o,o.BayId,v.Arrival);
            v.Until=v.Window+BayClearance+(o.Pit==PitPhase.Outbound?0:o.Pit==PitPhase.Service?Math.Max(0,v.Service-o.ServiceTicks):TypicalService);
            if(Math.Abs(old-v.Window)>60)PitEvent(o,"reschedule");
        }
    }
    string EntryDelay(RaceEntry c){
        var route=VisitRoute(c);double s=c.S-c.PitOrigin;
        int waiting=0;
        foreach(var other in Cars){
            if(other==c || other.Inactive)continue;
            if(other.Visit!=null && other.Pit==PitPhase.Inbound && other.Speed<1)waiting++;
            double gap=Delta(other.S-c.S);
            if(Math.Abs(gap)>Course.Track.BodyLength+1.5 || other.Pit==PitPhase.Service)continue;
            var side=route.At(Math.Min(Course.Pit.Entry,s+9)).P-Course.Track.Geometry(s+9).P;
            if((other.Pose.P-c.Pose.P).Dot(c.Pose.F.Left)*side.Dot(c.Pose.F.Left)>.15)return "miss: side occupied";
        }
        int spaces=(int)Math.Max(1,(BoxStation(c)-route.Line-PitLane.Maneuver)/(Course.Track.BodyLength+1));
        return waiting>=spaces || c.Visit.Window-c.Visit.Arrival>=spaces*(TypicalService+BayClearance)?"miss: queue capacity":null;
    }
    void UpdateVisit(RaceEntry c){
        var v=c.Visit;var route=VisitRoute(c);double s=c.S-c.PitOrigin;
        if(c.Pit==PitPhase.Requested){
            if(s<route.Start-Math.Max(16,c.Speed*1.8))return;
            if(v.Task==PitTask.Requested){
                if(!Schedule(c)){DeferVisit(c,"no eligible bay");return;}
                v.Task=PitTask.Preparing;
            }
            if(s<route.Start)return;
            string delay=c.Reversing || c.Realigning || s>route.Start+2?"miss: late approach":EntryDelay(c);
            if(delay!=null){DeferVisit(c,delay);return;}
            var at=route.At(s);v.StartS=s;v.ArrivalOffset=(c.Pose.P-at.P).Dot(at.F.Left);
            v.ArrivalSlope=Math.Clamp(c.Pose.F.Dot(at.F.Left)/Math.Max(.25,c.Pose.F.Dot(at.F)),-.7,.7);
            // The arriving car can be on either side of its nominal rail.
            // Check its own continuous join before leaving ordinary traffic.
            var prev=c.Pose;
            for(double sample=s+.5;sample<=Course.Pit.Entry;sample+=.5){
                var p=VisitPath(c,sample,reserved.GetValueOrDefault(c.Id));
                if(!Course.Pit.Fits(prev,p)){DeferVisit(c,"miss: lateral path outside pavement");return;}
                prev=p;
            }
            c.Corner=null;c.Join=null;c.YieldingTraffic=false;c.Pit=PitPhase.Inbound;c.PitEntered=Ticks;
            v.Task=PitTask.Committed;PitEvent(c,"commit");return;
        }
        if(c.Pit==PitPhase.Service){
            if(Ticks-v.ServiceStart<v.Service){c.ServiceTicks=Ticks-v.ServiceStart;return;}
            LastServiceTick=Ticks;c.ServiceTicks=v.Service;c.Tyre=new(){Compound=c.TargetTyre};c.Stints?.Add(c.TargetTyre);
            c.Pit=PitPhase.Outbound;v.Task=PitTask.Leaving;PitEvent(c,"service complete");return;
        }
        if(c.Pit==PitPhase.Inbound && Math.Abs(BoxStation(c)-s)<.025 && c.Speed<.16){
            var dock=route.At(BoxStation(c),reserved.GetValueOrDefault(c.Id));
            if((dock.P-c.Pose.P).Norm<.16 && c.Pose.F.Dot(dock.F)>.98){
                v.Service=DrawService(c);v.ServiceStart=Ticks;v.Task=PitTask.Docked;
                c.ServiceTicks=0;c.Pit=PitPhase.Service;PitEvent(c,"service start");return;
            }
        }
        if(c.Pit==PitPhase.Outbound && v.Until>0 && s>=BoxStation(c)+PitLane.Maneuver){
            ReleaseBay(c);v.Until=0;PitEvent(c,"bay clear");
        }
        if(c.Pit==PitPhase.Outbound && s>=route.End-.005){
            if(Version>=SimulationVersion.PitMerge){
                var road=roads[c.Model];
                c.Join=road.Join(c.S,c.Pose,c.Speed,route.ExitSide);
                road.PrepareJoin(c.Join);
                c.FollowingReference=c.Join.Side==0;c.DefendedAgainst=-1;
                c.NextCornerCheck=Ticks+15;
            }
            RecordStop(c);
            ReleaseBay(c);c.Pit=PitPhase.Track;
            c.Visit=null;c.From=c.To=0;c.Begin=c.End=c.S;c.Cooldown=60;c.Recovering=false;c.TrailCount=0;
            PitEvent(c,"merged");
        }
    }
    void RecordStop(RaceEntry c,bool completeTransit=true){
        var v=c.Visit;
        c.PitExited=Ticks;c.PitStops++;
        (c.PitHistory??=new()).Add(new(v.Service,v.Queue,Ticks-c.PitEntered,
            completeTransit?(Ticks-c.PitEntered)/60d-MainPassTime(c.Model):null,completeTransit && c.LastMainPass>0?(Ticks-c.PitEntered-c.LastMainPass)/60d:null));
    }
    internal void EndVisit(RaceEntry c){
        // A finish plane can precede the box, cross the stall or follow service.
        // Only a tyre set actually fitted counts as a stop.
        if(c.Pit==PitPhase.Outbound && c.Visit!=null)RecordStop(c,false);
        ReleaseBay(c);c.Visit=null;c.Pit=PitPhase.Track;
    }
    void TimeMainPass(RaceEntry c,double next){
        if(c.Pit>=PitPhase.Inbound || c.Disturbed){c.MainPassStart=0;return;}
        var route=pitRoutes[c.Model];double length=Course.Track.Length;
        double lap=length*Math.Floor((c.S-route.Start)/length);
        double start=lap+route.Start,end=lap+route.End;
        if(start<=c.S)start+=length;
        if(end<=c.S)end+=length;
        if(start<=next)c.MainPassStart=Ticks+(start-c.S)/(next-c.S);
        if(end<=next && c.MainPassStart>0){
            c.LastMainPass=Ticks+(end-c.S)/(next-c.S)-c.MainPassStart;c.MainPassStart=0;
        }
    }
    double MainPassTime(int model){
        var route=pitRoutes[model];double time=0;
        for(int i=0;i<32;i++){
            double a=route.Start+(route.End-route.Start)*i/32,b=a+(route.End-route.Start)/32;
            time+=references[model].Final.DistanceBetween(a,b)/Math.Max(1,references[model].Speed((a+b)*.5));
        }
        return time;
    }
    BodyPose VisitPath(RaceEntry c,double s,ServiceBay bay){
        var route=VisitRoute(c);var p=route.At(s,bay);var v=c.Visit;
        double reach=Math.Min(20,Course.Pit.Entry-route.Start),t=Math.Clamp((s-v.StartS)/reach,0,1),u=1-t;
        if(u==0)return p;
        double shift=u*u*((1+2*t)*v.ArrivalOffset+t*reach*v.ArrivalSlope);
        double slope=-6*t*u*v.ArrivalOffset/reach+u*(1-3*t)*v.ArrivalSlope;
        return new(p.P+p.F.Left*shift,(p.F+p.F.Left*slope).Unit);
    }
    bool MergeConflict(RaceEntry other,PitRoute route){
        // The time-to-mouth check in VisitMotion has already selected a possible
        // overlap. Compare both committed paths across the shared pavement.
        if(other.Join==null || other.Disturbed)return true;
        var road=roads[other.Model];
        double error=(other.Pose.P-road.At(other.S,other.Join).Pose.P).Norm;
        double start=route.Release;
        double otherStart=other.S+Delta(start-other.S);
        var a=route.At(start);var b=road.At(otherStart,other.Join).Pose;
        for(double s=start;s<route.End;){
            s=Math.Min(route.End,s+2);
            var next=route.At(s);var traffic=road.At(otherStart+s-start,other.Join).Pose;
            if(BodyContact.Swept(a,next,b,traffic,Course.Track.BodyWidth+.35+2*error,Course.Track.BodyLength+.5))return true;
            a=next;b=traffic;
        }
        return false;
    }
    Motion VisitMotion(RaceEntry c){
        var v=c.Visit;var route=VisitRoute(c);
        if(c.Pit==PitPhase.Service)return new(c.S,0,c.Pose);
        double s=c.S-c.PitOrigin;var bay=reserved.GetValueOrDefault(c.Id);
        var here=VisitPath(c,s,bay);var near=VisitPath(c,s+.12,bay);
        double scale=Math.Max(.45,(near.P-here.P).Norm/.12);
        double k=Math.Atan2(here.F.Cross(near.F),here.F.Dot(near.F))/(.12*scale);
        double cap=route.Target(s)*Math.Min(1,c.ReferenceSpeedFactor);
        double brake=.66*Math.Min(c.Handling.BrakeForce/c.Handling.Mass,c.Handling.Grip(c.Speed,1));
        cap=Math.Min(cap,Math.Sqrt(.8*c.Handling.Grip(c.Speed,1)/Math.Max(.001,Math.Abs(k))));
        bool limiter=s>=route.Line && s<route.Release && Course.Pit.PitSurface.Contains(c.Pose.P.Cell);
        if(limiter!=v.OnLimiter){v.OnLimiter=limiter;PitEvent(c,limiter?"limit begins":"limit ends");}
        if(limiter && v.Task==PitTask.Committed)v.Task=PitTask.Lane;
        double stop=c.Pit==PitPhase.Inbound?Math.Max(0,BoxStation(c)-s):double.PositiveInfinity;
        int blocker=-1;v.MergeHold=false;
        foreach(var o in Cars){
            if(o==c || o.Inactive)continue;
            double d=Delta(o.S-c.S);
            if(c.Pit==PitPhase.Outbound && s<route.Release && s>=route.Release-8 && o.Pit<PitPhase.Inbound){
                double toMerge=Course.Pit.Exit-s, rear=toMerge-d;
                if(rear>=-3 && rear<Math.Max(4,o.Speed*(toMerge/Math.Max(5,c.Speed)+.6)) && (o.Speed>1 || rear<4) &&
                    (Version<SimulationVersion.PitMerge || MergeConflict(o,route))){
                    double hold=Math.Max(0,route.Release-s-.25);
                    if(hold<stop){stop=hold;blocker=o.Id;v.MergeHold=true;}
                }
            }
            if(Math.Abs(d)>Math.Max(18,c.Speed*1.8))continue;
            // A car leaving its stall waits while still fully parked. Once
            // moving out, following through traffic yields to its swept merge.
            if(c.Pit==PitPhase.Outbound && bay!=null && s<=bay.Station+.03 &&
                o.Pit>=PitPhase.Inbound && o.Pit!=PitPhase.Service && d<5 && d> -Math.Max(8,1.4*o.Speed) &&
                Math.Abs((o.Pose.P-Course.Pit.Frame(s+d).P).Dot(bay.Parked.F.Left))<1.25 &&
                (o.Speed>.4 || d> -4)){
                stop=0;blocker=o.Id;
            }
            if(o.Pit==PitPhase.Outbound && reserved.TryGetValue(o.Id,out var departing) &&
                o.S-o.PitOrigin>departing.Station+.03 && d>0 && d<12){
                double gap=Math.Max(0,d-Course.Track.BodyLength-.45);
                double mergeLimit=Math.Sqrt(Math.Max(0,o.Speed*o.Speed+2*brake*gap));
                cap=Math.Min(cap,Math.Min(mergeLimit,o.Speed+gap));
                if(gap<.2)blocker=o.Id;
            }
            bool physicallyOccupied=bay!=null && BodyContact.Swept(o.Pose,o.Pose,bay.Parked,bay.Parked,Course.Track.BodyWidth,Course.Track.BodyLength);
            if(c.Pit==PitPhase.Inbound && (physicallyOccupied || o.BayId==c.BayId && o.Visit?.Until>0 && o.Pit>=PitPhase.Service)){
                double hold=Math.Max(0,BoxStation(c)-PitLane.Maneuver-1-s);
                if(hold<stop){stop=hold;blocker=o.Id;}
            }
            if(d<=0)continue;
            var ahead=VisitPath(c,s+d,bay);
            if(Math.Abs((o.Pose.P-ahead.P).Dot(ahead.F.Left))>Course.Track.BodyWidth+.25)continue;
            // Reserve a small braking margin through the stall weave. Drivers on
            // offset paths can close faster than their topology gap suggests.
            double clearance=Course.Track.BodyLength+.65;
            double gapToHull=Math.Max(0,d*scale-clearance);
            double bound=Math.Min(o.Speed+gapToHull,FollowingLimit(d*scale,c.Speed,Math.Max(0,o.Speed),o.ObservedAcceleration,brake,clearance,.30));
            if(bound<cap){cap=Math.Max(0,bound);blocker=o.Id;}
        }
        if(blocker!=v.Blocker){v.Blocker=blocker;PitEvent(c,blocker<0?"path clear":"waiting",blocker);}
        if(blocker>=0 && c.Speed<.3){v.Queue++;if(c.Pit==PitPhase.Inbound)v.Task=PitTask.Queued;}
        else if(v.Task==PitTask.Queued)v.Task=PitTask.Lane;
        if(s>=route.Release && c.Pit==PitPhase.Outbound)v.Task=PitTask.Merging;
        cap=Math.Min(cap,Math.Sqrt(2*brake*stop*scale));
        double yellow=YellowDistance(c);
        if(double.IsFinite(yellow))cap=Math.Min(cap,Math.Sqrt(49+2*brake*yellow));
        const double dt=TimeTrial.StepSeconds;
        double aheadCap=route.Target(s+.5)*Math.Min(1,c.ReferenceSpeedFactor);
        double feed=Math.Min(0,(aheadCap-route.Target(s)*Math.Min(1,c.ReferenceSpeedFactor))*c.Speed/(.5*scale));
        double wheel=c.Handling.RequestedWheel(c.Speed,cap,Math.Max(-brake,feed));
        double accel=c.Handling.Forces(c.Speed,k,wheel/c.Handling.EngineForce(c.Speed),-wheel/c.Handling.BrakeForce).Longitudinal;
        double speed=Math.Max(0,c.Speed+accel*dt);
        double advance=Math.Min(stop,(speed+c.Speed)*.5*dt/scale);
        if(advance<=1e-10)return new(c.S,0,c.Pose);
        var target=VisitPath(c,s+advance,bay);
        // Preserve residual from a traffic-truncated step and decay it per metre.
        double decay=Math.Max(0,1-advance);
        var next=new BodyPose(target.P+(c.Pose.P-here.P)*decay,(target.F+(c.Pose.F-here.F)*decay).Unit);
        if(!Course.Pit.Fits(c.Pose,next)){roadStopped[c.Id]=true;return new(c.S,0,c.Pose);}
        return new(c.S+advance,advance>=stop?0:speed,next,new(Math.Max(0,wheel/c.Handling.EngineForce(c.Speed)),Math.Max(0,-wheel/c.Handling.BrakeForce),k));
    }
}

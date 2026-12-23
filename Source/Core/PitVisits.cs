using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

public enum PitTask { Requested, Preparing, Committed, Lane, Queued, Docked, Leaving, Merging }
public sealed class PitVisit {
    public PitTask Task;
    public int Requested,Arrival,Window,Until,Service,ServiceStart,Queue;
    public double ArrivalOffset,ArrivalSlope,StartS;
    public int Blocker=-1;
    public bool OnLimiter,MergeHold;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool WaitingInBay;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool Deferred;
#if S8_LAB
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public StintPace? LabOnFresh;
#endif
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
#if RRLAB_SEASONS
        if(SeasonService=="median")return DrawTime(.5,ServiceOffset(Models[c.Model].Crew));
#endif
        uint x=unchecked((uint)(ServiceSeed??Seed) ^
#if RRLAB_SEASONS
            (SeasonService=="paired" ? (uint)c.Driver.Profile.Id+1 : (uint)c.Id+1)
#else
            ((uint)c.Id+1)
#endif
            *0x9e3779b9u ^ ((uint)c.PitStops+1)*0x85ebca6bu);
        x^=x>>16;x*=0x7feb352du;x^=x>>15;x*=0x846ca68bu;x^=x>>16;
        double u=(x+.5)/4294967296d;
        return DrawTime(u,ServiceOffset(Models[c.Model].Crew));
    }
    internal static int ServiceTime(double u,int crew)=>DrawTime(u,Engineering.ServiceShift(crew));
    static int DrawTime(double u,int offset){
        double draw=u<.6?144+Math.Sqrt(u*60*36):204-Math.Sqrt((1-u)*60*24);
        // Taper at the endpoints so the old support and save validation remain valid.
        return (int)Math.Round(draw+offset*Math.Min(1,Math.Min(draw-144,204-draw)/8));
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
            c.Visit=new(){Requested=Ticks,Deferred=late && Version>=SimulationVersion.GrandPrix};if(late)c.MissedPitEntries++;PitEvent(c,"request");
            if(late)PitEvent(c,"miss: late command");
        }
        c.TargetTyre=tyre.Value;c.Pit=PitPhase.Requested;return true;
    }
    void DeferVisit(RaceEntry c,string why){
        ReleaseBay(c);c.PitOrigin+=Course.Track.Length;c.MissedPitEntries++;
        // A deferred call bypasses regular pace review until the next visit.
        // Never leave the driver pushing for a whole extra lap on a worn set.
        if(Revised && !c.HoldPace && c.Tyre?.Used>=800000000)c.PaceMode=StintPace.Conserve;
        c.Visit=new(){Requested=c.Visit.Requested,Deferred=Version>=SimulationVersion.GrandPrix};PitEvent(c,why);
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
            if(Version>=SimulationVersion.Endurance && bay!=null){
                // A nominal vacancy can still leave the incoming path
                // blocked by a car waiting to leave its box.
                foreach(var o in Cars){
                    if(o==c || o.Inactive || o.Visit is not {Until:>0} prior ||
                        !reserved.TryGetValue(o.Id,out var berth))continue;
                    if(berth==bay)score+=Math.Clamp(prior.Until+120-eta,0,120);
                    else if(Math.Abs(berth.Station-bay.Station)<2*PitLane.Maneuver)
                        score+=Math.Clamp(48-Math.Abs(start-prior.Window)/4,0,48);
                }
            }
#if S8_LAB
            if(BayTest!=null && bay!=null)score=BayTest.Score(c,bay,eta,start,score);
#endif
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
    // Open a gap before the decision line. A second car entering just
    // ahead or a car already passing on the pit side can cover the slot
    // even when the current main-road rails are disjoint. Leave the
    // final occupancy check and a possible deferral to EntryDelay.
    double EntrySlot(RaceEntry car,PitRoute route,RoadFrame frame,double distance,double entry){
        if(car.Join==null || car.Speed<3.5 || distance>Math.Max(10,1.4*car.Speed))return entry;
        double clear=Course.Track.BodyLength+1.8;
        double approach=Math.Clamp(distance*frame.Scale/car.Speed,.32,1.35);
        foreach(var other in Cars){
            if(other==car || other.Inactive || other.Pit>=PitPhase.Service)continue;
            double gap=Delta(other.S-car.S);
            if(Version>=SimulationVersion.GrandPrix && other.Pit==PitPhase.Inbound && other.Visit!=null &&
               gap>0 && gap<clear+1.55*car.Speed && other.S-other.PitOrigin<=route.Line+clear){
                // Although the two rails are still separate, both cars are
                // joining the same lane. Budget braking distance now, while
                // there is still room before the commitment point.
                double brake=.60*Math.Min(car.Handling.BrakeForce/car.Handling.Mass,car.Handling.Grip(0,1));
                double cap=FollowingLimit(gap*Math.Min(1,frame.Scale),car.Speed,other.Speed,other.ObservedAcceleration,
                    brake,Course.Track.BodyLength+.65,.30);
                entry=Math.Min(entry,Math.Max(3.8,cap));
            }
            if(other.Speed<2 || gap>clear+3 || gap< -clear)continue;
            if(gap<0 && (other.Speed-car.Speed)*approach < .5-.65*gap)continue;
            double across=(other.Pose.P-car.Pose.P).Dot(car.Pose.F.Left);
            if(Math.Abs(across)<.65 && other.Pit==PitPhase.Track)continue;
            var gate=route.At(route.Start+9).P;
            var path=roads[car.Model].At(car.S+distance+9,car.Join).Pose;
            double side=(gate-Course.Track.Geometry(route.Start+9).P).Dot(path.F.Left);
            double turn=(gate-path.P).Dot(path.F.Left);
            if(other.Pit==PitPhase.Track && Math.Max(across*side,across*turn)<=.15)continue;
            double speed=other.Speed+.20*Math.Min(0,other.ObservedAcceleration);
            // Use the same extra margin as EntryDelay for an adjacent car
            // braking into the intended rail. Ease off while the gap forms.
            if(Revised && gap>=0 && other.Pit==PitPhase.Track && other.ObservedAcceleration<0)
                speed+=Math.Max(-1,Math.Min(.45,approach*.5)*other.ObservedAcceleration);
            // Use the difference between the actual vehicle progress
            // and the other lane's progress through the same curve.
            double scale=other.Join==null?1:roads[other.Model].At(other.S,other.Join).Scale;
            double aim=(speed/Math.Max(.65,scale)+(gap-clear)/approach)*frame.Scale;
            // After an aborted entry, tuck behind an overlapping car that
            // is already ahead. Do not slow in front of a car at our rear wheel.
            double ease=Revised && ModularPits && Course.Pit.Bays.Count==1 && car.Visit.Deferred && gap>=0 && approach>.55?2.5:1.5;
#if S8_LAB
            if(TrialMutualLift(car,other,gap,Math.Max(3.8,Math.Max(aim,car.Speed-ease)),entry))continue;
#endif
            entry=Math.Min(entry,Math.Max(3.8,Math.Max(aim,car.Speed-ease)));
        }
        return entry;
    }

    // Once a visitor starts preparing to cross our rail, account for
    // its approach speed before the racing join is replaced by the pit path.
    bool CrossingEntry(RaceEntry main,RaceEntry visitor,double gap){
        if(main.Join==null)return false;
        var route=VisitRoute(visitor);
        double distance=visitor.PitOrigin+route.Start-visitor.S;
        if(distance<0 || distance>Math.Max(8,visitor.Speed*1.25) ||
           (main.Speed-visitor.Speed)*distance>visitor.Speed*(gap+Course.Track.BodyLength+1))return false;
        var road=roads[main.Model];var rail=road.At(main.S+gap,main.Join).Pose;
        double side=(visitor.Pose.P-rail.P).Dot(rail.F.Left);
        if(Math.Abs(side)<Course.Track.BodyWidth)return false;
        double d=Math.Min(9,Course.Pit.Entry-route.Start);
        var next=road.At(main.S+gap+distance+d,main.Join).Pose;
        double after=(route.At(route.Start+d).P-next.P).Dot(next.F.Left);
        return side*after<=0 || Math.Abs(after)<Course.Track.BodyWidth+.35;
    }

    // Keep room for a signalled entry only while the visitor is a full car
    // ahead. Compare both planned rails at commitment, not the present lane
    // separation in the preceding bend. EntryDelay remains authoritative.
    double PitApproachLimit(RaceEntry main,RaceEntry visitor,double gap,RoadFrame frame,double current){
        double length=Course.Track.BodyLength;
        if(gap<length || main.Join==null || visitor.Join==null)return current;
        var route=VisitRoute(visitor);
        double distance=visitor.PitOrigin+route.Start-visitor.S;
        double closing=main.Speed-visitor.Speed;
        if(distance<0 || current<=main.Speed-2.25)return current;
        // Outside the normal sight distance only consider a car about to
        // lose the entry clearance within the next half second.
        bool near=distance<=Math.Max(8,visitor.Speed*1.25);
        double clear=length+1.5;
        bool measure=WeekendPolicy>=4 && (near ||
            distance<=Math.Max(8,visitor.Speed*1.65) && gap-.5*closing<=clear);
        bool AtRisk(double travel,double space){
            if(closing*travel>visitor.Speed*(space+length+1))return false;
            double eta=travel/Math.Max(4,visitor.Speed);
            return space-Math.Max(0,closing)*eta<=length+2;
        }
        bool original=near && AtRisk(distance,gap);
        if(!original && !measure)return current;

        var front=roads[visitor.Model].At(visitor.S+distance,visitor.Join).Pose;
        var rail=roads[main.Model].At(main.S+gap+distance,main.Join).Pose;
        double across=(rail.P-front.P).Dot(front.F.Left);
        if(Math.Abs(across)<.45)return current;
        var gate=route.At(route.Start+9).P;
        var line=roads[visitor.Model].At(visitor.S+distance+9,visitor.Join).Pose;
        double side=(gate-Course.Track.Geometry(route.Start+9).P).Dot(front.F.Left);
        double turn=(gate-line.P).Dot(line.F.Left);
        if(Math.Max(across*side,across*turn)<=.15)return current;

        double brake=AvailableBrake(main,main.Speed,frame.Curvature,main.Air);
        double Bound(double space)=>Math.Max(main.Speed-2.25,FollowingLimit(space,main.Speed,
            visitor.Speed,visitor.ObservedAcceleration,brake,length,1.5));
        // Only the additional courtesy lift is capped. Never raise a lower
        // limit from another car, the track, or a collision constraint.
        if(original)current=Math.Min(current,Bound(gap));
        if(!measure || current<=main.Speed-2.25)return current;

        // Equal station increments can cover very different distances on
        // the two rails. Integrate to the entry and to the last clear point
        // behind it. Keep signed distance when that point was just passed.
        double Arc(RaceEntry car,double span){
            var road=roads[car.Model];
            double scale=0;
            for(int i=0;i<3;i++)scale+=road.At(car.S+span*(i+.5)/3,car.Join).Scale;
            return span*scale/3;
        }
        double travel=Arc(visitor,distance);
        double space=Arc(main,distance+gap-clear)-travel+clear;
        return AtRisk(travel,space)?Math.Min(current,Bound(space)):current;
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
            if(Version>=SimulationVersion.Endurance && c.Join!=null && other.Pit<PitPhase.Inbound){
                // The centreline can still be inside the racing line nine
                // metres into the transition. Check across the actual rail
                // the driver is leaving, including a car at the rear wheel.
                var race=roads[c.Model].At(c.S+9,c.Join).Pose;
                var turn=route.At(s+9).P-race.P;
                var offset=other.Pose.P-c.Pose.P;
                if(offset.Dot(c.Pose.F.Left)*turn.Dot(race.F.Left)>.15)return "miss: crossing occupied rail";
            }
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
#if S8_LAB
            if(delay=="miss: queue capacity" && BayTest?.Vacant==true && TryVacantBay(c))delay=null;
#endif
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
            LastServiceTick=Ticks;c.ServiceTicks=v.Service;c.Tyre=TyreSet.Fresh(Version,c.TargetTyre);c.Stints?.Add(c.TargetTyre);
#if S8_LAB
            if(v.LabOnFresh is StintPace pace && !c.HoldPace)c.PaceMode=pace;
#endif
            if(Version>=SimulationVersion.GrandPrix)c.Tyre.FittedLap=c.Laps;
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
    // After finding a shared strip, check whether both cars arrive together.
    // Only release behind a car already clearing that first shared strip.
    // Credit a short, braking main-line trajectory against the earliest
    // possible pit arrival with full drive force (no drag, chord distance).
    bool ClearsAhead(RaceEntry c,RaceEntry other,PitRoute route,double at,double main,TrafficJoin path){
        if(other.Speed<7 || other.Reversing || other.Realigning ||
            other.Speed<=c.Speed+1 || other.Disturbed)return false;
        // A faster car can have already passed the nose before its plan
        // changes. From here it is a leader, still subject to the forward
        // speed bound and all ordinary swept-body checks.
        V offset=other.Pose.P-c.Pose.P;
        double advance=offset.Dot(c.Pose.F);
        if(advance>Course.Track.BodyLength+.4 &&
            other.Speed*other.Pose.F.Dot(c.Pose.F)>c.Speed+2)return true;
        double reach=(route.At(at).P-c.Pose.P).Norm;
        double limit=c.Handling.DriveForce/c.Handling.Mass;
        double arrival=2*reach/(c.Speed+Math.Sqrt(c.Speed*c.Speed+2*limit*reach)+.0001);
        double dt=Math.Clamp(arrival-.10,0,1.10);
        var road=roads[other.Model];
        double target=main+Course.Track.BodyLength+.65;
        double speed=Math.Min(other.Speed,road.At(target,path).Limit*other.ReferenceSpeedFactor);
        double braking=Math.Max(6,-other.ObservedAcceleration);
        double credit=Math.Max(0,speed*dt-.5*braking*dt*dt);
        double need=target-other.S;
        if(need<=0)return true;
        if(need>=credit*1.5)return false;
        var a=road.At(other.S,path);var b=road.At(.5*(other.S+target),path);var z=road.At(target,path);
        double travel=need*Math.Max(a.Scale,Math.Max(b.Scale,z.Scale));
        return travel<credit;
    }
    // Don't start cutting across an exit that a moving visitor can no
    // longer stop short of. This only rejects a NEW conflict. A car
    // already on a crossing line keeps the normal main-road priority.
    bool BlocksPitRelease(RaceEntry car,TrafficJoin path){
        if(!ModernPits || car.Speed<4 || car.Join==null)return false;
        double distance=Delta(Course.Pit.Exit-car.S);
        if(distance< -3 || distance>Math.Max(8,car.Speed*2.5))return false;
        foreach(var visitor in Cars){
            if(visitor.Pit!=PitPhase.Outbound || visitor.Inactive || visitor.Speed<1)continue;
            var route=VisitRoute(visitor);
            double s=visitor.S-visitor.PitOrigin;
            double space=route.Release-s-.25;
            if(space>8 || space<-.25)continue;
            double brake=.66*Math.Min(visitor.Handling.BrakeForce/visitor.Handling.Mass,visitor.Handling.Grip(visitor.Speed,1));
            if(space>.5+visitor.Speed*visitor.Speed/(2*.74*brake))continue;
            if(distance/car.Speed>ExitTime(visitor,route,s,out _)+1.05)continue;
            if(MergeConflict(visitor,car,route,path) && !MergeConflict(visitor,car,route))return true;
        }
        return false;
    }
    bool MergeConflict(RaceEntry c,RaceEntry other,PitRoute route,TrafficJoin path=null){
        // The time-to-mouth check in VisitMotion has already selected a possible
        // overlap. Compare both committed paths across the shared pavement.
        if(other.Join==null || other.Disturbed)return true;
        path??=other.Join;
        var road=roads[other.Model];
        double error=(other.Pose.P-road.At(other.S,path).Pose.P).Norm;
        // Adjacent racing rails can be as close as 1.35 m where the lane ends.
        // Ask for the clearance used between cars running side by side, not more.
        double pad=WeekendPolicy>=7?.20:.35;
        double start=route.Release;
        double otherStart=other.S+Delta(start-other.S);
        var a=route.At(start);var b=road.At(otherStart,path).Pose;
        for(double s=start;s<route.End;){
            s=Math.Min(route.End,s+2);
            var next=route.At(s);var traffic=road.At(otherStart+s-start,path).Pose;
            if(BodyContact.Swept(a,next,b,traffic,Course.Track.BodyWidth+pad+2*error,Course.Track.BodyLength+.5)){
                double at=Math.Max(start,s-2);
                return Version<SimulationVersion.Endurance || !ClearsAhead(c,other,route,at,otherStart+at-start,path);
            }
            a=next;b=traffic;
        }
        return false;
    }
    // A car on the pit route has no racing Join. A fixed continuation
    // of its current offset can miss a lane crossing at either end. Entry
    // includes the actual slope and offset from the departing side rail.
    bool ConvergingPit(RaceEntry visitor,double station,RaceEntry main,TrafficJoin path,double at,double look){
        if(visitor.Visit==null || path==null)return false;
        bool inbound=visitor.Pit==PitPhase.Inbound;
        if(!inbound && visitor.Pit!=PitPhase.Outbound)return false;
        var route=VisitRoute(visitor);
        double s=station-visitor.PitOrigin;
        if(inbound?s<route.Start || s>Course.Pit.Entry:s<route.Release || s>route.End+.1)return false;
        var road=roads[main.Model];double first=0;
        for(int j=0;j<=3;j++){
            double d=j*look/3;
            var a=inbound?VisitPath(visitor,s+d,null):
                s+d<=route.End?route.At(s+d):roads[visitor.Model].Sample(s+d,route.ExitSide).Pose;
            var b=road.At(at+d,path).Pose;
            double offset=(a.P-b.P).Dot(b.F.Left);
            if(j==0)first=offset;
            if(first*offset<=0 || Math.Abs(offset)<Course.Track.BodyWidth+.35+
                Course.Track.BodyLength*.5*Math.Abs(a.F.Cross(b.F)))return true;
        }
        return false;
    }

    // The car directly in front of a stall may be stationary on the through
    // path. Its centre can miss the parking line while its tail still covers
    // the turn-in. Inspect only the final car length, on the actual bay path.
    bool BlockedTurnIn(RaceEntry c,double s,ServiceBay bay,RaceEntry other,double gap){
        if(c.Pit!=PitPhase.Inbound || bay==null ||
            other.Pit!=PitPhase.Inbound && (other.Pit!=PitPhase.Outbound || reserved.ContainsKey(other.Id)) ||
            other.Speed>2.5 && other.Visit?.Blocker is not >=0)return false;
        double length=Course.Track.BodyLength;
        double end=Math.Min(s+gap,BoxStation(c));
        if(end<s || s+gap<bay.Station-PitLane.Maneuver-length)return false;
        var from=VisitPath(c,Math.Max(s,end-length-1),bay);
        for(int i=2;i>=0;i--){
            var to=VisitPath(c,Math.Max(s,end-(length+1)*i/3),bay);
            if(BodyContact.Swept(from,to,other.Pose,other.Pose,Course.Track.BodyWidth+.12,length+.12))return true;
            from=to;
        }
        return false;
    }
    // A car turning into the next box may have left the through lane
    // while its tail still crosses our release path. Check the actual
    // turn, only for a stalled or slowing arrival in a different box.
    bool BlockedDeparture(RaceEntry c,double s,ServiceBay bay,RaceEntry other,double gap){
        if(Version<SimulationVersion.GrandPrix || gap<=0 || other.Pit!=PitPhase.Inbound ||
            other.BayId==c.BayId || other.Speed>2.5 && other.Visit?.Blocker is not >=0 ||
            BoxStation(other)<=bay.Station)return false;
        var from=c.Pose;
        for(int i=1;i<=4;i++){
            var to=VisitPath(c,s+gap*i/4,bay);
            if(BodyContact.Swept(from,to,other.Pose,other.Pose,Course.Track.BodyWidth+.12,Course.Track.BodyLength+.12))return true;
            from=to;
        }
        return false;
    }
    // Earliest sustained arrival under a conservative launch and limiter.
    // A slow car can accelerate. Dividing by its present speed and adding
    // the entire launch delay counts much of the same travel twice.
    double ExitTime(RaceEntry c,PitRoute path,double s,out bool dockLimited){
        double distance=Math.Max(0,Course.Pit.Exit-s);
        double top=Math.Min(PitRoute.Limit,Math.Min(path.Target(path.Release),path.Target(Course.Pit.Exit)))*
            Math.Min(1,c.ReferenceSpeedFactor);
        top=Math.Max(3,top);
        double speed=Math.Min(top,c.Speed);
        double accel=.75*Math.Min(c.Handling.Grip(0,1),c.Handling.EngineForce(4)/c.Handling.Mass);
        double dockTime=0;
        if(Version>=SimulationVersion.GrandPrix && reserved.TryGetValue(c.Id,out var bay)){
            // A berth can run right up to the release. If a car at dock
            // speed cannot brake to the hold line after clearing its bay,
            // it must decide while still on the slower lateral manoeuvre.
            double clear=bay.Station+PitLane.Maneuver;
            double dock=Math.Min(top,path.DockSpeed(bay)*Math.Min(1,c.ReferenceSpeedFactor));
            double brake=.66*Math.Min(c.Handling.BrakeForce/c.Handling.Mass,c.Handling.Grip(dock,1));
            if(clear>s && path.Release-clear-.25<dock*dock/(2*.74*brake)){
                double end=Math.Min(clear,Course.Pit.Exit);
                var mid=VisitPath(c,(s+end)*.5,bay).P;
                double arc=(mid-c.Pose.P).Norm+(VisitPath(c,end,bay).P-mid).Norm;
                double launch=Math.Min(arc,Math.Max(0,(dock*dock-speed*speed)/(2*accel)));
                double exit=Math.Min(dock,Math.Sqrt(speed*speed+2*accel*launch));
                dockTime=2*launch/Math.Max(.001,speed+exit)+(arc-launch)/dock;
                speed=exit;s=end;distance=Course.Pit.Exit-end;
            }
        }
        double length=distance*(path.Scale(s)+2*path.Scale(s+distance*.5)+path.Scale(Course.Pit.Exit))*.25;
        double run=Math.Min(length,(top*top-speed*speed)/(2*accel));
        dockLimited=dockTime>0;
        return dockTime+2*run/Math.Max(.001,speed+Math.Sqrt(speed*speed+2*accel*run))+(length-run)/top;
    }
    // Use one ownership test on both sides. A car still braking inside
    // its berth must not also request priority from through traffic.
    bool AtBerth(RaceEntry c,ServiceBay bay,double s)=>
        s<=bay.Station+.03 || Version>=SimulationVersion.Endurance && c.Visit.WaitingInBay && s<=bay.Station+.15;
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
        bool held=v.MergeHold;
        int blocker=-1;v.MergeHold=false;
        bool waitInBay=false;
        bool exiting=c.Pit==PitPhase.Outbound && s<route.Release && s>=route.Release-8;
        bool dockLimited=false;
        double merge=exiting && Version>=SimulationVersion.Endurance?ExitTime(c,route,s,out dockLimited):0;
        foreach(var o in Cars){
            if(o==c || o.Inactive)continue;
            double d=Delta(o.S-c.S);
            if(exiting && o.Pit<PitPhase.Inbound){
                double toMerge=Course.Pit.Exit-s, rear=toMerge-d;
                double eta=Version>=SimulationVersion.Endurance?merge:toMerge/Math.Max(5,c.Speed);
                // Before the braking point, also consider a legal late
                // change to the exit side. Once committed, keep checking
                // actual crossing paths and the ordinary forward clearance.
                const double buffer=1.2;
                double reserve=route.Release-s-.25-buffer;
                bool uncertain=Version>=SimulationVersion.Endurance && o.Speed>5 &&
                    (held || reserve>=c.Speed*c.Speed/(2*.74*brake)) &&
                    Math.Abs(rear/o.Speed-eta)<.48;
                double horizon=eta+.6;
                if(Version>=SimulationVersion.Endurance)horizon+=.16;
                double approach=o.Speed*horizon;
                if(Version>=SimulationVersion.Endurance){
                    // A car accelerating up the straight can enter the
                    // original constant-speed horizon after our last
                    // braking point. Use observed acceleration, one second.
                    double duration=Math.Min(1,horizon);
                    // With no straight braking zone past the stall, include
                    // the full measured rise (the observer saturates at 10).
                    approach+=Math.Clamp(o.ObservedAcceleration,0,dockLimited?10:7)*duration*(horizon-.5*duration);
                    // A brief lift isn't a clear merge. When renewing the
                    // current hold, allow that same car to get back on power
                    // after the bend rather than repeatedly releasing the
                    // limiter car into its own last braking metre.
                    if(held && v.Blocker==o.Id && o.Speed>5){
                        double drive=Math.Clamp(o.Handling.EngineForce(o.Speed)/o.Handling.Mass-
                            o.Handling.DragDeceleration(o.Speed),0,8);
                        approach=Math.Max(approach,(horizon+.18)*o.Speed+drive*duration*(horizon-.5*duration));
                    }
                    // Re-evaluate the same conflict *before* running out of
                    // braking distance. An accelerating challenger can still
                    // close the last few metres while we leave a slow stall.
                    double room=route.Release-s-.25-c.Speed*c.Speed/(2*.74*brake);
                    // On a curved release the physical lane may be longer
                    // than the change in main-track station. Credit the
                    // chord to the hold point, a lower bound on usable road.
                    // Never extend the horizon after the braking point.
                    if(Version>=SimulationVersion.GrandPrix && room<=.25 && scale>1 &&
                        s<route.Release-.25 && o.Speed>5){
                        var line=VisitPath(c,route.Release-.25,bay);
                        room=Math.Max(room,(line.P-c.Pose.P).Norm-c.Speed*c.Speed/(2*.74*brake));
                    }
                    if(room>.25 && o.Speed>5)
                        approach+=.18*o.Speed*Math.Clamp((o.ObservedAcceleration+1)/5,0,1)*Math.Min(1,c.Speed/4);
                }
#if S8_LAB
                if(LabMerge!=null && rear>=-3 && rear<Math.Max(8,approach+8))
                    LabMerge(c,o,eta,rear,approach,uncertain,MergeConflict(c,o,route));
#endif
                if(rear>=-3 && rear<Math.Max(4,approach) && (o.Speed>1 || rear<4) &&
                    (Version<SimulationVersion.PitMerge || uncertain || MergeConflict(c,o,route))){
                    double hold=Math.Max(0,route.Release-s-.25);
                    if(Version>=SimulationVersion.Endurance){
                        // Aim slightly short of the last safe wait point.
                        // On a renewed hold during launch, spend only the
                        // braking distance still available inside that buffer.
                        double space=c.Speed*c.Speed/(2*.74*brake);
                        hold=Math.Min(hold,Math.Max(hold-buffer,space));
                    }
                    if(hold<stop){stop=hold;blocker=o.Id;v.MergeHold=true;}
                }
            }
            if(Math.Abs(d)>Math.Max(18,c.Speed*1.8))continue;
            // A car leaving its stall waits while still fully parked. Once
            // moving out, following through traffic yields to its swept merge.
            if(c.Pit==PitPhase.Outbound && bay!=null && AtBerth(c,bay,s) &&
#if S8_LAB
                !StopsShort(o,bay) &&
#endif
                o.Pit>=PitPhase.Inbound && o.Pit!=PitPhase.Service && d<5 && d> -Math.Max(8,1.4*o.Speed) &&
                (Math.Abs((o.Pose.P-Course.Pit.Frame(s+d).P).Dot(bay.Parked.F.Left))<1.25 ||
                 BlockedDeparture(c,s,bay,o,d) ||
                 Version>=SimulationVersion.Endurance && o.Pit==PitPhase.Outbound && o.Speed>.4 &&
                 reserved.TryGetValue(o.Id,out var leaving) && !AtBerth(o,leaving,o.S-o.PitOrigin)) &&
                (o.Speed>.4 || d> -4)){
                // An adjacent release can become visible a few steps after
                // launch. Brake within the stall instead of deleting speed.
                double room=Math.Max(0,bay.Station+.15-s);
                stop=Version>=SimulationVersion.Endurance?Math.Min(stop,Math.Min(room,c.Speed*c.Speed/(2*.74*brake))):0;
                waitInBay=Version>=SimulationVersion.Endurance;
                blocker=o.Id;
            }
            if(o.Pit==PitPhase.Outbound && reserved.TryGetValue(o.Id,out var departing) &&
                !AtBerth(o,departing,o.S-o.PitOrigin) && d>0 && d<12){
                double gap=Math.Max(0,d-Course.Track.BodyLength-.45);
                double mergeLimit=Math.Sqrt(Math.Max(0,o.Speed*o.Speed+2*brake*gap));
#if S8_LAB
                if(BayTest!=null && Math.Min(mergeLimit,o.Speed+gap)<cap)BayTest.DepartureLimit(c,o);
#endif
                cap=Math.Min(cap,Math.Min(mergeLimit,o.Speed+gap));
                if(gap<.2)blocker=o.Id;
            }
            bool physicallyOccupied=bay!=null && BodyContact.Swept(o.Pose,o.Pose,bay.Parked,bay.Parked,Course.Track.BodyWidth,Course.Track.BodyLength);
            if(c.Pit==PitPhase.Inbound && (physicallyOccupied || o.BayId==c.BayId && o.Visit?.Until>0 &&
                (o.Pit>=PitPhase.Service || Version>=SimulationVersion.Endurance && o.Pit==PitPhase.Inbound && d>0))){
                double hold=Math.Max(0,BoxStation(c)-PitLane.Maneuver-1-s);
                if(hold<stop){stop=hold;blocker=o.Id;}
            }
            if(d<=0)continue;
            var ahead=VisitPath(c,s+d,bay);
            double width=Course.Track.BodyWidth+.25;
            // An inbound car can queue halfway through a turn into its bay.
            // Its outside rear corner can still occupy the through lane.
            if(Version>=SimulationVersion.GrandPrix && c.Pit==PitPhase.Outbound &&
                o.Pit==PitPhase.Inbound && o.Visit?.Blocker>=0 && o.Visit.Blocker!=c.Id)
                width+=.5*Course.Track.BodyLength*Math.Abs(ahead.F.Cross(o.Pose.F));
            // Cars leaving different racing lines can still be a lane apart
            // when both commit to the single entry lane. Keep their order
            // while the lateral offsets unwind, before the limiter line.
            bool sameEntry=Version>=SimulationVersion.GrandPrix && c.Pit==PitPhase.Inbound &&
                s<route.Line && o.Pit==PitPhase.Inbound && o.S-o.PitOrigin<=route.Line+Course.Track.BodyLength;
            if(!sameEntry && Math.Abs((o.Pose.P-ahead.P).Dot(ahead.F.Left))>width){
                if(Version<SimulationVersion.Endurance)continue;
                if(o.Pit==PitPhase.Track && ConvergingPit(c,c.S+d,o,o.Join,o.S,Math.Clamp(c.Speed*.80,6,14))){
                    double mergeSpeed=Math.Max(2,o.Speed+.20*Math.Min(0,o.ObservedAcceleration)+
                        Math.Clamp(2*(d-Course.Track.BodyLength-.45),-7,4));
                    if(mergeSpeed<cap){cap=mergeSpeed;blocker=o.Id;}
                }else if(!BlockedTurnIn(c,s,bay,o,d))continue;
            }
            // Reserve a small braking margin through the stall weave. Drivers on
            // offset paths can close faster than their topology gap suggests.
            double clearance=Course.Track.BodyLength+.65;
            double gapToHull=Math.Max(0,d*scale-clearance);
            double bound=Math.Min(o.Speed+gapToHull,FollowingLimit(d*scale,c.Speed,Math.Max(0,o.Speed),o.ObservedAcceleration,brake,clearance,.30));
            if(bound<cap){cap=Math.Max(0,bound);blocker=o.Id;}
        }
        v.WaitingInBay=waitInBay;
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
        // Compare wheel demands. The lowest instantaneous
        // cap may be a slow leader while a fixed stop still requires harder
        // braking. Feed the spatial gradient through the actual path scale.
        double wheel=c.Handling.RequestedWheel(c.Speed,cap,Math.Max(-brake,feed));
        if(Version>=SimulationVersion.Endurance){
            void Approach(double target,double decel){
                double gradient=-decel*c.Speed/(Math.Max(.1,target)*scale);
                double demand=c.Handling.RequestedWheel(c.Speed,target,Math.Max(-brake,gradient));
                if(demand<wheel){wheel=demand;cap=target;}
            }
            if(bay!=null){
                double distance=bay.Station-s-PitLane.Maneuver;
                if(c.Pit==PitPhase.Inbound || distance>=-2*PitLane.Maneuver){
                    double dock=route.DockSpeed(bay)*Math.Min(1,c.ReferenceSpeedFactor);
                    Approach(Math.Sqrt(dock*dock+2*brake*Math.Max(0,distance)),distance>0?brake:0);
                }
            }
            if(double.IsFinite(stop))Approach(Math.Sqrt(2*.74*brake*stop),.74*brake);
        }
#if S8_LAB
        SimulationDiagnostics.SampleDrive(Diagnostics?.Drive,Ticks,c.Id,c.S,c.Speed,cap,
            blocker>=0?SpeedLimitSource.Traffic:SpeedLimitSource.PitEntry,
            Math.Clamp(wheel/c.Handling.EngineForce(c.Speed),0,1),Math.Clamp(-wheel/c.Handling.BrakeForce,0,1),
            c.Handling,1,k,k,rival:blocker);
#endif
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

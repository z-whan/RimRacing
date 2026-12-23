using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

public readonly record struct RecoveryPoint(double S,double X,double Z,double Fx,double Fz);

public sealed class RaceEntry
{
    public int Id, Model, NextGate, Cooldown, Launch, Changes, Defenses, Contacts, Recoveries, Wait;
    public double S, Speed, From, To, Begin, End, Finish=-1, ContactAt, LastChange=-100;
    public bool SessionStopped;
    [JsonIgnore] public bool Inactive=>SessionStopped || Finish>=0;
    public TyreSet Tyre;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public StintPace PaceMode;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool HoldPace;
    public List<Compound> Stints;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public PitVisit Visit;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public List<PitStopTime> PitHistory;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double MainPassStart,LastMainPass;
    public PitPhase Pit;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string BayId;
    public Compound TargetTyre;
    public double PitOrigin,PitEntryOffset;
    public bool MergeCommitted;
    public int MissedPitEntries;
    public int ServiceTicks,PitStops,PitEntered,PitExited;
    internal CarSpec Handling,BaseChassis;
    [JsonIgnore] public FollowingAir Air;
    internal int WakeSource=-1;
    internal int GripBand;
    internal double ReferenceSpeedFactor=1;
    public DriverState Driver;
    public double[] GateTimes;
    public CornerPath Corner;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public TrafficJoin Join;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public int TrafficTrigger;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool RecheckTraffic;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool YieldingTraffic;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int BlueFor;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int BlueHoldUntil;
    [JsonIgnore] internal bool BlueLift;
    // Policy 9. Nobody in front within the distance this car needs to stop.
    [JsonIgnore] internal bool RoadClear;
    public int NextCornerCheck;
    public double LastCorner=-1e8,ObservedAcceleration;
    // Previous 60 Hz sample in m/s². Unlike the smoothed pace observation
    // this carries the onset and magnitude of a sudden stop across a save.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double HardBraking;
    public bool Recovering,FollowingReference;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool LeavingTrajectory;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public double[] TransitionLimits;
    internal TrafficReference Reference;
    public double ReferenceLane(double s)=>Reference?.Lane(s)??To;
    public bool Reversing,Realigning;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int TrafficLeader;
    public int IncidentTicks,MarshalClean;
    public double IncidentOrigin;
    public int MotionTicks,CleanTicks,PoorWindows;
    public double WindowS,WindowX,WindowZ,WindowTravel,WindowYaw;
    [JsonIgnore] public bool Disturbed=>OnGravel || Realigning || Reversing || Recovering;

    // Policy 10. One blow counts as one contact until this tick.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int ImpactUntil;
    // Policy 11. The bend this car has already covered once, and its last change of line
    // made because the present one could not be kept.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double CoveredTo;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int ForcedAt;
    // Policy 11. The rival this car was level with at the last apex, and which of them has
    // to leave room until RoomUntil.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double NextApex,RoomUntil;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int RoomWith;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool RoomOwed;
    // Policy 10. Ticks spent within a few metres of StallAt, moving to and fro or not.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int StallTicks;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double StallAt;
    public double RetreatTo;
    public bool OnGravel;
    public int Excursions;
    public int RoadBlocks;
    public RecoveryPoint[] Trail=new RecoveryPoint[12];
    public int TrailHead,TrailCount;
    public int LastDecision=-180, DefendedAgainst=-1;
    // Policy 8. What the last late-braking attempt costs, between two stations.
    // Kept on the car, so that another change of line cannot escape it.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double DiveFrom,DiveTo,DiveLoss,DiveMiss;
    // Policy 8. Holds a covered inside line until this station.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public double GuardTo;
    [JsonIgnore] public BodyPose Pose;
    public double Lane(double s)
    {
        double target=FollowingReference ? ReferenceLane(s) : To;
        if(End<=Begin || s>=End)return target;
        double t=Math.Clamp((s-Begin)/(End-Begin),0,1);
        return From+(target-From)*t*t*t*(10+t*(-15+6*t));
    }
    public int Laps => Math.Max(0,(NextGate-1)/3);
}

public sealed partial class PackRace
{
    public readonly TrafficCourse Course;
    public bool Qualifying {get;internal set;}
    public readonly CarSpec[] Models;
    public readonly int Laps,Seed;
    public RaceEntry[] Cars {get;private set;}
    public int Ticks {get;private set;}
    public readonly long Signature;
    public SimulationVersion Version=>Models[0].Version;
    public bool Finished => Array.TrueForAll(Cars,c=>c.Inactive);
    private readonly TrafficReference[] references;
    private readonly CornerPlanner[] cornerPlanners;
    private readonly SpeedPlan[] plans;
    private readonly TrafficSpeed[] trafficSpeeds;
    internal int Water {get;set;}
    private void PrepareGrip(){
        foreach(var c in Cars){
            var chassis=Models[c.Model];
            if(c.Tyre!=null)c.Tyre.Endurance=Version>=SimulationVersion.Endurance;
            int band=c.Tyre==null?1000:(int)Math.Round((Water==0?c.Tyre.Grip:
                TyreSet.GripAt(c.Tyre.Compound,c.Tyre.Used/1e9,true,Water))*1000);
            if(c.GripBand==band && ReferenceEquals(c.BaseChassis,chassis))continue;
            c.GripBand=band;c.BaseChassis=chassis;
            c.Handling=band==1000?chassis:chassis with {LateralGrip=chassis.LateralGrip*band/1000d};
            c.ReferenceSpeedFactor=Math.Sqrt(band/1000d);
        }
    }
    // In S1 the lane table contains only curvature and upstream braking constraints.
    // Tyre reserve never scales the forward reachability or power balance.
    private double LaneSpeed(RaceEntry c,double s,double lane)=>
        Models[c.Model].Legacy ? Math.Min(0.83*Models[c.Model].MaximumSpeed,trafficSpeeds[c.Model].At(s,lane)*c.ReferenceSpeedFactor) :
        trafficSpeeds[c.Model].At(s,lane)*c.ReferenceSpeedFactor;
    private readonly Motion[] moves;
    private readonly bool[] halted,straightened;
    private readonly bool[] roadStopped,fullyInPit;
    private readonly int[] clearOrder;
    private readonly bool[] crossedOnLeft;
    public int RoadStops {get;private set;}
    public int LeftPasses,RightPasses,LappingPasses;
    internal DriverInputs[] LiveInputs;
    public SimulationDiagnostics Diagnostics {get;set;}
    internal readonly record struct Motion(double S,double Speed,BodyPose Pose,DriverInputs Inputs=default);
    private static readonly JsonSerializerOptions Json=new(){IncludeFields=true};

    public PackRace(TrafficCourse course,CarSpec[] models,int count,int laps,int seed,bool teamGrid=false,bool drivers=true,CarSpec entrantChassis=null,CarSpec[] assetSpecs=null)
    {
        if(count<2 || count>course.Slots.Count || laps<1 || models.Length<1)throw new ArgumentOutOfRangeException();
        var rng=new Random(seed);
        // A smaller field takes a prefix of the same seeded grid. Capacity
        // comparisons keep each returning driver's car and launch reaction.
        var roster=Enumerable.Range(0,20).Select(i=>i%models.Length).ToArray();
        rng.Shuffle(roster);
        int[] seats=null;
        if(teamGrid){
            var teams=Enumerable.Range(0,models.Length).ToArray();rng.Shuffle(teams);
            seats=teams.SelectMany(t=>new[]{2*t,2*t+1}).Take(count).ToArray();rng.Shuffle(seats);
        }
        if(entrantChassis!=null){
            models=(CarSpec[])models.Clone();
            models[seats.Min()/2]=entrantChassis;
        }
        var assetModels=new[]{-1,-1};
        if(assetSpecs!=null && (!teamGrid || assetSpecs.Length>2))throw new ArgumentException("Invalid asset entries");
        if(assetSpecs!=null){
            var expanded=models.ToList();
            for(int i=0;i<assetSpecs.Length;i++)if(assetSpecs[i]!=null){
                int index=expanded.IndexOf(assetSpecs[i]);
                if(index<0){index=expanded.Count;expanded.Add(assetSpecs[i]);}
                assetModels[i]=index;
            }
            models=expanded.ToArray();
        }
        if(models.Any(m=>m.Version!=models[0].Version || !Enum.IsDefined(m.Version)))
            throw new ArgumentException("Inconsistent simulation version");
        Course=course;Models=models;Laps=laps;Seed=seed;
        references=models.Select(course.Reference).ToArray();
        var historical=models[0].Version>=SimulationVersion.Corridor?null:new CornerPlanner(course);
        cornerPlanners=references.Select(r=>historical??r.Corners).ToArray();
        plans=models.Select((car,i)=>references[i].Final?.Plan??new SpeedPlan(course.Track,car,2)).ToArray();
        if(Version>=SimulationVersion.Racecraft){
            roads=models.Select((car,i)=>references[i].Road??=new RacecraftRoad(course,references[i],car)).ToArray();
            opponentForecasts=Enumerable.Range(0,count).Select(_=>new Motion[LongHorizon+1]).ToArray();
            forecastTicks=new int[count];forecastDepth=new int[count];nearby=new int[count];rivalReply=new Motion[LongHorizon+1];
        }
        else trafficSpeeds=models.Select((car,i)=>car.Version>=SimulationVersion.Corridor
            ? references[i].LaneLimits??=new TrafficSpeed(course,car) : new TrafficSpeed(course,car)).ToArray();
        long hash=17;
        foreach(var p in plans)hash=unchecked(hash*31+p.Signature());
        for(int i=0;i<course.Track.Length;i++)
        {
            var p=course.Point(i,1);
            hash=unchecked((hash*31+BitConverter.DoubleToInt64Bits(p.X))*31+BitConverter.DoubleToInt64Bits(p.Z));
        }
        if(course.Pit is PitLane pit)for(double s=pit.Entry;s<=pit.Exit;s+=.25){
            var point=pit.Frame(s).P;
            hash=unchecked((hash*31+BitConverter.DoubleToInt64Bits(point.X))*31+BitConverter.DoubleToInt64Bits(point.Z));
        }
        if(course.Pit!=null)hash=unchecked(hash*31+BitConverter.DoubleToInt64Bits(course.Pit.Box));
        if(course.Gravel!=null)foreach(var cell in course.Gravel.Cells.OrderBy(p=>p.X).ThenBy(p=>p.Z))
            hash=unchecked(hash*31+cell.X*65537L+cell.Z);
        if(ModularPits)foreach(var bay in course.Pit.Bays){
            hash=unchecked(hash*31+bay.Module.Parking.X);
            hash=unchecked(hash*31+bay.Module.Parking.Z);
            hash=unchecked(hash*31+BitConverter.DoubleToInt64Bits(bay.Station));
        }
        if(ModernPits){
            fullyInPit=new bool[count];
            pitRoutes=models.Select(model=>course.Pit.Route(course,model)).ToArray();
            foreach(var cell in course.Pit.PitSurface.Cells.OrderBy(p=>p.X).ThenBy(p=>p.Z))
                hash=unchecked(hash*31+cell.X*65537L+cell.Z);
        }
        if(Version>=SimulationVersion.GrandPrix)foreach(var model in models){
            hash=unchecked(((hash*31+model.Crew)*31+model.StrategyBias)*67+model.ScrubPercent);
            if(model.LoadedBraking)hash=unchecked(hash*31+1);
            if(model.TrimIdentity!=0)hash=unchecked(hash*31+32+model.TrimIdentity);
        }
        Signature=hash;
        Cars=new RaceEntry[count];moves=new Motion[count];halted=new bool[count];straightened=new bool[count];roadStopped=new bool[count];
        impactTries=new int[count];struck=new bool[count];stoppedBy=new int[count];ranInto=new int[count];
        clearOrder=new int[count*count];crossedOnLeft=new bool[count*count];
        for(int i=0;i<count;i++)
        {
            var slot=course.Slots[i];
            int model=teamGrid?seats[i]/2:roster[i];
            if(assetSpecs!=null && model==seats.Min()/2 && assetModels[seats[i]%2]>=0)model=assetModels[seats[i]%2];
            Cars[i]=new(){Id=i,NextGate=course.Slots[0].S>=0 ? (slot.S>=course.Track.Checkpoints[1]?2:1) : 0,GateTimes=teamGrid?new double[laps*3+1]:null,Model=model,Driver=teamGrid && drivers?DriverState.Start(DriverProfile.ForSeat(seats[i]),seed):null,S=slot.S,From=slot.Lane,To=slot.Lane,Begin=slot.S,End=slot.S,Pose=slot.Pose,Launch=rng.Next(3,25)};
            if(Version>=SimulationVersion.DriverBalance && Cars[i].Driver!=null)
                Cars[i].Launch=Cars[i].Driver.ReactionTicks(Cars[i].Launch);
        }
    }

    public IEnumerable<RaceEntry> Order() => Cars.OrderBy(c=>c.Finish<0 ? 1 : 0)
        .ThenBy(c=>c.Finish<0 ? -c.NextGate : c.Finish).ThenByDescending(c=>c.S).ThenBy(c=>c.Id);
    private bool OffMainLine(RaceEntry car){
        if(car.Pit<PitPhase.Inbound)return false;
        if(fullyInPit!=null)return fullyInPit[car.Id];
        if(car.Pit==PitPhase.Outbound && Course.Pit.Exit-(car.S-car.PitOrigin)>7)return true;
        var g=Course.Track.Geometry(car.S);
        return Math.Abs((car.Pose.P-g.P).Dot(g.Velocity.Unit.Left))>Course.Spread(car.S)+Course.Track.BodyWidth+0.5;
    }
    private double Delta(double s)
    {
        double l=Course.Track.Length;
        return s-l*Math.Floor(s/l+0.5);
    }

    private (double Ahead,double LeaderSpeed,double Rear,double RearSpeed,RaceEntry Leader) Space(RaceEntry c,double lane,double horizon,bool legacyOnly=false)
    {
        if(Qualifying)return (1000,1000,1000,0,null);
        double ahead=1000,rear=1000,v=1000,rv=0;
        RaceEntry leader=null;
        double width=Course.Track.BodyWidth+0.35;
        foreach(var other in Cars)
        {
            if(other==c || other.Inactive || OffMainLine(other) || legacyOnly && (other.Corner!=null || c.Corner!=null))continue;
            double d=TrafficGap(c,other);
            if(Math.Abs(d)>55)continue;
            double nextS=c.S+c.Speed*horizon;
            double predicted=d+(other.Speed-c.Speed)*horizon;
            double os=other.S+other.Speed*horizon;
            double otherSide;
            double clearance=width;
            if(other.Corner!=null || other.Disturbed){
                var frame=Course.Track.Geometry(other.S);
                double observed=(other.Pose.P-frame.P).Dot(frame.Velocity.Unit.Left);
                if(other.Realigning || other.Reversing)clearance+=.5*Course.Track.BodyLength*Math.Abs(other.Pose.F.Dot(frame.Velocity.Unit.Left));
                otherSide=observed+other.Pose.F.Dot(frame.Velocity.Unit.Left)*other.Speed*Math.Min(0.6,horizon);
            }else otherSide=EffectiveLane(other,os,other.Lane(os))*Course.Spread(os);
            double side=EffectiveLane(c,nextS,lane)*Course.Spread(nextS)-otherSide;
            if(Math.Abs(side)>clearance)continue;
            if(d>=0 && predicted<ahead){ahead=predicted;v=other.Speed;leader=other;}
            if(d<0 && -predicted<rear){rear=-predicted;rv=other.Speed;}
        }
        return (ahead,v,rear,rv,leader);
    }

    private double EffectiveLane(RaceEntry entry,double station,double lane) =>
        entry.Reference?.Final!=null && (entry.FollowingReference || entry.LeavingTrajectory && station<entry.End) ?
        lane : Course.EffectiveLane(station,lane);

    private bool CanCompletePass(RaceEntry c,RaceEntry leader,double side)
    {
        double a=c.S,b=a+Delta(leader.S-c.S),va=c.Speed,vb=leader.Speed;
        var candidate=new RaceEntry{From=c.Lane(a),To=side,Begin=a,End=a+Math.Max(8,c.Speed*1.25)};
        var queue=Space(leader,leader.To,0);
        double toClear=b-a+Course.Track.BodyLength+0.5;
        double advantage=Math.Max(0.8,LaneSpeed(c,a,side)-vb);
        int intervals=(int)Math.Ceiling(4*Math.Clamp(6+toClear/advantage,11.5,14));
        for(int i=0;i<intervals;i++)
        {
            if(Course.Spread(a)<0.81 || Course.Spread(b)<0.81)break;
            double Next(RaceEntry e,double s,double v,double cap,RaceEntry path)
            {
                var spec=e.Handling;
                double target=Math.Min(cap,LaneSpeed(e,s+0.4*v,path.Lane(s+0.4*v)));
                if(!spec.Legacy){
                    double k=trafficSpeeds[e.Model].CurvatureAt(s,path.Lane(s));
                    return spec.ForecastSpeed(v,k,target,.25);
                }
                double grip=spec.Grip(v,1);
                return v+Math.Clamp(target-v,-0.18*(e.Tyre==null?spec.BrakeForce/spec.Mass:Math.Min(grip,spec.BrakeForce/spec.Mass)),
                    0.18*(e.Tyre==null?spec.DriveForce/spec.Mass:Math.Min(grip,spec.DriveForce/spec.Mass)));
            }
            double previousA=va,previousB=vb;
            va=Next(c,a,va,double.PositiveInfinity,candidate);
            vb=Next(leader,b,vb,queue.Ahead<12 ? queue.LeaderSpeed+1 : double.PositiveInfinity,leader);
            if(c.Handling.Legacy){a+=.25*va;b+=.25*vb;}
            else {a+=.125*(previousA+va);b+=.125*(previousB+vb);}
            if(a-b>Course.Track.BodyLength+0.5)return true;
        }
        return false;
    }

    private void Shift(RaceEntry c,double lane,bool defense)
    {
        c.LeavingTrajectory=c.Reference?.Final!=null && c.FollowingReference && c.S>=c.End;
        c.From=c.Lane(c.S);c.FollowingReference=false;c.To=lane;c.Begin=c.S;c.End=c.S+Math.Max(8,c.Speed*1.25);
        c.Cooldown=180;c.LastChange=c.S;c.LastDecision=Ticks;c.Changes++;
        if(defense)c.Defenses++;
    }

    private static readonly double[] Targets={-1,1};
    private void Decide(RaceEntry c,bool caution=false)
    {
        var observe=Diagnostics?.Decision;
        if(c.S<c.End || !caution && (c.Cooldown>0 || Ticks-c.LastDecision<300 || c.S-c.LastChange<25)){
            observe?.Invoke(new(Ticks,c.Id,-1,"traffic",0,DecisionReason.Locked));return;
        }
        double lane=c.Lane(c.S);
        var here=Space(c,lane,0.55);
        if(caution && (here.Leader==null || here.Leader.IncidentTicks<90 || here.Leader.Speed>2))return;
        double potential=LaneSpeed(c,c.S+Math.Max(6,c.Speed),lane);
        bool attack=here.Ahead<Math.Max(11,c.Speed*1.4) &&
            (c.Speed>here.LeaderSpeed+0.65 || potential>here.LeaderSpeed+1.6) && here.Leader!=null;
        bool defense=!caution && !Qualifying && !attack && here.Rear>4.5 && here.Rear<Math.Min(13,4.5+3*(here.RearSpeed-c.Speed));
        RaceEntry challenger=null;
        if(c.DefendedAgainst>=0){
            var rival=Cars[c.DefendedAgainst];double behind=Delta(c.S-rival.S);
            if(rival.Inactive || behind<0 || behind>24)c.DefendedAgainst=-1;
        }
        if(defense){
            double nearest=16;
            foreach(var other in Cars){
                double behind=Delta(c.S-other.S);
                if(other!=c && !other.Inactive && behind>0 && behind<nearest &&
                    Math.Abs(other.Lane(other.S)*Course.Spread(other.S)-lane*Course.Spread(c.S))<Course.Track.BodyWidth+0.35){
                    nearest=behind;challenger=other;
                }
            }
            defense=challenger!=null && challenger.Id!=c.DefendedAgainst &&
                Math.Abs(Course.Track.Sample(c.S+Math.Max(4,c.Speed)).Curvature)>0.012;
        }
        if(!attack && !defense){
            observe?.Invoke(new(Ticks,c.Id,here.Leader?.Id??-1,"traffic",0,DecisionReason.NoOpportunity));
            if(!c.FollowingReference && !c.Recovering && Ticks>c.Launch+60 &&
                (Qualifying || HasRejoinGap(c))){
                var rejoin=new RaceEntry{From=lane,FollowingReference=true,Reference=c.Reference,Begin=c.S,
                    End=c.S+Math.Max(16,c.Speed*1.8)};
                if(SafeTransition(c,rejoin)){
                    Shift(c,0,false);c.FollowingReference=true;c.End=rejoin.End;c.TransitionLimits=rejoin.TransitionLimits;
                }
            }
            return;
        }
        var bend=Course.Track.Geometry(c.S+Math.Max(4,c.Speed));
        double inside=Math.Sign(bend.Velocity.Cross(bend.Acceleration));
        double best=0,choice=lane;
        double[] transition=null;
        int rivalId=(attack?here.Leader:challenger)?.Id??-1;
        string planner=attack?"attack":"defense";
        void Decision(double candidate,DecisionReason reason)=>observe?.Invoke(new(Ticks,c.Id,rivalId,planner,candidate,reason));
        foreach(double side in Targets)
        {
            if(Math.Abs(side-lane)<0.15 || defense && Math.Abs(side)>1){Decision(side,DecisionReason.Ineligible);continue;}
            double horizon=Math.Max(14,c.Speed*2);
            bool room=true;
            for(int j=0;j<=5;j++)
                if(Course.Spread(c.S+horizon*j/5)<0.88){room=false;break;}
            if(!room){Decision(side,DecisionReason.NoRoom);continue;}
            var now=Space(c,side,0);
            var near=Space(c,side,0.6);
            var far=Space(c,side,1.35);
            if(Math.Min(now.Rear,Math.Min(near.Rear,far.Rear))<Course.Track.BodyLength+0.8 ||
               Math.Min(now.Ahead,Math.Min(near.Ahead,far.Ahead))<Course.Track.BodyLength+1.1){Decision(side,DecisionReason.Gap);continue;}
            // Reject moving across a third car currently alongside.
            bool occupied=false;
            foreach(var o in Cars)
                if(o!=c && !o.Inactive && Math.Abs(Delta(o.S-c.S))<4.2 &&
                   (o.Lane(o.S)-lane)*(o.Lane(o.S)-side)<=0){occupied=true;break;}
            if(occupied){Decision(side,DecisionReason.Occupied);continue;}
            if(attack && !caution && !CanCompletePass(c,here.Leader,side)){Decision(side,DecisionReason.Forecast);continue;}
            double gain=attack ? Math.Min(32,far.Ahead)-Math.Min(32,here.Ahead)-2 :
                (side==inside ? 1 : -1);
            gain-=Math.Max(0,Math.Abs(side)-1);
            if(gain<=best){Decision(side,DecisionReason.Score);continue;}
            var probe=new RaceEntry{LeavingTrajectory=c.Reference?.Final!=null && c.FollowingReference,Reference=c.Reference,From=lane,To=side,Begin=c.S,End=c.S+Math.Max(8,c.Speed*1.25)};
            if(SafeTransition(c,probe)){
                if(choice!=lane)Decision(choice,DecisionReason.Replaced);
                best=gain;choice=side;transition=probe.TransitionLimits;
            }else Decision(side,DecisionReason.Sweep);
        }
        if(choice!=lane){
            Decision(choice,DecisionReason.Accepted);
            Shift(c,choice,defense);c.TransitionLimits=transition;
            if(defense)c.DefendedAgainst=challenger.Id;
        }
    }

    // Only correct close-range ordering during recovery. Unwrapped station
    // still governs classification and timing; use the road direction here
    // because a sideways car's nose does not indicate the direction of travel.
    private double TrafficGap(RaceEntry c,RaceEntry other){
        double gap=Delta(other.S-c.S);
        if(Math.Abs(gap)>9 || !(c.Disturbed || other.Disturbed))return gap;
        var delta=other.Pose.P-c.Pose.P;
        if(delta.Dot(delta)>81)return gap;
        return delta.Dot(Course.Track.Geometry(c.S+.5*gap).Velocity.Unit);
    }

    private bool HasRejoinGap(RaceEntry c){
        foreach(var other in Cars){
            if(other==c || other.Inactive)continue;
            double gap=Delta(other.S-c.S);
            double closing=gap>=0 ? c.Speed-other.Speed : other.Speed-c.Speed;
            if(Math.Abs(gap)<Math.Max(12,c.Speed*1.5)+0.5*Math.Max(0,closing))return false;
        }
        return true;
    }

    private bool SafeTransition(RaceEntry c,RaceEntry probe){
        BodyPose last=c.Pose;
        int pieces=(int)Math.Ceiling((probe.End-probe.Begin)/0.3);
        bool final=c.Reference?.Final!=null;
        var limits=final?new double[pieces+1]:null;
        var metres=final?new double[pieces]:null;
        var planned=final?At(probe,probe.Begin):last;
        for(int j=1;j<=pieces;j++){
            var next=At(probe,probe.Begin+(probe.End-probe.Begin)*j/pieces);
            if(!Course.OnRoad(last,next))return false;
            if(final){
                double ds=metres[j-1]=(next.P-planned.P).Norm;
                double k=Math.Abs(Math.Atan2(planned.F.Cross(next.F),planned.F.Dot(next.F)))/Math.Max(.001,ds);
                limits[j-1]=.83*c.Handling.LateralSpeed(k,1);
                planned=next;
            }
            last=next;
        }
        if(final){
            limits[pieces]=probe.FollowingReference ? .88*c.ReferenceSpeedFactor*c.Reference.BrakingSpeed(probe.End) :
                LaneSpeed(c,probe.End,probe.To);
            double brake=.49*Math.Min(c.Handling.BrakeForce/c.Handling.Mass,c.Handling.Grip(0,1));
            for(int j=pieces-1;j>=0;j--)
                limits[j]=Math.Min(limits[j],Math.Sqrt(limits[j+1]*limits[j+1]+2*brake*metres[j]));
            // Represent an unconstrained straight with a finite JSON number.
            for(int j=0;j<=pieces;j++)limits[j]=Math.Min(double.MaxValue,limits[j]);
            probe.TransitionLimits=limits;
        }
        return true;
    }

    public V TargetPoint(RaceEntry c,double s)
    {
        if(roads!=null && c.Join!=null)return roads[c.Model].At(s,c.Join).Pose.P;
        if(c.Corner!=null)return CornerPlanner.Point(Course.Track,s,c.Corner.Offset(s));
        if(c.Reference?.Final!=null && (c.FollowingReference || c.LeavingTrajectory && s<c.End))
        {
            V line=c.Reference.Frame(s).P;
            if(c.FollowingReference && s>=c.End)return line;
            double t=Math.Clamp((s-c.Begin)/Math.Max(.001,c.End-c.Begin),0,1);
            t=t*t*t*(10+t*(-15+6*t));
            return c.FollowingReference ? Course.Point(s,c.From)*(1-t)+line*t :
                line*(1-t)+Course.Point(s,c.To)*t;
        }
        return Course.Point(s,c.Lane(s));
    }

    private void EndCorner(RaceEntry c)
    {
        var g=Course.Track.Geometry(c.S);
        double offset=(c.Pose.P-g.P).Dot(g.Velocity.Unit.Left);
        c.Corner=null;c.TransitionLimits=null;c.LeavingTrajectory=false;
        c.From=Math.Clamp(offset/Math.Max(0.1,Course.Spread(c.S)),-2,2);
        c.FollowingReference=true;c.Begin=c.S;c.End=c.S+Math.Max(10,c.Speed*1.4);
    }

    internal static double CornerLimit(RaceEntry c,double station){
        // Old saves did not store the planning grip. Fresh soft is the
        // strongest possible set and gives a conservative migration bound.
        int planned=c.Corner.PlannedGripBand>0?c.Corner.PlannedGripBand:1090;
        return c.Corner.Speed(station)*Math.Min(1,Math.Sqrt((double)c.GripBand/planned));
    }

    internal static double FollowingBrake(RaceEntry c,double curvature){
        // A stopped car still needs a positive prospective braking budget to restart.
        double v=Math.Max(.01,c.Speed);
        return Math.Max(0, -.72*c.Handling.Forces(v,curvature,0,1).Longitudinal);
    }

    // Compare both corridors at the same road station.
    private bool Converging(RaceEntry c,RaceEntry other,double gap)
    {
        var track=Course.Track;
        var g=track.Geometry(other.S);
        double offset=(other.Pose.P-g.P).Dot(g.Velocity.Unit.Left);
        double drift=Math.Clamp(other.Pose.F.Dot(g.Velocity.Unit.Left)*other.Speed,-1.4,1.4);
        var spec=c.Handling;
        double brake=FollowingBrake(c,track.Sample(c.S).Curvature);
        double reserve=track.BodyLength+1+0.24*c.Speed+
            Math.Max(0,c.Speed*c.Speed-other.Speed*other.Speed)/(2*Math.Max(.001,brake));
        double halfAcceleration=spec.Legacy ? .5*spec.DriveForce/spec.Mass :
            .5*spec.Forces(c.Speed,track.Sample(c.S).Curvature,1,0).Longitudinal;
        for(int i=0;i<=3;i++){
            double t=i*0.4;
            // Arrival windows must overlap. A geometrical crossing alone
            // cannot block a car whose nose arrives after the other tail clears.
            double otherTravel=Math.Max(0,other.Speed*t+0.5*Math.Clamp(other.ObservedAcceleration,-3,3)*t*t);
            double projectedGap=gap+otherTravel-c.Speed*t;
            if(projectedGap>reserve+halfAcceleration*t*t || projectedGap< -track.BodyLength-1)continue;
            double s=c.S+Math.Max(0,gap)+otherTravel;
            var ego=At(c,s);
            var local=track.Geometry(s);
            V normal=local.Velocity.Unit.Left;
            double distance=Math.Abs((ego.P-local.P).Dot(normal)-offset-drift*(1-Math.Exp(-t)));
            double extent=track.BodyWidth+0.26+0.44*t+0.5*track.BodyLength*
                (Math.Abs(ego.F.Dot(normal))+Math.Abs(other.Pose.F.Dot(g.Velocity.Unit.Left)));
            if(distance<extent)return true;
        }
        return false;
    }

    private BodyPose At(RaceEntry c,double s)
    {
        if(roads!=null && c.Join!=null)return roads[c.Model].At(s,c.Join).Pose;
        if(c.Corner!=null)return CornerPlanner.Frame(Course.Track,c.Corner,s);
        const double e=0.03;
        if(c.Reference?.Final!=null)
        {
            if(c.FollowingReference && s>=c.End)return c.Reference.Frame(s);
            if(c.FollowingReference || c.LeavingTrajectory && s<c.End)
                return new(TargetPoint(c,s),(TargetPoint(c,s+e)-TargetPoint(c,s-e)).Unit);
        }
        V p=Course.Point(s,c.Lane(s));
        V a=Course.Point(s-e,c.Lane(s-e)), b=Course.Point(s+e,c.Lane(s+e));
        return new(p,(b-a).Unit);
    }

    // The conservative lane-width estimate can flag a bend as single-file
    // while two moving cars already occupy separate, continuous corridors.
    private bool HaveSeparateCorridors(RaceEntry car,RaceEntry rival,double gap)
    {
        if(gap>20 || car.Speed<2 || rival.Speed<2 ||
            car.Recovering || rival.Recovering || car.Reversing || rival.Reversing)return false;
        var track=Course.Track;
        var carFrame=track.Geometry(car.S);
        var rivalFrame=track.Geometry(rival.S);
        double carOffset=(car.Pose.P-carFrame.P).Dot(carFrame.Velocity.Unit.Left);
        double rivalOffset=(rival.Pose.P-rivalFrame.P).Dot(rivalFrame.Velocity.Unit.Left);
        if(Math.Abs(carOffset-rivalOffset)<track.BodyWidth+0.2)return false;

        int side=Math.Sign(carOffset-rivalOffset);
        double stride=Math.Max(1.6,car.Speed*0.23);
        const double clearance=0.24;
        for(int i=0;i<5;i++)
        {
            // Keep each car's unwrapped progress when the pair straddles the finish line.
            double ahead=i*stride;
            double carStation=car.S+gap+ahead;
            double rivalStation=rival.S+ahead;
            double laneDifference=EffectiveLane(car,carStation,car.Lane(carStation))-
                EffectiveLane(rival,rivalStation,rival.Lane(rivalStation));
            if(side*laneDifference*Course.Spread(rivalStation)<track.BodyWidth+clearance)return false;
            var a=At(car,carStation);
            var b=At(rival,rivalStation);
            double extent=0.5*(track.BodyWidth*(1+Math.Abs(a.F.Dot(b.F)))+
                track.BodyLength*Math.Abs(a.F.Cross(b.F)));
            if(side*(a.P-b.P).Dot(b.F.Left)<extent+clearance)return false;
        }
        return true;
    }

    internal Action<RaceEntry,double,double,double,int,string> Trace {get;set;}
    private Motion Propose(RaceEntry c)
    {
        if(c.Inactive || Ticks<c.Launch)return new(c.S,0,c.Pose);
        if(c.Pit>=PitPhase.Inbound)return PitMotion(c);
        if(c.Reversing)
        {
            const double dt=TimeTrial.StepSeconds;
            double remaining=Math.Max(0,c.S-c.RetreatTo);
            double previous=Math.Max(0,-c.Speed);
            var chassis=c.Handling;
            double acceleration=Math.Min(2,chassis.Legacy ? chassis.DriveForce/chassis.Mass :
                Math.Max(0,chassis.Forces(previous,0,1,0).Longitudinal));
            double dv=acceleration*dt;
            double arrival=Math.Sqrt(Math.Max(0,2*acceleration*remaining-dv*previous+dv*dv/4))-dv/2;
            double nextReverse=Math.Clamp(arrival,0,Math.Min(0.9,previous+dv));
            double back=c.S-Math.Min(remaining,(previous+nextReverse)*dt/2);
            BodyPose poseBack=new(c.Pose.P+c.Pose.F*(back-c.S),c.Pose.F);
            // Retrace measured poses at the verge. Turning toward a different
            // racing line while barely moving can swing the nose off the road.
            if(c.TrailCount>0){
                var previousPoint=c.Trail[(c.TrailHead+c.Trail.Length-1)%c.Trail.Length];
                var delta=new V(previousPoint.X,previousPoint.Z)-c.Pose.P;
                double alpha=Math.Min(1,(c.S-back)/Math.Max(delta.Norm,1e-9));
                var pastHeading=new V(previousPoint.Fx,previousPoint.Fz);
                poseBack=new(c.Pose.P+delta*alpha,(c.Pose.F+(pastHeading-c.Pose.F)*alpha).Unit);
                back=c.S+(previousPoint.S-c.S)*alpha;
            }
            return SafeRecovery(c,poseBack) ? new(back,-nextReverse,poseBack) : new(c.S,0,c.Pose);
        }
        if(c.OnGravel){
            var recovery=Runoff.ReturnStep(Course.Track,c.Pose,c.S,c.Speed,c.Handling);
            return ClipMotion(c,recovery);
        }
        if(roads!=null)return RacecraftMotion(c);
        var spec=c.Handling;var plan=plans[c.Model];
        double l=Course.Track.Length;
        bool final=c.Reference.Final!=null;
        bool onLine=final && c.FollowingReference && c.S>=c.End;
        double at=final ? plan.Track.Length+(c.Reference.Final.Arc(c.S)%plan.Track.Length+plan.Track.Length)%plan.Track.Length : l+((c.S%l+l)%l);
        int i=Array.BinarySearch(plan.Distance,at);
        i=Math.Clamp(i<0 ? ~i-1 : i,0,plan.Speed.Length-2);
        var observe=Diagnostics?.Drive;
        var source=SpeedLimitSource.CenterEnvelope;
        int rival=-1;
        double limit, feedForward=0;
        if(spec.Legacy){
            limit=.84*Math.Sqrt(Math.Max(0,plan.Speed[i]*plan.Speed[i]+2*plan.Acceleration(i)*(at-plan.Distance[i])));
            if(observe!=null && .84*spec.MaximumSpeed<limit*c.ReferenceSpeedFactor)source=SpeedLimitSource.ConfiguredCeiling;
            limit=Math.Min(.84*spec.MaximumSpeed,limit*c.ReferenceSpeedFactor);
        }else if(final){
            limit=double.PositiveInfinity;
            if(onLine){
                var profile=plan.BrakingProfile(i,at);
                double reserve=.88*c.ReferenceSpeedFactor;
                limit=reserve*profile.Speed;
                feedForward=reserve*reserve*profile.Acceleration;
                source=profile.Acceleration<0 ? SpeedLimitSource.ForwardBraking : SpeedLimitSource.Curvature;
            }
        }
        else limit=.84*c.ReferenceSpeedFactor*plan.BrakingProfile(i,at).Speed;
        void Cap(double value,SpeedLimitSource from){
            if(observe!=null && value<limit)source=from;
            limit=Math.Min(limit,value);
        }
        if(final && c.S<c.End && c.TransitionLimits is {Length:>1} caps){
            int j=(int)(Math.Clamp((c.S-c.Begin)/(c.End-c.Begin),0,1)*(caps.Length-1));
            Cap(caps[j],SpeedLimitSource.LaneBraking);
        }
        else if(!onLine)Cap(Math.Min(LaneSpeed(c,c.S,c.Lane(c.S)),LaneSpeed(c,c.S+c.Speed*0.40,c.Lane(c.S+c.Speed*0.40))),SpeedLimitSource.LaneEnvelope);
        double beforeReference=limit;
        if(!final && c.FollowingReference && c.S>=c.End)limit=Math.Min(Course.Spread(c.S),Course.Spread(c.S+Math.Max(3,c.Speed)))<1.05 ? Math.Min(limit,0.88*c.ReferenceSpeedFactor*c.Reference.BrakingSpeed(c.S)) : 0.88*c.ReferenceSpeedFactor*c.Reference.BrakingSpeed(c.S);
        if(observe!=null && limit!=beforeReference)source=SpeedLimitSource.ClippedReference;
        if(!final && c.FollowingReference && c.Speed>7 && c.Corner==null){
            // The projected solo line can clip to a different traffic lane.
            // Carry the upcoming lane's physical braking envelope upstream.
            double horizon=c.Speed*.75;
            double station=c.S+horizon;
            double next=LaneSpeed(c,station,c.Lane(station));
            double budget=FollowingBrake(c,Course.Track.Sample(c.S).Curvature);
            Cap(Math.Sqrt(next*next+2*budget*Math.Max(0,horizon-.25*c.Speed)),SpeedLimitSource.LaneBraking);
        }
        if(c.Corner!=null){limit=CornerLimit(c,c.S+0.20*c.Speed);feedForward=0;source=SpeedLimitSource.CornerManeuver;}
        var reference=At(c,c.S);
        var forward=At(c,c.S+0.16);
        double ds=(forward.P-reference.P).Norm;
        double k=Math.Atan2(reference.F.Cross(forward.F),reference.F.Dot(forward.F))/Math.Max(ds,0.001);
        double localCap=0.87*(spec.Legacy ? spec.CornerSpeed(Math.Abs(k),1) : spec.LateralSpeed(Math.Abs(k),1));
        Cap(localCap,observe!=null && spec.Legacy ? spec.CornerLimitSource(Math.Abs(k),1) : SpeedLimitSource.Curvature);
        if(spec.Legacy)Cap(spec.MaximumSpeed,SpeedLimitSource.ConfiguredCeiling);
        double beforeDriver=limit;
        if(c.Driver!=null)limit=c.Driver.Demand(limit,plan.PredictedTopSpeed,k);
        if(observe!=null && limit!=beforeDriver)source=SpeedLimitSource.DriverReserve;
        double distance=YellowDistance(c);
        if(double.IsFinite(distance))Cap(Math.Sqrt(49+2*FollowingBrake(c,k)*distance),SpeedLimitSource.YellowFlag);
        double steering=TrackingCurvature(c.Pose,reference,c.Speed,k);
        if(!Qualifying){
            var gap=Space(c,c.Lane(c.S),0,true);
            var merge=Space(c,c.Lane(c.S+Math.Max(4,c.Speed)),0.85,true);
            if(merge.Ahead<Math.Max(5,0.55*c.Speed) && merge.LeaderSpeed<=gap.LeaderSpeed)
                gap=(Math.Min(gap.Ahead,merge.Ahead),merge.LeaderSpeed,gap.Rear,gap.RearSpeed,merge.Leader);
            // Reserve a single-file gap before a two-wide corridor tapers. Include
            // stationary traffic: a time-only forecast cannot see beyond its nose.
            bool single=false;
            for(int probe=0;probe<=5;probe++)
                if(Course.Spread(c.S+probe*Math.Max(3,c.Speed*0.25))<0.88){single=true;break;}
            if(single)
            {
                foreach(var other in Cars)
                {
                    if(other.Inactive || OffMainLine(other) || other==c || c.Corner!=null || other.Corner!=null)continue;
                    double d=TrafficGap(c,other);
                    if(d>0 && d<gap.Ahead && !HaveSeparateCorridors(c,other,d))
                        gap=(d,other.Speed,gap.Rear,gap.RearSpeed,other);
                }
            }
            {
                foreach(var other in Cars){
                    if(other==c || other.Inactive || OffMainLine(other) || (other.Corner==null && c.Corner==null))continue;
                    double d=TrafficGap(c,other);
                    if(d<=0 || d>Math.Max(18,c.Speed*2+6) || d>=gap.Ahead)continue;
                    if(Converging(c,other,d))gap=(d,other.Speed,gap.Rear,gap.RearSpeed,other);
                }
                if(gap.Leader==null)single=false;
            }
            double leaderSpeed=gap.LeaderSpeed;
            double braking=FollowingBrake(c,k);
            if(gap.Leader!=null && c.Speed>3){
                var leader=gap.Leader;
                double preview=leader.S+leader.Speed*.4;
                double planned=leader.Corner!=null?CornerLimit(leader,preview):LaneSpeed(leader,preview,leader.Lane(preview));
                double observed=leader.Speed+.35*Math.Min(0,leader.ObservedAcceleration);
                leaderSpeed=Math.Min(leaderSpeed,Math.Max(0,Math.Min(observed,Math.Max(planned,leader.Speed-1.5))));
                if(c.Speed>leaderSpeed+.5){
                    braking=Math.Min(braking,FollowingBrake(c,steering));
                    var ahead=At(c,c.S+Math.Max(.5,c.Speed*.28));
                    double turn=Math.Atan2(reference.F.Cross(ahead.F),reference.F.Dot(ahead.F));
                    braking=Math.Min(braking,FollowingBrake(c,turn/Math.Max(.1,(ahead.P-reference.P).Norm)));
                }
            }
            // Braking-distance inequality plus a time headway, in centre-to-centre metres.
            // At racing speed retain the larger reaction margin. At queue speed
            // the sweep still protects the hull while equal-speed cars close up.
            double fast=Math.Clamp((c.Speed-8)/8,0,1);
            // On a broad road, compact only a slow aligned queue; cars on
            // converging racing lines need room for lateral body rotation.
            if(!single && (Course.Spread(c.S)>.95 || gap.Leader==null || c.Speed>5 || Math.Abs(c.Speed-gap.Leader.Speed)>1 || c.Pose.F.Dot(gap.Leader.Pose.F)<.99))
                fast=1;
            double spacing=Course.Track.BodyLength+(single ? 0.45 : 0.35)+fast*.5;
            if(gap.Leader is RaceEntry troubled && (troubled.IncidentTicks>=90 || troubled.Realigning || troubled.Reversing ||
                troubled.Recovering && troubled.Speed<2))spacing+=1.6;
            double free=Math.Max(0,gap.Ahead-spacing);
            // Closing traffic needs reaction distance in addition to the difference
            // in braking distances already accounted for below.
            free=Math.Max(0,free-(1-fast)*.35*Math.Max(0,c.Speed-gap.LeaderSpeed));
            double head=(.15+.09*fast)*braking;
            double follow=Math.Sqrt(head*head+leaderSpeed*leaderSpeed+2*braking*free)-head;
            // At a diagonal standstill station order can disagree with the
            // physical noses. Let the car already ahead along the common
            // heading creep clear under the same swept collision checks.
            if(c.Recovering && c.Wait>=12 && gap.Leader is RaceEntry stopped &&
                stopped.Speed<.1 && c.Speed<1 && gap.Ahead<Course.Track.BodyLength*.6 &&
                (c.Pose.P-stopped.Pose.P).Dot((c.Pose.F+stopped.Pose.F).Unit)>0){
                follow=Math.Max(.8,follow);spacing=Math.Min(spacing,gap.Ahead-.8);
            }
            Cap(follow,SpeedLimitSource.Traffic);
            if(gap.Ahead<spacing+1)Cap(Math.Max(0,gap.LeaderSpeed+gap.Ahead-spacing),SpeedLimitSource.Traffic);
            if(observe!=null && source==SpeedLimitSource.Traffic)rival=gap.Leader?.Id??-1;
        }
        if(c.Pit==PitPhase.Requested && (!ModularPits || c.BayId!=null)){
            double remaining=Course.Pit.Entry+c.PitOrigin-c.S;
            double brake=.55*Math.Min(spec.Grip(c.Speed,1),spec.BrakeForce/spec.Mass);
            Cap(Math.Sqrt(10.24+2*brake*Math.Max(0,remaining-c.Speed*.4)),SpeedLimitSource.PitEntry);
        }
        Trace?.Invoke(c,limit,steering,FollowingBrake(c,steering),-1,"proposal");
        var motion=DriveStep(c.S,c.Speed,c.Pose,spec,reference,forward,limit,TimeTrial.StepSeconds,feedForward:feedForward);
        return SecureProposal(c,motion,reference,forward,limit,k,steering,source,rival,feedForward);
    }

    // A full correction to the centre can alternate with a return to the
    // outside rail every step. Saturating lateral grip in both directions
    // leaves only drag to slow the car, even under full braking.
    private Motion EdgeReturn(RaceEntry c,BodyPose middle,BodyPose next,double target,double feed){
        var car=c.Handling;double speed=c.Speed;
        bool correct=WeekendPolicy>=2 && !Qualifying && c.Join is {Side: not 0} && speed>=2;
#if S8_LAB
        correct &= LabSettings.Current.EdgeModel is 0 or 5;
#endif
        if(correct){
            double budget=.75*Math.Min(car.Grip(speed,1,c.Air)/(speed*speed),car.MaxYawRate/speed);
            double bend=Math.Atan2(middle.F.Cross(next.F),middle.F.Dot(next.F))/Math.Max(.001,(next.P-middle.P).Norm);
            double offset=(middle.P-c.Pose.P).Dot(middle.F.Left);
            var line=middle with {P=c.Pose.P+middle.F.Left*Math.Clamp(offset,-.02,.02)};
            double steer=Math.Clamp(TrackingCurvature(c.Pose,line,speed,bend),-budget,budget);
            Motion Move(double dt)=>DriveStep(c.S,speed,c.Pose,car,middle,next,target,dt,steer,
                feedForward:Math.Min(feed,0),air:c.Air);
            var far=Move(.20).Pose;
            if(Course.Track.Fits(far.P,far.F,.04)){
                var near=Move(.10).Pose;
                if(Course.Track.Fits(near.P,near.F,.04))return Move(TimeTrial.StepSeconds);
            }
        }
        return DriveStep(c.S,speed,c.Pose,car,middle,next,target,TimeTrial.StepSeconds,air:c.Air);
    }

    private Motion SecureProposal(RaceEntry c,Motion motion,BodyPose reference,BodyPose forward,double limit,
        double k,double steering,SpeedLimitSource source,int rival,double feedForward,double throttleLimit=1){
        var spec=c.Handling;var observe=Diagnostics?.Drive;
        double l=Course.Track.Length;
        double drivenLimit=limit,drivenCurvature=k;
        // Check the integrated heading a short braking interval ahead. Only
        // steer inward when continuing this trajectory threatens the footprint.
        if(limit>0 && c.Pit<PitPhase.Inbound){
            double? plannedSteering=Version>=SimulationVersion.DriverStyles && c.Driver!=null && !OnGridLine(c)?steering:null;
            var preview=DriveStep(c.S,c.Speed,c.Pose,spec,reference,forward,limit,.20,plannedSteering,
                feedForward:feedForward,throttleLimit:throttleLimit,air:c.Air);
            if(!Course.Track.Fits(preview.Pose.P,preview.Pose.F,.04)){
                var middle=Course.Frame(c.S,0);var next=Course.Frame(c.S+.16,0);
                drivenLimit=Math.Min(limit,Math.Max(1.5,c.Speed*.8));
                motion=EdgeReturn(c,middle,next,drivenLimit,feedForward);
#if S8_LAB
                if(LabSettings.Current.EdgeModel is >0 and not 5 && !Qualifying && Version>=SimulationVersion.GrandPrix && c.Join is {Side: not 0})
                    TestEdge(c,middle,next,limit,feedForward,ref drivenLimit,ref motion);
#endif
                source=SpeedLimitSource.RuleOrSafety;
                if(observe!=null)drivenCurvature=Math.Atan2(middle.F.Cross(next.F),middle.F.Dot(next.F))/Math.Max(.001,(next.P-middle.P).Norm);
            }
            if(c.RoadBlocks>0 || !Course.Track.Fits(motion.Pose.P,motion.Pose.F)){
                motion=VergeMotion(c,reference,forward,limit);
                drivenLimit=Math.Min(limit,Math.Max(2,c.Speed*.72));drivenCurvature=k;
                source=SpeedLimitSource.Recovery;
            }
        }
        if(c.Realigning && limit>0){
            // Pursue a point on the local branch. A heading controller aimed
            // at the point alongside the car can keep circling that point.
            double projected=Course.Track.Project(c.Pose.P,c.S,Math.Min(6,l/4));
            var aim=Course.Point(projected+4,0)-c.Pose.P;
            double curve=2*aim.Dot(c.Pose.F.Left)/Math.Max(.5,aim.Dot(aim));
            var rejoin=DriveStep(c.S,c.Speed,c.Pose,spec,reference,forward,Math.Min(3,limit),TimeTrial.StepSeconds,curve,air:c.Air);
            if(Course.DrivingSweep(c.Pose,rejoin.Pose)){
                motion=rejoin;drivenLimit=Math.Min(3,limit);drivenCurvature=k;source=SpeedLimitSource.Recovery;
            }
        }
        if(!spec.Legacy && motion.Inputs.Throttle==1 && source is SpeedLimitSource.CenterEnvelope or SpeedLimitSource.ClippedReference or SpeedLimitSource.DriverReserve or SpeedLimitSource.LaneEnvelope)source=SpeedLimitSource.ForwardAcceleration;
        if(observe!=null)SimulationDiagnostics.SampleDrive(observe,Ticks,c.Id,c.S,c.Speed,drivenLimit,source,
            motion.Inputs.Throttle,motion.Inputs.Brake,spec,1,drivenCurvature,motion.Inputs.Curvature,
            rival:source==SpeedLimitSource.Traffic?rival:-1,air:c.Air);
        // Publish a canonical fixed-step proposal before both swept checks.
        // Waylith and the standalone CLR can differ in the last bits of their
        // trigonometry. Feeding these back into steering for several thousand
        // ticks amplified sub-picometre differences in a saved corner duel.
        var position=motion.Pose.P;
        var axis=motion.Pose.F;
        var pose=new BodyPose(new V(Math.Round(position.X,7),Math.Round(position.Z,7)),
            new V(Math.Round(axis.X,9),Math.Round(axis.Z,9)).Unit);
        motion=new Motion(Math.Round(motion.S,7),Math.Round(motion.Speed,7),pose,motion.Inputs);
        return ClipMotion(c,motion,limit,steering);
    }
    bool SafeRecovery(RaceEntry c,BodyPose pose)=>Course.DrivingSweep(c.Pose,pose) ||
        Course.Gravel?.Sweep(c.Pose,pose,c.S)==true;
    Motion ClipMotion(RaceEntry c,Motion motion,double? target=null,double steering=0){
        var pose=motion.Pose;
        if(!SafeRecovery(c,pose)){
            double lo=0,hi=1;
            BodyPose Partial(double fraction)=>new(c.Pose.P+(pose.P-c.Pose.P)*fraction,
                (c.Pose.F+(pose.F-c.Pose.F)*fraction).Unit);
            for(int part=0;part<8;part++){
                double mid=(hi+lo)*.5;
                if(SafeRecovery(c,Partial(mid)))lo=mid;else hi=mid;
            }
            Trace?.Invoke(c,target??Runoff.ReturnSpeed,steering,FollowingBrake(c,steering),-1,lo==0?"road-blocked":"road-clipped");
            Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,-1,"motion",lo,lo==0?DecisionReason.RoadBlocked:DecisionReason.RoadClipped));
            roadStopped[c.Id]=true;
            if(lo==0){RoadStops++;return new(c.S,0,c.Pose);}
            return new(c.S+(motion.S-c.S)*lo,motion.Speed*lo,Partial(lo),motion.Inputs);
        }
        return motion;
    }

    private Motion VergeMotion(RaceEntry c,BodyPose reference,BodyPose forward,double limit){
        double distance=Math.Clamp(c.Speed*.40,1.4,5);
        var goal=Course.Frame(c.S+distance,0);
        double speed=Math.Min(limit,Math.Max(2,c.Speed*.72));
        double best=double.NegativeInfinity,bestCurve=0;
        // Probe physically attainable arcs. A turn toward the centre can
        // swing the tail off the pavement; test the whole rectangle.
        double v=Math.Max(2,c.Speed);
        double curvature=Math.Min(.85,Math.Min(c.Handling.Grip(v,1)/(v*v),c.Handling.MaxYawRate/v));
        for(int i=-4;i<=4;i++){
            double curve=curvature*i/4;
            var pose=c.Pose;
            double score=0,step=distance/6;
            for(int j=0;j<6;j++){
                double yaw=curve*step;
                var axis=pose.F*Math.Cos(yaw)+pose.F.Left*Math.Sin(yaw);
                var next=new BodyPose(pose.P+(pose.F+axis).Unit*step,axis);
                if(!Course.DrivingSweep(pose,next))break;
                pose=next;score+=10;
                if(Course.Track.Fits(pose.P,pose.F,.20))score+=.3;
            }
            score-=(pose.P-goal.P).Norm+1.5*(1-pose.F.Dot(goal.F))+.04*Math.Abs(i);
            if(score>best){best=score;bestCurve=curve;}
        }
        return DriveStep(c.S,c.Speed,c.Pose,c.Handling,reference,forward,speed,TimeTrial.StepSeconds,bestCurve,air:c.Air);
    }

    private static double TrackingCurvature(BodyPose current,BodyPose reference,double velocity,double curvature){
        double look=.7+.1*velocity;
        double error=(reference.P-current.P).Dot(reference.F.Left);
        double heading=Math.Atan2(current.F.Cross(reference.F),current.F.Dot(reference.F));
        return curvature+2*heading/look+2*error/(look*look);
    }

    internal static Motion DriveStep(double station,double velocity,BodyPose current,CarSpec spec,
        BodyPose reference,BodyPose forward,double limit,double dt,double? curveOverride=null,double surface=1,double rolling=0,
        double feedForward=0,double throttleLimit=1,FollowingAir air=default)
    {
        double ds=(forward.P-reference.P).Norm;
        double k=Math.Atan2(reference.F.Cross(forward.F),reference.F.Dot(forward.F))/Math.Max(ds,0.001);
        double steering=curveOverride??TrackingCurvature(current,reference,velocity,k);
        double wheel=spec.RequestedWheel(velocity,limit,feedForward,air);
        if(throttleLimit<1)wheel=Math.Min(wheel,throttleLimit*spec.EngineForce(velocity));
        var forces=spec.Forces(velocity,steering,wheel/spec.EngineForce(velocity),-wheel/spec.BrakeForce,surface,air);
        double rate=1/dt;
        double speed=spec.IntegrateSpeed(velocity+(forces.Longitudinal-rolling)/rate);
        double turn=velocity>1e-6 ? forces.Lateral/(rate*velocity) : 0;
        V Rotate(V f,double a)=>f*Math.Cos(a)+f.Left*Math.Sin(a);
        double travel=(speed+velocity)/(2*rate);
        var pose=new BodyPose(current.P+Rotate(current.F,turn/2)*travel,Rotate(current.F,turn).Unit);
        // Local tangent projection keeps progress on its current branch. Position
        // and yaw are integrated independently of the planned line.
        double advance=Math.Clamp((pose.P-reference.P).Dot(reference.F)*0.16/Math.Max(ds,0.01),0,2.5*travel);
        double next=station+advance;
        return new(next,speed,pose,new(Math.Clamp(wheel/spec.EngineForce(velocity),0,1),Math.Clamp(-wheel/spec.BrakeForce,0,1),steering));
    }

    private void Halt(int i)
    {
        halted[i]=true;
        moves[i]=new(Cars[i].S,0,Cars[i].Pose);
        Diagnostics?.Decision?.Invoke(new(Ticks,i,-1,"motion",0,DecisionReason.ContactHalt));
    }

    // Truncate the rear proposal at the last swept-safe fraction. A second
    // conflict after another neighbour stops falls back to the stationary pose.
    private void BrakeAtContact(int rear,int front)
    {
        var c=Cars[rear];var proposed=moves[rear];
        if(halted[rear]){if(!AbsorbContact(rear,front))Halt(rear);return;}
        if(roads!=null && !c.Disturbed && c.Pit<PitPhase.Inbound && c.Speed>1 && moves[front].Speed>1 &&
            c.Pose.F.Dot(Cars[front].Pose.F)>.97 && Math.Abs(c.Speed-moves[front].Speed)<2){
            // Keep the common forward component for a grazing same-direction
            // conflict. The replacement must pass a strict full hull sweep;
            // the outer resolution loop rechecks every affected third car.
            double travel=Math.Min((proposed.Pose.P-c.Pose.P).Dot(c.Pose.F),
                (moves[front].Pose.P-Cars[front].Pose.P).Dot(c.Pose.F));
            double speed=2*travel/TimeTrial.StepSeconds-c.Speed;
            var straight=new BodyPose(c.Pose.P+c.Pose.F*travel,c.Pose.F);
            if(speed>0 && speed<=proposed.Speed+.000001 && Course.DrivingSweep(c.Pose,straight) &&
                !BodyContact.Swept(c.Pose,straight,Cars[front].Pose,moves[front].Pose,Course.Track.BodyWidth,Course.Track.BodyLength)){
                var frame=roads[c.Model].At(c.S,c.Join);
                double advance=travel*Math.Max(0,c.Pose.F.Dot(frame.Pose.F))/frame.Scale;
                moves[rear]=new(c.S+advance,speed,straight,proposed.Inputs);
                halted[rear]=true;
                Diagnostics?.Decision?.Invoke(new(Ticks,rear,front,"motion",travel,DecisionReason.ContactGlide));
                return;
            }
        }
        if(AbsorbContact(rear,front))return;
        double lo=0,hi=1;
        BodyPose AtFraction(double t)=>new(c.Pose.P+(proposed.Pose.P-c.Pose.P)*t,
            (c.Pose.F+(proposed.Pose.F-c.Pose.F)*t).Unit);
        for(int k=0;k<8;k++){
            double mid=(lo+hi)/2;var p=AtFraction(mid);
            if(BodyContact.Conflicts(c.Pose,p,Cars[front].Pose,moves[front].Pose,Course.Track.BodyWidth,Course.Track.BodyLength)
                || !(c.Pit>=PitPhase.Inbound?Course.Pit.Fits(c.Pose,p):SafeRecovery(c,p)))hi=mid;else lo=mid;
        }
        halted[rear]=true;
        moves[rear]=new(c.S+(proposed.S-c.S)*lo,0,lo==0?c.Pose:AtFraction(lo));
        Diagnostics?.Decision?.Invoke(new(Ticks,rear,front,"motion",lo,DecisionReason.ContactTruncated));
    }

    public void Step()
    {
        if(Finished)return;
        PrepareGrip();
        if(testSeats!=null)ReviewStrategy(testSeats,true);
        if(Ticks%30==0 && pitRoutes!=null && Array.Exists(Cars,c=>c.Visit?.Until>0))RefreshWindows();
        Array.Clear(halted);Array.Clear(straightened);Array.Clear(impactTries);Array.Clear(struck);Array.Fill(stoppedBy,Nobody);Array.Fill(ranInto,Nobody);
        Array.Clear(roadStopped);
        if(fullyInPit!=null)foreach(var car in Cars){
            fullyInPit[car.Id]=car.Pit>=PitPhase.Inbound && (car.Pit!=PitPhase.Outbound ||
                car.S-car.PitOrigin<VisitRoute(car).Release-8) &&
                Course.Pit.PitSurface.Fits(car.Pose.P,car.Pose.F,Course.Track.BodyWidth,Course.Track.BodyLength);
        }
        if(AirActive)SampleAir();
        if(WeekendPolicy>=9 && roads!=null)SampleQueues();
#if S8_TIMING
        Meter?.Phase(LabPhase.AI);
#endif
        if(BlueActive)foreach(var car in Cars){
            if((Ticks+car.Id)%6==0 || car.BlueFor>0)UpdateBlue(car);
            car.BlueLift=car.BlueFor>0 && car.Join?.Side is -1 or 1 && BlueRoom(car,Cars[car.BlueFor-1],car.Join,car.S);
        }
        foreach(var c in Cars)
        {
            c.Reference=references[c.Model];
            if(c.Inactive)continue;
#if S8_LAB
            if(WeekendPolicy==4 && c.Driver!=null && LabSettings.Current.FormModel!=0 &&
               c.Driver.TrialStyle(LabSettings.Current.FormModel,Qualifying,TestRules?.SessionNoise??true,TestRules?.ShortNoise??true)){}
            else
#endif
            if(WeekendPolicy>=5)c.Driver?.StepPerformance(Qualifying,TestRules?.SessionNoise??true,TestRules?.ShortNoise??true);
            else if(Version>=SimulationVersion.DriverStyles)c.Driver?.StepStyle(Version>=SimulationVersion.DriverBalance,
                TestRules?.SessionNoise??true,TestRules?.ShortNoise??true,Version>=SimulationVersion.Endurance);
            else c.Driver?.Step();
            if(c.OnGravel){if(c.Corner!=null)EndCorner(c);continue;}
            UpdatePit(c);if(c.Pit>=PitPhase.Inbound)continue;
            if(c.Cooldown>0)c.Cooldown--;
            bool caution=YellowDistance(c)<=Math.Max(2,c.Speed);
#if S8_LAB
            if(PendingFork!=null && TryFork(c,caution))continue;
#endif
            if(roads!=null){PlanTraffic(c,caution);continue;}
            if(c.Corner!=null && (caution || c.S>=c.Corner.End || c.Recovering || c.RoadBlocks>0))EndCorner(c);
            if(c.Corner!=null && c.Corner.Move!=CornerMove.Switchback && (Ticks+c.Id)%9==0 &&
               Ticks>=c.NextCornerCheck && c.S<c.Corner.Entry+0.68*(c.Corner.Exit-c.Corner.Entry)){
                var rival=Cars[c.Corner.Rival];
                double gap=Delta(rival.S-c.S);
                if(gap>0 && gap<Course.Track.BodyLength && rival.Speed>=c.Speed){
                    var replacement=cornerPlanners[c.Model].Choose(c,Cars,Models,Ticks,true,Diagnostics?.Decision);
                    if(replacement!=null)c.Corner=replacement;
                }
            }
            if(!c.Realigning && !c.Reversing && c.Corner==null && (Ticks+c.Id)%9==0){
                var corner=Qualifying || caution ? null : cornerPlanners[c.Model].Choose(c,Cars,Models,Ticks,observe:Diagnostics?.Decision);
                if(corner!=null){c.Corner=corner;c.LastCorner=corner.Entry;}
                else Decide(c,caution);
            }
        }
#if S8_TIMING
        Meter?.Phase(LabPhase.Physics);
#endif
        for(int i=0;i<Cars.Length;i++){
            moves[i]=Propose(Cars[i]);
            if(LiveInputs!=null)LiveInputs[i]=moves[i].Inputs;
        }
        if(Qualifying){
            // Each proposal has already passed the road sweep. Ghosts share timing only.
            for(int i=0;i<Cars.Length;i++)Commit(Cars[i],moves[i],false);
            Ticks++;
            return;
        }
#if S8_TIMING
        Meter?.Phase(LabPhase.Contact);
#endif
        // Reject an unsafe trailing motion first. Recheck neighbours when a proposal
        // changes. Each car gets at most one straight release, one truncation and one halt.
        bool changed;
        do
        {
            changed=false;
            for(int i=0;i<Cars.Length;i++)
            for(int j=i+1;j<Cars.Length;j++)
            {
                var a=Cars[i];var b=Cars[j];
                if(a.Inactive || b.Inactive || (moves[i].Pose==a.Pose && moves[j].Pose==b.Pose))continue;
                bool Hit()=>BodyContact.Conflicts(a.Pose,moves[i].Pose,b.Pose,moves[j].Pose,Course.Track.BodyWidth,Course.Track.BodyLength);
                if(!Hit())continue;
                int rear=TrafficGap(a,b)>=0 ? i : j,front=i+j-rear;
                Trace?.Invoke(Cars[rear],0,0,0,Cars[front].Id,"contact");
                if(!Cars[rear].Recovering && !halted[rear])Diagnostics?.PitEvent?.Invoke(Ticks,rear,"contact",front);
                if(moves[rear].Pose!=Cars[rear].Pose){Meet(stoppedBy,rear,front);BrakeAtContact(rear,front);changed=true;}
                if(moves[front].Pose!=Cars[front].Pose && Hit()){
                    var lead=Cars[front];var tail=Cars[rear];var proposal=moves[front];
                    bool clear=false;
                    bool visiting=Version>=SimulationVersion.GrandPrix && lead.Pit is PitPhase.Inbound or PitPhase.Outbound;
                    if(!straightened[front] && (lead.Pit<PitPhase.Inbound || visiting) && !lead.Reversing &&
                        proposal.Speed>0 && (lead.Pose.P-tail.Pose.P).Dot(lead.Pose.F)>0 &&
                        lead.Pose.F.Dot(tail.Pose.F)>.8 && (moves[rear].Speed==0 || WeekendPolicy>=10)){
                        straightened[front]=true;
                        // Unwind steering for one physical step if rotating the
                        // rear corner would catch the stationary car behind.
                        double travel=(lead.Speed+proposal.Speed)*.5*TimeTrial.StepSeconds;
                        var straight=new BodyPose(lead.Pose.P+lead.Pose.F*travel,lead.Pose.F);
                        if(visiting){
                            // On a curved pit join, even the first millimetre
                            // of steering can pinch a stationary car behind.
                            // Keep the route's physical advance, test the actual
                            // lane and both hulls, then decay the offset as usual.
                            if(Course.Pit.Fits(lead.Pose,straight)){
                                moves[front]=new(proposal.S,proposal.Speed,straight,proposal.Inputs);
                                clear=!Hit();
                            }
                        }else if(Course.DrivingSweep(lead.Pose,straight)){
                            var frame=At(lead,lead.S);
                            double advance=Math.Max(0,travel*lead.Pose.F.Dot(frame.F));
                            moves[front]=new(lead.S+advance,proposal.Speed,straight);
                            clear=!Hit();
                        }
                    }
                    if(!clear){Meet(stoppedBy,front,rear);HoldAtContact(front,rear);}
                    changed=true;
                }
            }
        }while(changed);
#if S8_TIMING
        Meter?.Phase(LabPhase.Other);
#endif
        for(int i=0;i<Cars.Length;i++)
        for(int j=i+1;j<Cars.Length;j++)
        {
            var a=Cars[i];var b=Cars[j];
            if(a.Inactive || b.Inactive)continue;
            double old=Delta(a.S-b.S),now=old+(moves[i].S-a.S)-(moves[j].S-b.S);
            int pair=i*Cars.Length+j;
            if(old*now<=0 && old!=now)
            {
                var passer=now>old?a:b;var passed=now>old?b:a;
                crossedOnLeft[pair]=(passer.Pose.P-passed.Pose.P).Dot(passed.Pose.F.Left)>0;
            }
            double clearance=Course.Track.BodyLength+0.1;
            if(Math.Abs(now)<clearance)continue;
            int order=Math.Sign(now);
            if(Math.Abs(now)<clearance*2)
            {
                var ahead=order>0 ? moves[i] : moves[j];
                var behind=order>0 ? moves[j] : moves[i];
                if(!ClearAhead(ahead.Pose,behind.Pose,Course.Track.BodyLength,Course.Track.BodyWidth))continue;
                if(clearOrder[pair]==-order && ahead.Speed>0)
                {
                    if(crossedOnLeft[pair])LeftPasses++;else RightPasses++;
                    bool lapping=Math.Abs(a.S-b.S)>Course.Track.Length/2;
                    if(lapping)LappingPasses++;
                    Diagnostics?.PassCompleted?.Invoke(order>0?a:b,ahead.S,lapping);
                    Diagnostics?.PassPair?.Invoke(Ticks,order>0?i:j,order>0?j:i,lapping);
                }
            }
            clearOrder[pair]=order;
        }
        for(int i=0;i<Cars.Length;i++){
            Commit(Cars[i],moves[i],halted[i] && (roads==null || moves[i].Speed==0));
            if(Cars[i].Inactive && Version>=SimulationVersion.PitMerge && Cars[i].Visit!=null)EndVisit(Cars[i]);
            else if(Cars[i].BayId!=null && Cars[i].Inactive)ReleaseBay(Cars[i]);
        }
        if(WeekendPolicy>=11 && !Qualifying && roads!=null)NoteRoom();
        Ticks++;
    }

    internal static bool ClearAhead(BodyPose ahead,BodyPose behind,double length,double width)
    {
        V axis=behind.F;
        double extent=(length*Math.Abs(ahead.F.Dot(axis))+width*Math.Abs(ahead.F.Left.Dot(axis)))/2;
        return ahead.F.Dot(axis)>0 && (ahead.P-behind.P).Dot(axis)>length/2+extent+0.1;
    }

    internal void WatchMotion(RaceEntry c,Motion m){
        if(c.Pit>=PitPhase.Inbound || Ticks<=c.Launch){c.MotionTicks=0;c.CleanTicks=0;c.PoorWindows=0;c.Realigning=false;return;}
        if(c.MotionTicks==0){
            c.WindowS=c.S;c.WindowX=c.Pose.P.X;c.WindowZ=c.Pose.P.Z;c.WindowTravel=0;c.WindowYaw=0;
        }
        c.WindowTravel+=(m.Pose.P-c.Pose.P).Norm;
        c.WindowYaw+=Math.Abs(Math.Atan2(c.Pose.F.Cross(m.Pose.F),c.Pose.F.Dot(m.Pose.F)));
        c.MotionTicks++;
        if(c.Disturbed || c.MotionTicks>=90){
            var frame=c.Reference?.Final!=null && c.FollowingReference && !c.Disturbed ? At(c,m.S) : Course.Frame(m.S,0);
            double aligned=m.Pose.F.Dot(frame.F);
            double error=(m.Pose.P-frame.P).Norm;
            bool tracking=aligned>.83 && error<2.5 && m.Speed>.6 && m.S>c.S;
            c.CleanTicks=tracking?Math.Min(120,c.CleanTicks+1):0;
            if(c.Realigning && c.CleanTicks>=48){c.Realigning=false;}
            if(c.MotionTicks>=90){
                double net=(m.Pose.P-new V(c.WindowX,c.WindowZ)).Norm;
                bool circling=c.WindowYaw>1.9 && net<c.WindowTravel*.6;
                bool stranded=c.Recovering && error>2.5 && aligned<.85 && net<.7;
                bool wandering=c.WindowTravel>1 && c.WindowYaw>.65 && (aligned<.4 || error>2.5) &&
                    (m.S-c.WindowS<.65*c.WindowTravel || net<c.WindowTravel*.75);
                c.PoorWindows=wandering?Math.Min(2,c.PoorWindows+1):0;
                if(c.PoorWindows>=2 || (circling && (aligned<.65 || error>2 || m.S-c.WindowS<1)) || stranded){
                    c.Realigning=true;c.CleanTicks=0;
                }
            }
        }
        if(c.MotionTicks>=90)c.MotionTicks=0;
    }

    private void Commit(RaceEntry c,Motion m,bool contact)
    {
        if(c.Inactive)return;
        if(TestRules?.FreezeWear!=true && c.Tyre!=null && m.Speed>=0 && c.Speed>=0){
            double dt=TimeTrial.StepSeconds;
            double mean=(m.Speed+c.Speed)*0.5;
            double longitudinal=contact || struck[c.Id]?0:(m.Speed-c.Speed)/dt+c.Handling.DragDeceleration(mean,c.Air);
            double yaw=Math.Atan2(c.Pose.F.Cross(m.Pose.F),c.Pose.F.Dot(m.Pose.F));
            c.Tyre.Roll((m.Pose.P-c.Pose.P).Norm,longitudinal,mean*yaw/dt,c.Handling.Grip(mean,1,c.Air),
                Version>=SimulationVersion.DriverBalance?c.Driver:null,c.Join is {Side: not 0}?c.Driver?.Profile.Aggression??0:0,c.PaceMode,Version>=SimulationVersion.GrandPrix,c.Handling.ScrubPercent);
        }
        if(!c.Reversing && m.S>c.S && (c.TrailCount==0 || c.S-c.Trail[(c.TrailHead+c.Trail.Length-1)%c.Trail.Length].S>=0.25)){
            c.Trail[c.TrailHead]=new(c.S,c.Pose.P.X,c.Pose.P.Z,c.Pose.F.X,c.Pose.F.Z);
            c.TrailHead=(c.TrailHead+1)%c.Trail.Length;c.TrailCount=Math.Min(c.TrailCount+1,c.Trail.Length);
        }
        if(c.Reversing && c.TrailCount>0){
            int i=(c.TrailHead+c.Trail.Length-1)%c.Trail.Length;
            if(m.S<=c.Trail[i].S+1e-9){c.TrailHead=i;c.TrailCount--;}
        }
        if(struck[c.Id] && !contact){
            if(Ticks>=c.ImpactUntil){c.Contacts++;NoteTouch(c,ranInto);}
            c.ImpactUntil=Ticks+60;
        }
        if(contact && !c.Recovering){
            c.Recovering=true;c.ContactAt=c.S;c.Contacts++;NoteTouch(c,struck[c.Id]?ranInto:stoppedBy);
            Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,-1,"motion",0,DecisionReason.RecoveryStarted));
        }
        if(Course.Gravel!=null && c.Pit<PitPhase.Inbound){
            bool outside=!Course.Track.Fits(m.Pose.P,m.Pose.F);
            if(outside && !c.OnGravel)c.Excursions++;
            if(outside || c.OnGravel){
                if(!c.Reversing)m=m with {S=Math.Clamp(m.S,c.S,c.S+(m.Pose.P-c.Pose.P).Norm)};
                if(!outside){c.FollowingReference=false;c.From=c.To=0;c.Cooldown=90;}
            }
            c.OnGravel=outside;
        }
        bool wasRealigning=c.Realigning;
        WatchMotion(c,m);
        if(!wasRealigning && c.Realigning)Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,-1,"motion",0,DecisionReason.RealignmentStarted));
        if(c.Recovering && !c.Realigning && m.S>c.ContactAt+Course.Track.BodyLength && c.CleanTicks>=36){
            c.Recovering=false;c.Recoveries++;
            Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,-1,"motion",0,DecisionReason.RecoveryEnded));
        }
        if(m.S==c.S && Ticks>c.Launch)c.Wait++;else c.Wait=0;
        if(c.TransitionLimits!=null && (m.S>=c.End || c.Disturbed))c.TransitionLimits=null;
        if(c.Reversing && (m.S<=c.RetreatTo+1e-6 || c.Wait>=18))
        {
            c.Reversing=false;c.LeavingTrajectory=false;
            var frame=Course.Track.Geometry(m.S);
            c.From=Math.Clamp((m.Pose.P-frame.P).Dot(frame.Velocity.Unit.Left)/Math.Max(.1,Course.Spread(m.S)),-2,2);
            c.FollowingReference=false;c.To=0;c.Begin=m.S;c.End=m.S+7;
            c.Cooldown=180;
        }
        if(roadStopped[c.Id])c.RoadBlocks=Math.Min(1000,c.RoadBlocks+1);
        else if(m.Speed>1)c.RoadBlocks=0;
        if(c.Pit<PitPhase.Inbound && !c.Reversing && ((c.Recovering || c.Realigning || roadStopped[c.Id]) && c.Wait>=50 || c.RoadBlocks>=12) && !(c.Realigning && m.Speed>.15) && (Ticks+c.Id*7)%43==0)
        {
            // A close queue can still leave enough room to unwind a corner.
            // Limit the retreat to clear physical space behind this footprint.
            double distance=1.6;
            while(distance>=.1){
                var back=new BodyPose(c.Pose.P-c.Pose.F*distance,c.Pose.F);
                if(!Cars.Any(o=>o!=c && !o.Inactive && BodyContact.Conflicts(c.Pose,back,o.Pose,o.Pose,
                    Course.Track.BodyWidth,Course.Track.BodyLength)))break;
                distance*=.5;
            }
            if(distance>=.1){
                c.RoadBlocks=0;c.Reversing=true;c.RetreatTo=c.S-distance;
                Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,-1,"motion",distance,DecisionReason.RetreatStarted));
                if(!c.Recovering){c.Recovering=true;c.ContactAt=c.S;}
            }
        }
        int g=c.NextGate%3;
        double expected=c.NextGate/3*Course.Track.Length+Course.Track.Checkpoints[g];
        var plane=Course.Track.TimingPlanes[g];
        double before=(c.Pose.P-plane.Point).Dot(plane.Normal),after=(m.Pose.P-plane.Point).Dot(plane.Normal);
        if(m.S>=c.S && Math.Abs(m.S-expected)<Math.Min(4,Course.Track.Length/8) && before<0 && after>=0)
        {
            if(c.GateTimes!=null)c.GateTimes[c.NextGate]=(Ticks-before/(after-before))/60;
            c.NextGate++;
            if(c.NextGate==Laps*3+1)c.Finish=(Ticks-before/(after-before))/60;
        }
        if(Version>=SimulationVersion.GrandPrix){
            double decel=60*(c.Speed-m.Speed);
            c.HardBraking=decel>8?decel:0;
        }
        double measured=Math.Clamp(60*(m.Speed-c.Speed),-10,10);
        c.ObservedAcceleration+=(measured-c.ObservedAcceleration)*0.08;
        if(Diagnostics?.Motion is { } observe)
            SimulationDiagnostics.SampleMotion(observe,Ticks,c.Id,m.S,c.Pose,m.Pose,c.Speed,
                c.Reversing?m.Speed:Math.Max(0,m.Speed),contact,c.Disturbed,!Course.Track.Fits(m.Pose.P,m.Pose.F));
        if(c.Join is {Grid: { } grid} path){
            if(c.S<path.Start+grid.Hold && m.S>=path.Start+grid.Hold)
                Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,-1,"launch-merge",path.Side,DecisionReason.Accepted));
            if(m.S>=path.Start+path.Length){
                c.Join=path with {Grid=null,Braking=null};
                Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,-1,"launch-complete",path.Side,DecisionReason.Accepted));
            }
        }
        if(c.YieldingTraffic && (c.Realigning || c.Reversing ||
            c.Join.Side==0 && m.S>=c.Join.Start+c.Join.Length))c.YieldingTraffic=false;
        if(pitRoutes!=null && m.S>c.S)TimeMainPass(c,m.S);
        c.S=m.S;c.Speed=c.Reversing ? m.Speed : Math.Max(0,m.Speed);c.Pose=m.Pose;
    }

    private sealed record Snapshot(int Ticks,int Left,int Right,int Lapping,RaceEntry[] Cars,double[][] Poses,int[] Order,bool[] LeftAtCrossing,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] SimulationVersion Simulation=SimulationVersion.Legacy,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] int? ServiceSeed=null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] int? ServiceDuration=null,
        [property:JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] TestRaceRules Test=null);

    // Read the discriminator before preparing vehicle-dependent geometry or speed plans.
    internal static bool TryReadVersion(string json,out SimulationVersion version){
        version=SimulationVersion.Legacy;
        try{
            using var doc=JsonDocument.Parse(json);
            if(doc.RootElement.ValueKind!=JsonValueKind.Object)return false;
            if(!doc.RootElement.TryGetProperty("Simulation",out var value))return true;
            if(value.ValueKind!=JsonValueKind.Number || !value.TryGetInt32(out int number))return false;
            version=(SimulationVersion)number;
            return Enum.IsDefined(version);
        }catch(JsonException){return false;}
    }
    public string Save()=>JsonSerializer.Serialize(new Snapshot(Ticks,LeftPasses,RightPasses,LappingPasses,Cars,
        Cars.Select(c=>new[]{c.Pose.P.X,c.Pose.P.Z,c.Pose.F.X,c.Pose.F.Z}).ToArray(),clearOrder,crossedOnLeft,Version,ServiceSeed,FixedServiceTicks,TestRules),Version>=SimulationVersion.PitLane2?RacePersistence.Motion:Json);
    public void Restore(string data)
    {
        Snapshot snapshot;
        try { snapshot=JsonSerializer.Deserialize<Snapshot>(data,Version>=SimulationVersion.PitLane2?RacePersistence.Motion:Json); }
        catch(JsonException e){throw new System.IO.InvalidDataException("Invalid race snapshot JSON",e);}
        int n=Cars.Length;
        if(snapshot?.Simulation!=Version || snapshot.Test!=TestRules || snapshot.Cars?.Length!=n || snapshot.Poses?.Length!=n ||
            snapshot.Order?.Length!=n*n || snapshot.LeftAtCrossing?.Length!=n*n ||
            snapshot.Ticks<0 || snapshot.Left<0 || snapshot.Right<0 || snapshot.Lapping<0)
            throw new System.IO.InvalidDataException("Invalid race snapshot dimensions or clock");
        for(int i=0;i<n;i++)
        {
            var c=snapshot.Cars[i];
            var p=snapshot.Poses[i];
            if(c!=null && (c.BlueFor<0 || c.BlueFor>n || c.BlueFor==i+1 || c.BlueHoldUntil<0 || c.ImpactUntil<0 || c.StallTicks<0 || !double.IsFinite(c.StallAt+c.CoveredTo+c.NextApex+c.RoomUntil) || c.ForcedAt<0 || c.RoomWith<0 || c.RoomWith>n ||
                Version<SimulationVersion.RaceDynamics && (c.BlueFor!=0 || c.BlueHoldUntil!=0)))
                throw new System.IO.InvalidDataException("Invalid blue flag target");
            var join=c?.Join;
            bool invalidJoin=join!=null && (roads==null || !join.Valid || c.DiveMiss is not (>=0 and <=1) || c.DiveLoss is not (>=0 and <1) || !double.IsFinite(c.DiveFrom+c.DiveTo+c.GuardTo) ||
                Version<SimulationVersion.RaceStart && (join.Grid!=null || join.Approach?.Grid!=null));
            if(c?.YieldingTraffic==true && (Version<SimulationVersion.DriverStyles || c.Join==null ||
                c.DefendedAgainst<0 || c.DefendedAgainst==i))throw new System.IO.InvalidDataException("Invalid traffic yield");
            if(c==null || !Enum.IsDefined(c.Pit) || c.Pit!=PitPhase.Track && (Course.Pit==null || !double.IsFinite(c.PitOrigin) || !Enum.IsDefined(c.TargetTyre) || (c.ServiceTicks<0 || c.ServiceTicks>(ModernPits?204:181))) || c.Tyre!=null && (!Enum.IsDefined(c.Tyre.Compound) || c.Tyre.Used<0 || c.Tyre.Used>TyreSet.WearLimit(Version)) || c.Driver!=null && !c.Driver.Valid() || c.GateTimes!=null && c.GateTimes.Length!=3*Laps+1 || invalidJoin || c.Corner!=null && !c.Corner.Valid(n) || c.Trail?.Length!=12 || c.TrailHead<0 || c.TrailHead>=12 || c.TrailCount<0 || c.TrailCount>12 || c.Id!=i || c.DefendedAgainst< -1 || c.DefendedAgainst>=n || c.Model<0 || c.Model>=Models.Length || p?.Length!=4 ||
                !Array.TrueForAll(p,double.IsFinite) || Math.Abs(p[2]*p[2]+p[3]*p[3]-1)>1e-7 ||
                c.NextGate<0 || c.NextGate>Laps*3+1 || (c.Finish>=0)!=(c.NextGate==Laps*3+1) ||
                !double.IsFinite(c.From) || (Version<SimulationVersion.Corridor && Math.Abs(c.From)>2.000001) || Math.Abs(c.To)>2.000001 || c.TransitionLimits!=null && (Version<SimulationVersion.Corridor || c.TransitionLimits.Length<2 || c.TransitionLimits.Any(v=>!double.IsFinite(v) || v<0)) || !double.IsFinite(c.Speed) || Models[c.Model].Legacy && c.Speed>Models[c.Model].MaximumSpeed ||
                c.Speed < -0.91 || c.Speed<0 && !c.Reversing)
                throw new System.IO.InvalidDataException($"Invalid race entry {i}");
        }
        if(snapshot.ServiceDuration is <144 or >204 || !ModernPits && (snapshot.ServiceDuration!=null || snapshot.ServiceSeed!=null))
            throw new System.IO.InvalidDataException("Invalid pit service configuration");
        foreach(var car in snapshot.Cars){
            if(!Enum.IsDefined(car.PaceMode) || Version<SimulationVersion.Endurance && (car.HoldPace || car.PaceMode!=StintPace.Normal))
                throw new System.IO.InvalidDataException("Invalid pace instruction");
            if(car.Tyre!=null){
                if(car.Tyre.AtLine<0 || car.Tyre.AtLine>car.Tyre.Used || !Enum.IsDefined(car.Tyre.LineMode) ||
                   Version<SimulationVersion.Endurance && (car.Tyre.AtLine!=0 || car.Tyre.LineMode!=StintPace.Normal))
                    throw new System.IO.InvalidDataException("Invalid tyre reading");
                car.Tyre.Endurance=Version>=SimulationVersion.Endurance;
            }
            var v=car.Visit;
            if(v==null && ModernPits && !car.Inactive && car.Pit!=PitPhase.Track || v!=null &&
                (!ModernPits || !Enum.IsDefined(v.Task) || !double.IsFinite(v.StartS+v.ArrivalOffset+v.ArrivalSlope) ||
                v.Blocker< -1 || v.Blocker>=n || v.Blocker==car.Id || v.Queue<0 || v.Requested<0 || v.Service<0 ||
                v.WaitingInBay && (Version<SimulationVersion.Endurance || car.Pit!=PitPhase.Outbound || v.Blocker<0) ||
                v.Service>204 || car.Pit==PitPhase.Service && (v.Service<144 || car.ServiceTicks>v.Service)))
                throw new System.IO.InvalidDataException("Invalid pit visit");
        }
        RestoreReservations(snapshot.Cars);
        ServiceSeed=snapshot.ServiceSeed;FixedServiceTicks=snapshot.ServiceDuration;
        if(forecastTicks!=null)Array.Clear(forecastTicks);
        Cars=snapshot.Cars;Ticks=snapshot.Ticks;LeftPasses=snapshot.Left;RightPasses=snapshot.Right;LappingPasses=snapshot.Lapping;
        snapshot.Order.CopyTo(clearOrder,0);snapshot.LeftAtCrossing.CopyTo(crossedOnLeft,0);
        foreach(var c in Cars)
        {
            c.Reference=references[c.Model];
            var p=snapshot.Poses[c.Id];
            c.Pose=new(new(p[0],p[1]),new(p[2],p[3]));
        }
    }
}

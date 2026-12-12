using System;

namespace RimRacing.Core;

public sealed partial class PackRace
{
    private readonly RacecraftRoad[] roads;
    private readonly Motion[][] opponentForecasts;
    private readonly int[] forecastTicks,nearby;
    private const int Horizon=12;
    private static double Interval(int step)=>step<=4?.10:.20;

    private static double FollowingLimit(double gap,double speed,double leaderSpeed,double leaderAcceleration,
        double brake,double length,double caution){
        double usable=Math.Max(0,gap-length-.34-caution);
        double closing=Math.Max(0,speed-leaderSpeed);
        double reaction=.20+.04*Math.Min(2,closing);
        double ahead=Math.Max(0,leaderSpeed+.35*Math.Min(0,leaderAcceleration));
        double head=reaction*brake;
        return Math.Min(Math.Sqrt(head*head+ahead*ahead+2*brake*usable)-head,
            Math.Max(0,ahead+1.6*(gap-length-.30-caution)));
    }

    private double AvailableBrake(RaceEntry car,double v,double k,FollowingAir air=default)=>
        Math.Max(.55,-.78*car.Handling.Forces(Math.Max(.01,v),k,0,1,1,air).Longitudinal);

    private double TrafficCeiling(RaceEntry car,RoadFrame frame,out int rival){
        rival=-1;
        double limit=double.PositiveInfinity;
        if(car.YieldingTraffic && car.DefendedAgainst>=0){
            var opponent=Cars[car.DefendedAgainst];
            limit=YieldLimit(car.S,opponent,opponent.S,opponent.Speed);
            if(double.IsFinite(limit))rival=opponent.Id;
        }
        double horizon=InteractionDistance(car,car.Speed,frame.Curvature,car.Air);
        foreach(var other in Cars){
            if(other==car || other.Inactive || OffMainLine(other))continue;
            double gap=TrafficGap(car,other);
            if(gap<0 || gap>horizon)continue;
            var state=new Motion(car.S,car.Speed,car.Pose);
            var lead=new Motion(other.S,Math.Max(0,other.Speed),other.Pose);
            double bound=NeighborLimit(car,car.Join,state,frame,other,lead,gap,other.Disturbed?.65:0,car.Air);
            if(bound<limit){limit=bound;rival=other.Id;}
        }
        return limit;
    }

    private double YieldLimit(double station,RaceEntry rival,double rivalStation,double speed){
        double gap=Delta(rivalStation-station),length=Course.Track.BodyLength;
        if(rival.Inactive || OffMainLine(rival) || gap<-.80*length || gap>length+1.2)return double.PositiveInfinity;
        // Create a gap behind the overlap partner while following the certified
        // rail, until there is room to merge back under the normal swept checks.
        return Math.Max(2,speed+Math.Clamp(.7*(gap-length-.45),-2.3,0));
    }

    private double InteractionDistance(RaceEntry car,double speed,double curvature,FollowingAir air)=>
        Course.Track.BodyLength+2+.4*speed+speed*speed/(2*AvailableBrake(car,speed,curvature,air));

    private double NeighborLimit(RaceEntry car,TrafficJoin path,Motion state,RoadFrame frame,
        RaceEntry other,Motion lead,double gap,double margin,FollowingAir air=default){
        var road=roads[car.Model];double width=Course.Track.BodyWidth,length=Course.Track.BodyLength;
        // A car can lag its selected line while steering. Reserve its actual nose
        // as well as the predicted cross-section when the rectangles are closing.
        V relative=lead.Pose.P-state.Pose.P;
        double longitudinal=relative.Dot(state.Pose.F);
        double lateral=relative.Dot(state.Pose.F.Left);
        double drift=lead.Speed*lead.Pose.F.Dot(state.Pose.F.Left);
        double sweepWidth=width+.20+.5*length*Math.Abs(state.Pose.F.Cross(lead.Pose.F));
        bool nose=longitudinal>0 && longitudinal<length+.55*state.Speed+1 &&
            Math.Min(Math.Abs(lateral),Math.Abs(lateral+.3*drift))<sweepWidth;
        var cross=road.At(state.S+gap,path);
        double across=(lead.Pose.P-cross.Pose.P).Dot(cross.Pose.F.Left);
        double extent=width+.26+.5*length*Math.Abs(cross.Pose.F.Cross(lead.Pose.F));
        if(!nose && Math.Abs(across)>extent){
            double look=Math.Max(1,.6*Math.Max(state.Speed,lead.Speed));
            var ego=road.At(state.S+gap+look,path).Pose;
            var ahead=other.Join==null?lead.Pose:roads[other.Model].At(lead.S+look,other.Join).Pose;
            double next=(ahead.P-ego.P).Dot(ego.F.Left);
            if(across*next>0 && Math.Abs(next)>width+.35+.5*length*Math.Abs(ahead.F.Cross(ego.F)))
                return double.PositiveInfinity;
        }
        double metres=Math.Max(0,gap*.5*(frame.Scale+cross.Scale));
        if(nose)metres=Math.Min(metres,longitudinal);
        return FollowingLimit(metres,state.Speed,lead.Speed,other.ObservedAcceleration,
            AvailableBrake(car,state.Speed,frame.Curvature,air),length,margin);
    }

    // Shared steering, pedals, friction circle and station integration for a live or isolated car.
    private static Motion DriveRoad(RaceEntry car,Motion state,RoadFrame frame,double cap,double dt,
        out double limit,out double steering,out double feed,out double throttle,TrafficJoin path,FollowingAir air=default){
        double reserve=car.ReferenceSpeedFactor;
        if(air!=default){
            // Adjust the cached braking envelope for the local loss of tyre load and
            // coast deceleration. The straight remains power-limited at the wheels.
            var spec=car.Handling;double v=state.Speed;
            double dry=spec.Grip(v,1),wet=spec.Grip(v,1,air);
            double brake=Math.Min(spec.BrakeForce/spec.Mass,dry)+spec.DragDeceleration(v);
            double local=Math.Min(spec.BrakeForce/spec.Mass,wet)+spec.DragDeceleration(v,air);
            reserve*=Math.Sqrt(Math.Min(wet/dry,local/brake));
        }
        limit=frame.Limit*reserve;
        // The backward envelope is a spatial speed gradient. A car held below
        // it by traffic traverses that gradient more slowly; at rest it is zero.
        feed=BrakeFeed(frame,reserve,state.Speed);
        var pose=frame.Pose;
        steering=TrackingCurvature(state.Pose,pose,state.Speed,frame.Curvature);
        throttle=1;
        if(car.Driver!=null){
            if(car.Handling.Version<SimulationVersion.DriverStyles)
                limit=car.Driver.Demand(limit,car.Handling.PredictedTopSpeed,frame.Curvature);
            else if(!OnGridLine(car))
                (limit,feed,steering,throttle)=car.Driver.Style(limit,feed,frame.Curvature,steering,state.Speed,
                    car.Handling.Version>=SimulationVersion.DriverBalance && path is {Side: not 0}?car.Driver.Profile.Aggression:0);
        }
        if(car.BlueLift && path?.Side==car.Join?.Side)throttle=Math.Min(throttle,.66);
        limit=Math.Min(limit,cap);
        var ahead=new BodyPose(pose.P+pose.F*(.16*frame.Scale),pose.F);
        return DriveStep(state.S,state.Speed,state.Pose,car.Handling,pose,ahead,limit,dt,steering,
            feedForward:feed,throttleLimit:throttle,air:air);
    }

    private static bool OnGridLine(RaceEntry car)=>
        car.Join?.Grid!=null && car.S<car.Join.Start+car.Join.Length;

    private static double BrakeFeed(RoadFrame frame,double reserve,double speed)=>
        frame.Feed*reserve*reserve*Math.Min(1,speed/Math.Max(.01,frame.Limit*reserve));

    private Motion RacecraftMotion(RaceEntry c){
        var frame=roads[c.Model].At(c.S,c.Join);
        int rival=-1;
        double cap=Qualifying?double.PositiveInfinity:TrafficCeiling(c,frame,out rival);
        if(Version>=SimulationVersion.PitLane2)c.TrafficLeader=cap<1 && rival>=0?rival+1:0;
        var source=SpeedLimitSource.Traffic;
        double yellow=YellowDistance(c);
        if(double.IsFinite(yellow)){
            double flag=Math.Sqrt(49+2*AvailableBrake(c,c.Speed,frame.Curvature,c.Air)*yellow);
            if(flag<cap){cap=flag;source=SpeedLimitSource.YellowFlag;}
        }
        if(!ModernPits && c.Pit==PitPhase.Requested && (!ModularPits || c.BayId!=null)){
            double distance=Course.Pit.Entry+c.PitOrigin-c.S;
            double brake=.55*Math.Min(c.Handling.Grip(c.Speed,1),c.Handling.BrakeForce/c.Handling.Mass);
            double entry=Math.Sqrt(10.24+2*brake*Math.Max(0,distance-c.Speed*.4));
            if(entry<cap){cap=entry;source=SpeedLimitSource.PitEntry;}
        }
        var state=new Motion(c.S,c.Speed,c.Pose);
        var motion=DriveRoad(c,state,frame,cap,TimeTrial.StepSeconds,out double limit,out double steering,
            out double feed,out double throttle,c.Join,c.Air);
        int trigger=(rival+1)*4+(frame.Feed< -2?1:0)+(double.IsFinite(yellow)?2:0);
        if(c.TrafficTrigger!=trigger){c.TrafficTrigger=trigger;c.RecheckTraffic=true;}
        if(!double.IsFinite(cap) || limit<cap)source=motion.Inputs.Throttle==1?SpeedLimitSource.ForwardAcceleration:
            frame.Feed<0?SpeedLimitSource.ForwardBraking:SpeedLimitSource.Curvature;
        Trace?.Invoke(c,limit,steering,AvailableBrake(c,c.Speed,steering,c.Air),rival,"proposal");
        var forward=new BodyPose(frame.Pose.P+frame.Pose.F*(.16*frame.Scale),
            (frame.Pose.F+frame.Pose.F.Left*(.16*frame.Scale*frame.Curvature)).Unit);
        return SecureProposal(c,motion,frame.Pose,forward,limit,frame.Curvature,steering,source,rival,feed,throttle);
    }

    private static Motion PredictStep(RaceEntry car,RacecraftRoad road,TrafficJoin path,Motion state,double cap,double dt,FollowingAir air){
        // A .20 s steering interval at 25 m/s can jump an entire apex or
        // overshoot the lateral feedback loop. Split the far samples internally.
        int steps=dt>.11?2:1;
        for(int i=0;i<steps;i++)
            state=DriveRoad(car,state,road.At(state.S,path),cap,dt/steps,out _,out _,out _,out _,path,air);
        return state;
    }

    private Motion[] Opponent(RaceEntry other){
        var samples=opponentForecasts[other.Id];
        if(forecastTicks[other.Id]==Ticks+1)return samples;
        forecastTicks[other.Id]=Ticks+1;
        var state=samples[0]=new(other.S,Math.Max(0,other.Speed),other.Pose);
        var road=roads[other.Model];
        if(ModernPits && other.Pit>=PitPhase.Inbound){
            double s=other.S-other.PitOrigin;
            for(int j=1;j<=Horizon;j++){
                double dt=Interval(j);double v=other.Pit==PitPhase.Service?0:Math.Max(0,Math.Min(state.Speed+.5*dt,VisitRoute(other).Target(s)));
                double ds=v*dt/VisitRoute(other).Scale(s);
                if(other.Pit==PitPhase.Inbound)ds=Math.Min(ds,Math.Max(0,BoxStation(other)-s));
                s+=ds;
                var pose=ds>0?VisitPath(other,s,reserved.TryGetValue(other.Id,out var allocated)?allocated:null):state.Pose;
                samples[j]=state=new(other.PitOrigin+s,ds>0?v:0,pose);
            }
            return samples;
        }
        var join=other.Join??road.Join(other.S,other.Pose,other.Speed,0);
        double time=0;
        for(int j=1;j<=Horizon;j++){
            double dt=Interval(j);time+=dt;
            if(Ticks+time*60>=other.Launch && !other.Reversing && other.Pit!=PitPhase.Service){
                // A recent queue/braking observation constrains the near forecast. The
                // farther estimate returns to the committed path and its upstream brake profile.
                double cap=time<.75 && other.ObservedAcceleration<-.3?
                    Math.Max(0,other.Speed+other.ObservedAcceleration*time):double.PositiveInfinity;
                if(other.YieldingTraffic && other.DefendedAgainst>=0){
                    var partner=Cars[other.DefendedAgainst];
                    cap=Math.Min(cap,YieldLimit(state.S,partner,partner.S+Math.Max(0,partner.Speed)*time,partner.Speed));
                }
                var air=OpponentAir(other,state,time-dt);
                state=PredictStep(other,road,join,state,cap,dt,air);
                if(!Course.DrivingSweep(samples[j-1].Pose,state.Pose))state=samples[j-1] with {Speed=0};
            }
            samples[j]=state;
        }
        return samples;
    }

    private DecisionReason Rollout(RaceEntry car,TrafficJoin path,int neighbors,out double score,out double progress,out int blockedBy,
        int rival=-1,bool yielding=false){
        score=double.NegativeInfinity;
        progress=0;
        blockedBy=-1;
        bool launch=OnGridLine(car);
        bool tactics=Version>=SimulationVersion.DriverStyles && !launch;
        double craft=car.Driver?.Profile.Racecraft??.5;
        double aggression=car.Driver?.Profile.Aggression??.5;
        var state=new Motion(car.S,car.Speed,car.Pose);
        var road=roads[car.Model];
        double risk=0,length=Course.Track.BodyLength,width=Course.Track.BodyWidth;
        for(int j=1;j<=Horizon;j++){
            var frame=road.At(state.S,path);
            double cap=double.PositiveInfinity,dt=Interval(j);
            int leader=-1;
            var air=CandidateAir(car,state,neighbors,j-1);
            double horizon=InteractionDistance(car,state.Speed,frame.Curvature,air);
            for(int i=0;i<neighbors;i++){
                var other=Cars[nearby[i]];var lead=opponentForecasts[other.Id][j-1];
                if(yielding && other.Id==rival)cap=Math.Min(cap,YieldLimit(state.S,other,lead.S,lead.Speed));
                double gap=Delta(lead.S-state.S);
                if(gap<0 || gap>horizon)continue;
                double margin=.02*j;
                if(tactics)margin+=craft*.014*j;
                double bound=NeighborLimit(car,path,state,frame,other,lead,gap,margin,air);
                if(bound<cap){cap=bound;leader=other.Id;}
                if(double.IsFinite(bound))risk+=dt*Math.Max(0,length+.65-gap*frame.Scale);

            }
            var next=PredictStep(car,road,path,state,cap,dt,air);
            if(launch && leader>=0 && blockedBy<0 && cap<frame.Limit*car.ReferenceSpeedFactor){
                var other=Cars[leader];
                V offset=other.Pose.P-car.Pose.P;
                double lateral=offset.Dot(car.Pose.F.Left);
                double crossing=lateral+.35*other.Speed*other.Pose.F.Dot(car.Pose.F.Left);
                double span=width+.20+.5*length*Math.Abs(other.Pose.F.Cross(car.Pose.F));
                // A later convergence alone does not make a free launch
                // blocked. Check the actual corridor ahead as well as rollout.
                if(offset.Dot(car.Pose.F)>0 && (lateral*crossing<0 || Math.Min(Math.Abs(lateral),Math.Abs(crossing))<span)){
                    var free=PredictStep(car,road,path,state,double.PositiveInfinity,dt,air);
                    if(free.Speed>next.Speed+.05)blockedBy=leader;
                }
            }
            progress=state.S-car.S;
            if(!Course.DrivingSweep(state.Pose,next.Pose))return DecisionReason.Sweep;
            for(int i=0;i<neighbors;i++){
                var f=opponentForecasts[nearby[i]];
                if(BodyContact.Conflicts(state.Pose,next.Pose,f[j-1].Pose,f[j].Pose,width+.06,length+.10))
                    return DecisionReason.Occupied;
            }
            state=next;
        }
        progress=state.S-car.S;
        score=progress+.55*state.Speed-risk;
        if(tactics && !yielding){
            score+=ExitValue(car,path,state,rival,craft);
            score-=risk*(.30+.65*craft-.25*aggression);
        }
        return DecisionReason.Accepted;
    }

    // Compare the next 18 m at equal station. This coarse continuation ranks
    // already safe candidates. It neither advances the forecast nor certifies a pass.
    private double ExitValue(RaceEntry car,TrafficJoin path,Motion state,int rival,double craft){
        var road=roads[car.Model];
        double speed=state.Speed,seconds=0,convergence=0,queueLoss=0;
        double gap=double.PositiveInfinity,side=0;
        Motion other=default;
        if(rival>=0){
            other=opponentForecasts[rival][Horizon];
            gap=Delta(other.S-state.S);
            var frame=road.At(state.S,path).Pose;
            side=(other.Pose.P-road.At(state.S+gap,path).Pose.P).Dot(frame.F.Left);
        }
        for(int i=1;i<=3;i++){
            double distance=6*i;
            var frame=road.At(state.S+distance,path);
            double metres=6*Math.Clamp(frame.Scale,.55,1.6);
            double accel=Math.Clamp(car.Handling.EngineForce(speed)/car.Handling.Mass-car.Handling.DragDeceleration(speed),0,4);
            double end=Math.Min(frame.Limit*car.ReferenceSpeedFactor,Math.Sqrt(speed*speed+2*accel*metres));
            double segmentTime=2*metres/Math.Max(4,speed+end);
            if(Version>=SimulationVersion.RaceDynamics && rival>=0 && gap>=0 && gap<state.Speed*1.5+3){
                // Price continued following when the 2 s rollout ends behind a queue.
                // Recheck lateral clearance after each 6 m and use the rival's committed rail.
                var leader=Cars[rival];double target=other.S+distance;
                var lead=leader.Join==null?roads[leader.Model].Sample(target,0):roads[leader.Model].At(target,leader.Join);
                var aligned=road.At(state.S+gap+distance,path);
                double lateral=Math.Abs((lead.Pose.P-aligned.Pose.P).Dot(aligned.Pose.F.Left));
                if(lateral<Course.Track.BodyWidth+.25){
                    double v=Math.Min(other.Speed,lead.Limit*leader.ReferenceSpeedFactor);
                    double closing=Math.Max(0,end-v);
                    double available=Math.Max(0,gap-Course.Track.BodyLength-.35);
                    queueLoss+=Math.Max(0,closing*segmentTime-available);
                    gap=Math.Max(Course.Track.BodyLength+.35,gap-closing*segmentTime);
                }
            }
            seconds+=segmentTime;
            speed=end;
            if(rival>=0 && path.Side!=0 && Math.Abs(gap)<2*Course.Track.BodyLength){
                var otherCar=Cars[rival];
                var otherRoad=roads[otherCar.Model];
                var opponent=otherCar.Join==null?otherRoad.Sample(other.S+distance,0):otherRoad.At(other.S+distance,otherCar.Join);
                double offset=(opponent.Pose.P-frame.Pose.P).Dot(frame.Pose.F.Left);
                if(offset*side<=0 || Math.Abs(offset)<Course.Track.BodyWidth+.25)
                    convergence+=Math.Max(0,1-Math.Abs(gap)/(2*Course.Track.BodyLength));
            }
        }
        double lost=seconds*Math.Max(5,state.Speed)-18;
        return -Math.Min(6,queueLoss)-.26*Math.Clamp(lost,-6,10)-(.28+.54*craft)*convergence;
    }

    private void PlanTraffic(RaceEntry c,bool caution){
        var road=roads[c.Model];
        if(c.Join==null){
            var slot=Course.Slots[c.Id];
            bool atGrid=!Qualifying && c.S==slot.S && c.Pose==slot.Pose;
            if(atGrid && Version>=SimulationVersion.RaceStart)
                c.Join=road.Launch(c.S,c.Pose,c.Handling);

            int side=0;
            // Retain the legacy join for old snapshots, pit exits or a grid
            // slot too close to a bend to fit a certified launch route.
            if(c.Join==null && !Qualifying && Array.Exists(Cars,o=>o!=c && !o.Inactive && Math.Abs(Delta(c.S-o.S))<16)){
                double distance=(c.Pose.P-road.Sample(c.S,0).Pose.P).Norm;
                foreach(int candidate in TargetsInt){
                    double d=(c.Pose.P-road.Sample(c.S,candidate).Pose.P).Norm;
                    if(d<distance){side=candidate;distance=d;}
                }
            }
            c.Join??=road.Join(c.S,c.Pose,c.Speed,side);
            road.PrepareJoin(c.Join);
            c.FollowingReference=c.Join.Side==0;
            if(atGrid && Diagnostics?.Decision is { } observe){
                observe(new(Ticks,c.Id,-1,c.Join.Grid==null?"grid-rail":"launch-line",c.Join.Side,DecisionReason.Accepted));
                if(c.Join.Grid?.Hold==0)observe(new(Ticks,c.Id,-1,"launch-merge",c.Join.Side,DecisionReason.Accepted));
            }
        }
        if(Qualifying || c.Reversing || c.Realigning || c.OnGravel || c.Pit!=PitPhase.Track && !(ModernPits && c.Visit?.Task==PitTask.Requested) || Ticks<c.Launch)return;
        if(c.YieldingTraffic && c.Join.Side==0)return;
        bool launch=OnGridLine(c);
        bool tactics=Version>=SimulationVersion.DriverStyles && !launch;
        double craft=c.Driver?.Profile.Racecraft??.5;
        double aggression=c.Driver?.Profile.Aggression??.5;
        // Tick-indexed and staggered. An immediate contact or lost rival interrupts commitment.
        bool eventCheck=c.RecheckTraffic && Ticks>=c.NextCornerCheck;
        int phase=(Ticks+7*c.Id)%15;
        if((Ticks<c.NextCornerCheck || phase!=0 && !eventCheck) && !(c.Wait==1 && c.Recovering))return;
        c.NextCornerCheck=Ticks+Math.Min(8,15-phase);c.RecheckTraffic=false;
        int neighbors=0;RaceEntry rival=null;double nearest=double.PositiveInfinity;
        foreach(var o in Cars){
            if(o==c || o.Inactive || OffMainLine(o))continue;
            double d=Delta(o.S-c.S);
            if(Math.Abs(d)>Math.Max(15,Math.Max(c.Speed,o.Speed)*2.6+4))continue;
            nearby[neighbors++]=o.Id;
            double rank=Math.Abs(d)+(d< -Course.Track.BodyLength?5:0);
            if(tactics)rank-=craft*Math.Clamp(Math.Sign(d)*(c.Speed-o.Speed)*.55,-2.5,2.5);
            if(rank<nearest){rival=o;nearest=rank;}
        }
        if(launch && (caution || rival==null))return;
        bool blue=!launch && !caution && c.BlueFor>0 && !c.YieldingTraffic;
        if(blue){
            var lapper=Cars[c.BlueFor-1];
            // A same-lap car already alongside keeps its normal collision and tactical priority.
            if(rival==null || rival==lapper || Math.Abs(Delta(rival.S-c.S))>Course.Track.BodyLength+1)
                rival=lapper;
            blue=rival==lapper;
        }
        bool engaged=blue || rival!=null && nearest<Math.Max(10,c.Speed*1.55);
        if(!launch && (!engaged && c.Join.Side==0 || c.Speed<1.2 && !(Version>=SimulationVersion.PitLane2 && caution && rival?.IncidentTicks>=42)))return;
        double rivalGap=rival==null?0:Delta(rival.S-c.S);
        bool defend=engaged && rivalGap< -Course.Track.BodyLength && rival.Speed>c.Speed+.3;
        bool attack=engaged && rivalGap>=-Course.Track.BodyLength;
        // Recheck at the normal cadence when a departing leader brakes. Do not
        // abandon an existing side-by-side commitment based on speed alone.
        if(Version>=SimulationVersion.DriverBalance && !launch && attack && c.Join.Side==0 &&
            rivalGap>Course.Track.BodyLength && rival.Speed-c.Speed>3-2*craft &&
            rival.ObservedAcceleration>=-1)
            attack=false;
        if(blue){defend=false;attack=false;}
        bool change=c.Join.Start+c.Join.Length>c.S;
        if(caution){attack=Version>=SimulationVersion.PitLane2 && attack && rival.IncidentTicks>=42 && rival.Speed<1.5;defend=false;}
        if(!blue && !launch && !attack && !defend && !c.YieldingTraffic && (c.Join.Side==0 || engaged))return;
        for(int i=0;i<neighbors;i++)Opponent(Cars[nearby[i]]);
        int id=rival?.Id??-1;
        string label=blue?"blue-yield":defend?"defense":attack?"attack":"rejoin";
        void Log(int side,DecisionReason reason)=>Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,id,label,side,reason));
        DecisionReason EvaluatePath(TrafficJoin path,out double score,out double progress,out int blockedBy){
            score=double.NegativeInfinity;
            progress=0;blockedBy=-1;
            var inspect=road.Inspect(path,c.Speed,c.Handling,engaged && path.Side!=0 && path.Grid==null,out _,c.S);
            if(inspect!=DecisionReason.Accepted)return inspect;
            if(!ReferenceEquals(path,c.Join))road.PrepareJoin(path);
            return Rollout(c,path,neighbors,out score,out progress,out blockedBy,
                c.YieldingTraffic?c.DefendedAgainst:id,c.YieldingTraffic);
        }
        var baseline=EvaluatePath(c.Join,out double best,out double baselineProgress,out int blockedBy);
        if(launch){
            // A nearby car is insufficient: it must actually restrict the
            // straight launch in the shared acceleration/braking rollout.
            if(blockedBy<0)return;
            id=blockedBy;
            label="launch-pass";
            attack=true;defend=false;
        }
        Log(c.Join.Side,baseline==DecisionReason.Accepted?DecisionReason.Baseline:baseline);
        bool urgent=baseline!=DecisionReason.Accepted;
        if(tactics && c.Join.Side!=0 && c.DefendedAgainst>=0 && !c.YieldingTraffic &&
            baseline is DecisionReason.NoRoom or DecisionReason.Occupied or DecisionReason.Sweep){
            var partner=Cars[c.DefendedAgainst];
            double gap=Delta(partner.S-c.S);
            // Give an overlap pair one yielding car. If their noses are
            // effectively level, break the tie by stable grid ID.
            bool giveWay=gap>.25 || gap>=-.25 && c.Id>partner.Id;
            if(giveWay && !(partner.YieldingTraffic && partner.DefendedAgainst==c.Id) &&
                double.IsFinite(YieldLimit(c.S,partner,partner.S,partner.Speed))){
                c.YieldingTraffic=true;
                Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,c.DefendedAgainst,"yield-start",c.Join.Side,baseline));
                forecastTicks[c.Id]=0;
            }
        }
        if(c.YieldingTraffic){
            label="yield-merge";
            attack=false;defend=false;
        }
        if(!urgent && !attack && !defend && !c.YieldingTraffic && c.Join.Side!=0 &&
            (blue && BlueRoom(c,rival,c.Join,Math.Max(c.S,c.Join.Start+c.Join.Length)) ||
             !blue && Ticks<c.BlueHoldUntil))return;
        if(change && !urgent && c.DefendedAgainst==id && !caution && !eventCheck && !c.YieldingTraffic)return;
        TrafficJoin selected=null;
        void Evaluate(TrafficJoin candidate){
            int side=candidate.Side;
            if(blue && !BlueRoom(c,rival,candidate,candidate.Start+candidate.Length)){Log(side,DecisionReason.NoRoom);return;}
            var reason=EvaluatePath(candidate,out double score,out double progress,out _);
            if(launch && reason==DecisionReason.Accepted && progress<baselineProgress+.65)
                reason=DecisionReason.Score;
            if(reason!=DecisionReason.Accepted){Log(side,reason);return;}
            // Differential progress plus exit velocity, cost of changing line, and
            // hysteresis for an already safe commitment. Only scores depend on aggression.
            double commitment=tactics?.32+.42*aggression:.60;
            score-=.30+.12*Math.Abs(candidate.Offset)+(change?commitment:0);
            if(side==0){
                // During the pit handoff, retain the safe exit rail when an
                // occupied racing line would already cost predicted progress.
                if(Version>=SimulationVersion.PitMerge && c.PitStops>0 && Ticks-c.PitExited<=120 && neighbors>0 &&
                    baseline==DecisionReason.Accepted && progress+.10<baselineProgress && !c.YieldingTraffic)return;
                score+=engaged?.35:2.5;
            }
            if(defend && side==Math.Sign(road.Sample(c.S+Math.Max(4,c.Speed),0).Curvature))score+=.7;
            if(attack && side!=0)score+=(tactics?.24:.20)*aggression;
            double minimum=tactics && side!=0?.15+.55*(1-aggression):.10;
            if(tactics && candidate.Approach!=null)minimum+=.30;
            if(Version>=SimulationVersion.DriverBalance && attack && side!=0 && rival!=null && !launch){
                double closing=c.Speed-rival.Speed;
                minimum+=craft*Math.Clamp(.25-.35*closing,-.45,.45);
            }
            if(!c.YieldingTraffic && !(blue && selected==null) && score<=best+minimum){Log(side,DecisionReason.Score);return;}
            best=score;selected=candidate;
        }
        foreach(int side in Choices)
            if((launch || side!=c.Join.Side) && (side==0 || attack || defend || blue))
                Evaluate(road.Join(c.S,c.Pose,c.Speed,side));
        // When covered on entry, carry the existing approach into the bend and
        // change direction for the exit. The queued join is part of the snapshot.
        double bend=road.Sample(c.S+4,0).Curvature;
        if(!launch && attack && rivalGap>0 && !change && Math.Abs(bend)>.025){
            int inside=Math.Sign(bend);
            if(c.Join.Side!=inside){
                double pivot=c.S+Math.Clamp(.48*c.Speed,3,8);
                var entry=road.At(pivot,c.Join).Pose;
                var switchback=road.Join(pivot,entry,c.Speed,inside) with {
                    Approach=c.Join.Approach==null?c.Join:c.Join with {Approach=null}};
                Evaluate(switchback);
            }
        }
        if(selected==null)return;
        if(blue)c.BlueHoldUntil=Ticks+90;
        if(selected.Approach!=null)label="switchback";
        Log(selected.Side,DecisionReason.Accepted);
        c.Join=selected;c.Changes++;c.LastDecision=Ticks;c.LastChange=c.S;
        if(!c.YieldingTraffic)c.DefendedAgainst=id;
        c.FollowingReference=selected.Side==0;
        if(defend)c.Defenses++;
        forecastTicks[c.Id]=0; // later IDs see the accepted path this tick
    }
    private static readonly int[] TargetsInt={-1,1};
    private static readonly int[] Choices={0,-1,1};
}

using System;

namespace RimRacing.Core;

public sealed partial class PackRace
{
    private readonly RacecraftRoad[] roads;
    private readonly Motion[][] opponentForecasts;
    private readonly int[] forecastTicks,forecastDepth,nearby;
    private readonly Motion[] rivalReply;
    private const int Horizon=12,LongHorizon=18;
    private static double Interval(int step)=>step<=4?.10:.20;

    private static double FollowingLimit(double gap,double speed,double leaderSpeed,double leaderAcceleration,
        double brake,double length,double caution,double reading=0,double slowing=0,double delay=.20,double floor=0){
        double usable=Math.Max(0,gap-length-.34-caution);
        double closing=Math.Max(0,speed-leaderSpeed);
        double reaction=delay+.04*Math.Min(2,closing);
        double ahead=Math.Max(0,leaderSpeed+.35*Math.Min(0,leaderAcceleration));
        // Braking consumes time AND road. The former projection assumed
        // a lower future leader speed without crediting any travel. Bound
        // that travel by a full stop at the stronger measured deceleration.
        if(reading>0 && leaderAcceleration<0){
            double stopping=leaderSpeed*Math.Sqrt(brake/Math.Max(brake,-leaderAcceleration));
            ahead=Math.Min(stopping,ahead+reading*Math.Max(0,stopping-ahead));
        }
        double head=reaction*brake;
        // t at the current braking demand, then a full stop. Credit only
        // deceleration already observed AND still requested by the line.
        double residual=slowing<=0?head:reaction*(brake-Math.Min(brake*.90,slowing*reading));
        // Policy 9. The car ahead keeps rolling at its corner speed, so only the
        // speed above that has to be lost within the gap. Zero is a full stop.
        floor=Math.Min(floor,ahead);
        if(floor>0){
            double over=ahead-floor;
            return Math.Min(floor+Math.Sqrt(head*residual+over*over+2*brake*usable)-residual,
                Math.Max(0,ahead+1.6*(gap-length-.30-caution)));
        }
        return Math.Min(Math.Sqrt(head*residual+ahead*ahead+2*brake*usable)-residual,
            Math.Max(0,ahead+1.6*(gap-length-.30-caution)));
    }

    // Policy 9. A driver in a queue may have to stop at any moment, so only a
    // leader with an open road is trusted to keep its corner speed.
    private void SampleQueues(){
        foreach(var c in Cars){
            c.RoadClear=false;
            if(c.Inactive || c.OnGravel || c.Pit!=PitPhase.Track || OnGridLine(c))continue;
            double reach=InteractionDistance(c,c.Speed,roads[c.Model].Sample(c.S,0).Curvature,c.Air);
            c.RoadClear=true;
            foreach(var o in Cars){
                if(o==c || o.Inactive)continue;
                double gap=Delta(o.S-c.S);
                if(gap>=0 && gap<reach){c.RoadClear=false;break;}
            }
        }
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
            // On the inside of a hairpin the way along the line can be twice the
            // real distance. Do not lose sight of a car right in front.
            if(gap<0 || gap>horizon && !(WeekendPolicy>=8 && gap<2*horizon &&
                (other.Pose.P-car.Pose.P).Norm<Course.Track.BodyLength+2))continue;
            var state=new Motion(car.S,car.Speed,car.Pose);
            var lead=new Motion(other.S,Math.Max(0,other.Speed),other.Pose);
            double bound=NeighborLimit(car,car.Join,state,frame,other,lead,gap,other.Disturbed?.65:0,car.Air);
#if S8_LAB
            if(LabSettings.Current.ClearModel>0)
                bound=TrialClearance(car,other,state,lead,gap,bound);
#endif
            if(Version>=SimulationVersion.GrandPrix && car.Pit==PitPhase.Track && other.Pit==PitPhase.Requested &&
                other.Visit?.Task==PitTask.Preparing &&
                (car.Speed>other.Speed+1 || other.Visit.Deferred && gap>=Course.Track.BodyLength) &&
                CrossingEntry(car,other,gap)){
                // A car already clear of our nose and signalling a second
                // approach needs room to cross. Preserve the entry clearance
                // when coming out of a bend, even before the speed differential
                // becomes obvious. Never request a gap from an overlap partner.
                double margin=other.Visit.Deferred && gap>=Course.Track.BodyLength?1.5:.4;
                bound=Math.Min(bound,FollowingLimit(gap,car.Speed,other.Speed,other.ObservedAcceleration,
                    AvailableBrake(car,car.Speed,frame.Curvature,car.Air),Course.Track.BodyLength,margin));
            }
            if(other.Pit==PitPhase.Requested && other.Visit?.Task==PitTask.Preparing &&
               car.Pit==PitPhase.Track && Version>=SimulationVersion.GrandPrix){
                if(WeekendPolicy>=2)bound=PitApproachLimit(car,other,gap,frame,bound);
#if S8_LAB
                else bound=TrialEntryFollowing(car,other,gap,frame,bound);
#endif
            }
#if S8_LAB
            if(WeekendPolicy>=2 && other.Pit==PitPhase.Requested && other.Visit?.Task==PitTask.Preparing)
                bound=TrialSignal(car,other,gap,frame,bound);
#endif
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
        // During the grid release both rows can converge before either
        // car reaches the settled racing line. Reserve the other's exit
        // early, while braking can still clear its rear corner.
        bool merging=Version>=SimulationVersion.GrandPrix && (OnGridLine(car) || OnGridLine(other)) &&
            longitudinal>0 && longitudinal<length+.52*state.Speed &&
            (lateral*drift<0 && Math.Abs(lateral)<sweepWidth+Math.Min(.85,.42*Math.Abs(drift)) ||
             state.Speed>lead.Speed+1 && Math.Abs(lateral)<sweepWidth+.42);
        // A launch rail can end while the car that just passed is
        // still beside us. Keep the clearance deadline until both cars
        // on the same rail can finish the merge without touching.
        if(Version>=SimulationVersion.GrandPrix && path?.Side==0 && other.Join?.Side==0 &&
            longitudinal>0 && longitudinal<length+.35 && lead.Speed>state.Speed+1 &&
            lateral*drift<0 && Math.Abs(lateral)<sweepWidth+Math.Min(.62,.40*Math.Abs(drift)) &&
            car.Pit==PitPhase.Track && other.Pit==PitPhase.Track)merging=true;
        // Launch joins can be released before the two rows have separated.
        // Until the first split, keep a half-second lateral lookahead for
        // converging cars with different speeds, including a yielding car
        // whose chosen side no longer carries a grid marker.
        if(Version>=SimulationVersion.GrandPrix && car.NextGate<=1 && other.NextGate<=1 &&
            car.Pit==PitPhase.Track && other.Pit==PitPhase.Track && longitudinal>0 &&
            longitudinal<length+.52*state.Speed && lateral*drift<0 && Math.Abs(drift)>.45 &&
            Math.Abs(lateral)<sweepWidth+Math.Min(.9,.52*Math.Abs(drift)) &&
            (Math.Abs(state.Speed-lead.Speed)>1 || car.YieldingTraffic))merging=true;
        if(merging)nose=true;
        bool tangent=!merging && nose && Version>=SimulationVersion.Endurance && Math.Abs(lateral)>sweepWidth &&
            lateral*across>0 && lead.Speed>4 && state.Speed>4 && !other.Disturbed && !car.Disturbed &&
            other.Join!=null && other.Join.Side!=path.Side && other.Pit==PitPhase.Track && car.Pit==PitPhase.Track;
        if((!nose || tangent) && Math.Abs(across)>extent &&
            !(Version>=SimulationVersion.Endurance && other.Pit>=PitPhase.Inbound &&
              ConvergingPit(other,lead.S,car,path,state.S+gap,Math.Clamp(.9*state.Speed,7,24)))){
            double look=Math.Max(1,.6*Math.Max(state.Speed,lead.Speed));
            var ego=road.At(state.S+gap+look,path).Pose;
            var ahead=other.Join==null?lead.Pose:roads[other.Model].At(lead.S+look,other.Join).Pose;
            double next=(ahead.P-ego.P).Dot(ego.F.Left);
            if(across*next>0 && Math.Abs(next)>width+.35+.5*length*Math.Abs(ahead.F.Cross(ego.F)) &&
                (!nose || ClearOnBend(car,path,state,other,lead,air)))
                return double.PositiveInfinity;
        }
        double metres=Math.Max(0,gap*.5*(frame.Scale+cross.Scale));
        if(Version>=SimulationVersion.Endurance && gap>length && path is {Side:0} &&
            state.S>=path.Start+path.Length)
            metres=references[car.Model].Final.DistanceBetween(state.S,state.S+gap);
        if(nose)metres=Math.Min(metres,longitudinal);
        // In a hairpin the straight distance to a crawling car is what counts,
        // not the longer way along the line.
        bool crawl=WeekendPolicy>=8 && state.Speed<6 && (nose || longitudinal>.6*length);
        if(crawl)metres=Math.Min(metres,relative.Norm);
        double speed=lead.Speed;
        if(Version>=SimulationVersion.Endurance && nose && longitudinal<1.7*length &&
            lateral*drift<0 && Math.Abs(lateral)<sweepWidth+Math.Abs(drift)*.3){
            // The car cutting across our bow only vacates longitudinal
            // road at the component of its speed along our heading.
            speed*=Math.Clamp(state.Pose.F.Dot(lead.Pose.F),0,1);
        }
        double reading=Version>=SimulationVersion.Endurance && !other.Disturbed && speed>4 &&
            !OffMainLine(other) && metres>length+.5?.40+.6*(car.Driver?.Profile.Racecraft??.5):0;
        double brake=AvailableBrake(car,state.Speed,frame.Curvature,air);
        // Weekend policy 11. Closing on a slower car into a bend, the tyres soon have to turn as
        // well and leave less for the brakes, least of all in the wet. When what is left there
        // cannot take off the difference in speed, plan with that instead of the present brakes.
        if(WeekendPolicy>=11 && state.Speed>lead.Speed+1 && state.Speed>5){
            double closing=state.Speed-lead.Speed,need=closing*closing/(2*Math.Max(.1,metres-length-.34));
            double left=AvailableBrake(car,.5*(state.Speed+lead.Speed),road.At(state.S+.5*gap,path).Curvature,air);
            if(need>left)brake=Math.Min(brake,left);
        }
        if(merging)margin+=.32;
        // Follow closer only a car that is racing normally. One that is giving
        // way or merging can brake at any moment.
        bool close=WeekendPolicy>=8 && !merging && !car.YieldingTraffic && !other.YieldingTraffic && !other.Disturbed && !car.Disturbed &&
            car.Pit==PitPhase.Track && other.Pit==PitPhase.Track && state.Speed>5 && speed>5;
        double floor=0;
        if(close && WeekendPolicy>=9 && other.RoadClear && car.BlueFor==0 && other.BlueFor==0 && (Marshal==null || Marshal.Flag==MarshalFlag.Green)){
            // Braking is expected where the line asks for it. Anything harder
            // is a surprise, and the car behind prepares for a full stop again.
            var theirs=roads[other.Model];
            if(other.HardBraking==0 || -theirs.Sample(lead.S,0).Feed>=RaceMoves.Expected*other.HardBraking)
                floor=Math.Min(speed,theirs.Slowest(lead.S)*other.ReferenceSpeedFactor*(RaceMoves.Trust+RaceMoves.TrustSkill*(car.Driver?.Profile.Racecraft??.5)));
        }
        double limit=FollowingLimit(metres,state.Speed,speed,other.ObservedAcceleration,
            brake,length,margin,reading,
            Math.Min(-car.ObservedAcceleration,-frame.Feed),close?RaceMoves.Reaction:.20,floor);
        // Let a car ahead clear before moving off, instead of matching its
        // speed inside the gap.
        if(crawl && metres<length+.3)limit=Math.Min(limit,Math.Max(0,speed+5*(metres-length-.3)));
        // The smoothed observation saturates at 10 m/s². In a full stop a
        // high-load car can brake much harder than the car behind. Compare
        // the latter's reserved braking budget with v² / (2 * clear road),
        // crediting only the distance at the leader's last measured rate.
        // DriveRoad tracks a traffic target at 7/s. The 12% response margin
        // cannot exceed the existing tyre, pedal and steering limits.
        if(Version>=SimulationVersion.GrandPrix && other.HardBraking>0 && state.Speed>4 &&
            (nose || Math.Abs(across)<extent)){
            double room=Math.Max(0,metres-length-.34-margin)+(speed*speed-floor*floor)/(2*other.HardBraking);
            double required=(state.Speed*state.Speed-floor*floor)/(2*Math.Max(.1,room));
            if(required>brake){
                double demand=Math.Min(required*1.12,brake/.78);
                limit=Math.Min(limit,Math.Max(0,state.Speed-demand/7));
            }
        }
        if(Version>=SimulationVersion.Endurance && lateral*drift<0 && longitudinal<length+.4 && state.Speed>3 &&
            (merging || car.YieldingTraffic && car.DefendedAgainst==other.Id ||
             path?.Grid!=null && path.Side==other.Join?.Side && state.S<path.Start+path.Length && nose ||
             nose && longitudinal>.5*length && Math.Abs(drift)>1 && lead.Speed>state.Speed+1 &&
             Math.Abs(across)<extent && Math.Abs(lateral)<sweepWidth+.4)){
            // A side-by-side merge has a deadline. Use the closing component
            // across our nose and the remaining body length to be cleared.
            double window=Math.Clamp((Math.Abs(lateral)-sweepWidth)/Math.Abs(drift),.12,.55);
            double ahead=lead.Speed*Math.Clamp(state.Pose.F.Dot(lead.Pose.F),0,1)+.2*Math.Min(0,other.ObservedAcceleration);
            limit=Math.Min(limit,Math.Max(2,ahead-Math.Min(8,(length+.4-longitudinal)/window)));
        }
        // The longitudinal order can swap twice in a bend. When a yield
        // is already in progress and a faster car is drawing clear, a
        // straight tangent can hide the tightening gap at the rear axle.
        if(Version>=SimulationVersion.Endurance && other.Join!=null && longitudinal>0 &&
           longitudinal<length+.35 && lead.Speed>state.Speed && state.Speed>3 &&
           (car.YieldingTraffic || other.BlueFor>0 && path.Side!=other.Join.Side) &&
           car.Pit==PitPhase.Track && other.Pit==PitPhase.Track &&
           !ClearOnBend(car,path,state,other,lead,air)){
            double forward=lead.Speed*Math.Clamp(state.Pose.F.Dot(lead.Pose.F),0,1);
            limit=Math.Min(limit,Math.Max(2,forward-(length+.45-longitudinal)/.32));
        }
        return limit;
    }

    // The nose test extrapolates two tangents for .3 s. In a bend these
    // can intersect while both cars are following separate curves. Require
    // actual separation now and downstream, then sweep the same interval
    // with steering and pedals before permitting independent acceleration.
    bool ClearOnBend(RaceEntry car,TrafficJoin path,Motion state,RaceEntry other,Motion lead,FollowingAir air){
        for(int i=0;i<3;i++){
            var a=PredictStep(car,roads[car.Model],path,state,double.PositiveInfinity,.1,air);
            var b=PredictStep(other,roads[other.Model],other.Join,lead,double.PositiveInfinity,.1,other.Air);
            if(BodyContact.Conflicts(state.Pose,a.Pose,lead.Pose,b.Pose,
                Course.Track.BodyWidth+.20,Course.Track.BodyLength+.20))return false;
            state=a;lead=b;
        }
        return true;
    }

    // Shared steering, pedals, friction circle and station integration for a live or isolated car.
    private Motion DriveRoad(RaceEntry car,Motion state,RoadFrame frame,double cap,double dt,
        out double limit,out double steering,out double feed,out double throttle,TrafficJoin path,FollowingAir air=default,
        bool following=false){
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
#if S8_LAB
        reserve*=LabSettings.Current.Envelope;
#endif
        limit=frame.Limit*reserve;
        // The backward envelope is a spatial speed gradient. A car held below
        // it by traffic traverses that gradient more slowly; at rest it is zero.
        feed=BrakeFeed(frame,reserve,state.Speed);
#if S8_LAB
        feed*=LabSettings.Current.BrakeFeed;
#endif
        var pose=frame.Pose;
        steering=TrackingCurvature(state.Pose,pose,state.Speed,frame.Curvature);
        throttle=1;
        if(car.Driver!=null){
            if(car.Handling.Version<SimulationVersion.DriverStyles)
                limit=car.Driver.Demand(limit,car.Handling.PredictedTopSpeed,frame.Curvature);
            else if(!OnGridLine(car))
                (limit,feed,steering,throttle)=car.Driver.Style(limit,feed,frame.Curvature,steering,state.Speed,
                    car.Handling.Version>=SimulationVersion.DriverBalance && path is {Side: not 0} &&
                    (car.Handling.Version<SimulationVersion.Endurance || (car.DefendedAgainst>=0 || !ReferenceEquals(path,car.Join)) && car.BlueFor==0 &&
                     !car.YieldingTraffic)?car.Driver.Profile.Aggression:0,car.PaceMode,car.Handling.Version>=SimulationVersion.GrandPrix);
        }
        // Late braking works the front tyres past the apex. Power comes back
        // later, and a driver with better racecraft loses less of the exit.
        // Nobody, the driver included, sees a mistake coming before it happens.
        if(car.DiveTo>state.S && car.S>=car.DiveFrom){
            if(state.S>=car.DiveFrom){
                throttle*=1-car.DiveLoss;
                double slow=1-RaceMoves.MissDrop*car.DiveMiss;
                limit*=slow;feed*=slow*slow;
            }
        }else if(path is {Approach: {Commit: >1} over} && state.S>=path.Start && state.S<path.Start+RaceMoves.ExitMetres)
            throttle*=1-RaceMoves.CleanLoss(over.Commit,car.Driver?.Profile.Racecraft??.5);
        if(car.BlueLift && path?.Side==car.Join?.Side)throttle=Math.Min(throttle,.66);
        // Limit wheel demand independently. Adding the gradient of the
        // free line to an already lower traffic target brakes twice.
        // The faster 7/s response also fits the .10 s forecast substep.
        if(car.Handling.Version>=SimulationVersion.Endurance && following && cap<limit)
            feed=Math.Min(feed+3*(limit-cap),4*(cap-state.Speed));
        limit=Math.Min(limit,cap);
#if S8_LAB
        if(LabSettings.Current.TurnModel>0 && car.Handling.Version>=SimulationVersion.GrandPrix)
            TestTurn(car,state,frame,path,air,ref limit,ref steering,ref feed);
        else
#endif
        if(WeekendPolicy>=3 && path is {Side: not 0} && state.S>=path.Start+path.Length &&
            frame.Feed<-.25 && state.Speed>=4 && state.Speed>limit && steering*frame.Curvature>0 &&
            state.Speed>frame.Limit*car.ReferenceSpeedFactor)
            steering=ReserveBraking(car.Handling,state.Speed,frame.Curvature,steering,limit,feed,air);
        var ahead=new BodyPose(pose.P+pose.F*(.16*frame.Scale),pose.F);
        return DriveStep(state.S,state.Speed,state.Pose,car.Handling,pose,ahead,limit,dt,steering,
            feedForward:feed,throttleLimit:throttle,air:air);
    }

    // Once even the rail itself asks for all available lateral force, adding
    // steering error can starve the brakes. Trade some yaw for the requested
    // wheel deceleration. Air drag needs no tyre force. DriveStep still owns
    // the actual forces, and a lower traffic target alone cannot trigger this.
    private static double ReserveBraking(CarSpec car,double speed,double bend,double steering,double limit,
        double feed,FollowingAir air){
        double grip=car.Grip(speed,1,air),square=speed*speed;
        if(Math.Abs(bend)*square<grip)return steering;
        double demand=3*(speed-limit)-feed-car.DragDeceleration(speed,air);
        if(demand<=0)return steering;
        double brake=Math.Min(demand,.52*grip);
        double maximum=Math.Sqrt(grip*grip-brake*brake)/square;
        return Math.Clamp(steering,-maximum,maximum);
    }

    private static bool OnGridLine(RaceEntry car)=>
        car.Join?.Grid!=null && car.S<car.Join.Start+car.Join.Length;

    private static double BrakeFeed(RoadFrame frame,double reserve,double speed)=>
        frame.Feed*reserve*reserve*Math.Min(1,speed/Math.Max(.01,frame.Limit*reserve));

    // A periodic braking curve normally includes the bend beyond the line.
    // Release only that demand on a settled, straight final run. A flag,
    // traffic cap or correction in SecureProposal always retains priority.
#if S8_LAB
    internal Action<RaceEntry,double,double> FinishProbe;
#endif
    RoadFrame FinishStraight(RaceEntry c,RoadFrame frame){
        if(!Revised || Qualifying || c.NextGate!=3*Laps || c.Pit!=PitPhase.Track ||
           c.S<c.Join.Start+c.Join.Length || c.Disturbed || c.BlueFor!=0 || frame.Feed>=0)return frame;
        double remaining=Laps*Course.Track.Length+Course.Track.Checkpoints[0]-c.S;
        if(remaining is <0 or >32 || Math.Abs(frame.Curvature)>.003 ||
           c.Pose.F.Dot(frame.Pose.F)<.999 || (c.Pose.P-frame.Pose.P).Norm>.25)return frame;
        var road=roads[c.Model];
        for(double d=0;d<remaining+1;d+=.6){
            var ahead=road.Sample(c.S+d,c.Join.Side);
            if(Math.Abs(ahead.Curvature)>.003 || ahead.Pose.F.Dot(frame.Pose.F)<.999)return frame;
        }
        return frame with {Feed=0,Limit=Math.Max(frame.Limit,c.Handling.PredictedTopSpeed)};
    }

    private Motion RacecraftMotion(RaceEntry c){
        var frame=roads[c.Model].At(c.S,c.Join);
        int rival=-1;
        double cap=Qualifying?double.PositiveInfinity:TrafficCeiling(c,frame,out rival);
#if S8_LAB
        var periodic=frame;
#endif
        if(Version>=SimulationVersion.PitLane2)c.TrafficLeader=cap<1 && rival>=0?rival+1:0;
        var source=SpeedLimitSource.Traffic;
#if S8_LAB
        if(c==BrakeSubject){cap=0;source=SpeedLimitSource.RuleOrSafety;}
#endif
        if(SpeedCaps!=null)cap=Math.Min(cap,SpeedCaps[c.Id]);
        double yellow=YellowDistance(c);
        if(!double.IsFinite(cap) && !double.IsFinite(yellow))frame=FinishStraight(c,frame);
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
        if(Version>=SimulationVersion.Endurance && c.Pit==PitPhase.Requested && c.Visit!=null){
            var route=VisitRoute(c);
            double distance=route.Start+c.PitOrigin-c.S;
            if(distance>=0 && distance<=Math.Max(16,1.8*c.Speed)){
                // Continue the pit braking envelope upstream of commitment.
                // Credit the time it takes the ordinary pedals to follow a
                // falling target, including when starting on an offset rail.
                double initial=.96*route.Target(route.Start)*Math.Min(1,c.ReferenceSpeedFactor);
                double brake=.55*Math.Min(c.Handling.Grip(0,1),c.Handling.BrakeForce/c.Handling.Mass);
                double entry=Math.Sqrt(initial*initial+2*brake*Math.Max(0,distance-c.Speed*.34));
                double slot=EntrySlot(c,route,frame,distance,entry);
#if S8_LAB
                slot=TestApproach(c,route,frame,distance,slot);
                if(slot<Math.Min(entry,cap) && LabSlot!=null && !LabSlot(c))slot=entry;
#endif
                entry=slot;
                if(entry<cap){cap=entry;source=SpeedLimitSource.PitEntry;}
            }
        }
        var state=new Motion(c.S,c.Speed,c.Pose);
        var motion=DriveRoad(c,state,frame,cap,TimeTrial.StepSeconds,out double limit,out double steering,
            out double feed,out double throttle,c.Join,c.Air,source==SpeedLimitSource.Traffic && rival>=0);
#if S8_LAB
        if(FinishProbe!=null && periodic.Feed!=frame.Feed){
            var old=DriveRoad(c,state,periodic,cap,TimeTrial.StepSeconds,out _,out _,out _,out _,c.Join,c.Air);
            FinishProbe(c,old.Inputs.Brake,motion.Inputs.Brake);
        }
#endif
        int trigger=(rival+1)*4+(frame.Feed< -2?1:0)+(double.IsFinite(yellow)?2:0);
        if(c.TrafficTrigger!=trigger){c.TrafficTrigger=trigger;c.RecheckTraffic=true;}
        if(!double.IsFinite(cap) || limit<cap)source=motion.Inputs.Throttle==1?SpeedLimitSource.ForwardAcceleration:
            frame.Feed<0?SpeedLimitSource.ForwardBraking:SpeedLimitSource.Curvature;
#if S8_LAB
        if(LabDemand!=null && source==SpeedLimitSource.Traffic && rival>=0){
            var free=DriveRoad(c,state,frame,double.PositiveInfinity,TimeTrial.StepSeconds,
                out _,out _,out _,out _,c.Join,c.Air);
            LabDemand(c.Id,(free.Speed-motion.Speed)/TimeTrial.StepSeconds);
        }
#endif
        Trace?.Invoke(c,limit,steering,AvailableBrake(c,c.Speed,steering,c.Air),rival,"proposal");
        var forward=new BodyPose(frame.Pose.P+frame.Pose.F*(.16*frame.Scale),
            (frame.Pose.F+frame.Pose.F.Left*(.16*frame.Scale*frame.Curvature)).Unit);
        return SecureProposal(c,motion,frame.Pose,forward,limit,frame.Curvature,steering,source,rival,feed,throttle);
    }

    private Motion PredictStep(RaceEntry car,RacecraftRoad road,TrafficJoin path,Motion state,double cap,double dt,FollowingAir air,bool following=false){
        // A .20 s steering interval at 25 m/s can jump an entire apex or
        // overshoot the lateral feedback loop. Split the far samples internally.
        int steps=dt>.11?2:1;
        for(int i=0;i<steps;i++)
            state=DriveRoad(car,state,road.At(state.S,path),cap,dt/steps,out _,out _,out _,out _,path,air,following);
        return state;
    }

    private Motion[] Opponent(RaceEntry other,int depth=Horizon){
        var samples=opponentForecasts[other.Id];
        if(forecastTicks[other.Id]==Ticks+1 && forecastDepth[other.Id]>=depth)return samples;
        forecastTicks[other.Id]=Ticks+1;forecastDepth[other.Id]=depth;
        var state=samples[0]=new(other.S,Math.Max(0,other.Speed),other.Pose);
        var road=roads[other.Model];
        if(ModernPits && other.Pit>=PitPhase.Inbound){
            double s=other.S-other.PitOrigin;
            var route=VisitRoute(other);
            if(Version>=SimulationVersion.Endurance && other.Pit==PitPhase.Outbound && s>=route.Release){
                // Once released, a car can use its full engine and will
                // continue down the exit rail beyond the last pit sample.
                // Holding its old limiter acceleration understates both
                // its forward reach and its closing angle onto that rail.
                var spec=other.Handling;
                for(int j=1;j<=depth;j++){
                    double dt=Interval(j),v=state.Speed;
                    double accel=spec.EngineForce(v)/spec.Mass-spec.DragDeceleration(v);
                    var frame=s>=route.End?road.Sample(s,route.ExitSide):default;
                    double scale=s>=route.End?frame.Scale:route.Scale(s);
                    double target=s>=route.End?frame.Limit:route.Target(s);
                    double next=Math.Clamp(target*Math.Min(1,other.ReferenceSpeedFactor),
                        Math.Max(0,v-dt*spec.BrakeForce/spec.Mass),v+dt*Math.Max(0,accel));
                    s+=.5*(v+next)*dt/Math.Max(.45,scale);
                    var pose=s>=route.End?road.Sample(s,route.ExitSide).Pose:route.At(s);
                    samples[j]=state=new(other.PitOrigin+s,next,pose);
                }
                return samples;
            }
            for(int j=1;j<=depth;j++){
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
        for(int j=1;j<=depth;j++){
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
        int rival=-1,bool yielding=false,int depth=Horizon,bool contest=false,double apex=double.PositiveInfinity){
        contestLead=double.NegativeInfinity;contestPress=0;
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
        if(contest)rivalReply[0]=opponentForecasts[rival][0];
        for(int j=1;j<=depth;j++){
            if(contest)rivalReply[j]=Reply(Cars[rival],rivalReply[j-1],car,path,state,j);
            var frame=road.At(state.S,path);
            double cap=double.PositiveInfinity,dt=Interval(j);
            int leader=-1;
            var air=CandidateAir(car,state,neighbors,j-1);
            double horizon=InteractionDistance(car,state.Speed,frame.Curvature,air);
            for(int i=0;i<neighbors;i++){
                var other=Cars[nearby[i]];var lead=contest && other.Id==rival?rivalReply[j-1]:opponentForecasts[other.Id][j-1];
                if(yielding && other.Id==rival)cap=Math.Min(cap,YieldLimit(state.S,other,lead.S,lead.Speed));
                double gap=Delta(lead.S-state.S);
                if(gap<0 || gap>horizon)continue;
                double margin=.02*j;
                if(tactics)margin+=craft*.014*j;
#if S8_LAB
                margin*=LabSettings.Current.ForecastMargin;
#endif
                double bound=NeighborLimit(car,path,state,frame,other,lead,gap,margin,air);
                if(bound<cap){cap=bound;leader=other.Id;}
                if(double.IsFinite(bound))risk+=dt*Math.Max(0,length+.65-gap*frame.Scale);

            }
            var next=PredictStep(car,road,path,state,cap,dt,air,leader>=0);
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
                var f=contest && nearby[i]==rival?rivalReply:opponentForecasts[nearby[i]];
                if(BodyContact.Conflicts(state.Pose,next.Pose,f[j-1].Pose,f[j].Pose,width+.06,length+.10))
                    return DecisionReason.Occupied;
            }
            if(contest){
                double lead=-Delta(rivalReply[j].S-next.S);
                if(state.S<apex && next.S>=apex)contestLead=lead;
                // How far the rival has to lift while we are still beside it.
                if(lead<length+.2)contestPress=Math.Max(contestPress,opponentForecasts[rival][j].Speed-rivalReply[j].Speed);
            }
            state=next;
        }
        progress=state.S-car.S;
        score=progress+.55*state.Speed-risk;
        // Position is worth more than the distance itself.
        if(contest && Delta(rivalReply[depth].S-state.S)<-length)score+=RaceMoves.PlaceValue*(.4+aggression);
#if S8_LAB
        score+=(LabSettings.Current.ExitWeight-1)*.55*state.Speed;
#endif
        if(tactics && !yielding){
            score+=ExitValue(car,path,state,rival,craft,contest?rivalReply[depth]:rival>=0?opponentForecasts[rival][depth]:default);
            score-=risk*(.30+.65*craft-.25*aggression);
        }
        return DecisionReason.Accepted;
    }

    // Compare the next 18 m at equal station. This coarse continuation ranks
    // already safe candidates. It neither advances the forecast nor certifies a pass.
    private double ExitValue(RaceEntry car,TrafficJoin path,Motion state,int rival,double craft,Motion other){
        var road=roads[car.Model];
        double speed=state.Speed,seconds=0,convergence=0,queueLoss=0;
        double gap=double.PositiveInfinity,side=0;
        if(rival>=0){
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
        if(WeekendPolicy>=11 && c.YieldingTraffic && c.DefendedAgainst>=0 && OwesRoom(c,Cars[c.DefendedAgainst])==false)StopYielding(c,Cars[c.DefendedAgainst]);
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
#if S8_LAB
        int options=LabSettings.Current.LaneChoice;
        double potential=0;
        if(WeekendPolicy>=3 && (options is >=5 and <=9 or >=12 and <=17) && engaged && !blue && !launch && !caution &&
           !c.YieldingTraffic && !rival.Disturbed && !c.Disturbed && c.Join.Side==0 &&
           c.Pit==PitPhase.Track && rival.Pit==PitPhase.Track &&
           Delta(rival.S-c.S)>Course.Track.BodyLength && c.S>=c.Join.Start+c.Join.Length)
            potential=TrialPotential(c,rival,options);
#endif
        // A car already at the apex can appear very slow to a driver who
        // has not braked yet. Compare speed at the same station before
        // paying for a separate rail. Preserve overlap and incident priority.
        if(Version>=SimulationVersion.Endurance && engaged && !blue && !launch && !caution &&
            !c.YieldingTraffic && !rival.Disturbed){
            double gap=Delta(rival.S-c.S);
            if(gap>Course.Track.BodyLength+2){
                double atLeader=road.Sample(c.S+gap,0).Limit*c.ReferenceSpeedFactor;
                double closing=Math.Max(0,Math.Min(atLeader,c.Speed)-rival.Speed);
#if S8_LAB
                closing=Math.Max(closing,potential);
#endif
                double reach=Course.Track.BodyLength+Math.Max(4,c.Speed*(1.05-.60*craft))+1.25*closing;
                if(gap>reach)engaged=false;
            }else if(gap< -Course.Track.BodyLength-2){
                double atDefender=roads[rival.Model].Sample(c.S,0).Limit*rival.ReferenceSpeedFactor;
                double closing=Math.Max(0,Math.Min(atDefender,rival.Speed)-c.Speed);
                if(-gap>Course.Track.BodyLength+Math.Max(3,c.Speed*.45)+closing*.8)engaged=false;
            }
        }
        if(!launch && (!engaged && c.Join.Side==0 || c.Speed<1.2 && !(Version>=SimulationVersion.PitLane2 && caution && rival?.IncidentTicks>=42)))return;
        double rivalGap=rival==null?0:Delta(rival.S-c.S);
        bool defend=engaged && rivalGap< -Course.Track.BodyLength && rival.Speed>c.Speed+.3;
        bool attack=engaged && rivalGap>=-Course.Track.BodyLength;
        // Recheck at the normal cadence when a departing leader brakes. Do not
        // abandon an existing side-by-side commitment based on speed alone.
        if(Version>=SimulationVersion.DriverBalance && !launch && attack && c.Join.Side==0 &&
#if S8_LAB
            potential<=0 &&
#endif
            rivalGap>Course.Track.BodyLength && rival.Speed-c.Speed>3-2*craft &&
            rival.ObservedAcceleration>=-1)
            attack=false;
        if(blue){defend=false;attack=false;}
        bool change=c.Join.Start+c.Join.Length>c.S;
        if(caution){attack=Version>=SimulationVersion.PitLane2 && attack && rival.IncidentTicks>=42 && rival.Speed<1.5;defend=false;}
        bool near=WeekendPolicy>=8 && RaceMoves.Guard>0 && !blue && !launch && !caution && rivalGap<0 && engaged;
        if(!blue && !launch && !attack && !defend && !c.YieldingTraffic && !near && !(WeekendPolicy>=8 && c.DiveMiss>0 && c.S<c.DiveTo) && (c.Join.Side==0 || engaged))return;
#if S8_TIMING
        Meter?.Phase(LabPhase.Forecast);
#endif
        bool moves=WeekendPolicy>=8 && !launch && !caution && !blue && !c.YieldingTraffic && rival!=null &&
            !rival.Disturbed && !c.Disturbed && rival.Pit==PitPhase.Track && c.Pit==PitPhase.Track;
        RacecraftRoad.Bend corner=default;
        bool turn=moves && road.Ahead(c.S,out corner);
        bool zone=turn && attack && rivalGap>-1 && corner.Apex-c.S<4+RaceMoves.ZoneSeconds*c.Speed;
        // Skill decides how much of the grip a driver uses off the racing line.
        double lineCommit=moves?RaceMoves.LineCommit+RaceMoves.LineSkill*craft:0;
        // Cover the inside once, before braking, if a car is close enough to try
        // it there. Whether a driver does is a matter of temperament.
        bool guard=turn && RaceMoves.Guard>0 && engaged && rivalGap< -Course.Track.BodyLength &&
            rivalGap>-Course.Track.BodyLength-RaceMoves.GuardSeconds*c.Speed && rival.Speed>c.Speed-1.5 && c.S<corner.Entry && corner.Entry-c.S<1.4*c.Speed && c.Speed>corner.Speed+3 &&
            Chance(c,corner.Key,1)<RaceMoves.Guard*(.15+.85*aggression);
        int depth=Horizon;
        for(int i=0;i<neighbors;i++)Opponent(Cars[nearby[i]],depth);
#if S8_TIMING
        Meter?.Phase(LabPhase.AI);
#endif
        int id=rival?.Id??-1;
        string label=blue?"blue-yield":defend?"defense":attack?"attack":"rejoin";
        string move=null;
        void Log(int side,DecisionReason reason)=>Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,id,move??label,side,reason));
        DecisionReason EvaluatePath(TrafficJoin path,out double score,out double progress,out int blockedBy,bool contest=false,double apex=double.PositiveInfinity){
#if S8_LAB
            LabPath?.Invoke(c,path,id);
#endif
#if S8_TIMING
            using var prediction=Meter?.Candidate();
#endif
            score=double.NegativeInfinity;
            progress=0;blockedBy=-1;
            var inspect=road.Inspect(path,c.Speed,c.Handling,engaged && path.Side!=0 && path.Grid==null && !(path.Approach?.Commit>1) && path.Reach==0,out _,c.S);
#if S8_LAB
            if(inspect==DecisionReason.NoRoom && options is >=28 and <=31 && WeekendPolicy>=3 &&
               !caution && !launch && !blue && !c.YieldingTraffic && (attack || options==30 && defend) && rival!=null &&
               TrialFlanks(c,rival,path,neighbors,options)){
                inspect=road.Inspect(path,c.Speed,c.Handling,false,out _,c.S);
                Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,id,"flank-audit",path.Side,inspect));
            }
#endif
            if(inspect!=DecisionReason.Accepted)return inspect;
            if(!ReferenceEquals(path,c.Join)){
                if(path.Approach is { Commit: >1, Braking: null } first)road.PrepareJoin(first);
                road.PrepareJoin(path);
                if(Version>=SimulationVersion.Endurance && BlocksPitRelease(c,path))return DecisionReason.Occupied;
            }
            return Rollout(c,path,neighbors,out score,out progress,out blockedBy,
                c.YieldingTraffic?c.DefendedAgainst:id,c.YieldingTraffic,depth,contest,apex);
        }
        // A dive is one decision: hold it through the apex unless it stops being safe.
        bool diving=moves && c.S<c.Join.Start+2 && c.Join.Approach?.Commit>1;
        var baseline=EvaluatePath(c.Join,out double best,out double baselineProgress,out int blockedBy,diving && rivalGap>-Course.Track.BodyLength*2 && id==c.DefendedAgainst);
        // A driver who covered the inside stays there until the apex.
        if(WeekendPolicy>=8 && c.S<c.GuardTo && c.Join.Side!=0 && !blue && !caution && !c.YieldingTraffic && baseline==DecisionReason.Accepted){
            Log(c.Join.Side,DecisionReason.Baseline);return;
        }
        if(moves && c.DiveMiss>0 && c.S>=c.DiveFrom && c.S<c.DiveTo && c.Join.Approach?.Commit>1 && !diving){
            // Too deep. The car drifts out if nobody is there.
            int inner=c.Join.Side;bool beside=false;
            for(int i=0;i<neighbors;i++)beside|=Math.Abs(Delta(Cars[nearby[i]].S-c.S))<Course.Track.BodyLength+1.5;
            var wide=road.Join(c.S,c.Pose,c.Speed,-inner,1,Math.Min(1.6,.5+c.DiveMiss));
            if(!beside && inner!=0 && EvaluatePath(wide,out _,out _,out _)==DecisionReason.Accepted && !CutsOffRival(c,wide,neighbors,baseline)){
                Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,id,"overrun",wide.Side,DecisionReason.Accepted));
                c.Join=wide;c.Changes++;c.LastDecision=Ticks;c.LastChange=c.S;c.FollowingReference=false;forecastTicks[c.Id]=0;
                return;
            }
        }
        if(diving && baseline==DecisionReason.Accepted){Log(c.Join.Side,DecisionReason.Baseline);return;}
        if(launch){
            // A nearby car is insufficient: it must actually restrict the
            // straight launch in the shared acceleration/braking rollout.
            if(blockedBy<0)return;
            id=blockedBy;
            label="launch-pass";
            attack=true;defend=false;
        }
        Log(c.Join.Side,baseline==DecisionReason.Accepted?DecisionReason.Baseline:baseline);
#if S8_LAB
        LabRating?.Invoke(c,c.Join,id,"keep",best,baselineProgress,best,0);
#endif
        bool urgent=baseline!=DecisionReason.Accepted;
        if(tactics && c.Join.Side!=0 && c.DefendedAgainst>=0 && !c.YieldingTraffic &&
            baseline is DecisionReason.NoRoom or DecisionReason.Occupied or DecisionReason.Sweep){
            var partner=Cars[c.DefendedAgainst];
            double gap=Delta(partner.S-c.S);
            // When level, check which nose is moving ahead. Project both
            // velocities onto the same axis so the tie-break is symmetric.
            if(Version>=SimulationVersion.Endurance && Math.Abs(gap)<=.25 &&
                !partner.Disturbed && c.Pose.F.Dot(partner.Pose.F)>.85){
                var axis=(partner.Pose.F+c.Pose.F).Unit;
                gap+=.20*(partner.Pose.F*partner.Speed-c.Pose.F*c.Speed).Dot(axis);
            }
            // Stable ID only resolves an otherwise indistinguishable tie.
            bool giveWay=gap>.25 || gap>=-.25 && c.Id>partner.Id;
            if(WeekendPolicy>=11 && !partner.Disturbed && OwesRoom(c,partner) is { } owes)giveWay=owes;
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
        double baselineScore=best;
        TrafficJoin selected=null;
#if S8_LAB
        int alternate=0,choice=options==9?2:options<5?options:0;
#endif
        string plan=null;
        // Policy 11. A move the rules forbid is no option, unless the present line cannot be kept.
        bool code=WeekendPolicy>=11 && !launch && !blue && !caution && !c.YieldingTraffic && c.BlueFor==0;
        bool forced=code && urgent && !CanHoldLine(c,baseline,blockedBy),covering=false,bending=false;
        double longScore=double.NaN,bestMove=0,miss=0;
        // Committed moves are judged over a longer forecast, against holding
        // the present line for the same time. Ordinary options keep theirs.
        void Commit(TrafficJoin candidate,string name){
            depth=LongHorizon;
            if(double.IsNaN(longScore)){
                for(int i=0;i<neighbors;i++)Opponent(Cars[nearby[i]],depth);
                var hold=EvaluatePath(c.Join,out longScore,out _,out _);
                if(hold!=DecisionReason.Accepted)longScore=baselineScore;
            }
            Evaluate(candidate,name);
            depth=Horizon;
        }
        void Evaluate(TrafficJoin candidate,string name=null){
            int side=candidate.Side;move=name;
            var first=name=="late-brake"?candidate.Approach:candidate;
            if(blue && !BlueRoom(c,rival,candidate,candidate.Start+candidate.Length)){Log(side,DecisionReason.NoRoom);return;}
            if(Version>=SimulationVersion.Endurance && !launch &&
                RejoiningAcrossOverlap(c,first,neighbors)){Log(side,DecisionReason.Occupied);return;}
#if S8_LAB
            if(WeekendPolicy>=3 && options>=32 && !launch && side==0 &&
                TrialReturn(c,candidate,neighbors,options)){Log(side,DecisionReason.Occupied);return;}
#endif
            var reason=EvaluatePath(candidate,out double score,out double progress,out _,moves && attack && side!=0 && rivalGap>0,
                name=="late-brake"?corner.Apex:double.PositiveInfinity);
            // A dive that does not reach the apex level with the rival is not a
            // move. Aggressive drivers accept being up to a third of a car back.
            if(reason==DecisionReason.Accepted && name=="late-brake" && contestLead<-RaceMoves.Hope-aggression)reason=DecisionReason.Forecast;
            // Nor is one that only works if the car beside us backs out of it.
            if(reason==DecisionReason.Accepted && moves && contestPress>RaceMoves.Press+RaceMoves.PressNerve*aggression)reason=DecisionReason.Occupied;
#if S8_LAB
            if(choice>0 && side!=0 && candidate.Approach==null &&
                (reason==DecisionReason.NoRoom || choice>=2 && reason==DecisionReason.Profile ||
                 choice==3 && reason is DecisionReason.Occupied or DecisionReason.Sweep))
                alternate|=side>0?1:2;
            if(reason==DecisionReason.Accepted && side==0 && !launch &&
                LabSettings.Current.MergeModel>0 && TestMerge(c,candidate,neighbors,progress-baselineProgress,urgent))
                reason=DecisionReason.Occupied;
#endif
            if(launch && reason==DecisionReason.Accepted && progress<baselineProgress+.65)
                reason=DecisionReason.Score;
            bool covers=false,breaks=reason==DecisionReason.Accepted && code && BreaksCode(c,candidate,neighbors,out covers);
            if(breaks && !forced)reason=DecisionReason.Conduct;
            if(reason!=DecisionReason.Accepted){Log(side,reason);return;}
            // Differential progress plus exit velocity, cost of changing line, and
            // hysteresis for an already safe commitment. Only scores depend on aggression.
            double commitment=tactics?.32+.42*aggression:.60;
            score-=.30+.12*Math.Abs(first.Offset)+(change?commitment:0);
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
            if(tactics && candidate.Approach!=null)minimum+=name==null?.30:0;
            if(Version>=SimulationVersion.DriverBalance && attack && side!=0 && rival!=null && !launch){
                double closing=c.Speed-rival.Speed;
#if S8_LAB
                if(potential>0 && options is >=7 and <=9){
                    closing=Math.Max(closing,potential);
                    if(options>=8)score+=Math.Min(.75,potential*.3);
                }
                if(options>=12 && potential>0 && !change && !urgent && candidate.Approach==null)
                    score+=TrialOpening(options,potential,c,rivalGap,road,candidate);
#endif
                minimum+=craft*Math.Clamp(.25-.35*closing,-.45,.45);
            }
#if S8_LAB
            minimum+=LabSettings.Current.PassThreshold;
            LabRating?.Invoke(c,candidate,id,label,score,progress,baselineScore,minimum);
#endif
            // Apply the cost of abandoning the current plan once. An option
            // tested later does not have to beat a provisional winner by it too.
            if(name!=null){
                score-=miss*RaceMoves.Caution*(1.3-aggression);
                if(score<=longScore+minimum || plan!=null && score<=bestMove){Log(side,DecisionReason.Score);return;}
                bestMove=score;selected=candidate;plan=name;covering=covers;bending=breaks;return;
            }
            bool reject=Version>=SimulationVersion.Endurance?
                (!blue && score<=baselineScore+minimum || selected!=null && score<=best):
                !(blue && selected==null) && score<=best+minimum;
            if(!c.YieldingTraffic && reject){Log(side,DecisionReason.Score);return;}
            best=score;selected=candidate;plan=name;covering=covers;bending=breaks;
        }
        // The nominal join assumes constant speed. On an open exit the car
        // may gain speed throughout the transition. A longer arc leaves
        // traction for acceleration. Compare to the downstream limit, since
        // a backwards braking envelope can fall far above actual speed.
        bool gaining=Version>=SimulationVersion.Endurance && attack && !launch && !change && !caution &&
            c.Join.Side==0 && rivalGap>Course.Track.BodyLength+.5 && c.Speed>9 && rivalGap>1.4*(c.Speed-rival.Speed);
        foreach(int side in Choices){
            if(!launch && side==c.Join.Side || side!=0 && !attack && !defend && !blue)continue;
            // Moving away from the inside in front of a bend is not a defence.
            if(near && turn && defend && side==-corner.Side && corner.Apex-c.S<2.5*c.Speed)continue;
            var candidate=road.Join(c.S,c.Pose,c.Speed,side,lineCommit);
            if(gaining && side!=0){
                double span=Math.Min(245,candidate.Length*1.3);
                var end=road.Sample(c.S+span,side);
                if(end.Limit>c.Speed*1.08 && Math.Abs(end.Curvature)*c.Speed*c.Speed<c.Handling.Grip(c.Speed,1)*.35)
                {
                    // The long exit arc can be occupied further downstream.
                    // Also evaluate the nominal candidate under identical safety checks.
                    if(Revised)Evaluate(candidate);
                    candidate=candidate with {Length=span};
                }
            }
            Evaluate(candidate);
        }
        // Lines placed beside the rival's actual position rather than at a fixed
        // offset from the racing line. The forecast discards the unsafe ones.
        if(moves && attack && rivalGap>Course.Track.BodyLength && (!change || urgent)){
            var beside=road.Sample(rival.S,0).Pose;
            double at=(rival.Pose.P-beside.P).Dot(beside.F.Left);
            for(int option=0;option<4;option++){
                double offset=option switch{0=>at-RaceMoves.Berth,1=>at+RaceMoves.Berth,2=>at-RaceMoves.Berth-1,_=>at+RaceMoves.Berth+1};
                if(!road.Line(rival.S,offset,out int side,out double reach) || Math.Abs(reach-1)<.15 ||
                    side==c.Join.Side && Math.Abs(reach-(c.Join.Reach==0?1:c.Join.Reach))<.15)continue;
                Evaluate(road.Join(c.S,c.Pose,c.Speed,side,lineCommit,reach));
            }
        }
        // When covered on entry, carry the existing approach into the bend and
        // change direction for the exit. The queued join is part of the snapshot.
        double bend=road.Sample(c.S+4,0).Curvature;
        if(!launch && attack && rivalGap>0 && !change && Math.Abs(bend)>.025 && !moves){
            int inside=Math.Sign(bend);
            if(c.Join.Side!=inside){
                double pivot=c.S+Math.Clamp(.48*c.Speed,3,8);
                var entry=road.At(pivot,c.Join).Pose;
                var switchback=road.Join(pivot,entry,c.Speed,inside) with {
                    Approach=c.Join.Approach==null?c.Join:c.Join with {Approach=null}};
                Evaluate(switchback);
            }
        }
        // Late braking down the inside. Also available to a car already on that
        // side, whose join only has to raise its commitment.
        if(zone && RaceMoves.Dive>0 &&
            (!change || c.Join.Side==corner.Side && c.Join.Commit<=1 && c.Join.Approach==null) && c.Join.Side!=-corner.Side &&
            rivalGap>0 && rivalGap<RaceMoves.Reach && c.Speed>corner.Speed+2 &&
            c.S<corner.Entry+RaceMoves.LastCall*(corner.Apex-corner.Entry) &&
            c.S>c.DiveTo+RaceMoves.Rest*Course.Track.Length &&
            Chance(c,corner.Key,2)<RaceMoves.Dive*aggression*aggression){
            // Aggression picks how late, skill how often that works.
            double commit=1.3+.7*aggression;
            miss=RaceMoves.MissRisk(commit,craft,c.Driver?.Profile.Consistency??.5);
            var dive=c.Join.Side==corner.Side?c.Join with {Commit=commit,Braking=null,Approach=null}:
                road.Join(c.S,c.Pose,c.Speed,corner.Side,commit);
            double late=Math.Max(corner.Apex+1,dive.Start+dive.Length);
            var apex=road.At(late,dive);
            // Leave the other car its road on the way out.
            Commit(road.Join(late,apex.Pose,Math.Min(c.Speed,apex.Limit),corner.Side,1) with {Approach=dive},"late-brake");
        }
#if S8_LAB
        if(WeekendPolicy>=3 && (options is >=10 and <=27 or 31) && !launch && !caution && !blue && !change &&
            !c.YieldingTraffic && c.Join.Side==0 && attack && rivalGap>Course.Track.BodyLength &&
            (options!=26 || gaining) && (options!=27 || selected==null)){
            foreach(int side in Choices){
                if(side==0)continue;
                var basic=road.Join(c.S,c.Pose,c.Speed,side);
                foreach(double factor in TrialBlends(options)){
                    double span=Math.Clamp(basic.Length*factor,5,245);
                    if(span!=basic.Length)Evaluate(basic with {Length=span});
                    if(span==245)break;
                }
            }
        }
        if(WeekendPolicy>=3 && selected==null && alternate!=0 && !launch && !caution &&
            !blue && !change && !c.YieldingTraffic && c.Join.Side==0 && attack && rivalGap>0){
            // Only after all ordinary options fail. No shortcut around the
            // normal downstream room, profile, sweep or trajectory tests.
            int use=alternate;
            foreach(int side in Choices){
                if(side==0 || (use&(side>0?1:2))==0)continue;
                var basic=road.Join(c.S,c.Pose,c.Speed,side);
                if(basic.Length>5)Evaluate(basic with {Length=Math.Max(5,.85*basic.Length)});
                if(basic.Length<245){
                    Evaluate(basic with {Length=Math.Min(245,1.15*basic.Length)});
                    if(basic.Length*1.15<245)Evaluate(basic with {Length=Math.Min(245,1.35*basic.Length)});
                }
                if(choice==4){
                    double pivot=c.S+Math.Clamp(.25*c.Speed,2,6);
                    var start=road.At(pivot,c.Join).Pose;
                    Evaluate(road.Join(pivot,start,c.Speed,side) with {
                        Approach=c.Join.Approach==null?c.Join:c.Join with {Approach=null}});
                }
            }
        }
#endif
        move=null;
        if(guard && !change && selected==null && c.Join.Side!=corner.Side && baseline==DecisionReason.Accepted){
            var cover=road.Join(c.S,c.Pose,c.Speed,corner.Side,lineCommit);
            var reason=EvaluatePath(cover,out _,out double kept,out _);
            if(reason==DecisionReason.Accepted && kept<baselineProgress-RaceMoves.GuardCost*(.5+aggression))reason=DecisionReason.Score;
            if(reason==DecisionReason.Accepted && code && BreaksCode(c,cover,neighbors,out covering))reason=DecisionReason.Conduct;
            if(reason==DecisionReason.Accepted){selected=cover;label="cover";defend=true;}
            else Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,id,"cover",cover.Side,reason));
        }
        if(selected==null)return;
        if(WeekendPolicy>=6 && !launch && CutsOffRival(c,plan=="late-brake"?selected.Approach:selected,neighbors,baseline))return;
#if S8_LAB
        if(RearTrial>0 && !launch && CheckClosing(c,selected,neighbors,baseline))return;
#endif
        if(covering && road.NextApex(c.S,out double defended,out _))c.CoveredTo=defended;
        if(bending)c.ForcedAt=Ticks;
        if(blue)c.BlueHoldUntil=Ticks+90;
        if(selected.Approach!=null)label=plan??"switchback";
        Log(selected.Side,DecisionReason.Accepted);
        c.GuardTo=label=="cover"?corner.Apex:0;
        if(plan=="late-brake"){
            // The attempt is settled here, from the race seed, driver, lap and
            // bend. It does not depend on when a game was saved.
            double craftLoss=RaceMoves.CleanLoss(selected.Approach.Commit,craft);
            bool failed=Chance(c,corner.Key,3)<miss;
            c.DiveMiss=failed?.4+.6*Chance(c,corner.Key,4):0;
            c.DiveFrom=corner.Apex-(failed?RaceMoves.MissEarly:0);
            c.DiveTo=corner.Apex+RaceMoves.ExitMetres+RaceMoves.MissMetres*c.DiveMiss;
            c.DiveLoss=Math.Min(.95,craftLoss+RaceMoves.MissLoss*c.DiveMiss);
        }
        c.Join=selected;c.Changes++;c.LastDecision=Ticks;c.LastChange=c.S;
        if(!c.YieldingTraffic)c.DefendedAgainst=id;
        c.FollowingReference=selected.Side==0;
        if(defend)c.Defenses++;
        forecastTicks[c.Id]=0; // later IDs see the accepted path this tick
    }

    // An opponent just outside the overlap check can arrive before a
    // diagonal move is complete. Compare both intended lines at the same
    // station while the bodies may be alongside. No cooperation is assumed.
    bool CutsOffRival(RaceEntry car,TrafficJoin path,int count,DecisionReason current){
        if(current is not (DecisionReason.Accepted or DecisionReason.Occupied) ||
           car.Pit!=PitPhase.Track || car.Disturbed || Math.Abs(path.Offset)<.1)return false;
        double width=Course.Track.BodyWidth,length=Course.Track.BodyLength;
        for(int i=0;i<count;i++){
            var rival=Cars[nearby[i]];
            if(rival.Pit!=PitPhase.Track || rival.Disturbed || rival.Join==null)continue;
            double gap=Delta(rival.S-car.S);
            if(gap>=-length || gap< -length-18)continue;
            double alignment=car.Pose.F.Dot(rival.Pose.F);
            double closing=rival.Speed*alignment-car.Speed;
            if(alignment<.85 || closing<6)continue;
            var relative=rival.Pose.P-car.Pose.P;
            double behind=-relative.Dot(car.Pose.F);
            double across=relative.Dot(car.Pose.F.Left);
            if(behind<length || across*path.Offset>=0 || Math.Abs(across)<width*.7)continue;
            double start=Math.Max(0,(behind-length-.25)/closing);
            if(start>.30)continue;
            double end=Math.Min(1.2,(behind+length+.25)/closing);
            for(int k=0;k<4;k++){
                double s=car.S+car.Speed*(start+(end-start)*k/3);
                var a=roads[car.Model].At(s,path).Pose;
                var b=roads[rival.Model].At(rival.S+Delta(s-rival.S),rival.Join).Pose;
                double y=(b.P-a.P).Dot(a.F.Left);
                if(y*across<=0 || Math.Abs(y)<width+.20+.5*length*Math.Abs(a.F.Cross(b.F)))return true;
            }
        }
        return false;
    }

    // A car alongside may brake in response to our merge. Do not depend on
    // it vacating the lane at full throttle, even if a free rollout clears.
    private bool RejoiningAcrossOverlap(RaceEntry c,TrafficJoin path,int neighbors){
        double length=Course.Track.BodyLength,width=Course.Track.BodyWidth;
        for(int i=0;i<neighbors;i++){
            var other=Cars[nearby[i]];
            if(other.Join==null)continue;
            double gap=Delta(other.S-c.S);
            bool closing=gap>length+.25 && other.Join.Side==path.Side && c.Speed>other.Speed+1 &&
                gap<length+.35+1.25*(c.Speed-other.Speed);
            // Policy 9. The same from the other seat: do not swing across the
            // nose of a car that is arriving fast on the line we want.
            bool rear=WeekendPolicy>=9 && path.Side!=0 && gap< -length-.25 && other.Join.Side==path.Side && other.Speed>c.Speed+1 &&
                -gap<length+.35+1.25*(other.Speed-c.Speed);
            closing|=rear;
            if(!closing && Math.Abs(gap)>length+.25)continue;
            var relative=other.Pose.P-c.Pose.P;
            double ahead=relative.Dot(c.Pose.F);
            if(!closing && Math.Abs(ahead)>length+.25)continue;
            double y=relative.Dot(c.Pose.F.Left);
            if(y*path.Offset>=0)continue;
            // A rival level with us has just queued a switchback from
            // the reference. Its approach still occupies that line. Do not
            // commit both changes in one step. Recheck on the normal cadence.
            if(WeekendPolicy>=4 && path.Side==0 && c.Join.Side!=0 &&
               other.LastDecision==Ticks && other.DefendedAgainst==c.Id &&
               other.Join.Approach?.Side==0 && other.Join.Side==-c.Join.Side &&
               other.S<other.Join.Start && c.S>=c.Join.Start+c.Join.Length &&
               Math.Abs(gap)<=length/3 && Math.Abs(ahead)<=length/3 &&
               c.Pit==PitPhase.Track && other.Pit==PitPhase.Track)return true;
            if(Math.Abs(y)<width)continue;
            // A free rollout of a car boxed in beside us can be optimistic.
            // Before heading into its lane, leave the same braking margin as
            // a follower, even if its current plan accelerates away.
            if(rear){
                // Refuse when that car could no longer follow us by its own rule.
                double brake=AvailableBrake(other,other.Speed,roads[other.Model].At(other.S,other.Join).Curvature,other.Air);
                if(ahead<0 && c.Pose.F.Dot(other.Pose.F)>.9 &&
                    other.Speed>FollowingLimit(-ahead,other.Speed,c.Speed,c.ObservedAcceleration,brake,length,0))return true;
                continue;
            }
            if(closing){
                var frame=roads[c.Model].At(c.S,c.Join);
                double brake=AvailableBrake(c,c.Speed,frame.Curvature,c.Air);
                if(ahead>0 && c.Pose.F.Dot(other.Pose.F)>.9 &&
                    c.Speed>FollowingLimit(ahead,c.Speed,other.Speed,other.ObservedAcceleration,brake,length,0))return true;
                continue;
            }
            double end=path.Start+path.Length;
            var a=roads[c.Model].Sample(end,path.Side).Pose;
            var b=roads[other.Model].At(other.S+Delta(end-other.S),other.Join).Pose;
            double across=(b.P-a.P).Dot(a.F.Left);
            if(y*across<0 || Math.Abs(across)<width+.20+.5*length*Math.Abs(a.F.Cross(b.F)))return true;
        }
        return false;
    }
    private static readonly int[] TargetsInt={-1,1};
    private static readonly int[] Choices={0,-1,1};
}

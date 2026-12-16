using System;
using System.Collections.Generic;

namespace RimRacing.Core;

public interface ITrial
{
    SpeedPlan Plan { get; }
    int Steps { get; }
    List<double> Splits { get; }
    bool Finished { get; }
    double Elapsed { get; }
    double Speed { get; }
    double Distance { get; }
    Station Pose { get; }
    void Step();
}

public sealed class TrackedTrial : ITrial
{
    // Leave force in reserve for feedback correcting position and heading errors.
    public const double SpeedFraction = 0.88;
    public SpeedPlan Plan { get; }
    public int Steps { get; private set; }
    public List<double> Splits { get; } = new();
    public bool Blocked { get; private set; }
    public bool Finished => Splits.Count == Plan.Laps*3;
    public double Elapsed => Finished ? Splits[^1] : Steps*TimeTrial.StepSeconds;
    public double Speed { get; private set; }
    public double Distance { get; private set; }
    public V Position { get; private set; }
    public double Heading { get; private set; }
    public V Forward => new(Math.Cos(Heading),Math.Sin(Heading));
    public Station Pose => new(Position,Forward,0,0,0);
    internal Runoff Gravel {get;set;}
    public Queue<V> Trail { get; } = new();
    public double Target {get{
        var (planned,feed)=Profile(Distance,true);
        if(Driver==null)return planned;
        double curvature=Plan.Track.Sample(Distance).Curvature;
        return Plan.Car.Version>=SimulationVersion.DriverStyles?Driver.Style(planned,Math.Min(0,feed),curvature,0,Speed,grandPrix:Plan.Car.Version>=SimulationVersion.GrandPrix).Limit:
            Driver.Demand(planned,Plan.PredictedTopSpeed,curvature);
    }}
    public DriverState Driver {get;}
    public TyreSet Tyre {get;}
    public double Throttle {get;private set;}
    public double Brake { get; private set; }
    public SimulationDiagnostics Diagnostics {get;set;}
    public TrackedTrial(SpeedPlan plan, double initialOffset=0,DriverState driver=null,TyreSet tyre=null)
    {
        Plan=plan;Driver=driver;Tyre=tyre;
        if(tyre!=null)tyre.Endurance=plan.Car.Version>=SimulationVersion.Endurance;
        var s=plan.Track.Sample(0);
        Position=s.Position+s.Forward.Left*initialOffset;
        Heading=Math.Atan2(s.Forward.Z,s.Forward.X);
        if (!plan.Track.Fits(Position,Forward)) throw new ArgumentOutOfRangeException(nameof(initialOffset));
        Trail.Enqueue(Position);
    }

    public (double Speed,double Acceleration) Profile(double s)=>Profile(s,false);
    private (double Speed,double Acceleration) Profile(double s,bool driving)
    {
        var plan=Plan;
        s=Math.Clamp(s,0,plan.Distance[plan.Finish]);
        int found=Array.BinarySearch(plan.Distance,s);
        int edge=Math.Min(found<0 ? ~found-1 : found,plan.Distance.Length-2);
        double a=plan.Acceleration(edge);
        double v=Math.Sqrt(Math.Max(0,plan.Speed[edge]*plan.Speed[edge]+2*a*(s-plan.Distance[edge])));
        double grip=Tyre?.Grip??1;
        if(!plan.Car.Legacy){
            var safety=plan.BrakingProfile(edge,s);
            double reserve=SpeedFraction*Math.Sqrt(grip);
            var constraint=(Speed:reserve*safety.Speed,Acceleration:reserve*reserve*safety.Acceleration);
            return driving || constraint.Speed<v ? constraint : (v,a);
        }
        return (SpeedFraction*Math.Min(plan.Car.MaximumSpeed,v*Math.Sqrt(grip)),SpeedFraction*SpeedFraction*a*grip);
    }

    // During a tick translation is a chord and heading rotates continuously.
    // Certify the swept rectangle using its midpoint and a corner displacement bound.
    private bool Safe(V start,V end,double yaw,double turn,int depth)
    {
        V mid=(start+end)*0.5;
        double angle=yaw+turn/2;
        V axis=new(Math.Cos(angle),Math.Sin(angle));
        double radius=0.5*Math.Sqrt(Plan.Track.BodyLength*Plan.Track.BodyLength+Plan.Track.BodyWidth*Plan.Track.BodyWidth);
        double pad=(end-start).Norm/2+2*radius*Math.Sin(Math.Abs(turn)/4);
        if(Plan.Track.Fits(mid,axis,pad)) return true;
        return depth<6 && Plan.Track.Fits(mid,axis) &&
            Safe(start,mid,yaw,turn/2,depth+1) && Safe(mid,end,angle,turn/2,depth+1);
    }

    public void Step()
    {
        if(Finished || Blocked) return;
        const double dt=TimeTrial.StepSeconds;
        var p=Plan.Track.Geometry(Distance);
        V tangent=p.Velocity.Unit;
        double k=p.Velocity.Cross(p.Acceleration)/Math.Pow(p.Velocity.Norm,3);
        double error=(p.P-Position).Dot(tangent.Left);
        double angle=Math.Atan2(Forward.Cross(tangent),Forward.Dot(tangent));
        double look=0.7+Speed*0.10;
        double command=k+2*angle/look+2*error/(look*look);
        var target=Profile(Distance,true);
        double throttleLimit=1;
        if(Driver!=null){
            if(Plan.Car.Version>=SimulationVersion.DriverStyles){
                Driver.StepStyle(Plan.Car.Version>=SimulationVersion.DriverBalance,endurance:Plan.Car.Version>=SimulationVersion.Endurance);
                (target.Speed,target.Acceleration,command,throttleLimit)=Driver.Style(target.Speed,
                    Math.Min(0,target.Acceleration),k,command,Speed,grandPrix:Plan.Car.Version>=SimulationVersion.GrandPrix);
            }else{
                Driver.Step();
                target.Speed=Driver.Demand(target.Speed,Plan.PredictedTopSpeed,k);
            }
        }
        bool outside=Gravel!=null && !Plan.Track.Fits(Position,Forward);
        if(outside){
            var aim=Plan.Track.Sample(Distance+Math.Clamp(2.5+.18*Speed,3,5)).Position-Position;
            command=Runoff.Steering(aim,Forward,Speed,Plan.Car.Grip(Speed,Plan.Surface*(Tyre?.Grip??1)*Runoff.GripFactor));target=(Runoff.ReturnSpeed,0);
            throttleLimit=1;
        }
        double wheel=Plan.Car.RequestedWheel(Speed,target.Speed,target.Acceleration);
        if(throttleLimit<1)wheel=Math.Min(wheel,throttleLimit*Plan.Car.EngineForce(Speed));
        Throttle=Math.Clamp(wheel/Plan.Car.EngineForce(Speed),0,1);
        Brake=Math.Clamp(-wheel/Plan.Car.BrakeForce,0,1);
        var force=Plan.Car.Forces(Speed,command,wheel/Plan.Car.EngineForce(Speed),Brake,Plan.Surface*(Tyre?.Grip??1)*(outside?Runoff.GripFactor:1));
        double nextSpeed=Plan.Car.IntegrateSpeed(Speed+(force.Longitudinal-(outside?Runoff.RollingDeceleration:0))*dt);
        double travel=(Speed+nextSpeed)*dt/2;
        double turn=Speed>1e-6 ? force.Lateral/Speed*dt : 0;
        V next=Position+new V(Math.Cos(Heading+turn/2),Math.Sin(Heading+turn/2))*travel;
        if(Diagnostics?.Drive is { } observe)
        {
            var source=outside?SpeedLimitSource.Recovery:Plan.LimitSource(Distance);
            if(!Plan.Car.Legacy && !outside)source=Throttle>=1 ? SpeedLimitSource.ForwardAcceleration : target.Acceleration<0 ? SpeedLimitSource.ForwardBraking : SpeedLimitSource.Curvature;
            if(!outside && Throttle<1 && Driver!=null && target.Speed<Profile(Distance,true).Speed)source=SpeedLimitSource.DriverReserve;
            SimulationDiagnostics.SampleDrive(observe,Steps,0,Distance,Speed,target.Speed,source,
                Throttle,Brake,Plan.Car,Plan.Surface*(Tyre?.Grip??1)*(outside?Runoff.GripFactor:1),
                k,command,outside?Runoff.RollingDeceleration:0);
        }
        if(!Safe(Position,next,Heading,turn,0) && Gravel?.Sweep(new(Position,Forward),new(next,new(Math.Cos(Heading+turn),Math.Sin(Heading+turn))),Distance)!=true)
        {
            Blocked=true;
            Diagnostics?.Decision?.Invoke(new(Steps,0,-1,"trial",0,DecisionReason.RoadBlocked));
            return;
        }
        double nextS=Plan.Track.Project(next,Distance,Math.Min(Plan.Track.Length/4,travel+0.06));
        if(outside || Gravel!=null && !Plan.Track.Fits(next,new(Math.Cos(Heading+turn),Math.Sin(Heading+turn))))nextS=Math.Clamp(nextS,Distance,Distance+travel);
        int gate=(Splits.Count+1)%3;
        double crossing=(Splits.Count+1)/3*Plan.Track.Length+Plan.Track.Checkpoints[gate];
        var plane=Plan.Track.TimingPlanes[gate];
        double before=(Position-plane.Point).Dot(plane.Normal);
        double after=(next-plane.Point).Dot(plane.Normal);
        if(Math.Abs(nextS-crossing)<Math.Min(3,Plan.Track.Length/8) && before<0 && after>=0)
            Splits.Add((Steps-before/(after-before))*dt);
        Tyre?.Roll(travel,force.Longitudinal+Plan.Car.DragDeceleration(Speed),force.Lateral,
            Plan.Car.Grip(Speed,Plan.Surface*(Tyre?.Grip??1)),Plan.Car.Version>=SimulationVersion.DriverBalance?Driver:null,
            grandPrix:Plan.Car.Version>=SimulationVersion.GrandPrix,scrubPercent:Plan.Car.ScrubPercent);
        if(Diagnostics?.Motion is { } motion)
        {
            V nextForward=new(Math.Cos(Heading+turn),Math.Sin(Heading+turn));
            SimulationDiagnostics.SampleMotion(motion,Steps,0,nextS,new(Position,Forward),new(next,nextForward),
                Speed,nextSpeed,false,outside,!Plan.Track.Fits(next,nextForward));
        }
        Position=next;
        Heading+=turn;
        Speed=nextSpeed;
        Distance=nextS;
        Steps++;
        if((Steps%3)==0)
        {
            Trail.Enqueue(Position);
            if(Trail.Count>180) Trail.Dequeue();
        }
    }

    public void Restore(double x,double z,double heading,double speed,double distance,int steps,
        bool blocked,IEnumerable<double> splits)
    {
        Position=new V(x,z); Heading=heading; Speed=speed; Distance=distance; Steps=steps; Blocked=blocked;
        Splits.Clear(); Splits.AddRange(splits);
        Trail.Clear(); Trail.Enqueue(Position);
    }
}

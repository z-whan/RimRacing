using System;

namespace RimRacing.Core;

public enum SpeedLimitSource
{
    ConfiguredCeiling, PowerBalance, Curvature, ForwardAcceleration, ForwardBraking, StartingOrSectorStop,
    CenterEnvelope, LaneEnvelope, ClippedReference, LaneBraking, CornerManeuver, DriverReserve,
    Traffic, YellowFlag, PitEntry, Recovery, RuleOrSafety, Unattributed
}

public enum DecisionReason
{
    Locked, NoOpportunity, Ineligible, NoBend, NoRival, NoRoom, Gap, Occupied, Forecast,
    Score, Sweep, Profile, Baseline, Replaced, Accepted, RoadClipped, RoadBlocked,
    ContactTruncated, ContactHalt, RecoveryStarted, RecoveryEnded, RetreatStarted, RealignmentStarted, ContactGlide, Conduct
}

public readonly record struct DriveDiagnostic(int Tick,int Car,double Station,double Speed,double Target,
    SpeedLimitSource Limit,double Throttle,double Brake,double WheelForce,double DragForce,
    double Longitudinal,double Lateral,double PlannedCurvature,double SteeringCurvature,
    bool ActuatorSpeedClamp,int Rival);

public readonly record struct MotionDiagnostic(int Tick,int Car,double Station,BodyPose Pose,double Speed,
    double Longitudinal,double Lateral,double Curvature,bool HardStop,bool Recovering,bool Outside);

public readonly record struct DecisionDiagnostic(int Tick,int Car,int Rival,string Planner,double Candidate,DecisionReason Reason);

// Observers are optional, synchronous and outside persisted simulation state.
// Use diagnostics for bounded recordings. Callbacks must not mutate or reenter the simulator.
public sealed class SimulationDiagnostics
{
    public Action<int,int,int,bool> PassPair {get;init;}
    public Action<RaceEntry,double,bool> PassCompleted {get;init;}
    public Action<int,int,string,int> PitEvent {get;set;}
    public Action<DriveDiagnostic> Drive {get;init;}
    public Action<MotionDiagnostic> Motion {get;init;}
    public Action<DecisionDiagnostic> Decision {get;init;}

    internal static void SampleDrive(Action<DriveDiagnostic> sink,int tick,int car,double station,
        double speed,double target,SpeedLimitSource source,double throttle,double brake,CarSpec spec,
        double surface,double plannedCurvature,double steering,double rolling=0,int rival=-1,FollowingAir air=default)
    {
        if(sink==null)return;
        var forces=spec.Forces(speed,steering,throttle,brake,surface,air);
        double drag=spec.Drag*(1-air.DragLoss)*speed*speed;
        double wheel=(forces.Longitudinal+spec.DragDeceleration(speed,air))*spec.Mass;
        double net=forces.Longitudinal-rolling;
        if(!spec.Legacy && source==SpeedLimitSource.ForwardAcceleration && throttle==1 && Math.Abs(net)<.01)
            source=SpeedLimitSource.PowerBalance;
        bool cap=spec.Legacy && speed+net*TimeTrial.StepSeconds>spec.MaximumSpeed;
        sink(new(tick,car,station,speed,target,source,throttle,brake,wheel,drag,net,forces.Lateral,
            plannedCurvature,steering,cap,rival));
    }

    internal static void SampleMotion(Action<MotionDiagnostic> sink,int tick,int car,double station,
        BodyPose start,BodyPose end,double previous,double speed,bool stopped,bool recovering,bool outside)
    {
        if(sink==null)return;
        double turn=Math.Atan2(start.F.Cross(end.F),start.F.Dot(end.F));
        double travel=(end.P-start.P).Norm;
        const double dt=TimeTrial.StepSeconds;
        sink(new(tick,car,station,end,speed,(speed-previous)/dt,
            (speed+previous)*.5*turn/dt,travel>1e-8?turn/travel:0,stopped,recovering,outside));
    }
}

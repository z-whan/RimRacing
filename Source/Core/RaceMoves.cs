using System;

namespace RimRacing.Core;

// Policy 8. Racecraft numbers: what drivers plan, dare and get wrong. None
// changes tyres, brakes or the friction circle.
internal static class RaceMoves {
    // Planned share of straight-line braking at commitment 2. The racing line
    // plans .72, the original side rails .56.
    internal const double LatestBudget=.90;
    // Side rails: 0 is the old reserve, 1 matches the racing line. Grows with racecraft only.
    internal const double LineCommit=.2,LineSkill=.6;
    // Centre distance of a line beside the rival, and the widest offset rail.
    internal const double Berth=1.35,Outermost=3.4;
    // Forecast metres that finishing clear ahead of the rival is worth.
    internal const double PlaceValue=4;
    // Following: seconds of reaction kept in hand (.20 before), and slipstream (1 = unchanged).
    internal const double Reaction=.10,Tow=1;
    // Policy 9. Share of its corner speed the car ahead is trusted to keep.
    internal const double Trust=.3,TrustSkill=.5;
    // Policy 9. Share of the leader's hard braking the racing line has to explain.
    internal const double Expected=.6;
    // m/s a car alongside may be made to lift: everyone, and extra at full aggression.
    internal const double Press=.4,PressNerve=.8;
    // Covering the inside: how often at full aggression, how close the threat
    // must be in seconds, and the forecast metres a driver gives up for it.
    internal const double Guard=.9,GuardSeconds=.55,GuardCost=1.5;
    // Late braking: chance per opportunity (times aggression squared), laps of
    // rest after an attempt, how far ahead and behind it is considered, and how
    // late in the braking zone it may still start.
    internal const double Dive=1.2,Rest=.3,ZoneSeconds=2.2,Reach=16,LastCall=.45;
    // Metres behind at the apex, on top of aggression, that still count as a try.
    internal const double Hope=.3;
    // Throttle lost after the apex of a clean attempt.
    internal const double ExitLoss=.35,ExitMetres=12;
    // Chance of a mistake (rises with lateness, falls with skill) and its price:
    // speed, throttle and distance. Caution is how much drivers fear it.
    internal const double MissBase=.24,MissLate=.30,MissSkill=1.2;
    internal const double MissDrop=.24,MissLoss=.6,MissMetres=28,MissEarly=2,Caution=5;
    internal static double CleanLoss(double commit,double craft)=>ExitLoss*(commit-1)*(1.3-.6*craft);
    internal static double MissRisk(double commit,double craft,double consistency)=>
        Math.Clamp(MissBase+MissLate*(commit-1)-MissSkill*(.7*craft+.3*consistency-.65),.05,.85);
}

public sealed partial class PackRace {
    // Outcome of the last contested rollout. Scratch, never persisted.
    double contestLead,contestPress;
    // The rival is not a moving obstacle. Once our nose is ahead, its own
    // traffic rule brakes for us. Predict it with that same rule, so that a
    // forecast can neither demand room a driver would not give nor refuse
    // every move that needs the car behind to lift.
    Motion Reply(RaceEntry rival,Motion state,RaceEntry car,TrafficJoin path,Motion ego,int j){
        var road=roads[rival.Model];
        var join=rival.Join??road.Join(rival.S,rival.Pose,rival.Speed,0);
        var frame=road.At(state.S,join);
        double cap=double.PositiveInfinity,dt=Interval(j);
        double time=j<=4?.10*j:.40+.20*(j-4);
        if(time<.75 && rival.ObservedAcceleration<-.3)cap=Math.Max(0,rival.Speed+rival.ObservedAcceleration*time);
        var air=OpponentAir(rival,state,time-dt);
        double gap=Delta(ego.S-state.S);
        bool following=false;
        if(gap>=0 && gap<=InteractionDistance(rival,state.Speed,frame.Curvature,air)){
            var keep=car.Join;car.Join=path;
            double bound=NeighborLimit(rival,join,state,frame,car,ego,gap,0,air);
            car.Join=keep;
            if(bound<cap){cap=bound;following=true;}
        }
        return PredictStep(rival,road,join,state,cap,dt,air,following);
    }

    // Uniform draw for one driver at one bend of one lap. Stateless.
    double Chance(RaceEntry c,int bend,int purpose){
        uint x=unchecked((uint)Seed*2654435761u^((uint)c.Id+1u)*2246822519u^((uint)bend+7u)*3266489917u^(uint)purpose*668265263u);
        for(int i=0;i<2;i++){x^=x>>15;x=unchecked(x*2246822519u);x^=x>>13;x=unchecked(x*3266489917u);x^=x>>16;}
        return x/4294967296d;
    }
}

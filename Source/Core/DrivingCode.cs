using System;

namespace RimRacing.Core;

// Weekend policy 11. The sporting rules as drivers keep them: no change of line under
// braking, one defensive move per attack, and a car's width for a rival entitled to it.
// Every measure is taken from the racing line, never from the edge of the road.
internal static class DrivingCode {
    // Metres further from the racing line that count as a move.
    internal const double Move=.5;
    // Seconds within which a following car is attacking.
    internal const double Threat=.7;
    // Metres the inside car's centre may be behind and still be entitled to room.
    internal const double Mirror=.8;
    // Deceleration, in m/s², from which a car counts as braking.
    internal const double Braking=3,Planned=2;
    // Share of its braking a driver can use to stay on the present line in need.
    internal const double Reserve=.75;
    // Going round a car in front, seen from where the move began: it was in the way and the
    // move leads away from it. Pulling in behind it is no such move.
    internal static bool Avoids(double ahead,double move)=>Math.Abs(ahead)<2.2 && Math.Abs(ahead-move)>Math.Abs(ahead)+.3;
}

public sealed partial class PackRace {
    double LineOffset(RacecraftRoad road,double s,V p){var f=road.Sample(s,0).Pose;return (p-f.P).Dot(f.F.Left);}

    // Whether this change of line would break the code. A first cover is allowed and
    // reported through covers, so that the caller can count it.
    bool BreaksCode(RaceEntry c,TrafficJoin path,int count,out bool covers){
        covers=false;
        var road=roads[c.Model];var join=path.Approach??path;
        double end=join.Start+join.Length;
        double from=LineOffset(road,c.S,c.Pose.P),to=LineOffset(road,end,road.At(end,join).Pose.P),move=to-from;
        if(Math.Abs(move)<DrivingCode.Move || Math.Abs(to)<Math.Abs(from)+.3)return false;
        bool threat=false;
        for(int i=0;i<count;i++){
            var o=Cars[nearby[i]];
            if(o.Pit!=PitPhase.Track || o.Disturbed || o.BlueFor!=0)continue;
            double gap=Delta(o.S-c.S),side=LineOffset(road,o.S,o.Pose.P)-from;
            if(gap>0 && gap<Math.Max(6,.6*c.Speed) && DrivingCode.Avoids(side,move))return false;
            if(gap<0 && -gap<DrivingCode.Threat*Math.Max(6,c.Speed) && o.Speed>c.Speed-1.5 &&
                (Math.Abs(side)<.4 || Math.Sign(side)==Math.Sign(move)))threat=true;
        }
        if(!threat)return false;
        bool braking=c.HardBraking>DrivingCode.Braking;
        for(int k=0;k<=4 && !braking;k++)braking=road.At(c.S+k*.15*join.Length,c.Join).Feed<-DrivingCode.Planned;
        if(braking || c.S<c.CoveredTo)return true;
        covers=true;
        return false;
    }

    // The planner calls a line unsafe when it needs more than half of the brakes. That
    // is no excuse to move across a follower while the car can still make the line.
    bool CanHoldLine(RaceEntry c,DecisionReason reason,int blocker){
        if(blocker>=0 && Delta(Cars[blocker].S-c.S)>0)return false;
        return reason is DecisionReason.Occupied ||
            reason==DecisionReason.Profile && roads[c.Model].Inspect(c.Join,c.Speed,c.Handling,false,out _,c.S,DrivingCode.Reserve)==DecisionReason.Accepted;
    }

    // Two cars side by side at a bend: does this one have to give way? Null away from a
    // bend. Never true for both cars, since both measure on the same road. What
    // held at the apex still holds on the way out.
    bool? OwesRoom(RaceEntry c,RaceEntry other){
        if(c.RoomWith==other.Id+1 && other.RoomWith==c.Id+1 && c.S<c.RoomUntil)return c.RoomOwed;
        var a=c.Id<other.Id?c:other;var b=a==c?other:c;
        double middle=a.S+.5*Delta(b.S-a.S);
        if(!roads[a.Model].NextApex(middle,out double apex,out int side) || apex-middle>Math.Max(8,1.2*Math.Max(a.Speed,b.Speed)))return null;
        return Owing(a,b,side) is { } id?id==c.Id:null;
    }
    // The inside car is entitled to room from .8 m behind, the outside car only when it
    // is not behind. When both are, neither has to give way (-1) and each keeps to a line
    // that leaves room.
    int? Owing(RaceEntry a,RaceEntry b,int side){
        var road=roads[a.Model];
        double lateral=LineOffset(road,b.S,b.Pose.P)-LineOffset(road,a.S,a.Pose.P);
        if(Math.Abs(lateral)<.5*Course.Track.BodyWidth)return null;
        var inside=lateral*side>0?b:a;var outside=inside==a?b:a;
        double lead=Delta(inside.S-outside.S);
        if(lead<-DrivingCode.Mirror)return inside.Id;
        if(lead>0)return outside.Id;
        return -1;
    }
    const double RoomAfter=24;
    void StopYielding(RaceEntry c,RaceEntry to){
        if(!c.YieldingTraffic || c.DefendedAgainst!=to.Id)return;
        c.YieldingTraffic=false;c.RecheckTraffic=true;forecastTicks[c.Id]=0;
        Diagnostics?.Decision?.Invoke(new(Ticks,c.Id,to.Id,"yield-stop",c.Join?.Side??0,DecisionReason.Conduct));
    }
    // Fixes who owes room when the first of two cars passes the apex.
    void NoteRoom(){
        foreach(var c in Cars){
            if(c.Inactive || c.S<c.NextApex)continue;
            var road=roads[c.Model];bool passed=c.NextApex>0;double apex=c.NextApex;
            if(!road.NextApex(c.S+.01,out c.NextApex,out _)){c.NextApex=1e12;continue;}
            if(!passed || c.S-apex>2 || c.Pit!=PitPhase.Track || c.Disturbed || !road.NextApex(apex-1,out _,out int side))continue;
            foreach(var o in Cars){
                if(o==c || o.Inactive || o.Pit!=PitPhase.Track || o.Disturbed || Delta(c.S-o.S)<0 || Delta(c.S-o.S)>Course.Track.BodyLength)continue;
                var a=c.Id<o.Id?c:o;var b=a==c?o:c;
                if(Owing(a,b,side) is not { } id)continue;
                foreach(var (x,y) in new[]{(c,o),(o,c)}){
                    x.RoomWith=y.Id+1;x.RoomUntil=x.S+RoomAfter;x.RoomOwed=x.Id==id;
                    if(!x.RoomOwed)StopYielding(x,y);
                }
            }
        }
    }
}

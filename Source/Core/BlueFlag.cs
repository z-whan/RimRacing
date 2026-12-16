using System;

namespace RimRacing.Core;

public sealed partial class PackRace {
    bool BlueActive=>Version>=SimulationVersion.RaceDynamics && !Qualifying && (TestRules?.BlueFlags??true);
    internal bool LappingApproach(RaceEntry slow,RaceEntry fast){
        if(fast==slow || fast.Inactive || slow.Inactive || slow.Pit!=PitPhase.Track || fast.Pit!=PitPhase.Track ||
            slow.Disturbed || fast.Disturbed || fast.Speed<3 || fast.NextGate-slow.NextGate<2)return false;
        double length=Course.Track.Length;
        double gain=fast.S-slow.S;
        if(gain<.5*length)return false;
        double local=-Delta(gain);
        bool incumbent=slow.BlueFor==fast.Id+1;
        if(!incumbent && Version>=SimulationVersion.Endurance && local>Course.Track.BodyLength+1){
            // Acquire on a stable approach. A car still on the straight
            // can appear fast as the one ahead reaches the apex.
            if(local>Math.Max(6,1.35*fast.Speed) || fast.Pose.F.Dot(slow.Pose.F)<.88 ||
                fast.Speed<slow.Speed)return false;
        }
        if(local<-(incumbent?Course.Track.BodyLength+1:0) || local>Math.Max(7,1.65*fast.Speed) ||
            fast.Speed+(incumbent?2:.30)<slow.Speed)return false;
        var offset=slow.Pose.P-fast.Pose.P;
        double forward=offset.Dot(fast.Pose.F);
        return fast.Pose.F.Dot(slow.Pose.F)>.76 && Math.Abs(local-forward)<3+.25*Math.Abs(local) &&
            Math.Abs(offset.Dot(fast.Pose.F.Left))<4+.14*Math.Abs(local);
    }
    void UpdateBlue(RaceEntry c){
        int next=0;double nearest=double.PositiveInfinity;
        if(!c.Inactive && c.Pit==PitPhase.Track && !c.Disturbed && YellowDistance(c)>Math.Max(3,c.Speed*1.4)){
            foreach(var o in Cars){
                if(!LappingApproach(c,o))continue;
                double local=Delta(c.S-o.S);
                double gap=Math.Abs(local)+(local<0?Course.Track.BodyLength+2:0);
                if(Version>=SimulationVersion.Endurance && local>=0 && c.BlueFor==o.Id+1)
                    gap-=.5*Course.Track.BodyLength;
                if(gap<nearest){nearest=gap;next=o.Id+1;}
            }
        }
        if(next!=c.BlueFor){
            if(c.BlueFor!=0)Diagnostics?.PitEvent?.Invoke(Ticks,c.Id,"blue-end",c.BlueFor-1);
            c.BlueFor=next;
            if(next!=0)Diagnostics?.PitEvent?.Invoke(Ticks,c.Id,"blue-start",next-1);
            c.RecheckTraffic=true;
        }
    }
    bool BlueRoom(RaceEntry slow,RaceEntry fast,TrafficJoin line,double station){
        var road=roads[slow.Model];var other=roads[fast.Model];
        // Compare both committed corridors at two common stations. Wait through
        // a pinch or a bend; standard full-vehicle rollout still certifies the join.
        if(line.Side==0)return false;
        for(int j=0;j<2;j++){
            double s=station+(j==0?0:Math.Max(5,slow.Speed*.55));
            var frame=road.At(s,line);if(Math.Abs(frame.Curvature)>.033)return false;
            double peer=fast.S+Delta(s-fast.S);
            var target=fast.Join==null?other.Sample(peer,0):other.At(peer,fast.Join);
            if(Math.Abs((frame.Pose.P-target.Pose.P).Dot(target.Pose.F.Left))<Course.Track.BodyWidth+.35)return false;
        }
        return true;
    }
}


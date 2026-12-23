using System;

namespace RimRacing.Core;

// Fractions removed from the two aerodynamic coefficients. Still air is default.
public readonly record struct FollowingAir(double DragLoss,double DownforceLoss){
    internal static double Weight(BodyPose follower,double speed,BodyPose source,double sourceSpeed,
        double stationGap,double width,double length){
        double reach=length+1.55*sourceSpeed;
        if(stationGap<=0 || stationGap>reach*1.25 || sourceSpeed<=3 || speed<=2)return 0;
        V offset=source.P-follower.P;
        double along=offset.Dot(source.F);
        if(along<=0 || along>=reach || Math.Abs(along-stationGap)>3+.25*stationGap)return 0;
        double lateral=Math.Abs(offset.Dot(source.F.Left));
        double radius=width*.98+along*.042;
        if(lateral>=radius)return 0;
        double alignment=Math.Clamp((source.F.Dot(follower.F)-.83)/.17,0,1);
        double u=Math.Clamp((along-length)/(reach-length),0,1);
        double fade=1-u*u*(3-2*u);
        double side=1-lateral*lateral/(radius*radius);
        return fade*side*side*alignment*Math.Clamp((sourceSpeed-3)/9,0,1)*Math.Clamp((speed-2)/8,0,1);
    }
}

public sealed partial class PackRace {
    bool AirActive=>Version>=SimulationVersion.RaceDynamics && !Qualifying &&
        (TestRules==null || TestRules.Slipstream || TestRules.DirtyAir);
    FollowingAir AirFrom(double w)=>new(TestRules?.Slipstream==false?0:(WeekendPolicy>=8?.19*RaceMoves.Tow:.19)*w,TestRules?.DirtyAir==false?0:.07*w);
    double WakeWeight(Motion ego,Motion lead)=>FollowingAir.Weight(ego.Pose,ego.Speed,lead.Pose,lead.Speed,
        Delta(lead.S-ego.S),Course.Track.BodyWidth,Course.Track.BodyLength);
    void SampleAir(){
        foreach(var c in Cars){
            c.Air=default;c.WakeSource=-1;
            if(c.Inactive || c.Pit!=PitPhase.Track || c.OnGravel)continue;
            var state=new Motion(c.S,c.Speed,c.Pose);
            double best=0;
            foreach(var o in Cars){
                if(o==c || o.Inactive || o.Pit!=PitPhase.Track || o.OnGravel)continue;
                double w=WakeWeight(state,new(o.S,o.Speed,o.Pose));
                if(w>best){best=w;c.WakeSource=o.Id;}
            }
            c.Air=AirFrom(best);
        }
    }
    // Predict the observed source along its committed road for the opponent cache.
    // Candidate rollouts below can use the full set of already-isolated opponents.
    FollowingAir OpponentAir(RaceEntry car,Motion state,double time){
        if(car.WakeSource<0)return default;
        var lead=Cars[car.WakeSource];
        double s=lead.S+lead.Speed*time;
        var pose=lead.Join==null?roads[lead.Model].Sample(s,0).Pose:roads[lead.Model].At(s,lead.Join).Pose;
        return AirFrom(WakeWeight(state,new(s,lead.Speed,pose)));
    }
    FollowingAir CandidateAir(RaceEntry ego,Motion state,int neighbors,int j){
        if(!AirActive || ego.Pit!=PitPhase.Track || ego.OnGravel)return default;
        double best=0;
        for(int i=0;i<neighbors;i++){
            int id=nearby[i];var car=Cars[id];
            if(car.Pit==PitPhase.Track && !car.OnGravel)best=Math.Max(best,WakeWeight(state,opponentForecasts[id][j]));
        }
        return AirFrom(best);
    }
}


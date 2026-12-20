using System;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

// World-space grid pose and straight travel before blending into the selected road line.
public sealed record GridLine(double X,double Z,double Fx,double Fz,double Hold)
{
    internal V Origin=>new(X,Z);
    internal V Forward=>new(Fx,Fz);
    internal bool Valid=>double.IsFinite(X) && double.IsFinite(Z) &&
        Math.Abs(Forward.Dot(Forward)-1)<1e-7 && Hold is >=0 and <=12;
}

// Saved coefficients describe a lateral join in metres on the selected world trajectory.
// A plan survives a reload without running another tactical decision.
public sealed record TrafficJoin(int Side,double Start,double Length,double Offset,double Slope)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public TrafficJoin Approach {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public double[] Braking {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public GridLine Grid {get;init;}
    internal bool Valid => (Grid==null || Grid.Valid && Grid.Hold<Length && Approach==null) && (Braking==null || Braking.Length is >=2 and <=279 && Array.TrueForAll(Braking,v=>double.IsFinite(v) && v>=0)) && (Approach==null || Approach.Approach==null && Approach.Valid && Approach.Start<=Start) && Side is >=-1 and <=1 && double.IsFinite(Start) && Length is >=3 and <=250
        && double.IsFinite(Offset) && Math.Abs(Slope)<=.5;
    internal double Shift(double s){
        double t=Math.Clamp((s-Start)/Length,0,1), u=1-t;
        return Offset*u*u*u*(1+3*t+6*t*t)+Slope*Length*t*u*u*u*(1+3*t);
    }
}

internal readonly record struct RoadFrame(BodyPose Pose,double Scale,double Curvature,double Limit,double Feed);
internal sealed class RacecraftRoad
{
    private readonly TrafficCourse course;
    private readonly CarSpec spec;
    private readonly RoadFrame[][] rails=new RoadFrame[3][];
    private readonly double step;
    private readonly int count;
    internal RacecraftRoad(TrafficCourse course,TrafficReference reference,CarSpec spec){
        this.course=course;this.spec=spec;
        count=(int)Math.Ceiling(course.Track.Length/.65);
        step=course.Track.Length/count;
        var line=new BodyPose[count];
        var room=new double[count];
        for(int i=0;i<count;i++)line[i]=reference.Frame(i*step);
        foreach(int side in new[]{0,-1,1}){
            var points=new V[count];
            for(int i=0;i<count;i++){
                var p=line[i];
                room[i]=0;
                if(side==0)continue;
                V normal=p.F.Left*side;
                bool modern=spec.Version>=SimulationVersion.Endurance;
                double margin=modern?.40:.20;
                double reach=Math.Min(modern?1.86:2.3,
                    course.Track.Surface.RayWidth(p.P,normal)-course.Track.BodyWidth/2-margin);
                var before=line[(i+count-1)%count];var after=line[(i+1)%count];
                double yaw=Math.Atan2(before.F.Cross(after.F),before.F.Dot(after.F));
                if(side*yaw>0)reach=Math.Min(reach,(modern?.40:.65)*(after.P-before.P).Norm/(side*yaw));
                for(double d=.12;d<=reach;d+=.12){
                    if(!course.Track.Fits(p.P+normal*d,p.F,margin))break;
                    room[i]=d;
                }
                if(modern){
                    double lo=room[i],hi=Math.Min(reach,lo+.12);
                    for(int q=0;q<3 && hi>lo;q++){
                        double d=q==0 && hi==reach?hi:.5*(lo+hi);
                        if(course.Track.Fits(p.P+normal*d,p.F,margin))lo=d;
                        else hi=d;
                    }
                    room[i]=lo;
                }
            }
            // Bound lateral slope on both approaches to a pinch, including the lap seam.
            for(int j=0;j<2*count;j++){int i=j%count;room[i]=Math.Min(room[i],room[(i+count-1)%count]+.14*step);}
            for(int j=2*count-1;j>=0;j--){int i=j%count;room[i]=Math.Min(room[i],room[(i+1)%count]+.14*step);}
            if(side!=0 && spec.Version>=SimulationVersion.Endurance)points=SmoothRail(line,room,points,side);
            else for(int i=0;i<count;i++){
                double offset=(room[(i+count-1)%count]+4*room[i]+room[(i+1)%count])/6;
                points[i]=line[i].P+line[i].F.Left*(side*offset);
            }
            var frames=rails[side+1]=new RoadFrame[count];
            var caps=new double[count];
            for(int i=0;i<count;i++){
                V a=points[i]-points[(i+count-1)%count],b=points[(i+1)%count]-points[i];
                double metres=(a.Norm+b.Norm)*.5;
                double k=Math.Atan2(a.Cross(b),a.Dot(b))/Math.Max(.01,metres);
                var pose=side==0?line[i]:new BodyPose(points[i],(a+b).Unit);
                frames[i]=new(pose,metres/step,k,0,0);
                // The world spline already uses a 72% backward braking budget.
                // Keep a distinct tracking reserve on offset rails and transitions.
                double main=spec.Version>=SimulationVersion.Endurance?.97:.88;
                caps[i]=side==0?main*reference.BrakingSpeed(i*step):
                    (spec.Version>=SimulationVersion.Endurance?.91:.84)*spec.LateralSpeed(Math.Abs(k),1);
            }
            if(side!=0){
                double brake=(spec.Version>=SimulationVersion.Endurance?.56:.50)*Math.Min(spec.BrakeForce/spec.Mass,spec.Grip(0,1));
                for(int j=2*count-1;j>=0;j--){
                    int i=j%count,next=(i+1)%count;
                    caps[i]=Math.Min(caps[i],Math.Sqrt(caps[next]*caps[next]+2*brake*(points[i]-points[next]).Norm));
                }
            }
            for(int i=0;i<count;i++){
                // Only the negative gradient is a feed-forward braking demand.
                double next=caps[(i+1)%count],v=caps[i];
                double feed=next<v && double.IsFinite(v)?Math.Max(-spec.BrakeForce/spec.Mass,
                    (next*next-v*v)/(2*Math.Max(.01,(points[i]-points[(i+1)%count]).Norm))):0;
                frames[i]=frames[i] with {Limit=v,Feed=feed};
            }
        }
    }

    // A .12 m step in room on a .65 m mesh can otherwise look like an apex.
    // Smooth the entire periodic offset. Reserve the overshoot of the filter
    // on neighbouring samples too, so tight sections remain inside the corridor.
    V[] SmoothRail(BodyPose[] line,double[] room,V[] points,int side){
#if S8_LAB
        int mode=spec.Version==SimulationVersion.GrandPrix?LabSettings.Current.RailModel:0;
        int radius=mode switch { 1 or 4 or 6=>12, 2=>8, _=>20 };
        double trimRate=mode is 3 or 4 or 6?.0015:.00055;
        if(mode is 5 or 6)for(int i=0;i<count;i++)room[i]=Math.Min(room[i],course.Track.BodyWidth+.53);
#else
        const int radius=20;
        const double trimRate=.00055;
#endif
        double[] target=new double[count];
        for(int i=0;i<count;i++){
            double sum=0;
            for(int j=-radius;j<=radius;j++)
                sum+=(radius+1-Math.Abs(j))*room[(i+j+count)%count];
            target[i]=sum/((radius+1)*(radius+1));
        }
        for(int i=0;i<count;i++){
            double trim=0;
            for(int j=-radius;j<=radius;j++){
                int k=(i+j+count)%count;
                trim=Math.Max(trim,target[k]-room[k]-trimRate*j*j);
            }
            double offset=Math.Max(0,target[i]-trim);
            points[i]=line[i].P+line[i].F.Left*(side*offset);
        }
        // The normal itself rotates quickly at the apex. Smooth small
        // high-frequency deviations in world space while preserving curves.
        var buffer=new V[count];
        for(int pass=0;pass<4;pass++){
            for(int i=0;i<count;i++){
                var near=points[(i+count-1)%count]+points[(i+1)%count];
                var far=points[(i+count-2)%count]+points[(i+2)%count];
                buffer[i]=(points[i]*17+near*12-far*3)*(1d/35);
            }
            (points,buffer)=(buffer,points);
        }
        return points;
    }

    internal RoadFrame Sample(double station,int side){
        double u=station/step;
        u-=count*Math.Floor(u/count);
        int i=Math.Min(count-1,(int)u);
        double t=u-i;
        var rail=rails[side+1];var a=rail[i];var b=rail[(i+1)%count];
        var pose=new BodyPose(a.Pose.P+(b.Pose.P-a.Pose.P)*t,(a.Pose.F+(b.Pose.F-a.Pose.F)*t).Unit);
        double limit=double.IsFinite(a.Limit+b.Limit)?a.Limit+(b.Limit-a.Limit)*t:Math.Min(a.Limit,b.Limit);
        return new(pose,a.Scale+(b.Scale-a.Scale)*t,a.Curvature+(b.Curvature-a.Curvature)*t,limit,a.Feed);
    }

    internal TrafficJoin Join(double s,BodyPose pose,double speed,int side){
        var target=Sample(s,side);
        double offset=(pose.P-target.Pose.P).Dot(target.Pose.F.Left);
        double slope=Math.Clamp(pose.F.Dot(target.Pose.F.Left)*target.Scale/Math.Max(.5,pose.F.Dot(target.Pose.F)),-.5,.5);
        double length=Math.Clamp(Math.Max(5,Math.Max(1,speed)*Math.Sqrt(6*Math.Abs(offset)/(.48*spec.Grip(speed,1))))/Math.Max(.5,target.Scale),5,245);
        return new(side,s,length,offset,slope);
    }

    internal TrafficJoin Launch(double station,BodyPose pose,CarSpec handling){
        // Hold the grid tangent on a clear straight. Shorten it for a nearby
        // turn, and certify the whole blend and its exit before using it.
        for(int hold=12;hold>=0;hold-=3){
            var path=Blend(hold,14);
            if(path!=null)return path;
        }
        return Blend(0,9)??Blend(0,6);

        TrafficJoin Blend(int hold,double blend){
            TrafficJoin best=null;
            double cost=double.PositiveInfinity;
            double length=hold+blend,end=station+length;
            for(int side=-1;side<=1;side++){
                var exit=Sample(end,side).Pose;
                double deviation=(exit.P-pose.P-pose.F*length).Norm;
                if(deviation>=cost)continue;
                var path=new TrafficJoin(side,station,length,0,0){
                    Grid=new(pose.P.X,pose.P.Z,pose.F.X,pose.F.Z,hold)};
                if(Inspect(path,0,handling,false,out _)!=DecisionReason.Accepted)continue;
                best=path;
                cost=deviation;
            }
            return best;
        }
    }

    private static BodyPose GridPose(double s,TrafficJoin join,RoadFrame rail){
        var grid=join.Grid;
        double run=s-join.Start;
        V start=grid.Origin+grid.Forward*run;
        if(run<=grid.Hold)return new(start,grid.Forward);
        double blend=join.Length-grid.Hold;
        double t=Math.Min(1,(run-grid.Hold)/blend);
        double u=1-t;
        double amount=t*t*t*(10+t*(-15+6*t));
        double slope=30*t*t*u*u/blend;
        V offset=rail.Pose.P-start;
        V tangent=grid.Forward*(1-amount)+rail.Pose.F*(rail.Scale*amount)+offset*slope;
        return new(start+offset*amount,tangent.Unit);
    }

    private BodyPose JoinPose(double s,TrafficJoin join,RoadFrame road){
        if(join.Grid!=null)return GridPose(s,join,road);
        double t=Math.Clamp((s-join.Start)/join.Length,0,1),u=1-t;
        double offset=join.Shift(s);
        double slope=-30*join.Offset*t*t*u*u/join.Length+join.Slope*u*u*(1+2*t-15*t*t);
        V f=road.Pose.F;
        return new(road.Pose.P+f.Left*offset,(f*(road.Scale*(1-road.Curvature*offset))+f.Left*slope).Unit);
    }

    internal RoadFrame At(double s,TrafficJoin join){
        if(s<join.Start && join.Approach!=null)return At(s,join.Approach);
        var road=Sample(s,join.Side);
        if(s>=join.Start+join.Length)return road;
        var p=JoinPose(s,join,road);
        var q=JoinPose(s+.16,join,Sample(s+.16,join.Side));
        double ds=Math.Max(.01,(q.P-p.P).Norm);
        double k=Math.Atan2(p.F.Cross(q.F),p.F.Dot(q.F))/ds;
        double curvatureLimit=.86*spec.LateralSpeed(Math.Abs(k),1);
        double limit=join.Grid==null?Math.Min(road.Limit,curvatureLimit):curvatureLimit;
        double feed=join.Grid==null?road.Feed:0;
        if(join.Braking is { } caps){
            double u=Math.Clamp((s-join.Start)/join.Length,0,1)*(caps.Length-1);
            int i=Math.Min((int)u,caps.Length-2);
            double a=caps[i],b=caps[i+1],v=a+(b-a)*(u-i);
            if(v<limit){
                limit=v;
                feed=Math.Clamp((b-a)*v*(caps.Length-1)/join.Length/(join.Grid==null?road.Scale:ds/.16),-spec.BrakeForce/spec.Mass,0);
            }
        }
        return new(p,ds/.16,k,limit,feed);
    }

    // Certify the entire join, its exit and the entry speed using physical travel.
    // The destination rail already carries the braking envelope from the entire lap.
    internal DecisionReason Inspect(TrafficJoin join,double speed,CarSpec handling,bool requireParallel,out double entryLimit,double? from=null){
        double start=from??join.Start;
        double exit=Math.Max(start,join.Start+join.Length);
        double after=exit+Math.Max(2.5*course.Track.BodyLength,.85*speed);
        int n=(int)Math.Ceiling((after-start)/1.25);
        var downstream=At(after,join);
        double grip=Math.Sqrt(handling.LateralGrip/spec.LateralGrip);
        double cap=downstream.Limit*grip;
        double brake=.50*Math.Min(handling.BrakeForce/handling.Mass,handling.Grip(0,1));
        entryLimit=0;
        for(int j=n-1;j>=0;j--){
            double s=start+(after-start)*j/n;
            var frame=At(s,join);
            if(requireParallel && s>=exit-.01 && !Parallel(s,join.Side))return DecisionReason.NoRoom;
            if(!course.OnRoad(frame.Pose,downstream.Pose))return DecisionReason.Sweep;
            double ds=(downstream.Pose.P-frame.Pose.P).Norm;
            cap=Math.Min(Math.Min(frame.Limit*grip,.92*handling.LateralSpeed(Math.Abs(frame.Curvature),1)),Math.Sqrt(cap*cap+2*brake*ds));
            downstream=frame;
        }
        entryLimit=cap;
        return speed<=cap+.65?DecisionReason.Accepted:DecisionReason.Profile;
    }

    // Cache the braking constraint of the extra transition curvature when committing.
    // Racing along a side rail already uses its periodic, whole-lap backward envelope.
    internal void PrepareJoin(TrafficJoin join){
        int n=(int)Math.Ceiling(join.Length/.9);
        var caps=new double[n+1];
        var next=At(join.Start+join.Length,join);
        // A finite JSON encoding for an unbounded straight, safe to square.
        caps[n]=Math.Min(Math.Sqrt(double.MaxValue)*.5,next.Limit);
        for(int i=n-1;i>=0;i--){
            var curr=At(join.Start+join.Length*i/n,join);
            double metres=(next.Pose.P-curr.Pose.P).Norm;
            double brake=.48*Math.Min(spec.Grip(0,1),spec.BrakeForce/spec.Mass);
            caps[i]=Math.Min(curr.Limit,Math.Sqrt(caps[i+1]*caps[i+1]+2*brake*metres));
            next=curr;
        }
        join.Braking=caps;
    }

    internal bool Parallel(double s,int side){
        var a=Sample(s,side).Pose;var b=Sample(s,side==0?1:0).Pose;
        return Math.Abs((a.P-b.P).Dot(b.F.Left))>=.5*(course.Track.BodyWidth*(1+Math.Abs(a.F.Dot(b.F)))+
            course.Track.BodyLength*Math.Abs(a.F.Cross(b.F)))+.22;
    }
}

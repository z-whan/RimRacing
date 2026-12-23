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
    // Policy 8. 0 keeps the original offset-rail reserve, 1 matches the racing
    // line, 2 is the latest braking point a driver may choose for one corner.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double Commit {get;init;}
    // Policy 8. Fraction of the side rail's offset. 0 means the full rail.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double Reach {get;init;}
    internal bool Valid => Commit is >=0 and <=2 && Reach is >=0 and <=2 && (Grid==null || Grid.Valid && Grid.Hold<Length && Approach==null) && (Braking==null || Braking.Length is >=2 and <=279 && Array.TrueForAll(Braking,v=>double.IsFinite(v) && v>=0)) && (Approach==null || Approach.Approach==null && Approach.Valid && Approach.Start<=Start) && Side is >=-1 and <=1 && double.IsFinite(Start) && Length is >=3 and <=250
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
    // Limit and feed of the offset rails at the two higher commitments.
    private readonly (double Limit,double Feed)[][][] committed={new (double,double)[3][],new (double,double)[3][]};
    // A second pair of rails, as far out as the road allows. Reach 1 to 2.
    private readonly RoadFrame[][] outer=new RoadFrame[3][];
    private readonly (double Limit,double Feed)[][][] committedOuter={new (double,double)[3][],new (double,double)[3][]};
    internal readonly record struct Bend(double Entry,double Apex,double Exit,int Side,double Drop,double Speed,int Key=0);
    internal readonly Bend[] Bends;
    private readonly double step;
    private readonly int count;
    internal RacecraftRoad(TrafficCourse course,TrafficReference reference,CarSpec spec){
        this.course=course;this.spec=spec;
        count=(int)Math.Ceiling(course.Track.Length/.65);
        step=course.Track.Length/count;
        var line=new BodyPose[count];
        var room=new double[count];
        for(int i=0;i<count;i++)line[i]=reference.Frame(i*step);
        bool wider=spec.Version>=SimulationVersion.GrandPrix;
        foreach(var (side,far) in wider?new[]{(0,false),(-1,false),(1,false),(-1,true),(1,true)}:new[]{(0,false),(-1,false),(1,false)}){
            var points=new V[count];
            for(int i=0;i<count;i++){
                var p=line[i];
                room[i]=0;
                if(side==0)continue;
                V normal=p.F.Left*side;
                bool modern=spec.Version>=SimulationVersion.Endurance;
                double margin=modern?.40:.20;
                double reach=Math.Min(far?RaceMoves.Outermost:modern?1.86:2.3,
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
            var frames=(far?outer:rails)[side+1]=new RoadFrame[count];
            var caps=new double[count];
            var bend=new double[count];
            for(int i=0;i<count;i++){
                V a=points[i]-points[(i+count-1)%count],b=points[(i+1)%count]-points[i];
                double metres=(a.Norm+b.Norm)*.5;
                double k=Math.Atan2(a.Cross(b),a.Dot(b))/Math.Max(.01,metres);
                var pose=side==0?line[i]:new BodyPose(points[i],(a+b).Unit);
                frames[i]=new(pose,metres/step,k,0,0);bend[i]=k;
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
            if(side!=0 && spec.Version>=SimulationVersion.GrandPrix)for(int level=0;level<2;level++)
                (far?committedOuter:committed)[level][side+1]=Envelope(points,bend,.97,level==0?.72:RaceMoves.LatestBudget,level==1);
        }
        Bends=spec.Version>=SimulationVersion.GrandPrix?FindBends():Array.Empty<Bend>();
        if(spec.Version>=SimulationVersion.GrandPrix)slowest=Slowest(rails[1]);
    }

    // Lowest speed the racing line asks for within the distance a car needs to
    // stop from that station. A car racing normally does not go below it.
    readonly double[] slowest;
    double[] Slowest(RoadFrame[] line){
        var result=new double[count];
        double brake=.72*Math.Min(spec.BrakeForce/spec.Mass,spec.Grip(0,1)),top=spec.PredictedTopSpeed;
        for(int i=0;i<count;i++){
            double v=Math.Min(top,line[i].Limit),low=v;
            int n=Math.Min(count-1,(int)((v*v/(2*brake)+4)/step));
            for(int j=1;j<=n;j++)low=Math.Min(low,line[(i+j)%count].Limit);
            result[i]=low;
        }
        return result;
    }
    internal double Slowest(double station){
        if(slowest==null)return 0;
        double u=station/step;u-=count*Math.Floor(u/count);
        return slowest[Math.Min(count-1,(int)u)];
    }

    (double,double)[] Envelope(V[] points,double[] bend,double lateral,double braking,bool late){
        var caps=new double[count];
        for(int i=0;i<count;i++)caps[i]=lateral*spec.LateralSpeed(Math.Abs(bend[i]),1);
        double brake=braking*Math.Min(spec.BrakeForce/spec.Mass,spec.Grip(0,1));
        for(int j=2*count-1;j>=0;j--){
            int i=j%count,next=(i+1)%count;
            double v=caps[next],room=brake;
            if(late && double.IsFinite(v)){
                // A late brake reaches into the bend. Cornering comes first, the brakes
                // get what is left of the friction circle. Ignoring that, the car
                // arrives at the slowest point too fast and slides off its line.
                double grip=spec.Grip(v,1),side=Math.Abs(bend[next])*v*v;
                room=Math.Min(brake,lateral*Math.Sqrt(Math.Max(0,grip*grip-side*side)));
            }
            caps[i]=Math.Min(caps[i],Math.Sqrt(v*v+2*room*(points[i]-points[next]).Norm));
        }
        var result=new (double,double)[count];
        for(int i=0;i<count;i++){
            double next=caps[(i+1)%count],v=caps[i];
            result[i]=(v,next<v && double.IsFinite(v)?Math.Max(-spec.BrakeForce/spec.Mass,
                (next*next-v*v)/(2*Math.Max(.01,(points[i]-points[(i+1)%count]).Norm))):0);
        }
        return result;
    }

    // Braking zones of the racing line: where the envelope starts to fall at
    // more than 2 m/s², its minimum, and the end of the bend that follows.
    Bend[] FindBends(){
        var line=rails[1];
        var list=new System.Collections.Generic.List<Bend>();
        double top=.98*spec.PredictedTopSpeed;
        for(int i=0;i<count;i++){
            if(line[i].Feed>=-2 || line[(i+count-1)%count].Feed<-2)continue;
            int j=i,quiet=0,low=i;
            while(j<i+count && quiet<4){
                quiet=line[j%count].Feed<-2?0:quiet+1;
                if(line[j%count].Limit<line[low%count].Limit)low=j;
                j++;
            }
            while(low<i+count && line[(low+1)%count].Limit<line[low%count].Limit)low++;
            double entry=Math.Min(top,line[i].Limit),speed=line[low%count].Limit;
            double turn=0;
            for(int n=low-6;n<=low+6;n++)turn+=line[(n+count)%count].Curvature;
            int side=Math.Sign(turn);
            int end=low;
            while(end<low+count && Math.Abs(line[end%count].Curvature)>.02 && end-low<60)end++;
            if(entry-speed>=3 && side!=0 &&
               (list.Count==0 || low*step-list[^1].Apex>4))
                list.Add(new(i*step,low*step,end*step,side,entry-speed,speed));
        }
        return list.ToArray();
    }

    // Every bend of the racing line, braked for or not: the tightest point within 10 m.
    (double S,int Side)[] apexes;
    internal (double S,int Side)[] Apexes=>apexes??=FindApexes();
    (double S,int Side)[] FindApexes(){
        double lap=course.Track.Length;int n=(int)lap;
        var bend=new double[n];
        for(int i=0;i<n;i++)bend[i]=Sample(i*lap/n,0).Curvature;
        var list=new System.Collections.Generic.List<(double,int)>();
        for(int i=0;i<n;i++){
            double top=Math.Abs(bend[i]);
            if(top<.03)continue;
            bool peak=true;
            for(int j=-10;j<=10 && peak;j++){
                double other=Math.Abs(bend[(i+j+n)%n]);
                peak=!(other>top || j<0 && other==top);
            }
            if(peak)list.Add((i*lap/n,Math.Sign(bend[i])));
        }
        return list.ToArray();
    }
    internal bool NextApex(double station,out double apex,out int side){
        double lap=course.Track.Length,best=double.PositiveInfinity;apex=0;side=0;
        foreach(var (s,turn) in Apexes){
            double d=s-station;d-=lap*Math.Floor(d/lap);
            if(d<best){best=d;apex=station+d;side=turn;}
        }
        return side!=0;
    }

    // The next braking zone whose apex lies ahead of a station (unwrapped).
    internal bool Ahead(double station,out Bend bend){
        bend=default;
        double lap=course.Track.Length,best=double.PositiveInfinity;
        foreach(var b in Bends){
            double d=b.Apex-station;d-=lap*Math.Floor(d/lap);
            if(d>=best)continue;
            best=d;double shift=station+d-b.Apex;
            bend=b with {Entry=b.Entry+shift,Apex=b.Apex+shift,Exit=b.Exit+shift,
                Key=(int)Math.Round(shift/lap)*64+Array.IndexOf(Bends,b)};
        }
        return Bends.Length>0;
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

    internal RoadFrame Sample(double station,int side)=>Interpolate(station,rails[side+1]);
    // Offset of a point from the racing line, as a side and a reach.
    internal bool Line(double station,double offset,out int side,out double reach){
        side=Math.Sign(offset);reach=0;
        if(side==0 || outer[side+1]==null)return false;
        var line=Sample(station,0).Pose;
        double full=(Sample(station,side).Pose.P-line.P).Dot(line.F.Left)*side,most=(Interpolate(station,outer[side+1]).Pose.P-line.P).Dot(line.F.Left)*side;
        double wanted=Math.Abs(offset);
        if(full<.3 || wanted>most+.05)return false;
        reach=wanted<=full?Math.Max(.2,wanted/full):1+Math.Clamp((wanted-full)/Math.Max(.01,most-full),0,1);
        return true;
    }
    RoadFrame Interpolate(double station,RoadFrame[] rail){
        double u=station/step;
        u-=count*Math.Floor(u/count);
        int i=Math.Min(count-1,(int)u);
        double t=u-i;
        var a=rail[i];var b=rail[(i+1)%count];
        var pose=new BodyPose(a.Pose.P+(b.Pose.P-a.Pose.P)*t,(a.Pose.F+(b.Pose.F-a.Pose.F)*t).Unit);
        double limit=double.IsFinite(a.Limit+b.Limit)?a.Limit+(b.Limit-a.Limit)*t:Math.Min(a.Limit,b.Limit);
        return new(pose,a.Scale+(b.Scale-a.Scale)*t,a.Curvature+(b.Curvature-a.Curvature)*t,limit,a.Feed);
    }

    // Rail of a join, with its commitment and reach. Squared speeds and feeds
    // are linear in the braking budget, so a weighted mean is a real envelope.
    internal RoadFrame Sample(double station,TrafficJoin join)=>Sample(station,join.Side,join.Commit,join.Reach);
    RoadFrame Sample(double station,int side,double commit,double reach){
        if(reach>1 && side!=0 && outer[side+1]!=null){
            var near=Sample(station,side,commit,0);
            var wide=Rail(station,outer[side+1],committedOuter,side,commit);
            double w=reach-1;
            var body=new BodyPose(near.Pose.P+(wide.Pose.P-near.Pose.P)*w,(near.Pose.F+(wide.Pose.F-near.Pose.F)*w).Unit);
            return new(body,near.Scale+(wide.Scale-near.Scale)*w,near.Curvature+(wide.Curvature-near.Curvature)*w,
                Math.Min(near.Limit+(wide.Limit-near.Limit)*w,.97*spec.LateralSpeed(Math.Abs(near.Curvature+(wide.Curvature-near.Curvature)*w),1)),
                near.Feed+(wide.Feed-near.Feed)*w);
        }
        var road=Rail(station,rails[side+1],committed,side,commit);
        if(side==0 || reach is 0 or >=1)return road;
        var line=Sample(station,0);
        var pose=new BodyPose(line.Pose.P+(road.Pose.P-line.Pose.P)*reach,(line.Pose.F+(road.Pose.F-line.Pose.F)*reach).Unit);
        return new(pose,line.Scale+(road.Scale-line.Scale)*reach,line.Curvature+(road.Curvature-line.Curvature)*reach,
            Math.Min(line.Limit+(road.Limit-line.Limit)*reach,spec.LateralSpeed(Math.Abs(line.Curvature+(road.Curvature-line.Curvature)*reach),1)*.97),
            line.Feed+(road.Feed-line.Feed)*reach);
    }
    RoadFrame Rail(double station,RoadFrame[] frames,(double Limit,double Feed)[][][] budgets,int side,double commit){
        var road=Interpolate(station,frames);
        if(commit>0 && side!=0){
            double u=station/step;
            u-=count*Math.Floor(u/count);
            int i=Math.Min(count-1,(int)u),n=(i+1)%count;
            double t=u-i;
            (double Limit,double Feed) At(int level){
                if(level==0)return (road.Limit,road.Feed);
                var rail=budgets[level-1][side+1];
                return (rail[i].Limit+(rail[n].Limit-rail[i].Limit)*t,rail[i].Feed);
            }
            int low=commit>=1?1:0;
            double w=commit-low;
            var a=At(low);var b=At(low+1<=2?low+1:2);
            double limit=double.IsFinite(a.Limit+b.Limit)?Math.Sqrt(a.Limit*a.Limit*(1-w)+b.Limit*b.Limit*w):Math.Min(a.Limit,b.Limit);
            road=road with {Limit=limit,Feed=a.Feed+(b.Feed-a.Feed)*w};
        }
        return road;
    }
    static double Raise(double commit)=>commit<=1?1+.286*commit:1.286+(RaceMoves.LatestBudget/.56-1.286)*(commit-1);

    internal TrafficJoin Join(double s,BodyPose pose,double speed,int side,double commit=0,double reach=0){
        var target=Sample(s,side,commit,reach);
        double offset=(pose.P-target.Pose.P).Dot(target.Pose.F.Left);
        double slope=Math.Clamp(pose.F.Dot(target.Pose.F.Left)*target.Scale/Math.Max(.5,pose.F.Dot(target.Pose.F)),-.5,.5);
        double length=Math.Clamp(Math.Max(5,Math.Max(1,speed)*Math.Sqrt(6*Math.Abs(offset)/(.48*spec.Grip(speed,1))))/Math.Max(.5,target.Scale),5,245);
        return new(side,s,length,offset,slope){Commit=side==0?0:commit,Reach=side==0?0:reach};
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
        var road=Sample(s,join);
        if(s>=join.Start+join.Length)return road;
        var p=JoinPose(s,join,road);
        var q=JoinPose(s+.16,join,Sample(s+.16,join));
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
    internal DecisionReason Inspect(TrafficJoin join,double speed,CarSpec handling,bool requireParallel,out double entryLimit,double? from=null,double share=.50){
        double start=from??join.Start;
        double exit=Math.Max(start,join.Start+join.Length);
        double after=exit+Math.Max(2.5*course.Track.BodyLength,.85*speed);
        int n=(int)Math.Ceiling((after-start)/1.25);
        var downstream=At(after,join);
        double grip=Math.Sqrt(handling.LateralGrip/spec.LateralGrip);
        double cap=downstream.Limit*grip;
        double brake=share*Raise(Math.Max(join.Commit,join.Approach?.Commit??0))*Math.Min(handling.BrakeForce/handling.Mass,handling.Grip(0,1));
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
            double brake=.48*Raise(join.Commit)*Math.Min(spec.Grip(0,1),spec.BrakeForce/spec.Mass);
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

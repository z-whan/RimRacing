using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public enum CornerMove { Follow, Inside, Outside, Switchback, Cover }

public sealed class CornerPath
{
    public CornerMove Move;
    public int Rival;
    public double Start, Entry, Exit, End, Sign;
    public int PlannedGripBand;
    public double[] Marks, Offsets, Speeds;
    public double Offset(double s){
        int i=0;
        while(i+1<Marks.Length-1 && s>Marks[i+1])i++;
        double t=Math.Clamp((s-Marks[i])/(Marks[i+1]-Marks[i]),0,1);
        return Offsets[i]+(Offsets[i+1]-Offsets[i])*t*t*t*(10+t*(-15+6*t));
    }
    public double Speed(double s){
        double u=Math.Clamp((s-Start)/(End-Start),0,1)*(Speeds.Length-1);
        int i=Math.Min((int)u,Speeds.Length-2);
        return Speeds[i]+(Speeds[i+1]-Speeds[i])*(u-i);
    }
    internal bool Valid(int count)=>Enum.IsDefined(Move) && Rival>=0 && Rival<count &&
        double.IsFinite(Entry) && (Sign==1 || Sign==-1) && Entry<Exit && Exit<End &&
        End>Start && Marks?.Length==5 && Marks[0]==Start && Marks[4]==End &&
        Offsets?.Length==5 && Speeds?.Length>=2 && Speeds.Length<512 &&
        Marks.All(double.IsFinite) && Offsets.All(double.IsFinite) && Speeds.All(v=>double.IsFinite(v)&&v>=0) &&
        Enumerable.Range(1,4).All(i=>Marks[i]>Marks[i-1]);
}

internal sealed class CornerPlanner
{
    private readonly record struct Bend(double Start,double Length,int Sign);
    private readonly List<Bend> bends=new();
    private readonly TrafficCourse course;
    private Circuit Track=>course.Track;
    internal CornerPlanner(TrafficCourse course,FinalTrajectory final=null){
        this.course=course;
        int n=(int)Math.Ceiling(Track.Length);double ds=Track.Length/n;
        V Heading(double station)=>final==null ? Track.Geometry(station).Velocity.Unit :
            final.Plan.Track.Geometry(final.Arc(station)).Velocity.Unit;
        var sides=new int[n];
        for(int i=0;i<n;i++){
            V f=Heading(i*ds-2),g=Heading(i*ds+2);
            double yaw=Math.Atan2(f.Cross(g),f.Dot(g));
            if(Math.Abs(yaw)>0.075)sides[i]=Math.Sign(yaw);
        }
        for(int i=0;i<n;i++){
            if(sides[i]==0 || sides[(i+n-1)%n]==sides[i])continue;
            int j=1;while(j<n && sides[(i+j)%n]==sides[i])j++;
            if(j*ds>=5 && j*ds<Track.Length*0.55)bends.Add(new(i*ds,j*ds,sides[i]));
        }
    }

    internal static V Point(Circuit t,double s,double offset){
        var g=t.Geometry(s);return g.P+g.Velocity.Unit.Left*offset;
    }
    internal static BodyPose Frame(Circuit t,CornerPath path,double s){
        V P(double u)=>Point(t,u,path.Offset(u));
        return new(P(s),(P(s+0.045)-P(s-0.045)).Unit);
    }
    private static double Lateral(Circuit t,RaceEntry c){
        var g=t.Geometry(c.S);return (c.Pose.P-g.P).Dot(g.Velocity.Unit.Left);
    }

    // Extrapolate only motion visible at the current instant. Predicted traffic
    // keeps its observed lateral trend briefly and brakes for its own curvature.
    private sealed class Forecast
    {
        internal const double Dt=0.20;
        internal readonly BodyPose[] P=new BodyPose[91];
        internal readonly double[] S=new double[91],Vels=new double[91];
        internal Forecast(Circuit t,RaceEntry car,double s,double offset){
            P[0]=car.Pose;S[0]=s;Vels[0]=car.Speed;
            var g=t.Geometry(s);
            double drift=Math.Clamp(car.Pose.F.Dot(g.Velocity.Unit.Left)*car.Speed,-1.4,1.4);
            for(int i=1;i<P.Length;i++){
                double before=S[i-1],v=Vels[i-1],time=i*Dt;
                var a=t.Geometry(before+Math.Max(2,0.7*v));
                double k=a.Velocity.Cross(a.Acceleration)/Math.Pow(a.Velocity.Norm,3);
                double factor=Math.Max(0.5,1-k*offset);
                // Continue the measured pace and decay its recent trend. This
                // requires neither the rival's vehicle specification nor its target.
                double next=Math.Max(0,car.Speed+Math.Clamp(car.ObservedAcceleration,-3,3)*
                    (1-Math.Exp(-time/0.65))*0.65);
                if(car.Handling is {Legacy:false} spec){
                    // Preserve the observed trend, bounded by the rival's tyres, power and corner.
                    double bound=spec.LateralSpeed(Math.Abs(k/factor),1)*.87;
                    double desired=Math.Min(next,bound);
                    double min=spec.Forces(v,k/factor,0,1).Longitudinal;
                    double max=spec.Forces(v,k/factor,1,0).Longitudinal;
                    next=spec.IntegrateSpeed(v+Math.Clamp(desired-v,min*Dt,max*Dt));
                }
                S[i]=before+(next+v)*0.5*Dt/factor;Vels[i]=next;
                double lateral=offset+drift*(1-Math.Exp(-time));
                var h=t.Geometry(S[i]);P[i]=new(h.P+h.Velocity.Unit.Left*lateral,h.Velocity.Unit);
            }
        }
        internal int Index(double time)=>Math.Clamp((int)Math.Floor(time/Dt),0,P.Length-2);
        internal double EarliestFollowingScore(double gate)
        {
            // If turning directly onto the leader's line is infeasible, staying
            // behind still cannot reach the gate before that leader. Compare
            // against its forecast without crediting any extra following delay.
            int next=Array.FindIndex(S,s=>s>=gate);
            if(next<=0 || S[next]<=S[next-1])return double.NegativeInfinity;
            double part=(gate-S[next-1])/(S[next]-S[next-1]);
            return (next-1+part)*Dt-Math.Min(0.8,Vels[next]*0.035)-0.08;
        }
        internal BodyPose Pose(double time){
            int i=Index(time);double f=Math.Clamp(time/Dt-i,0,1);
            return new(P[i].P+(P[i+1].P-P[i].P)*f,(P[i].F+(P[i+1].F-P[i].F)*f).Unit);
        }
    }

    internal CornerPath Choose(RaceEntry car,RaceEntry[] field,CarSpec[] models,int tick,bool counter=false,
        Action<DecisionDiagnostic> observe=null){
        if(car.Speed<3 || car.Recovering || car.Reversing || !counter && tick<car.NextCornerCheck)return null;
        car.NextCornerCheck=tick+(car.Driver==null?24:18+(int)(24*(1-car.Driver.Profile.Racecraft)));
        double entry=0,exit=0,sign=0,nearest=double.PositiveInfinity;
        foreach(var bend in bends){
            double d=bend.Start-car.S;
            d-=Track.Length*Math.Floor(d/Track.Length+0.5);
            if(d< -0.68*bend.Length || d>Math.Clamp(car.Speed*2.5,14,36) || d>=nearest)continue;
            nearest=d;entry=car.S+d;exit=entry+bend.Length;sign=bend.Sign;
        }
        if(sign==0 || !counter && Math.Abs(entry-car.LastCorner)<2){
            observe?.Invoke(new(tick,car.Id,-1,"corner",-1,sign==0?DecisionReason.NoBend:DecisionReason.Locked));return null;
        }
        RaceEntry rival=null;double gap=100;
        var observers=new List<(RaceEntry Car,double Gap)>();
        foreach(var other in field){
            if(other==car || other.Inactive || other.Pit>=PitPhase.Inbound)continue;
            double d=other.S-car.S;d-=Track.Length*Math.Floor(d/Track.Length+0.5);
            if(Math.Abs(d)<65)observers.Add((other,d));
            if(Math.Abs(d)<Math.Abs(gap)){rival=other;gap=d;}
        }
        if(rival==null || Math.Abs(gap)>Math.Min(14,Math.Max(6,car.Speed)) ||
           gap< -3 && (nearest<4 || rival.Speed+0.4<car.Speed)){
            observe?.Invoke(new(tick,car.Id,rival?.Id??-1,"corner",-1,DecisionReason.NoRival));return null;
        }
        void Decision(CornerMove move,DecisionReason reason)=>observe?.Invoke(new(tick,car.Id,rival.Id,"corner",(int)move,reason));
        // The overlap partner gets space from turn-in through exit. Far-behind
        // followers have no claim on the apex.
        var spec=car.Handling??models[car.Model];double start=car.S;
        double initial=Lateral(Track,car),otherOffset=Lateral(Track,rival)*sign;
        double apex=entry+0.5*(exit-entry);
        bool midcorner=apex-start<3;
        if(exit-start<5)return null;
        double sideWidth=double.PositiveInfinity,outerWidth=sideWidth;
        for(double u=Math.Max(start,entry);u<=exit;u+=1.5){
            var st=Track.Sample(u);
            sideWidth=Math.Min(sideWidth,sign>0?st.LeftWidth:st.RightWidth);
            outerWidth=Math.Min(outerWidth,sign>0?st.RightWidth:st.LeftWidth);
        }
        double margin=Track.BodyWidth/2+0.32;
        double inside=Math.Min(1.65,sideWidth-margin),outside=Math.Min(1.65,outerWidth-margin);
        // A single asymmetric edge must not veto an otherwise viable corridor.
        // Final certification checks the swept and driven body, including the tail.
        if(inside<0 || outside<0 || inside+outside<Track.BodyWidth+0.55){
            observe?.Invoke(new(tick,car.Id,rival.Id,"corner",-1,DecisionReason.NoRoom));return null;
        }
        var traffic=observers.Select(o=>new Forecast(Track,o.Car,start+o.Gap,Lateral(Track,o.Car))).ToArray();
        var leader=traffic[observers.FindIndex(o=>o.Car==rival)];
        double end=exit+Math.Min(18,Track.Length/9);
        CornerPath best=null;
        double bestScore=gap>0 ? leader.EarliestFollowingScore(end) : double.NegativeInfinity;
        foreach(CornerMove move in Enum.GetValues<CornerMove>()){
            if((counter || midcorner) && move!=CornerMove.Follow && move!=CornerMove.Switchback ||
                move==CornerMove.Cover && (gap>0 || nearest<4 || car.Speed-rival.Speed>0.4) ||
                move==CornerMove.Switchback && (otherOffset<0.18 || gap< -Track.BodyLength) ||
                move==CornerMove.Inside && (gap< -1 || otherOffset>inside-Track.BodyWidth) ||
                move==CornerMove.Outside && gap< -3){Decision(move,DecisionReason.Ineligible);continue;}
            double first=Math.Clamp(entry-start,3,(apex-start)*0.8 <3 ? 3 : (apex-start)*0.8)+start;
            if(midcorner)first=start+0.15*(exit-start);
            else if(first>=apex){Decision(move,DecisionReason.Ineligible);continue;}
            bool cross=move==CornerMove.Switchback, outer=move==CornerMove.Outside;
            double apexAt=cross?Math.Max(first+0.5,entry+0.24*(exit-entry)):apex;
            if(midcorner && move==CornerMove.Follow)apexAt=first+0.5;
            double line=move==CornerMove.Follow ? (gap<0?initial:Lateral(Track,rival)) : sign*(outer||cross?-outside:inside);
            var path=new CornerPath{Move=move,Rival=rival.Id,Start=start,Entry=entry,Exit=exit,End=end,Sign=sign,
                Marks=new[]{start,first,apexAt,cross?exit-0.05*(exit-entry):exit,end},Offsets=new[]{initial,line,
                    cross?-sign*outside:line,cross?sign*Math.Min(1.2,inside):line,
                    cross?sign*inside:line}};
            // A defensive inside line carries its small radius through the apex.
            // Release steering after the apex along a wider exit when clear.
            if(move==CornerMove.Cover)path.Offsets[3]=path.Offsets[4]=-sign*outside*0.65;
            if(midcorner && cross)path.Offsets[1]=path.Offsets[2]=initial;
            path.Offsets[4]=0;
            if(!Profile(path,spec,car)){Decision(move,DecisionReason.Profile);continue;}
            double score=Evaluate(path,car,spec,traffic,leader,out bool risk,out var reason);
            if(move==CornerMove.Follow){
                Decision(move,double.IsFinite(score)?DecisionReason.Baseline:reason);
                if(double.IsFinite(score))bestScore=score-(car.Driver==null?0.08:0.16*(1-car.Driver.Profile.Aggression));continue;
            }
            if(risk){Decision(move,reason);continue;}
            if(score<bestScore){
                if(best!=null)Decision(best.Move,DecisionReason.Replaced);
                bestScore=score;best=path;
            }else Decision(move,DecisionReason.Score);
        }
        if(best!=null)Decision(best.Move,DecisionReason.Accepted);
        return best;
    }

    internal bool Profile(CornerPath path,CarSpec spec,RaceEntry car){
        int n=1+(int)Math.Ceiling((path.End-path.Start)/0.7);
        if(n>=512)return false;
        var cap=new double[n];var dist=new double[n];var curve=new double[n];
        double ds=(path.End-path.Start)/(n-1);BodyPose last=car.Pose;
        for(int i=0;i<n;i++){
            double s=path.Start+i*ds;var pose=Frame(Track,path,s);
            if(!Track.Fits(pose.P,pose.F,0.35) || !course.OnRoad(last,pose))return false;
            dist[i]=(pose.P-last.P).Norm;
            double k=i==0?0:Math.Abs(Math.Atan2(last.F.Cross(pose.F),last.F.Dot(pose.F)))/Math.Max(0.01,dist[i]);
            curve[i]=k;cap[i]=0.83*(spec.Legacy ? spec.CornerSpeed(k,1) : spec.LateralSpeed(k,1));last=pose;
        }
        // The next braking zone can begin before the exit gate. Continue
        // the braking envelope into the reference used after this manoeuvre.
        var downstream=car.Reference??course.Reference(spec);
        cap[n-1]=Math.Min(cap[n-1],0.83*car.ReferenceSpeedFactor*Math.Min(downstream.BrakingSpeed(path.End),downstream.BrakingSpeed(path.End+2)));
        for(int i=n-2;i>=0;i--){
            double v=Math.Min(cap[i],cap[i+1]);
            double usable=-spec.Forces(v,curve[i+1],0,1).Longitudinal;
            cap[i]=Math.Min(cap[i],Math.Sqrt(cap[i+1]*cap[i+1]+2*dist[i+1]*0.78*Math.Max(0,usable)));
        }
        path.PlannedGripBand=car.GripBand;
        path.Speeds=cap;
        return car.Speed<=cap[0]+0.35;
    }

    private double Evaluate(CornerPath path,RaceEntry car,CarSpec spec,Forecast[] traffic,Forecast rival,out bool risk,out DecisionReason reason){
        double s=path.Start,v=car.Speed,time=0;
        BodyPose last=car.Pose;risk=false;reason=DecisionReason.Forecast;bool overlapsAtTurnIn=false;
        while(s<path.End && time<17.8){
            const double dt=1d/12;
            var pose=Frame(Track,path,s);
            var ahead=Frame(Track,path,s+0.16);
            double target=path.Speed(s+0.2*v);
            if(path.Move==CornerMove.Follow){
                int i=rival.Index(time);
                if(rival.S[i]>=s)target=Math.Min(target,Math.Max(0,rival.Vels[i]+(rival.S[i]-s-5)*0.8));
            }
            var motion=PackRace.DriveStep(s,v,last,spec,pose,ahead,target,dt);
            var next=motion.Pose;
            s=motion.S;
            if(path.Move!=CornerMove.Follow && (!Track.Fits(next.P,next.F,0.22) || !course.OnRoad(last,next))){
                risk=true;reason=DecisionReason.Sweep;return double.PositiveInfinity;
            }
            if(path.Move==CornerMove.Inside && s<=0.5*(path.Entry+path.Exit)){
                var opponent=rival.Pose(time+dt);
                var delta=next.P-opponent.P;
                if(next.F.Dot(opponent.F)>0.5 && Math.Abs(delta.Dot(opponent.F))<Track.BodyLength*0.85 &&
                   Math.Abs(delta.Dot(opponent.F.Left))>=Track.BodyWidth)overlapsAtTurnIn=true;
            }
            if(path.Move!=CornerMove.Follow)foreach(var other in traffic){
                if(BodyContact.Swept(last,next,other.Pose(time),other.Pose(time+dt),Track.BodyWidth+0.28,Track.BodyLength+0.5)){
                    risk=true;reason=DecisionReason.Occupied;return double.PositiveInfinity;
                }
            }
            last=next;v=motion.Speed;time+=dt;
        }
        if(s<path.End || path.Move==CornerMove.Inside && !overlapsAtTurnIn){risk=true;return double.PositiveInfinity;}
        return time+(path.End-s)/Math.Max(2,v)-Math.Min(0.8,v*0.035);
    }
}

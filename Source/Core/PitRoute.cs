using System;

namespace RimRacing.Core;

// Station is the same unwrapped timing coordinate used on both branches.
// Build once per frozen chassis. The offset follows the connected asphalt
// cross-section; markers identify the branch and never supply wheel targets.
internal sealed class PitRoute {
    internal const double Limit=9;
    internal readonly double Start,End,Line,Release,Length,PassSeconds;
    internal readonly string Fault;
    internal readonly int ExitSide;
    readonly BodyPose[] samples;
    readonly double[] speed,scale;
    readonly double interval;
    readonly PitLane lane;
    readonly System.Collections.Generic.Dictionary<string,double> dockSpeeds;
    internal double DockSpeed(ServiceBay bay)=>dockSpeeds[bay.Id];

    internal PitRoute(TrafficCourse course,TrafficReference reference,CarSpec car,PitLane branch){
        lane=branch;var track=course.Track;
        if(car.Version>=SimulationVersion.Endurance)dockSpeeds=new();
        double join=Math.Min(24,(track.Length-(lane.Exit-lane.Entry))*.22);
        Start=lane.Entry-join;End=lane.Exit+join;
        int n=(int)Math.Ceiling((End-Start)/.25);
        interval=(End-Start)/n;samples=new BodyPose[n+1];speed=new double[n+1];scale=new double[n+1];
        var points=new V[n+1];
        double first=lane.FirstGuide,last=lane.LastGuide;
        double Edge(double s,double guide){
            var g=track.Geometry(s);var target=lane.Frame(guide);
            int side=Math.Sign((target.P-track.Geometry(guide).P).Dot(track.Geometry(guide).Velocity.Unit.Left));
            if(side==0)return 0;
            return side*Math.Max(0,Math.Min(5,track.Surface.RayWidth(g.P,g.Velocity.Unit.Left*side)-track.BodyWidth*.5-.45));
        }
        double entryEdge=Edge(lane.Entry,first),exitEdge=Edge(lane.Exit,last);
        double entryOffset=entryEdge,exitOffset=exitEdge;
        RacecraftRoad road=null;
        if(car.Version>=SimulationVersion.PitMerge){
            road=reference.Road??=new RacecraftRoad(course,reference,car);
            var g=track.Geometry(lane.Exit);
            var edge=g.P+g.Velocity.Unit.Left*exitEdge;
            var line=road.Sample(lane.Exit,0).Pose;
            int side=Math.Sign((edge-line.P).Dot(line.F.Left));
            if((road.Sample(lane.Exit,side).Pose.P-edge).Norm<(line.P-edge).Norm)ExitSide=side;
        }
        V Point(double s){
            var g=track.Geometry(s);
            if(s<=lane.Entry || s>=lane.Exit){
                bool inbound=s<=lane.Entry;
                var race=!inbound && ExitSide!=0?road.Sample(s,ExitSide).Pose.P:reference.Frame(s).P;
                double blend=Smooth((inbound?s-Start:End-s)/join);
                var edge=g.P+g.Velocity.Unit.Left*(inbound?entryOffset:exitOffset);
                return race+(edge-race)*blend;
            }
            var path=lane.Frame(s);
            double extra=s<first?entryOffset*(1-Smooth((s-lane.Entry)/(first-lane.Entry))):
                s>last?exitOffset*Smooth((s-last)/(lane.Exit-last)):0;
            return path.P+g.Velocity.Unit.Left*extra;
        }
        double enter=0,leave=0;
        // A bend can pinch the approach between samples of the main racing
        // line. Try successively smaller nonzero offsets and recertify the hull.
        double[] factors={1,.75,.50,.30};
        int attempts=ExitSide==0?factors.Length:2*factors.Length;
        for(int attempt=0;attempt<attempts;attempt++){
            // Retain P4's certified centre join if the side rail pinches on this layout.
            if(attempt==factors.Length)ExitSide=0;
            double factor=factors[attempt%factors.Length];
            entryOffset=entryEdge*factor;exitOffset=exitEdge*factor;Length=0;Fault=null;
            for(int i=0;i<=n;i++)points[i]=Point(Start+i*interval);
            enter=leave=double.NaN;bool leftDedicated=false;
            for(int i=0;i<=n;i++){
                int a=Math.Max(0,i-1),b=Math.Min(n,i+1);double s=Start+i*interval;
                samples[i]=new(points[i],(points[b]-points[a]).Unit);
                scale[i]=(points[b]-points[a]).Norm/((b-a)*interval);
                if(i>0){
                    Length+=(points[i]-points[i-1]).Norm;
                    if(!lane.Fits(samples[i-1],samples[i]))Fault??=$"Widen the paved transition at {points[i].Cell}";
                }
                if(lane.PitSurface.Fits(points[i],samples[i].F,track.BodyWidth,track.BodyLength)){
                    if(!double.IsFinite(enter))enter=s;
                    if(leftDedicated)Fault??=$"Connect the dedicated pavement at {points[i].Cell}";
                    leave=s;
                }else if(double.IsFinite(enter))leftDedicated=true;
            }
            if(!double.IsFinite(enter) || leave-enter<3)Fault??="Dedicated pavement lacks a continuous full-car lane";
            if(Fault==null)foreach(var bay in lane.Bays){
                var prev=At(bay.Station-PitLane.Maneuver,bay);
                double peak=0;
                for(int j=1;j<=80;j++){
                    var next=At(bay.Station-PitLane.Maneuver+2*PitLane.Maneuver*j/80,bay);
                    if(!lane.Fits(prev,next)){Fault=$"Widen the docking approach at {next.P.Cell}";break;}
                    if(dockSpeeds!=null)peak=Math.Max(peak,Math.Abs(Math.Atan2(prev.F.Cross(next.F),prev.F.Dot(next.F)))/
                        Math.Max(.001,(next.P-prev.P).Norm));
                    prev=next;
                }
                if(dockSpeeds!=null)dockSpeeds[bay.Id]=Math.Min(Limit,.84*car.CornerSpeed(peak,1));
                if((At(bay.Station,bay).P-bay.Parked.P).Norm>.10)Fault=$"Move bay {bay.Id} clear of the transition";
                if(Fault!=null)break;
            }
            if(Fault==null)break;
        }
        if(Fault!=null)return;
        Line=Math.Min(enter+5,(enter+leave)*.5);Release=leave;
        for(int i=n;i>=0;i--){
            int a=Math.Max(0,i-2),b=Math.Min(n,i+2);double s=Start+i*interval;
            double yaw=Math.Abs(Math.Atan2(samples[a].F.Cross(samples[b].F),samples[a].F.Dot(samples[b].F)));
            double k=yaw/Math.Max(.01,(points[b]-points[a]).Norm);
            double cap=Math.Min(car.PredictedTopSpeed,Math.Min(car.MaxYawRate/Math.Max(.0001,k),Math.Sqrt(.78*car.Grip(0,1)/Math.Max(.0001,k))));
            if(s>=Line && s<=Release)cap=Math.Min(cap,Limit);
            if(s>=lane.Exit)cap=Math.Min(cap,reference.BrakingSpeed(s)*.88);
            if(i<n){
                double d=(points[i+1]-points[i]).Norm;
                double brake=.60*Math.Min(car.BrakeForce/car.Mass,car.Grip(0,1));
                cap=Math.Min(cap,Math.Sqrt(speed[i+1]*speed[i+1]+2*brake*d));
                PassSeconds+=d/Math.Max(1,(speed[i+1]+cap)*.5);
            }
            speed[i]=cap;
        }
    }
    static double Smooth(double u){u=Math.Clamp(u,0,1);return u*u*(3-2*u);}
    int Index(double s,out double t){
        double value=Math.Clamp((s-Start)/interval,0,samples.Length-1);
        int i=Math.Min(samples.Length-2,(int)value);t=value-i;return i;
    }
    internal double Target(double s){int i=Index(s,out double t);return speed[i]+(speed[i+1]-speed[i])*t;}
    internal double Scale(double s){int i=Index(s,out _);return scale[i];}
    internal BodyPose At(double s,ServiceBay bay=null){
        int i=Index(s,out double t);var a=samples[i];var b=samples[i+1];
        var p=new BodyPose(a.P+(b.P-a.P)*t,(a.F+(b.F-a.F)*t).Unit);
        if(bay==null || Math.Abs(s-bay.Station)>=PitLane.Maneuver)return p;
        var dock=lane.BayFrame(bay,s);var basePose=lane.Frame(s);
        return new(p.P+(dock.P-basePose.P),(p.F+(dock.F-basePose.F)).Unit);
    }
}

public sealed partial class PitLane {
    readonly System.Collections.Generic.Dictionary<CarSpec,PitRoute> routes=new();
    internal PitRoute Route(TrafficCourse course,CarSpec spec){
        if(!routes.TryGetValue(spec,out var route))routes[spec]=route=new(course,course.Reference(spec),spec,this);
        return route;
    }
    internal double FirstGuide=>anchors[1].S;
    internal double LastGuide=>anchors[^2].S;
    internal RoadSurface PitSurface {get;private set;}
}

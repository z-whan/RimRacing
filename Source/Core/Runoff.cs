using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// Cross-sections identify which stretch of asphalt a gravel cell can serve.
// Racing lines, speed plans and grid generation continue to see the original RoadSurface.
public sealed class Runoff {
    internal const int MaxDepth=4;
    internal const double GripFactor=.52,RollingDeceleration=1.6,ReturnSpeed=3;
    internal static double Steering(V aim,V forward,double speed,double grip){
        double curve=2*aim.Dot(forward.Left)/Math.Max(.5,aim.Dot(aim));
        // Reserve longitudinal grip for braking before tightening the return arc.
        if(speed>ReturnSpeed+1){
            double limit=.68*grip/(speed*speed);curve=Math.Clamp(curve,-limit,limit);
        }
        return curve;
    }
    readonly Circuit track;
    readonly Dictionary<Cell,(double S,double Distance)> owner=new();
    readonly HashSet<Cell> gravel=new();
    readonly HashSet<Cell> ambiguous=new();
    internal IEnumerable<Cell> Cells=>gravel;
    internal bool Contains(Cell cell)=>gravel.Contains(cell);
    internal static Runoff Create(Circuit track,IEnumerable<Cell> installed){
        var sand=installed.ToHashSet();
        if(sand.Count==0)return null;
        var result=new Runoff(track,sand);
        return result.gravel.Count==0?null:result;
    }
    Runoff(Circuit track,HashSet<Cell> sand){
        this.track=track;
        int n=(int)Math.Ceiling(track.Length/.4);
        for(int i=0;i<n;i++){
            double s=track.Length*i/n;var st=track.Sample(s);
            foreach(int side in new[]{-1,1}){
                var normal=st.Forward.Left*side;
                double width=side>0?st.LeftWidth:st.RightWidth;
                bool outside=false;
                for(double d=0;d<=width+MaxDepth+.35;d+=.35){
                    var cell=(st.Position+normal*d).Cell;
                    bool road=track.Surface.Contains(cell);
                    if(!road && !sand.Contains(cell) || road && outside)break;
                    if(!road){gravel.Add(cell);outside=true;}
                    double dist=(cell.Center-st.Position).Norm;
                    if(owner.TryGetValue(cell,out var previous)){
                        if(Math.Abs(Math.IEEERemainder(s-previous.S,track.Length))>8)ambiguous.Add(cell);
                        if(previous.Distance<=dist)continue;
                    }
                    owner[cell]=(s,dist);
                }
            }
        }
        gravel.ExceptWith(ambiguous);
    }
    internal bool Sweep(BodyPose from,BodyPose to,double station){
        bool Local(Cell c)=>!ambiguous.Contains(c) && owner.TryGetValue(c,out var loc) &&
            Math.Abs(Math.IEEERemainder(loc.S-station,track.Length))<=7 && (track.Surface.Contains(c)||gravel.Contains(c));
        return track.Surface.FitsSweep(from,to,track.BodyWidth,track.BodyLength,Local);
    }
    internal static PackRace.Motion ReturnStep(Circuit track,BodyPose pose,double s,double speed,CarSpec spec){
        double projected=track.Project(pose.P,s,Math.Min(3,track.Length/4));
        var st=track.Sample(projected);
        var aim=track.Sample(projected+Math.Clamp(2.5+.18*speed,3,5)).Position-pose.P;
        double steering=Steering(aim,pose.F,speed,spec.Grip(speed,GripFactor));
        var reference=new BodyPose(st.Position,st.Forward);
        var ahead=track.Sample(projected+.16);
        var m=PackRace.DriveStep(s,speed,pose,spec,reference,new(ahead.Position,ahead.Forward),ReturnSpeed,TimeTrial.StepSeconds,steering,GripFactor,RollingDeceleration);
        double travel=(m.Pose.P-pose.P).Norm;
        return m with {S=Math.Clamp(track.Project(m.Pose.P,s,Math.Min(travel+.01,track.Length/4)),s,s+travel)};
    }
}

// The planner's standard gravel rule (T6): on the outside of every bend tighter than 18 m radius, up to 3.2 m
// past the road edge, keeping only cells the start gate would own and enrol as runoff. V3.2 reuses it for the
// official Grand Prix venues so that both kinds of circuit get the same traps.
public static class SafetyGravel {
    public static HashSet<Cell> Recommend(Circuit track,ISet<Cell> road,Func<Cell,bool> excluded){
        var candidate=new HashSet<Cell>();
        for(double s=0;s<track.Length;s+=.5){
            var st=track.Sample(s);
            if(Math.Abs(st.Curvature)<=1/18d)continue;
            var outer=st.Forward.Left*(st.Curvature>0?-1:1);
            double edge=st.Curvature>0?st.RightWidth:st.LeftWidth;
            for(double d=edge+.35;d<=edge+3.2;d+=.35){
                var c=(st.Position+outer*d).Cell;
                if(!road.Contains(c))candidate.Add(c);
            }
        }
        if(excluded!=null)candidate.RemoveWhere(c=>excluded(c));
        var owned=Runoff.Create(track,candidate);
        return owned==null?new HashSet<Cell>():new HashSet<Cell>(owned.Cells);
    }
}

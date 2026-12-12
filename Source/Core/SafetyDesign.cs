using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

internal enum SafetyRisk { Braking, FastBend, TightBend, Obstacle }
internal sealed record SafetyZone(double Station,SafetyRisk Risk,Cell[] Cells);

internal static class SafetyDesign
{
    internal static SafetyZone[] Survey(TrackAnalysis report,int depth,Func<Cell,bool> open,Func<Cell,bool> obstacle)
    {
        var track=report.Course.Track;
        var points=report.Points;
        int lookAhead=Math.Clamp((int)Math.Round(4/report.Step),1,points.Length-1);
        int reach=Math.Clamp(depth,2,Runoff.MaxDepth);
        var zones=new List<SafetyZone>();
        foreach(int side in new[]{-1,1}){
            var risks=new SafetyRisk?[points.Length];
            var exits=new (V Edge,V Outer)[points.Length];
            for(int i=0;i<points.Length;i++){
                var p=points[i];
                if(p.Motion is not { } motion)continue;
                var pose=motion.Pose;
                var outer=pose.F.Left*side;
                var edge=pose.P+outer*track.Surface.RayWidth(pose.P,outer);
                exits[i]=(edge,outer);
                if(Outside(edge,outer,1.5).Any(obstacle)){
                    risks[i]=SafetyRisk.Obstacle;
                    continue;
                }

                var near=points[(i+lookAhead)%points.Length].Motion;
                double turn=near.HasValue?pose.F.Cross(near.Value.Pose.F):0;
                double curvature=motion.Curvature;
                if(side*turn>=-.025 && side*curvature>=-.012)continue;
                if(p.Brake || points[(i+points.Length-2)%points.Length].Brake)
                    risks[i]=SafetyRisk.Braking;
                else if(motion.Speed*motion.Speed*Math.Abs(curvature)>5)
                    risks[i]=SafetyRisk.FastBend;
                else if(Math.Abs(turn)>.18 || Math.Abs(curvature)>.055 || p.Narrow)
                    risks[i]=SafetyRisk.TightBend;
            }
            foreach(var run in report.Runs(i=>risks[i].HasValue)){
                var cells=new HashSet<Cell>();
                var kinds=new List<SafetyRisk>();
                for(int j=0;j<run.Count;j++){
                    int i=(run.First+j)%points.Length;
                    kinds.Add(risks[i].Value);
                    var pose=points[i].Motion.Value.Pose;
                    AddCells(exits[i]);
                    var next=(i+1)%points.Length;
                    if(!risks[next].HasValue)continue;
                    var nextPose=points[next].Motion.Value.Pose;
                    // Fill between adjacent measured poses so a diagonal exit
                    // does not leave one-cell holes between rays.
                    for(int k=1;k<3;k++){
                        double t=k/3d;
                        var position=pose.P+(nextPose.P-pose.P)*t;
                        if(!track.Surface.Contains(position.Cell))continue;
                        var outer=(pose.F+(nextPose.F-pose.F)*t).Unit.Left*side;
                        AddCells((position+outer*track.Surface.RayWidth(position,outer),outer));
                    }
                }
                void AddCells((V Edge,V Outer) ray){
                    foreach(var cell in Outside(ray.Edge,ray.Outer,reach)){
                        if(obstacle(cell) || !open(cell))break;
                        cells.Add(cell);
                    }
                }
                var risk=kinds.Contains(SafetyRisk.Obstacle)?SafetyRisk.Obstacle:kinds.GroupBy(x=>x).OrderByDescending(g=>g.Count()).First().Key;
                zones.Add(new(((run.First+run.Count*.5)*report.Step)%report.Length,risk,cells.ToArray()));
            }
        }
        // Use the same branch ownership and depth limits as the installed gravel.
        var usable=Runoff.Create(track,zones.SelectMany(z=>z.Cells));
        return zones.OrderBy(z=>z.Station).Select(z=>z with {
            Cells=z.Cells.Where(c=>usable?.Contains(c)==true).ToArray()
        }).ToArray();

        IEnumerable<Cell> Outside(V edge,V direction,double distance){
            Cell? last=null;
            bool outside=false;
            for(double offset=.025;offset<=distance;offset+=.25){
                var cell=(edge+direction*offset).Cell;
                if(last==cell)continue;
                last=cell;
                if(track.Surface.Contains(cell)){
                    if(outside)yield break;
                    continue;
                }
                outside=true;
                yield return cell;
            }
        }
    }
}

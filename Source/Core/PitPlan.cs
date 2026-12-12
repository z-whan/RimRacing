using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// A three-click plan contains the same guide markers consumed by certification.
// The raster is only a construction product; vehicles use the continuous lane.
public sealed record PitPlan(BodyPose Entry,BodyPose Exit,BodyPose[] Guides,HashSet<Cell> Pavement,PitLane Lane){
    public static PitPlan Create(Circuit track,Cell entry,Cell exit,Cell offset){
        if(!track.Surface.Contains(entry) || !track.Surface.Contains(exit))
            throw new PitLayoutError("Direction","Both arrows must be on this track");
        double Station(Cell c){
            double best=double.MaxValue,result=0;
            for(double s=0;s<track.Length;s+=.25){
                double distance=(track.Geometry(s).P-c.Center).Norm;
                if(distance<best){best=distance;result=s;}
            }
            return result;
        }
        double start=Station(entry),end=Station(exit);
        if(end<start)end+=track.Length;
        double middle=Station(offset);if(middle<start)middle+=track.Length;
        if(middle<=start || middle>=end || end-start>track.Length*.5)
            throw new PitLayoutError("Order","Offset must lie alongside the selected section",offset);
        var g=track.Geometry(middle);
        double side=(offset.Center-g.P).Dot(g.Velocity.Unit.Left);
        double ramp=Math.Max(9,Math.Ceiling(Math.Abs(side)*1.65));
        if(Math.Abs(side)<3 || end-start<2*ramp+5)throw new PitLayoutError("Spacing","Insufficient transition distance",offset);
        BodyPose Mark(double s,double lateral,Cell? at=null){
            var sample=track.Geometry(s);var tangent=sample.Velocity.Unit;
            var forward=Math.Abs(tangent.X)>Math.Abs(tangent.Z)?new V(Math.Sign(tangent.X),0):new V(0,Math.Sign(tangent.Z));
            return new((at??(sample.P+tangent.Left*lateral).Cell).Center,forward);
        }
        var a=Mark(start,0,entry);var b=Mark(end,0,exit);
        var guides=new[]{Mark(start+ramp,side),Mark(end-ramp,side)};
        var cells=new HashSet<Cell>();
        Cell? previous=null;
        for(double at=start;at<end+.25;at+=.25){
            double s=Math.Min(end,at);var sample=track.Geometry(s);
            double t=Math.Clamp(Math.Min(s-start,end-s)/ramp,0,1);
            var p=sample.P+sample.Velocity.Unit.Left*((side+Math.Sign(side))*t*t*(3-2*t));
            if(previous!=p.Cell){
                cells.UnionWith(TrackStroke.Cells(previous??p.Cell,p.Cell,5,5));
                previous=p.Cell;
            }
        }
        cells.ExceptWith(track.Surface.Cells);
        var lane=PitLane.BuildModular(track,track.Surface.Cells,cells,a,b,guides,Array.Empty<BayModule>());
        return new(a,b,guides,cells,lane);
    }
}

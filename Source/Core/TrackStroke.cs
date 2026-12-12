using System;
using System.Collections.Generic;

namespace RimRacing.Core;

public static class TrackStroke {
    // Sample cell centres against the tapered segment and its round end caps.
    public static IEnumerable<Cell> Cells(Cell a,Cell b,int fromWidth,int toWidth){
        int dx=b.X-a.X,dz=b.Z-a.Z;
        double r0=.5*fromWidth,dr=.5*(toWidth-fromWidth);
        double curvature=(double)dx*dx+(double)dz*dz-dr*dr;
        int pad=(Math.Max(fromWidth,toWidth)+1)/2;
        for(int x=Math.Min(a.X,b.X)-pad;x<=Math.Max(a.X,b.X)+pad;x++){
            double lo=dx==0?0:Math.Clamp((x-a.X-pad)/(double)dx,0,1);
            double hi=dx==0?1:Math.Clamp((x-a.X+pad)/(double)dx,0,1);
            double z0=a.Z+lo*dz,z1=a.Z+hi*dz;
            for(int z=(int)Math.Floor(Math.Min(z0,z1))-pad;z<=Math.Ceiling(Math.Max(z0,z1))+pad;z++){
                // Minimise squared distance minus squared radius across
                // the swept disks; this also includes both complete caps.
                double t=curvature<=0?(dr>=0?1:0):
                    Math.Clamp(((x-a.X)*dx+(z-a.Z)*dz+r0*dr)/curvature,0,1);
                double radius=r0+dr*t;
                double ex=x-a.X-t*dx,ez=z-a.Z-t*dz;
                if(ex*ex+ez*ez<=radius*radius)yield return new(x,z);
            }
        }
    }
}

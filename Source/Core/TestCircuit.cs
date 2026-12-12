using System;
using System.Collections.Generic;

namespace RimRacing.Core;

public static class TestCircuit
{
    public static readonly Cell Gate=new(-14,-29);
    // Vertices in driving order. Trim is the distance from a vertex to each
    // tangent point; radius specifies half the paved width at that section.
    private static readonly (V P,double Trim,double Radius)[] Turns={
        (new(46,-29),7,4.5), (new(50,-13),7,4.5), (new(27,-13),5,3.5),
        (new(16,-4),7,3), (new(27,6),7,3), (new(48,10),9,3.5),
        (new(47,29),10,4), (new(26,36),10,4), (new(4,36),4,3),
        (new(-5,28),4,3), (new(-26,28),6,3), (new(-38,36),6,3.5),
        (new(-51,24),8,3.5), (new(-51,8),6,3.5), (new(-37,-3),6,4),
        (new(-38,-29),5,4.5)
    };

    public static HashSet<Cell> Pavement()
    {
        var cells=new HashSet<Cell>();
        void Paint(V p,double radius){
            for(int x=(int)Math.Floor(p.X-radius);x<=p.X+radius;x++)
                for(int z=(int)Math.Floor(p.Z-radius);z<=p.Z+radius;z++)
                    if((new V(x,z)-p).Norm<=radius)cells.Add(new(x,z));
        }
        V Exit(int i){
            var t=Turns[i];
            return t.P+(Turns[(i+1)%Turns.Length].P-t.P).Unit*t.Trim;
        }
        for(int i=0;i<Turns.Length;i++){
            int previous=(i+Turns.Length-1)%Turns.Length;
            var turn=Turns[i];
            V from=Exit(previous),entry=turn.P+(Turns[previous].P-turn.P).Unit*turn.Trim;
            int steps=Math.Max(1,(int)Math.Ceiling((entry-from).Norm*5));
            for(int j=0;j<=steps;j++){
                double t=(double)j/steps;
                Paint(from+(entry-from)*t,Turns[previous].Radius+(turn.Radius-Turns[previous].Radius)*t);
            }
            V end=Exit(i);
            steps=(int)Math.Ceiling(2*turn.Trim*5);
            for(int j=0;j<=steps;j++){
                double t=(double)j/steps;
                Paint(DesignEdge.Quadratic(entry,turn.P,end,t),turn.Radius);
            }
        }
        return cells;
    }
}

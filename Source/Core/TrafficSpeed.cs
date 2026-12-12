using System;

namespace RimRacing.Core;

// Curvature and physical distance depend on the corridor, not on the entrant.
internal sealed class LaneGeometry
{
    public readonly double[,] Curvature, Metres;
    public readonly double Step;
    public readonly int Count;
    public LaneGeometry(TrafficCourse course)
    {
        Count=(int)Math.Ceiling(course.Track.Length/0.32);
        Step=course.Track.Length/Count;
        Curvature=new double[3,Count];
        Metres=new double[3,Count];
        for(int lane=0;lane<3;lane++)
        {
            var a=course.Frame(0,lane-1);
            for(int i=0;i<Count;i++)
            {
                double dsMin=double.PositiveInfinity,kMax=0;
                for(int j=1;j<=4;j++)
                {
                    var b=course.Frame((i+j/4d)*Step,lane-1);
                    double ds=(b.P-a.P).Norm;
                    dsMin=Math.Min(dsMin,4*ds);
                    kMax=Math.Max(kMax,Math.Abs(Math.Atan2(a.F.Cross(b.F),a.F.Dot(b.F)))/Math.Max(ds,0.0001));
                    a=b;
                }
                Curvature[lane,i]=kMax;
                Metres[lane,i]=dsMin;
            }
        }
    }
}

internal sealed class TrafficSpeed
{
    private readonly double[,] cap;
    private readonly LaneGeometry geometry;
    private readonly double step,length;
    public TrafficSpeed(TrafficCourse course,CarSpec car)
    {
        length=course.Track.Length;
        geometry=course.LaneGeometry;
        int n=geometry.Count;
        step=geometry.Step;
        cap=new double[3,n];
        double braking=0.49*Math.Min(car.BrakeForce/car.Mass,car.Grip(0,1));
        for(int lane=0;lane<3;lane++)
        {
            for(int i=0;i<n;i++)cap[lane,i]=0.83*(car.Legacy ? car.CornerSpeed(geometry.Curvature[lane,i],1) : car.LateralSpeed(geometry.Curvature[lane,i],1));
            for(int pass=0;pass<2;pass++)
                for(int i=n-1;i>=0;i--)
                {
                    double next=cap[lane,(i+1)%n];
                    cap[lane,i]=Math.Min(cap[lane,i],Math.Sqrt(next*next+2*braking*geometry.Metres[lane,i]));
                }
        }
    }
    internal double CurvatureAt(double s,double lane){
        int i=(int)(((s%length+length)%length)/step)%geometry.Count;
        double index=Math.Clamp(lane+1,0,2);
        return Math.Max(geometry.Curvature[(int)Math.Floor(index),i],geometry.Curvature[(int)Math.Ceiling(index),i]);
    }

    public double At(double s,double lane)
    {
        int i=(int)(((s%length+length)%length)/step)%cap.GetLength(1);
        double index=Math.Clamp(lane+1,0,2);
        // Between two lines, use the lower adjacent envelope.
        return Math.Min(cap[(int)Math.Floor(index),i],cap[(int)Math.Ceiling(index),i]);
    }
}

using System;
namespace RimRacing.Core;

// Historical cars follow the clipped offset table. S2 follows the world spline;
// its offset table is used only to estimate lateral occupancy in traffic.
internal sealed class TrafficReference
{
    private readonly double[] offsets, speeds, brakingSpeeds;
    private readonly double scale;
    internal readonly FinalTrajectory Final;
    internal readonly CornerPlanner Corners;
    internal TrafficSpeed LaneLimits;
    internal RacecraftRoad Road;
    internal BodyPose Frame(double station)
    {
        var g=Final.Plan.Track.Geometry(Final.Arc(station));
        return new(g.P,g.Velocity.Unit);
    }
    internal TrafficReference(TrafficCourse course,CarSpec car)
    {
        var center=course.Track;
        if(car.Version>=SimulationVersion.Corridor){
            Final=FinalTrajectory.For(center,car);
            if(car.Version==SimulationVersion.Corridor)Corners=new CornerPlanner(course,Final);
        }
        var plan=Final?.Plan??RacingLine.Plan(center,car,LineMode.MinimumTime,2);
        int count=(int)Math.Ceiling(center.Length/0.7);
        scale=count/center.Length;
        offsets=new double[count]; speeds=new double[count];
        if(!car.Legacy && Final==null)brakingSpeeds=new double[count];
        double progress=0;
        for(int i=0;i<count;i++){
            double s=i/scale;var station=center.Sample(s);
            progress=Final!=null ? Final.Arc(s) : plan.Track.Project(station.Position,progress,4);
            var delta=plan.Track.Geometry(progress).P-station.Position;
            if(Final!=null)offsets[i]=delta.Dot(station.Forward.Left)/Math.Max(.01,course.Spread(s));
            else{
                var across=course.Point(s,1)-station.Position;
                offsets[i]=Math.Clamp(delta.Dot(across)/Math.Max(0.01,across.Dot(across)),-1,1)*Math.Clamp((course.Spread(s)-0.8)/0.35,0,1);
            }
            double at=plan.Track.Length+(progress%plan.Track.Length+plan.Track.Length)%plan.Track.Length;
            int j=Array.BinarySearch(plan.Distance,at);
            j=Math.Clamp(j<0 ? ~j-1 : j,0,plan.Speed.Length-2);
            if(brakingSpeeds!=null)brakingSpeeds[i]=plan.BrakingProfile(j,at).Speed;
            speeds[i]=Math.Sqrt(Math.Max(0,plan.Speed[j]*plan.Speed[j]+2*plan.Acceleration(j)*(at-plan.Distance[j])));
        }
    }
    private double Sample(double s,double[] values){
        int n=values.Length;double u=(s*scale%n+n)%n;int i=(int)u%n;double t=u-Math.Floor(u),h=1-t;
        return (values[(i+n-1)%n]*h*h*h+values[i]*(4-6*t*t+3*t*t*t)+values[(i+1)%n]*(1+3*t+3*t*t-3*t*t*t)+values[(i+2)%n]*t*t*t)/6;
    }
    internal double BrakingSpeed(double s)
    {
        if(Final==null)return Sample(s,brakingSpeeds??speeds);
        var plan=Final.Plan;
        double l=plan.Track.Length, at=Final.Arc(s)%l;
        at=l+(at<0?l+at:at);
        int edge=Array.BinarySearch(plan.Distance,at);
        return plan.BrakingProfile(edge<0?~edge-1:edge,at).Speed;
    }
    internal double Lane(double s)=>Sample(s,offsets);
    internal double Speed(double s)=>Sample(s,speeds);
}

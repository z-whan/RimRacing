using System;
using System.Linq;

namespace RimRacing.Core;

public enum LineMode { Center, MinimumCurvature, MinimumTime }

public static class RacingLine
{
    // Search smooth corridor offsets. Each stencil moves a control point in the local
    // normal only. The fourth difference penalizes bending; tension shortens paths.
    public static SpeedPlan Plan(Circuit center, CarSpec car, LineMode mode, int laps)
    {
        if (car.Version < SimulationVersion.Corridor) return HistoricalPlan(center, car, mode, laps);
        var cache = center.SessionPlans ??= new();
        if (cache.TryGetValue((car,mode,laps),out var plan)) return plan;
        if (mode == LineMode.MinimumTime)
        {
            var final = FinalTrajectory.For(center, car).Plan;
            plan = final.Laps == laps ? final : new SpeedPlan(final.Track, car, laps);
        }
        else
        {
            var path = mode == LineMode.Center ? center : (center.Corridor ??= new DrivableCorridor(center)).Smoothest();
            plan = new SpeedPlan(path, car, laps);
        }
        return cache[(car,mode,laps)] = plan;
    }

    internal static SpeedPlan HistoricalPlan(Circuit center, CarSpec car, LineMode mode, int laps)
    {
        var baseline = new SpeedPlan(center, car, laps);
        if (mode == LineMode.Center) return baseline;
        int n = Math.Max(12, (int)Math.Ceiling(center.Length / 2));
        var stations = Enumerable.Range(0,n).Select(i => center.Sample(i * center.Length/n)).ToArray();
        double Energy(Circuit circuit)
        {
            int count = (int)Math.Ceiling(circuit.Length * 2);
            double sum = 0;
            for (int i=0; i<count; i++)
            {
                var (_,v,a) = circuit.Geometry(i*circuit.Length/count);
                double k = v.Cross(a)/Math.Pow(v.Norm,3);
                sum += k*k;
            }
            return sum*circuit.Length/count;
        }
        var best = baseline;
        double lowest = mode == LineMode.MinimumTime ? FlyingTime(baseline) : Energy(center);
        foreach (double allowance in new[] {0.30,0.75,1.25})
        foreach (double tension in mode==LineMode.MinimumTime ? new[] {0.0,0.07,0.22,-1.0} : new[] {0.0,0.07,0.22})
        {
            var points = stations.Select(s=>s.Position).ToArray();
            var next = new V[n];
            // When the car is already speed-limited, favor shortening the path.
            // In grip-limited corners prioritize curvature smoothing.
            var tensions=new double[n];
            for(int i=0;i<n;i++)
            {
                int edge=Array.BinarySearch(baseline.Distance,center.Length*(1+(double)i/n));
                double ratio=baseline.Speed[edge<0 ? ~edge-1 : edge]/car.PredictedTopSpeed;
                tensions[i]=tension>=0 ? tension : 0.35*Math.Pow(ratio,4);
            }
            for(int pass=0;pass<100;pass++)
            {
                for(int i=0;i<n;i++)
                {
                    var s=stations[i];
                    var normal=s.Forward.Left;
                    V d2=(points[(i+n-1)%n]+points[(i+1)%n])*0.5-points[i];
                    V wide=(points[(i+n-2)%n]+points[(i+2)%n])*0.5-points[i];
                    V move=(d2*4-wide)*0.16+d2*tensions[i];
                    double offset=(points[i]+move-s.Position).Dot(normal);
                    double left=Math.Min(allowance,Math.Max(0,s.LeftWidth-center.BodyWidth/2-0.3));
                    double right=Math.Min(allowance,Math.Max(0,s.RightWidth-center.BodyWidth/2-0.3));
                    next[i]=s.Position+normal*Math.Clamp(offset,-right,left);
                }
                (next,points)=(points,next);
            }
            Circuit candidate;
            try { candidate = center.WithControls(points); }
            catch (TrackError) { continue; }
            // Preserve the map's sector planes rather than moving them to thirds of a new length.
            bool gatesValid = true;
            for (int g=1;g<3;g++)
            {
                var gate = center.Sample(center.Checkpoints[g]);
                double near = candidate.Project(gate.Position,candidate.Length*g/3, candidate.Length/6);
                double span = Math.Min(3,candidate.Length/16);
                double lo=near-span, hi=near+span;
                double Side(double s) => (candidate.Geometry(s).P-gate.Position).Dot(gate.Forward);
                if (Side(lo)>=0 || Side(hi)<=0) { gatesValid=false; break; }
                for(int j=0;j<34;j++) { double m=(lo+hi)/2; if(Side(m)<0) lo=m; else hi=m; }
                candidate.Checkpoints[g]=(lo+hi)/2;
                candidate.TimingPlanes[g]=center.TimingPlanes[g];
            }
            if (!gatesValid) continue;
            var plan = mode==LineMode.MinimumTime ? new SpeedPlan(candidate,car,laps) : null;
            double score = plan==null ? Energy(candidate) : FlyingTime(plan);
            if(score < lowest)
            {
                lowest=score;
                best=plan ?? new SpeedPlan(candidate,car,laps);
            }
        }
        return best;
    }

    public static double FlyingTime(SpeedPlan plan)
    {
        int n=plan.Finish/plan.Laps;
        double time=0;
        for(int i=n;i<2*n;i++)
            time+=2*(plan.Distance[i+1]-plan.Distance[i])/(plan.Speed[i]+plan.Speed[i+1]);
        return time;
    }
}

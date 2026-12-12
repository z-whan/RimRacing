using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// Ordered cross-sections of the *connected* pavement at this station. A ray stops
// at the first missing cell. Bounds are independent on each side and apply to
// control points only; the full spline and rotating hull still need certification.
internal sealed class DrivableCorridor
{
    private readonly Circuit topology;
    private readonly Station[] sections;
    private readonly double[] left, right, seed;
    private readonly List<Circuit> candidates = new();
    private readonly Dictionary<Circuit,TrajectoryMap> maps = new();
    internal TrajectoryMap MapOf(Circuit path) => maps.TryGetValue(path,out var map) ? map : TrajectoryMap.Create(topology,path);
    internal IReadOnlyList<Circuit> Candidates => candidates;

    internal DrivableCorridor(Circuit topology,bool recover=false)
    {
        this.topology = topology;
        int n = Math.Max(16, (int)Math.Ceiling(topology.Length / 2));
        sections = new Station[n];
        left = new double[n];
        right = new double[n];
        seed = new double[n];
        for (int i = 0; i < n; i++)
        {
            var p = sections[i] = topology.Sample(topology.Length * i / n);
            // For clearance recovery start in the nearest feasible interval,
            // even when zero offset itself cannot accommodate the tail.
            if(!topology.Fits(p.Position,p.Forward)){
                double room=Math.Max(p.LeftWidth,p.RightWidth);
                for(double d=.1;d<room && seed[i]==0;d+=.1)
                    foreach(int sign in new[]{-1,1}){
                        if(d>=(sign>0?p.LeftWidth:p.RightWidth))continue;
                        if(topology.Fits(p.Position+p.Forward.Left*(sign*d),p.Forward)){
                            seed[i]=sign*d;break;
                        }
                    }
            }
            left[i] = Reach(p, 1, p.LeftWidth,seed[i]);
            right[i] = Reach(p, -1, p.RightWidth,seed[i]);
        }
        if(recover){
            // A rotated tail on a biased initial spline can leave both of its
            // instantaneous normals unusable. Take a longer chord for a fresh
            // cross-section seed and certify it against the original branch.
            var middle=new V[n];
            for(int i=0;i<n;i++){
                double s=topology.Length*i/n;
                V p=sections[i].Position;
                V across=(topology.Geometry(s+3).P-topology.Geometry(s-3).P).Unit.Left;
                double l=topology.Surface.RayWidth(p,across),r=topology.Surface.RayWidth(p,across*(-1));
                middle[i]=p+across*((l-r)*.5);
            }
            TryControls(middle);
        }
        foreach (double tension in new[] { 0.0, .10, .35 })
        foreach (double margin in new[] { .85, .54 })
            TryControls(Relax(tension, margin));
        TryControls(Relax(.1,1));
    }

    internal IEnumerable<(double Station,V Point,double Lower,double Upper)> Sections()
    {
        for(int i=0;i<sections.Length;i++)
            yield return (topology.Length*i/sections.Length,sections[i].Position,seed[i]-right[i],seed[i]+left[i]);
    }

    private double Reach(Station station, int side, double width, double start)
    {
        // Stop before local section normals fold across each other. The opposite
        // (expanding) side is unaffected. Never look through an off-road cell.
        double upper = width - topology.BodyWidth / 2;
        if (side * station.Curvature > 0)
            upper = Math.Min(upper, .8 / (side * station.Curvature));
        double last = 0;
        for (double d = .12; d + side*start < upper; d += .12)
        {
            if (!topology.Fits(station.Position + station.Forward.Left * (start+side*d), station.Forward, .18)) break;
            last = d;
        }
        return last;
    }

    private V[] Relax(double tension, double fraction)
    {
        int n = sections.Length;
        var points = sections.Select((p,i) => p.Position+p.Forward.Left*seed[i]).ToArray();
        var next = new V[n];
        // Fair the world polygon at successively smaller physical wavelengths.
        // Project the proposed displacement, not the neighbours, onto each section.
        foreach (int stride in new[] { 8, 4, 2, 1 })
        for (int iter = 0; iter < 36; iter++)
        {
            for (int i = 0; i < n; i++)
            {
                V bend = (points[(i+n-stride)%n]+points[(i+stride)%n])*.5-points[i];
                V wide = (points[(i+n-2*stride)%n]+points[(i+2*stride)%n])*.5-points[i];
                var station = sections[i];
                var normal = station.Forward.Left;
                double offset = (points[i] + (bend*4-wide)*.16 + bend*tension - station.Position).Dot(normal);
                next[i] = station.Position + normal * Math.Clamp(offset, seed[i]-fraction*right[i], seed[i]+fraction*left[i]);
            }
            (points,next)=(next,points);
        }
        return points;
    }

    private void TryControls(V[] controls)
    {
        try
        {
            var candidate = topology.WithControls(controls);
            var map = TrajectoryMap.Create(topology, candidate);
            if (map != null) { candidates.Add(candidate); maps.Add(candidate,map); }
        }
        catch (TrackError) { } // The entire candidate is rejected by the swept hull or gate.
    }

    internal Circuit Smoothest() => candidates.Prepend(topology).OrderBy(Energy).First();
    private static double Energy(Circuit path)
    {
        double sum = 0;
        int n = (int)Math.Ceiling(path.Length);
        for (int i=0; i<n; i++)
        {
            var g=path.Geometry(i*path.Length/n);
            double k=g.Velocity.Cross(g.Acceleration)/Math.Pow(g.Velocity.Norm,3);
            sum+=k*k;
        }
        return sum*path.Length/n;
    }
}

// Station is a timing/order coordinate. The car follows the spline at its own
// arc distance. Build a monotone map by intersecting successive local planes;
// any fold, infield crossing, skipped sector or reverse tangent rejects a line.
internal sealed class TrajectoryMap
{
    private readonly double[] arc;
    private readonly double scale;
    private TrajectoryMap(double[] arc, double length) { this.arc=arc; scale=(arc.Length-1)/length; }

    internal double At(double s)
    {
        int n=arc.Length-1;
        double u=s*scale;
        u-=n*Math.Floor(u/n);
        int i=Math.Min(n-1,(int)u);
        return arc[i]+(arc[i+1]-arc[i])*(u-i);
    }

    internal double StationAt(double distance){
        int i=Array.BinarySearch(arc,distance);
        if(i>=0)return i/scale;
        i=Math.Clamp(~i-1,0,arc.Length-2);
        return (i+(distance-arc[i])/(arc[i+1]-arc[i]))/scale;
    }

    internal static TrajectoryMap Create(Circuit topology,Circuit path)
    {
        int n=Math.Max(16,(int)Math.Ceiling(topology.Length/.5));
        var arc=new double[n+1];
        double step=topology.Length/n;
        for(int i=1;i<n;i++)
        {
            var g=topology.Geometry(i*step);
            V axis=g.Velocity.Unit;
            // At the seam the physical finish plane may differ from the
            // thinning tangent. Blend its plane into the local cross-sections.
            double seam=Math.Min(i,n-i)*step;
            if(seam<4) axis=(axis*seam+topology.TimingPlanes[0].Normal.Unit*(4-seam)).Unit;
            double lo=arc[i-1], hi=Math.Min(path.Length,lo+4*step);
            double Side(double s)=>(path.Geometry(s).P-g.P).Dot(axis);
            if(Side(lo)>=0 || Side(hi)<0)return null;
            for(int j=0;j<22;j++){double mid=(lo+hi)*.5;if(Side(mid)<0)lo=mid;else hi=mid;}
            double value=arc[i]=(lo+hi)*.5;
            var q=path.Geometry(value);
            V delta=q.P-g.P;
            if(q.Velocity.Unit.Dot(axis)<.35 ||
                delta.Norm>1e-6 && topology.Surface.RayWidth(g.P,delta)+1e-7<delta.Norm)return null;
        }
        if(path.Length-arc[n-1]>4*step)return null;
        arc[n]=path.Length;
        var map=new TrajectoryMap(arc,topology.Length);
        for(int gate=1;gate<3;gate++)
        {
            var plane=topology.TimingPlanes[gate];
            double near=map.At(topology.Checkpoints[gate]);
            double lo=Math.Max(0,near-2),hi=Math.Min(path.Length,near+2);
            double Side(double s)=>(path.Geometry(s).P-plane.Point).Dot(plane.Normal);
            if(Side(lo)>=0 || Side(hi)<=0)return null;
            for(int j=0;j<32;j++){double m=(lo+hi)*.5;if(Side(m)<0)lo=m;else hi=m;}
            path.Checkpoints[gate]=(lo+hi)*.5;
            path.TimingPlanes[gate]=plane;
        }
        return map;
    }
}

internal sealed class FinalTrajectory
{
    internal readonly SpeedPlan Plan;
    internal readonly TrajectoryMap Map;
    private FinalTrajectory(SpeedPlan plan,TrajectoryMap map){Plan=plan;Map=map;}
    internal double Arc(double station)=>Map?.At(station)??station;
    internal double StationAt(double distance)=>Map?.StationAt(distance)??distance;
    internal double DistanceBetween(double start,double end){
        if(Map==null)return end-start;
        double ds=Arc(end)-Arc(start);
        return ds<0?ds+Plan.Track.Length:ds;
    }

    internal static FinalTrajectory For(Circuit topology,CarSpec car)
    {
        if(topology.Trajectories.TryGetValue(car,out var found))return found;
        var corridor=topology.Corridor??=new DrivableCorridor(topology);
        var best=new FinalTrajectory(new SpeedPlan(topology,car,2),null);
        double score=RacingLine.FlyingTime(best.Plan);
        void Consider(Circuit candidate)
        {
            if(candidate==topology)return;
            var map=corridor.MapOf(candidate);
            if(map==null)return;
            var plan=new SpeedPlan(candidate,car,2);
            double t=RacingLine.FlyingTime(plan);
            if(t<score){best=new(plan,map);score=t;}
        }
        foreach(var candidate in corridor.Candidates)Consider(candidate);
        // Include the certified S1 minimum-time solution in the same objective.
        Consider(RacingLine.HistoricalPlan(topology,car with {Version=SimulationVersion.NaturalPower},LineMode.MinimumTime,2).Track);
        if(topology.PreviousLines!=null)
            foreach(var values in topology.PreviousLines)
            {
                if(values==null || values.Length<12 || values.Length%2!=0 || !values.All(double.IsFinite))continue;
                var points=new V[values.Length/2];
                for(int i=0;i<points.Length;i++)points[i]=new(values[2*i],values[2*i+1]);
                try{Consider(topology.WithControls(points));}
                catch(TrackError){ }
            }
        topology.Trajectories.Add(car,best);
        return best;
    }
}

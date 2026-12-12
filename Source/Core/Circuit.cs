using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;
public readonly record struct Station(V Position, V Forward, double Curvature, double LeftWidth, double RightWidth)
{
    public double Width => LeftWidth + RightWidth;
}

internal readonly record struct Cubic(V A, V B, V C, V D)
{
    private static V Mix(V a, V b, double t) => a * (1 - t) + b * t;
    public (V P, V Velocity, V Acceleration) At(double t)
    {
        var a = Mix(A, B, t);
        var b = Mix(B, C, t);
        var c = Mix(C, D, t);
        var d = Mix(a, b, t);
        var e = Mix(b, c, t);
        return (Mix(d, e, t), (e - d) * 3, (c - b * 2 + a) * 6);
    }

    public void Split(out Cubic left, out Cubic right)
    {
        var a = (A + B) * 0.5;
        var b = (B + C) * 0.5;
        var c = (C + D) * 0.5;
        var d = (a + b) * 0.5;
        var e = (b + c) * 0.5;
        var p = (d + e) * 0.5;
        left = new(A, a, d, p);
        right = new(p, e, c, D);
    }

    // The first derivative lies inside the triangle of these three vectors,
    // and the second derivative inside the segment joining their differences.
    public double CurvatureBound()
    {
        V u = (B - A) * 3, v = (C - B) * 3, w = (D - C) * 3;
        V axis = At(0.5).Velocity.Unit;
        double lower = Math.Min(axis.Dot(u), Math.Min(axis.Dot(v), axis.Dot(w)));
        if (lower <= 0) throw new InvalidOperationException("Unbounded tangent cone");
        V a = (v - u) * 2, b = (w - v) * 2;
        double Numerator(V d) => Math.Max(Math.Abs(d.Cross(a)), Math.Abs(d.Cross(b)));
        return Math.Max(Numerator(u), Math.Max(Numerator(v), Numerator(w))) / (lower * lower * lower);
    }

    public void Certify(RoadSurface road, double width, double length, int depth = 0)
    {
        var(mid, velocity, _) = At(0.5);
        if (velocity.Norm < 1e-10)
            throw new TrackError(TrackFault.DegenerateTangent, mid.Cell);
        var f = velocity.Unit;
        // Convex hull bounds translation. The derivative is a positive combination
        // of three control edges; their angular cone bounds the rotated corners.
        double translation = Math.Max(Math.Max((A - mid).Norm, (B - mid).Norm), Math.Max((C - mid).Norm, (D - mid).Norm));
        double Angle(V edge) => Math.Atan2(Math.Abs(f.Cross(edge)), f.Dot(edge));
        double angle = Math.Max(Angle(B - A), Math.Max(Angle(C - B), Angle(D - C)));
        double radius = Math.Sqrt(width * width + length * length) / 2;
        double pad = translation + 2 * radius * Math.Sin(angle / 2);
        if (angle < Math.PI / 2 && road.Fits(mid, f, width, length, pad))
            return;
        if (depth >= 15 || !road.Fits(mid, f, width, length))
            throw new TrackError(TrackFault.BodyClearance, mid.Cell);
        Split(out var left, out var right);
        left.Certify(road, width, length, depth + 1);
        right.Certify(road, width, length, depth + 1);
    }
}

public sealed class Circuit
{
    private const int Substeps = 8;
    private readonly Cubic[] spans;
    private readonly double[] distance;
    private readonly double origin;
    private readonly RoadSurface road;
    internal readonly V[] Controls;
    internal readonly Dictionary<CarSpec, FinalTrajectory> Trajectories = new();
    internal Dictionary<(CarSpec,LineMode,int),SpeedPlan> SessionPlans;
    internal DrivableCorridor Corridor;
    internal Circuit OriginalTopology { get; set; }
    internal double[][] PreviousLines;
    internal double[][] DrivenLines() => Trajectories.Values.Select(t=>t.Plan.Track.Controls)
        .Prepend(Controls).Distinct().Select(p=>p.SelectMany(v=>new[]{v.X,v.Z}).ToArray()).ToArray();
    internal Cell GateCell => gateCell;
    internal RoadSurface Surface=>road;
    public readonly List<List<V>> Boundaries;
    public double GridOrigin {get; internal set;}
    public readonly List<double> Grid = new();
    public readonly double[] Checkpoints;
    internal readonly (V Point,V Normal)[] TimingPlanes;
    public double Length => distance[^1];
    internal readonly double BodyWidth, BodyLength;
    private readonly Cell gateCell;
    private readonly V gateDirection;
    internal Circuit WithControls(V[] points) =>
        new(road, Boundaries, points, BodyWidth, BodyLength, gateCell, gateDirection);
    internal bool Fits(V position, V heading, double pad = 0) =>
        road.Fits(position, heading, BodyWidth, BodyLength, pad);
    internal bool FitsSweep(BodyPose a,BodyPose b)=>road.FitsSweep(a,b,BodyWidth,BodyLength);
    internal (V P, V Velocity, V Acceleration) Geometry(double progress) => PoseAt(origin + progress);

    internal Circuit(RoadSurface surface, List<List<V>> boundaries, V[] points, double width, double length, Cell gate, V direction, bool certify = true)
    {
        Controls = points;
        road = surface;
        BodyWidth = width;
        BodyLength = length;
        gateCell = gate;
        gateDirection = direction;
        Boundaries = boundaries;
        int n = points.Length;
        spans = new Cubic[n];
        distance = new double[n * Substeps + 1];
        for (int i = 0; i < n; i++)
        {
            var a = points[(i + n - 1) % n];
            var b = points[i];
            var c = points[(i + 1) % n];
            var d = points[(i + 2) % n];
            var curve = new Cubic((a + b * 4 + c) * (1d / 6), (b * 2 + c) * (1d / 3), (b + c * 2) * (1d / 3), (b + c * 4 + d) * (1d / 6));
            if (certify) curve.Certify(road, width, length);
            spans[i] = curve;
            var prev = curve.A;
            for (int j = 1; j <= Substeps; j++)
            {
                var p = curve.At((double)j / Substeps).P;
                int k = i * Substeps + j;
                distance[k] = distance[k - 1] + (p - prev).Norm;
                prev = p;
            }
        }

        // Intersect the local reference line with the gate plane, so zero is on
        // the actual timing line even if the player placed the marker off-centre.
        double range = Math.Min(Length / 4, Math.Max(4, (points[0] - gate.Center).Norm + 3));
        double lo = -range, hi = range;
        double Side(double s) => (PoseAt(s).P - gate.Center).Dot(direction);
        if (Side(lo) > 0 || Side(hi) < 0)
            throw new TrackError(TrackFault.GateOnBend, gate);
        for (int i = 0; i < 38; i++)
        {
            double mid = (lo + hi) / 2;
            if (Side(mid) < 0)
                lo = mid;
            else
                hi = mid;
        }

        origin = (lo + hi) / 2;
        var gateOffset=PoseAt(origin).P-gate.Center;
        if(gateOffset.Norm>1e-9 && road.RayWidth(gate.Center,gateOffset)<gateOffset.Norm)
            throw new TrackError(TrackFault.GateOnBend,gate);
        Checkpoints = new[]
        {
            0d,
            Length / 3,
            2 * Length / 3
        };
        TimingPlanes=new (V,V)[3];
        TimingPlanes[0]=(gate.Center,direction);
        for(int i=1;i<3;i++)
        {
            var at=Geometry(Checkpoints[i]);
            TimingPlanes[i]=(at.P,at.Velocity.Unit);
        }
        double separation = Math.Sqrt(width * width + length * length) + 0.3;
        for (double back = length / 2 + 0.2; back < Length / 2 && Grid.Count < 20; back += separation)
        {
            var p = PoseAt(origin - back).P;
            if (Grid.All(s => (PoseAt(origin + s).P - p).Norm >= separation - 0.25))
                Grid.Add(Length - back);
        }
    }

    private double Wrap(double s)
    {
        double m = s % Length;
        return m < 0 ? m + Length : m;
    }

    private int Segment(double s)
    {
        int k = Array.BinarySearch(distance, s);
        return Math.Min(k < 0 ? ~k - 1 : k, distance.Length - 2);
    }

    private (V P, V Velocity, V Acceleration) PoseAt(double raw)
    {
        double s = Wrap(raw);
        int k = Segment(s);
        double fraction = (s - distance[k]) / (distance[k + 1] - distance[k]);
        return spans[k / Substeps].At((k % Substeps + fraction) / Substeps);
    }

    public Station Sample(double progress)
    {
        var(p, v, a) = PoseAt(origin + progress);
        var f = v.Unit;
        return new(p, f, v.Cross(a) / Math.Pow(v.Norm, 3), road.RayWidth(p, f.Left), road.RayWidth(p, f.Left * (-1)));
    }

    // Endpoints come from the same arc-length table used to render and time the car.
    public (double Start, double MaxCurvature)[] DynamicsBands()
    {
        var bands = new List<(double Start, double MaxCurvature)>();
        int index = 0;
        void Visit(Cubic curve, int parts)
        {
            if (parts > 1)
            {
                curve.Split(out var left, out var right);
                Visit(left, parts / 2);
                Visit(right, parts / 2);
                return;
            }
            bands.Add((Wrap(distance[index++] - origin), curve.CurvatureBound()));
        }
        foreach (var span in spans) Visit(span, Substeps);
        return bands.OrderBy(b => b.Start).ToArray();
    }

    // Unwrapped result nearest the supplied previous lap distance, constrained
    // to the physically reachable window. Includes both clipped endpoint segments.
    public double Project(V p, double previous, double maxTravel)
    {
        if (!double.IsFinite(previous)) throw new ArgumentOutOfRangeException(nameof(previous));
        if (!double.IsFinite(maxTravel) || maxTravel < 0 || maxTravel >= Length / 2)
            throw new ArgumentOutOfRangeException(nameof(maxTravel));
        double start = previous - maxTravel, end = previous + maxTravel, s = start, best = start, min = double.PositiveInfinity;
        var a = PoseAt(origin + s).P;
        while (s < end)
        {
            double raw = Wrap(origin + s);
            int k = Segment(raw);
            double next = Math.Min(end, Math.Max(Math.BitIncrement(s), s + Math.Max(1e-8, distance[k + 1] - raw)));
            var b = PoseAt(origin + next).P;
            var d = b - a;
            double t = d.Dot(d) > 0 ? Math.Clamp((p - a).Dot(d) / d.Dot(d), 0, 1) : 0;
            double error = (p - (a + d * t)).Dot(p - (a + d * t));
            if (error < min)
            {
                min = error;
                best = s + (next - s) * t;
            }

            s = next;
            a = b;
        }

        return best;
    }
}

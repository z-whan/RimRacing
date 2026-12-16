using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;
public readonly record struct V(double X, double Z)
{
    public override string ToString() => $"({X:F3}, {Z:F3})";
    public static V operator +(V a, V b) => new(a.X + b.X, a.Z + b.Z);
    public static V operator -(V a, V b) => new(a.X - b.X, a.Z - b.Z);
    public static V operator *(V a, double k) => new(a.X * k, a.Z * k);
    public double Dot(V b) => X * b.X + Z * b.Z;
    public double Cross(V b) => X * b.Z - Z * b.X;
    public double Norm => Math.Sqrt(Dot(this));
    public V Unit => this * (1 / Norm);
    public V Left => new(-Z, X);
    public Cell Cell => new((int)Math.Floor(X), (int)Math.Floor(Z));
}

public readonly record struct Cell(int X, int Z)
{
    public override string ToString() => $"({X}, {Z})";
    public V Center => new(X + 0.5, Z + 0.5);

    public Cell Shift(int x, int z) => new(X + x, Z + z);
}

public enum TrackFault
{
    DegenerateTangent,
    BodyClearance,
    GateOnBend,
    CornerContact,
    MissingAsphalt,
    Detached,
    Open,
    MultipleLoops,
    Branch,
    Junction,
    SmallLoop,
    MultipleCycles,
    GateDirection,
    Obstructed, FinishCount, StartStraight, CircuitConflict, DesignConflict, SharedSafety
}

public sealed class TrackError(TrackFault fault, Cell cell) : Exception(fault.ToString())
{
    public TrackFault Fault { get; } = fault;
    public Cell At { get; } = cell;
}

public sealed class RoadSurface
{
    internal readonly HashSet<Cell> Cells;
    // Immutable surface. Cache the contiguous run of occupied squares
    // starting at each (x,z), along +z. A full column of the bounding box
    // needs no SAT. Partial columns still check every off-road square.
    private readonly int x0,z0,nx,nz;
    private readonly byte[] runs;
    public RoadSurface(IEnumerable<Cell> cells)
    {
        Cells = new(cells);
        if(Cells.Count==0)return;
        int x1=int.MinValue,z1=int.MinValue;
        x0=z0=int.MaxValue;
        foreach(var c in Cells){
            x0=Math.Min(x0,c.X);x1=Math.Max(x1,c.X);
            z0=Math.Min(z0,c.Z);z1=Math.Max(z1,c.Z);
        }
        // Keep sparse, very large or disconnected input on the hash set.
        long w=(long)x1-x0+1,h=(long)z1-z0+1;
        if(w>262144 || h>262144 || w*h>Math.Min(262144,64L*Cells.Count))return;
        nx=(int)w;nz=(int)h;
        runs=new byte[nx*nz];
        foreach(var c in Cells)runs[(c.X-x0)*nz+(c.Z-z0)]=1;
        for(int i=0;i<runs.Length;i+=nz)
            for(int j=i+nz-2;j>=i;j--)
                if(runs[j]!=0)runs[j]=(byte)Math.Min(255,1+runs[j+1]);
    }
    private int Run(int x,int z) =>
        (uint)(x-x0)<(uint)nx && (uint)(z-z0)<(uint)nz ? runs[(x-x0)*nz+(z-z0)] : 0;
    public bool Contains(Cell cell) => runs==null?Cells.Contains(cell):Run(cell.X,cell.Z)>0;
    // Separating axes for an oriented vehicle rectangle and each off-road unit square.
    public bool Fits(V p, V forward, double width, double length, double pad = 0)
    {
        double norm = forward.Norm;
        if (!double.IsFinite(norm) || norm == 0 || !double.IsFinite(width + length + pad)
            || width <= 0 || length <= 0 || pad < 0 || !double.IsFinite(p.X + p.Z))
            return false;
        forward *= 1 / norm;
        var side = forward.Left;
        double a = length / 2 + pad, b = width / 2 + pad;
        double ex = a * Math.Abs(forward.X) + b * Math.Abs(side.X);
        double ez = a * Math.Abs(forward.Z) + b * Math.Abs(side.Z);
        double halfCell = (Math.Abs(forward.X) + Math.Abs(forward.Z)) / 2;
        int first=(int)Math.Floor(p.Z-ez);
        double last=Math.Ceiling(p.Z+ez);
        for (int x = (int)Math.Floor(p.X - ex); x < Math.Ceiling(p.X + ex); x++){
            if(runs!=null && Run(x,first)>=last-first)continue;
            for (int z = first; z < last; z++)
            {
                if (Contains(new(x, z)))
                    continue;
                V delta = new(x + 0.5 - p.X, z + 0.5 - p.Z);
                if (Math.Abs(delta.Dot(forward)) < a + halfCell && Math.Abs(delta.Dot(side)) < b + halfCell)
                    return false;
            }
        }

        return true;
    }

    // The swept rectangle lies in the convex hull of its endpoint corners
    // enlarged by the sagitta of the longest corner arc. Seek a separating
    // axis against every off-road square, including at a grazing endpoint.
    internal bool FitsSweep(BodyPose a,BodyPose b,double width,double length,Func<Cell,bool> permitted=null){
        double angle=Math.Abs(Math.Atan2(a.F.Cross(b.F),a.F.Dot(b.F)));
        double sag=Math.Sqrt(width*width+length*length)*Math.Pow(Math.Sin(angle*.25),2);
        double Extent(BodyPose pose,V axis)=>.5*(length*Math.Abs(pose.F.Dot(axis))+width*Math.Abs(pose.F.Left.Dot(axis)))+sag;
        V xAxis=new(1,0),zAxis=new(0,1);
        double ax=Extent(a,xAxis),az=Extent(a,zAxis),bx=Extent(b,xAxis),bz=Extent(b,zAxis);
        for(int x=(int)Math.Floor(Math.Min(a.P.X-ax,b.P.X-bx));x<Math.Ceiling(Math.Max(a.P.X+ax,b.P.X+bx));x++)
        for(int z=(int)Math.Floor(Math.Min(a.P.Z-az,b.P.Z-bz));z<Math.Ceiling(Math.Max(a.P.Z+az,b.P.Z+bz));z++){
            var cell=new Cell(x,z);
            if(permitted?.Invoke(cell)??Contains(cell))continue;
            V da=a.P-cell.Center,db=b.P-cell.Center;
            bool Outside(V axis){
                double ea=Extent(a,axis)+.5*(Math.Abs(axis.X)+Math.Abs(axis.Z));
                double eb=Extent(b,axis)+.5*(Math.Abs(axis.X)+Math.Abs(axis.Z));
                double pa=da.Dot(axis),pb=db.Dot(axis);
                return pa>=ea && pb>=eb || pa<=-ea && pb<=-eb;
            }
            if(!Outside(xAxis) && !Outside(zAxis) && !Outside(a.F) && !Outside(a.F.Left) &&
                !Outside(b.F) && !Outside(b.F.Left))return false;
        }
        return true;
    }

    // Grid traversal stops at the first exposed cell edge on this side of the road.
    public double RayWidth(V origin, V dir)
    {
        double norm = dir.Norm;
        if (!double.IsFinite(norm) || norm == 0)
            throw new ArgumentException("Expected a nonzero road cross-section direction", nameof(dir));
        dir *= 1 / norm;
        var c = origin.Cell;
        int sx = Math.Sign(dir.X), sz = Math.Sign(dir.Z);
        double dx = sx == 0 ? double.PositiveInfinity : 1 / Math.Abs(dir.X);
        double dz = sz == 0 ? double.PositiveInfinity : 1 / Math.Abs(dir.Z);
        double tx = sx == 0 ? dx : (c.X + (sx > 0 ? 1 : 0) - origin.X) / dir.X;
        double tz = sz == 0 ? dz : (c.Z + (sz > 0 ? 1 : 0) - origin.Z) / dir.Z;
        double t = 0;
        while (Contains(c))
        {
            t = Math.Min(tx, tz);
            if (tx == t)
            {
                c = c.Shift(sx, 0);
                tx += dx;
            }

            if (tz == t)
            {
                c = c.Shift(0, sz);
                tz += dz;
            }
        }

        return t;
    }

    internal List<List<V>> Boundaries()
    {
        var edges = new Dictionary<Cell, Cell>();
        void Add(Cell a, Cell b)
        {
            if (!edges.TryAdd(a, b))
                throw new TrackError(TrackFault.CornerContact, a);
        }

        foreach (var c in Cells)
        {
            var e = c.Shift(1, 0);
            var n = c.Shift(0, 1);
            var ne = c.Shift(1, 1);
            if (!Contains(c.Shift(0, -1)))
                Add(c, e);
            if (!Contains(e))
                Add(e, ne);
            if (!Contains(n))
                Add(ne, n);
            if (!Contains(c.Shift(-1, 0)))
                Add(n, c);
        }

        var loops = new List<List<V>>();
        // Enumerate the initial keys once. Each directed unit edge is consumed once.
        foreach (var start in edges.Keys.ToArray())
        {
            if (!edges.ContainsKey(start))
                continue;
            var loop = new List<V>();
            var p = start;
            do
            {
                loop.Add(new(p.X, p.Z));
                var next = edges[p];
                edges.Remove(p);
                p = next;
            }
            while (p != start);
            loops.Add(loop);
        }

        return loops;
    }
}

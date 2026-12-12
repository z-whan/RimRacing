using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public enum CornerShape { Smooth, Quadratic, Circular }
// Store coordinates by their IEEE bits. Waylith's decimal JSON writer rounds
// doubles, including snapped points projected onto an oblique tangent.
public sealed record DesignPoint(
    [property:System.Text.Json.Serialization.JsonConverter(typeof(DesignCoordinate))] double X,
    [property:System.Text.Json.Serialization.JsonConverter(typeof(DesignCoordinate))] double Z,int Width,int Size,CornerShape Shape) {
    internal V Position=>new(X,Z);
    // Circuit Planner: Auto lets DesignSolver choose Size; FixedShape keeps a
    // player-chosen shape for an automatic size. Saves before v0.2 read false
    // for both, so every earlier point keeps its exact locked corner.
    public bool Auto {get;init;}
    public bool FixedShape {get;init;}
}
// Balanced is the zero value so designs without a style read as the default.
public enum CornerStyle { Balanced, Flowing, Tight }
// Segment i runs from point i to point i+1 in point order. FinishFromEnd is
// measured back from the end of that segment's straight in the travel direction.
public sealed record TimingSpec(int Segment,double FinishFromEnd);
// Side: 0 automatic, 1 left, -1 right of travel. Boxes: 0 recommends a count.
// EntryBeforeFinish / ExitAfterFinish (metres along the timing straight) pin
// the lane; null lets the planner place it.
public sealed record PitSpec(int Side,int Boxes){
    public bool Enabled {get;init;}=true;
    public double? EntryBeforeFinish {get;init;}
    public double? ExitAfterFinish {get;init;}
}
internal sealed class DesignCoordinate : System.Text.Json.Serialization.JsonConverter<double> {
    public override double Read(ref System.Text.Json.Utf8JsonReader reader,Type type,System.Text.Json.JsonSerializerOptions options)
        =>BitConverter.Int64BitsToDouble(reader.GetInt64());
    public override void Write(System.Text.Json.Utf8JsonWriter writer,double value,System.Text.Json.JsonSerializerOptions options)
        =>writer.WriteNumberValue(BitConverter.DoubleToInt64Bits(value));
}
public sealed record TrackDesign(string Id,int Revision,bool Closed,DesignPoint[] Points){
    // Optional planner settings. Certification and frozen snapshots never read them.
    public CornerStyle Style {get;init;}
    public bool Reverse {get;init;}
    public TimingSpec Timing {get;init;}
    public PitSpec Pit {get;init;}
    public bool Gravel {get;init;}
    public bool NoViewing {get;init;}
    // Records compare arrays by reference; planner caches need value equality.
    public bool SameAs(TrackDesign other)=>other!=null && Id==other.Id && Revision==other.Revision && Closed==other.Closed &&
        Points.SequenceEqual(other.Points) && Style==other.Style && Reverse==other.Reverse && Timing==other.Timing &&
        Pit==other.Pit && Gravel==other.Gravel && NoViewing==other.NoViewing;
}
internal sealed class SketchError(string reason,Cell at) : Exception(reason) {
    internal Cell At {get;}=at;
}

// An edge owns the straight following one corner and the curved approach to the next.
// Four neighbouring vertices completely determine it, including both endpoint trims.
internal sealed class DesignEdge {
    internal readonly record struct Sample(V P,double Width);
    internal readonly List<Sample> Samples=new();
    internal readonly HashSet<Cell> Cells=new();
    internal readonly V Entry,Exit;
    private readonly V vertex,incoming,outgoing;
    private readonly CornerShape shape;
    private readonly double angle,trim,radius;

    internal static V Quadratic(V a,V v,V b,double t){
        double u=1-t;
        return a*(u*u)+v*(2*u*t)+b*(t*t);
    }
    static (double trim,double angle) Corner(DesignPoint a,DesignPoint b,DesignPoint c){
        if(a==null || c==null)return (0,0);
        var u=b.Position-a.Position;var v=c.Position-b.Position;
        if(Math.Min(u.Norm,v.Norm)<.1)throw new SketchError("Duplicate",b.Position.Cell);
        double turn=Math.Atan2(u.Cross(v),u.Dot(v));
        if(Math.Abs(turn)>Math.PI-.01)throw new SketchError("UTurn",b.Position.Cell);
        if(Math.Abs(turn)<1e-8)return (0,0);
        return (b.Shape==CornerShape.Circular?b.Size*Math.Tan(Math.Abs(turn)*.5):b.Size,turn);
    }
    internal DesignEdge(DesignPoint before,DesignPoint a,DesignPoint b,DesignPoint after){
        var delta=b.Position-a.Position;
        if(delta.Norm<.1)throw new SketchError("Duplicate",b.Position.Cell);
        incoming=delta.Unit;outgoing=after==null?incoming:(after.Position-b.Position).Unit;
        double previous=Corner(before,a,b).trim;
        (trim,angle)=Corner(a,b,after);
        if(previous+trim>delta.Norm+1e-8 || a.Width!=b.Width && previous+trim>=delta.Norm-1e-8)throw new SketchError("Overlap",b.Position.Cell);
        vertex=b.Position;shape=b.Shape;radius=b.Size;
        V start=a.Position+incoming*previous;
        Entry=vertex-incoming*trim;Exit=vertex+outgoing*trim;
        Samples.Add(new(start,a.Width));
        // Short chords keep ownership/arc distance local. All straight samples are exact.
        int n=Math.Max(1,(int)Math.Ceiling((Entry-start).Norm));
        for(int j=1;j<=n;j++){
            double t=(double)j/n;
            Add(start+(Entry-start)*t,a.Width+(b.Width-a.Width)*t,0);
        }
        if(trim==0)return;
        // For symmetric polynomial fillets the largest turning rate and lowest
        // derivative magnitude both occur at the midpoint. Reject an inner
        // pavement edge folding back through the centre of curvature.
        double cos=Math.Cos(angle*.5),sin=Math.Abs(Math.Sin(angle*.5));
        double maxCurvature=shape==CornerShape.Circular?1/radius:
            sin/(trim*cos*cos)*(shape==CornerShape.Smooth?1.5:1);
        if(maxCurvature*b.Width*.5>=1)throw new SketchError("Narrow",b.Position.Cell);
        // Linear interpolation error <= max|p''| / (8*n^2). Polynomial second
        // differences bound the derivative by the convex hull property.
        double bound=shape switch {
            CornerShape.Circular=>radius*angle*angle,
            CornerShape.Quadratic=>2*(Exit-vertex*2+Entry).Norm,
            _=>12*trim
        };
        n=Math.Max((int)Math.Ceiling(Math.Sqrt(bound/(8*.015))),(int)Math.Ceiling(2*trim));
        for(int j=1;j<=n;j++)Add(Bend((double)j/n),b.Width,bound/(8*n*n));
    }
    internal V Bend(double t){
        if(t==0)return Entry;
        if(t==1)return Exit;
        if(shape==CornerShape.Quadratic)return Quadratic(Entry,vertex,Exit,t);
        if(shape==CornerShape.Circular){
            double a=angle*t,sign=Math.Sign(angle);
            return Entry+incoming*(radius*sign*Math.Sin(a))+incoming.Left*(sign*radius*(1-Math.Cos(a)));
        }
        // Quartic Bezier: the first and last three controls are collinear.
        // End tangents are nonzero and end curvatures exactly match a straight.
        double u=1-t;
        return vertex+incoming*(-trim*u*u*u*(u+2*t))+outgoing*(trim*t*t*t*(t+2*u));
    }
    void Add(V end,double width,double error){
        var last=Samples[^1];V d=end-last.P;
        double r=last.Width*.5+error,dr=(width-last.Width)*.5;
        double den=d.Dot(d)-dr*dr;
        double pad=Math.Max(r,r+dr)+1e-9;
        for(int x=(int)Math.Ceiling(Math.Min(last.P.X,end.X)-pad-.5);x<=Math.Max(last.P.X,end.X)+pad-.5;x++)
        for(int z=(int)Math.Ceiling(Math.Min(last.P.Z,end.Z)-pad-.5);z<=Math.Max(last.P.Z,end.Z)+pad-.5;z++){
            var c=new Cell(x,z);V q=c.Center-last.P;
            double t=den<=0?(dr>0?1:0):Math.Clamp((q.Dot(d)+r*dr)/den,0,1);
            V diff=q-d*t;
            if(diff.Dot(diff)<=Math.Pow(r+dr*t,2)+1e-9)Cells.Add(c);
        }
        if(d.Norm>1e-9)Samples.Add(new(end,width));
    }
}

internal sealed class DesignRibbon {
    internal readonly HashSet<Cell> Cells=new();
    internal readonly V[] Controls;
    internal readonly HashSet<Cell>[] Edges;
    internal static (DesignPoint before,DesignPoint a,DesignPoint b,DesignPoint after) Neighbours(
        IReadOnlyList<DesignPoint> p,bool closed,int i){
        int n=p.Count;
        DesignPoint Point(int j)=>closed?p[(j+n)%n]:j<0||j>=n?null:p[j];
        return(Point(i-1),Point(i),Point(i+1),Point(i+2));
    }
    internal DesignRibbon(TrackDesign design){
        var points=design.Points;
        if(points.Length<(design.Closed?3:2))throw new SketchError("Few",points.Length==0?default:points[0].Position.Cell);
        var samples=new List<DesignEdge.Sample>();
        int n=design.Closed?points.Length:points.Length-1;
        Edges=new HashSet<Cell>[n];
        for(int i=0;i<n;i++){
            var (prev,a,b,next)=Neighbours(points,design.Closed,i);
            var edge=new DesignEdge(prev,a,b,next);
            Edges[i]=edge.Cells;
            Cells.UnionWith(edge.Cells);
            foreach(var s in edge.Samples)
                if(samples.Count==0 || (samples[^1].P-s.P).Norm>1e-8)samples.Add(s);
        }
        var lengths=new double[samples.Count];
        for(int i=1;i<lengths.Length;i++)lengths[i]=lengths[i-1]+(samples[i].P-samples[i-1].P).Norm;
        double total=lengths[^1];
        // Detect touching ribbons, including antiparallel hairpins whose outside
        // silhouette still has the expected number of holes.
        var visits=new Dictionary<Cell,(double s,double width)>();
        for(int i=0;i<samples.Count;i++){
            var sample=samples[i];var key=sample.P.Cell;
            int reach=(int)Math.Ceiling(sample.Width*.5+7+.8);
            for(int x=-reach;x<=reach;x++)for(int z=-reach;z<=reach;z++){
                var c=key.Shift(x,z);
                if(!visits.TryGetValue(c,out var old))continue;
                double gap=Math.Abs(lengths[i]-old.s);
                if(design.Closed)gap=Math.Min(gap,total-gap);
                double diameter=(old.width+sample.Width)*.5;
                if(gap>2*diameter+3 && (sample.P-c.Center).Norm<diameter+.65)
                    throw new SketchError("Merge",key);
            }
            visits[key]=(lengths[i],sample.Width);
        }
        try{
            if(new RoadSurface(Cells).Boundaries().Count!=(design.Closed?2:1))
                throw new SketchError("Merge",points[0].Position.Cell);
        }catch(TrackError e){throw new SketchError("Merge",e.At);}
        int count=Math.Max(4,(int)Math.Ceiling(total));
        Controls=new V[count];
        int k=1;
        for(int i=0;i<count;i++){
            double s=total*i/(design.Closed?count:count-1);
            while(k<lengths.Length-1 && lengths[k]<s)k++;
            var a=samples[k-1].P;
            Controls[i]=a+(samples[k].P-a)*((s-lengths[k-1])/(lengths[k]-lengths[k-1]));
        }
    }
    internal static V[] Order(V[] controls,Cell gate,V direction){
        int k=Enumerable.Range(0,controls.Length).MinBy(i=>(controls[i]-gate.Center).Norm);
        int n=controls.Length;
        double alignment=(controls[(k+1)%n]-controls[(k+n-1)%n]).Unit.Dot(direction.Unit);
        if(Math.Abs(alignment)<.55)throw new TrackError(TrackFault.GateDirection,gate);
        return Enumerable.Range(0,n).Select(i=>controls[(k+n+i*Math.Sign(alignment))%n]).ToArray();
    }
}

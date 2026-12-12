using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public enum IssueSeverity { Error, Warning }
// Point / Segment are -1 when not applicable. Measured and Limit carry the
// numbers shown to the player and written to validation reports (metres).
public sealed record DesignIssue(string Code,IssueSeverity Severity,int Point,int Segment,V At,double Measured=0,double Limit=0){
    public V? Suggest {get;init;}
    public V[] Split {get;init;}
    public bool Locked {get;init;}
}
public sealed record CornerInfo(int Point,double Turn,double MinTrim,double PreferredTrim,double Trim,int Size,CornerShape Shape,bool Auto){
    public double MinSize=>DesignSolver.SizeFromTrim(Shape,Turn,MinTrim);
}

public sealed class SolvedDesign {
    public TrackDesign Design {get;}
    public IReadOnlyList<CornerInfo> Corners {get;}
    public IReadOnlyList<DesignIssue> Issues {get;}
    internal DesignRibbon Ribbon {get;}
    public bool Valid=>Ribbon!=null && Design.Closed && !Issues.Any(i=>i.Severity==IssueSeverity.Error);
    public double Length {get;}
    internal SolvedDesign(TrackDesign design,CornerInfo[] corners,List<DesignIssue> issues,DesignRibbon ribbon){
        Design=design;Corners=corners;Issues=issues;Ribbon=ribbon;
        if(ribbon!=null){
            var c=ribbon.Controls;double total=0;
            for(int i=1;i<c.Length;i++)total+=(c[i]-c[i-1]).Norm;
            if(design.Closed)total+=(c[0]-c[^1]).Norm;
            Length=total;
        }
    }
    public IEnumerable<Cell> Cells=>Ribbon?.Cells??Enumerable.Empty<Cell>();
}

// Chooses fillet sizes for automatic corners. Fixed corners keep their size,
// so every design saved before v0.2 passes through bit for bit. The result is
// always rebuilt by DesignRibbon; nothing here relaxes its checks.
public static class DesignSolver {
    public const int MinWidth=3,MaxWidth=13,MaxPreferredTrim=46,UTurnDegrees=170;
    static readonly double[] styleRadius={9,13,6};
    public static double StyleRadius(CornerStyle style,int width)=>styleRadius[(int)style]*Math.Sqrt(width/5d);
    public static double TrimOf(CornerShape shape,double turn,double size)=>
        shape==CornerShape.Circular?size*Math.Tan(Math.Abs(turn)*.5):size;
    public static double SizeFromTrim(CornerShape shape,double turn,double trim)=>
        shape==CornerShape.Circular?trim/Math.Tan(Math.Abs(turn)*.5):trim;
    // Same curvature bound as DesignEdge's Narrow rejection, expressed as a trim.
    public static double NarrowTrim(CornerShape shape,double turn,int width){
        double h=Math.Abs(turn)*.5,half=width*.5,cos=Math.Cos(h);
        return shape switch {
            CornerShape.Circular=>half*Math.Tan(h),
            CornerShape.Quadratic=>Math.Sin(h)*half/(cos*cos),
            _=>1.5*Math.Sin(h)*half/(cos*cos)
        };
    }
    static double CurveTrim(CornerShape shape,double turn,double radius){
        double h=Math.Abs(turn)*.5,cos=Math.Cos(h);
        return shape switch {
            CornerShape.Circular=>radius*Math.Tan(h),
            CornerShape.Quadratic=>radius*Math.Sin(h)/(cos*cos),
            _=>1.5*radius*Math.Sin(h)/(cos*cos)
        };
    }
    public static double MinTrim(CornerShape shape,double turn,int width)=>
        shape==CornerShape.Circular?(width*.5*1.1+.2)*Math.Tan(Math.Abs(turn)*.5):NarrowTrim(shape,turn,width)*1.1+.2;
    public static double PreferredTrim(CornerShape shape,double turn,int width,CornerStyle style){
        double min=MinTrim(shape,turn,width);
        double pref=Math.Min(MaxPreferredTrim,CurveTrim(shape,turn,StyleRadius(style,width)));
        return Math.Max(pref,min);
    }
    static double Turn(DesignPoint a,DesignPoint b,DesignPoint c){
        var u=b.Position-a.Position;var v=c.Position-b.Position;
        return Math.Atan2(u.Cross(v),u.Dot(v));
    }

    public static SolvedDesign Solve(TrackDesign design){
        var issues=new List<DesignIssue>();
        var points=design.Points??Array.Empty<DesignPoint>();
        int n=points.Length;
        if(n<(design.Closed?3:2)){
            issues.Add(new("Few",IssueSeverity.Error,-1,-1,n==0?default:points[0].Position,n,design.Closed?3:2));
            return new(design,Array.Empty<CornerInfo>(),issues,null);
        }
        for(int i=0;i<n;i++){
            var p=points[i];
            if(p.Width<MinWidth || p.Width>MaxWidth || p.Width%2==0)
                issues.Add(new("Width",IssueSeverity.Error,i,-1,p.Position,p.Width,MaxWidth));
        }
        int edges=design.Closed?n:n-1;
        var length=new double[edges];
        bool duplicate=false;
        for(int e=0;e<edges;e++){
            length[e]=(points[(e+1)%n].Position-points[e].Position).Norm;
            if(length[e]<1){
                duplicate=true;
                issues.Add(new("Duplicate",IssueSeverity.Error,(e+1)%n,e,points[(e+1)%n].Position,length[e],1));
            }
        }
        var turn=new double[n];
        var shapes=points.Select(p=>p.Shape).ToArray();
        bool Corner(int i)=>design.Closed || i>0 && i<n-1;
        if(!duplicate)for(int i=0;i<n;i++){
            if(!Corner(i))continue;
            turn[i]=Turn(points[(i+n-1)%n],points[i],points[(i+1)%n]);
            var p=points[i];
            if(p.Auto && !p.FixedShape)shapes[i]=Math.Abs(turn[i])>100*Math.PI/180?CornerShape.Circular:CornerShape.Smooth;
            if(Math.Abs(turn[i])>UTurnDegrees*Math.PI/180 && (p.Auto || Math.Abs(turn[i])>Math.PI-.01)){
                var before=points[(i+n-1)%n].Position;var after=points[(i+1)%n].Position;
                var u=(p.Position-before).Unit;var normal=u.Left;
                double gap=Math.Max(1.6*p.Width+6,12)*.5;
                double side=(after-p.Position).Dot(normal)>=0?1:-1;
                V Snap(V v)=>new(Math.Floor(v.X)+.5,Math.Floor(v.Z)+.5);
                issues.Add(new("UTurn",IssueSeverity.Error,i,-1,p.Position,Math.Abs(turn[i])*180/Math.PI,UTurnDegrees){
                    Split=new[]{Snap(p.Position-normal*(gap*side)),Snap(p.Position+normal*(gap*side))},Locked=!p.Auto});
            }
        }
        if(issues.Any(x=>x.Severity==IssueSeverity.Error && x.Code is "Duplicate" or "UTurn" or "Width"))
            return new(design,Array.Empty<CornerInfo>(),issues,null);

        var sizes=points.Select(p=>p.Size).ToArray();
        var trims=new double[n];var mins=new double[n];var prefs=new double[n];
        List<int> tight=null;
        for(int pass=0;pass<2;pass++){
            for(int i=0;i<n;i++){
                trims[i]=mins[i]=prefs[i]=0;
                if(!Corner(i) || Math.Abs(turn[i])<1e-8)continue;
                var p=points[i];
                if(p.Auto){
                    mins[i]=MinTrim(shapes[i],turn[i],p.Width);
                    prefs[i]=PreferredTrim(shapes[i],turn[i],p.Width,design.Style);
                }else mins[i]=prefs[i]=TrimOf(shapes[i],turn[i],p.Size);
            }
            var alloc=Enumerable.Repeat(double.PositiveInfinity,n).ToArray();
            tight=new List<int>();
            for(int e=0;e<edges;e++){
                int a=e,b=(e+1)%n;
                double room=length[e]-(points[a].Width!=points[b].Width?.5:0)-1e-6;
                double ta,tb;
                if(prefs[a]+prefs[b]<=room){ta=prefs[a];tb=prefs[b];}
                else if(mins[a]+mins[b]<=room){
                    double extra=room-mins[a]-mins[b],span=prefs[a]-mins[a]+prefs[b]-mins[b];
                    ta=mins[a]+extra*(prefs[a]-mins[a])/span;tb=mins[b]+extra*(prefs[b]-mins[b])/span;
                }else{ta=mins[a];tb=mins[b];tight.Add(e);}
                alloc[a]=Math.Min(alloc[a],ta);alloc[b]=Math.Min(alloc[b],tb);
            }
            for(int i=0;i<n;i++){
                if(mins[i]==0)continue;
                var p=points[i];
                if(!p.Auto){trims[i]=mins[i];continue;}
                double raw=SizeFromTrim(shapes[i],turn[i],alloc[i]);
                int minSize=(int)Math.Ceiling(SizeFromTrim(shapes[i],turn[i],mins[i])-1e-9);
                sizes[i]=Math.Clamp(Math.Max((int)Math.Floor(raw+1e-9),minSize),2,999);
                trims[i]=TrimOf(shapes[i],turn[i],sizes[i]);
            }
            // Integer sizes can still exceed a tight edge. Report the actual shortfall.
            tight.Clear();
            for(int e=0;e<edges;e++){
                int a=e,b=(e+1)%n;
                double room=length[e]-(points[a].Width!=points[b].Width?.5:0);
                if(trims[a]+trims[b]>room+1e-9)tight.Add(e);
            }
            if(pass==0){
                bool changed=false;
                foreach(int e in tight)foreach(int i in new[]{e,(e+1)%n}){
                    var p=points[i];
                    if(p.Auto && !p.FixedShape && shapes[i]!=CornerShape.Circular && Corner(i)){shapes[i]=CornerShape.Circular;changed=true;}
                }
                if(!changed)break;
            }
        }
        var solved=points.Select((p,i)=>p.Auto?p with {Size=sizes[i],Shape=shapes[i]}:p).ToArray();
        var corners=Enumerable.Range(0,n).Where(Corner).Select(i=>new CornerInfo(i,turn[i],mins[i],prefs[i],trims[i],solved[i].Size,shapes[i],points[i].Auto)).ToArray();
        foreach(int e in tight){
            int a=e,b=(e+1)%n;
            double need=trims[a]+trims[b]+(points[a].Width!=points[b].Width?.5:0);
            double minimum=mins[a]+mins[b]+(points[a].Width!=points[b].Width?.5:0);
            double deficit=Math.Max(minimum,need)-length[e];
            // Move the later point outward along this edge unless only the earlier one can move.
            int moved=points[b].Auto || !points[a].Auto?b:a;
            var dir=(points[b].Position-points[a].Position).Unit;
            var target=points[moved].Position+(moved==b?dir:dir*(-1))*(Math.Max(0,deficit)+1.5);
            issues.Add(new("Tight",IssueSeverity.Error,moved,e,(points[a].Position+points[b].Position)*.5,length[e],length[e]+Math.Max(0,deficit)){
                Suggest=new V(Math.Floor(target.X)+.5,Math.Floor(target.Z)+.5),Locked=!points[a].Auto || !points[b].Auto});
        }
        for(int i=0;i<n;i++){
            var p=points[i];
            if(p.Auto || mins[i]==0)continue;
            double limit=NarrowTrim(shapes[i],turn[i],p.Width);
            if(TrimOf(shapes[i],turn[i],p.Size)<=limit+1e-9)
                issues.Add(new("Narrow",IssueSeverity.Error,i,-1,p.Position,p.Size,Math.Ceiling(SizeFromTrim(shapes[i],turn[i],MinTrim(shapes[i],turn[i],p.Width)))){Locked=true});
        }
        var result=design with {Points=solved};
        DesignRibbon ribbon=null;
        if(!issues.Any(x=>x.Severity==IssueSeverity.Error)){
            try{ribbon=new DesignRibbon(result);}
            catch(SketchError e){
                var at=e.At.Center;
                issues.Add(new(e.Message,IssueSeverity.Error,NearestPoint(solved,at),NearestSegment(solved,design.Closed,at),at));
            }
        }
        if(!design.Closed)issues.Add(new("Open",IssueSeverity.Error,n-1,-1,points[^1].Position));
        return new(result,corners,issues,ribbon);
    }
    public static int NearestPoint(IReadOnlyList<DesignPoint> points,V at){
        int best=-1;double d=double.MaxValue;
        for(int i=0;i<points.Count;i++){double x=(points[i].Position-at).Norm;if(x<d){d=x;best=i;}}
        return best;
    }
    public static int NearestSegment(IReadOnlyList<DesignPoint> points,bool closed,V at){
        int n=points.Count,best=-1;double d=double.MaxValue;
        for(int e=0;e<(closed?n:n-1);e++){
            V a=points[e].Position,b=points[(e+1)%n].Position,ab=b-a;
            double t=ab.Dot(ab)<1e-9?0:Math.Clamp((at-a).Dot(ab)/ab.Dot(ab),0,1);
            double x=(a+ab*t-at).Norm;
            if(x<d){d=x;best=e;}
        }
        return best;
    }
    // Applies a Tight or UTurn suggestion. Returns null when the issue has none.
    public static TrackDesign Repair(TrackDesign design,DesignIssue issue){
        var pts=design.Points.ToList();
        if(issue.Code=="Tight" && issue.Suggest is V s && issue.Point>=0){
            pts[issue.Point]=pts[issue.Point] with {X=s.X,Z=s.Z};
            return design with {Points=pts.ToArray()};
        }
        if(issue.Code=="UTurn" && issue.Split!=null && issue.Point>=0){
            var p=pts[issue.Point];
            pts[issue.Point]=p with {X=issue.Split[0].X,Z=issue.Split[0].Z,Auto=true};
            pts.Insert(issue.Point+1,p with {X=issue.Split[1].X,Z=issue.Split[1].Z,Auto=true});
            var timing=design.Timing;
            if(timing!=null && timing.Segment>issue.Point)timing=timing with {Segment=timing.Segment+1};
            return design with {Points=pts.ToArray(),Timing=timing};
        }
        if(issue.Code=="Narrow" && issue.Point>=0){
            pts[issue.Point]=pts[issue.Point] with {Auto=true,FixedShape=true};
            return design with {Points=pts.ToArray()};
        }
        return null;
    }
}

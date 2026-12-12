using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public readonly record struct BodyPose(V P,V F)
{
    internal static BodyPose Mid(BodyPose a,BodyPose b) => new((a.P+b.P)*0.5,(a.F+b.F).Unit);
}

public static class BodyContact
{
    private static bool Separated(BodyPose a,BodyPose b,double width,double length,double pad)
    {
        V d=b.P-a.P;
        bool Gap(V axis) => Math.Abs(d.Dot(axis)) >
            (Math.Abs(a.F.Dot(axis))+Math.Abs(b.F.Dot(axis)))*length/2+
            (Math.Abs(a.F.Left.Dot(axis))+Math.Abs(b.F.Left.Dot(axis)))*width/2+pad;
        return Gap(a.F)||Gap(a.F.Left)||Gap(b.F)||Gap(b.F.Left);
    }

    // Swept occupancy includes time zero. On a fixed separating axis the
    // centres can open faster than either rotating corner can approach.
    internal static bool Conflicts(BodyPose a,BodyPose an,BodyPose b,BodyPose bn,double width,double length)
    {
        if(!Swept(a,an,b,bn,width,length))return false;
        V offset=b.P-a.P, travel=(bn.P-b.P)-(an.P-a.P);
        double radius=0.5*Math.Sqrt(width*width+length*length);
        double turn=Math.Abs(Math.Atan2(a.F.Cross(an.F),a.F.Dot(an.F)))+Math.Abs(Math.Atan2(b.F.Cross(bn.F),b.F.Dot(bn.F)));
        // Midpoint subdivision interpolates the shortest arc at constant angular speed.
        double best=double.NegativeInfinity,opening=0;
        void Check(V axis){
            double centre=offset.Dot(axis);
            double gap=Math.Abs(centre)-0.5*(length*(Math.Abs(a.F.Dot(axis))+Math.Abs(b.F.Dot(axis)))+
                width*(Math.Abs(a.F.Left.Dot(axis))+Math.Abs(b.F.Left.Dot(axis))));
            if(gap>best){best=gap;opening=Math.Sign(centre)*travel.Dot(axis);}
        }
        Check(a.F);Check(a.F.Left);Check(b.F);Check(b.F.Left);
        // For an already penetrating pair accept translation only. Its SAT
        // depth cannot grow when the initially least-overlapping axis opens.
        if(best+Math.Min(0,opening)>radius*turn)return false;
        if(best<0 && (a.F!=an.F || b.F!=bn.F))return true;
        return opening<=radius*turn+1e-12;
    }

    internal static double Bound(BodyPose a,BodyPose b,double radius) =>
        (a.P-b.P).Norm/2+radius*(a.F-b.F).Norm; // bounds either half of the angular sweep

    public static bool Swept(BodyPose a,BodyPose an,BodyPose b,BodyPose bn,double width=1,double length=3,int depth=0)
    {
        double diameter=Math.Sqrt(width*width+length*length);
        double reach=diameter+(an.P-a.P).Norm+(bn.P-b.P).Norm;
        V d=a.P-b.P;
        if(d.Dot(d)>reach*reach) return false;
        var am=BodyPose.Mid(a,an);var bm=BodyPose.Mid(b,bn);
        double pad=Bound(a,an,diameter/2)+Bound(b,bn,diameter/2);
        if(Separated(am,bm,width,length,pad))return false;
        if(!Separated(am,bm,width,length,0)||depth>=8)return true;
        return Swept(a,am,b,bm,width,length,depth+1)||Swept(am,an,bm,bn,width,length,depth+1);
    }
}

public sealed class TrafficCourse
{
    internal TrafficCourse WithGravel(Runoff sand){
        var course=(TrafficCourse)MemberwiseClone();course.Gravel=sand;return course;
    }
    public Runoff Gravel {get;internal set;}
    public PitLane Pit {get;internal set;}
    private readonly Dictionary<CarSpec,TrafficReference> references=new();
    internal TrafficReference Reference(CarSpec car){
        if(!references.TryGetValue(car,out var value))references[car]=value=new TrafficReference(this,car);
        return value;
    }
    private LaneGeometry laneGeometry;
    internal LaneGeometry LaneGeometry => laneGeometry ??= new LaneGeometry(this);
    public Circuit Track {get;}
    private readonly double[] offsets;
    private readonly double[] extension;
    private readonly V[] lateral;
    private readonly double interval;
    public readonly List<(double S,double Lane,BodyPose Pose)> Slots=new();
    public readonly int Recommended;
    public readonly double TwoWideFraction;

    public readonly double GridOrigin;
    public TrafficCourse(Circuit track, bool legacyLaneWidths=false,double? gridOrigin=null)
    {
        Track=track;
        int n=Math.Max(12,(int)Math.Ceiling(track.Length));
        interval=track.Length/n;
        var raw=new double[n];
        offsets=new double[n];extension=new double[n];
        lateral=new V[n];
        for(int i=0;i<n;i++)
        {
            var p=track.Sample(i*interval);
            double limit=Math.Min(1.35,Math.Min(p.LeftWidth,p.RightWidth)-track.BodyWidth/2-0.3);
            // Leave extra room for the rotated tail on tight raster corners.
            double curvedLimit=1.35/(1+8*Math.Abs(p.Curvature));
            if(!legacyLaneWidths)
            {
                // On broad asphalt a tight centreline need not squeeze both
                // lanes together. All candidate offsets still pass the
                // rotated-body and swept-road checks below.
                double extraWidth=Math.Clamp(Math.Min(p.LeftWidth,p.RightWidth)-2.1,0,1);
                curvedLimit=Math.Max(curvedLimit,0.9*extraWidth);
            }
            limit=Math.Min(limit,curvedLimit);
            for(double o=0.1;o<=limit;o+=0.1)
            {
                if(!track.Fits(p.Position+p.Forward.Left*o,p.Forward,0.25) ||
                   !track.Fits(p.Position-p.Forward.Left*o,p.Forward,0.25))break;
                raw[i]=o;
            }
        }
        for(int i=0;i<n;i++)
        {
            double w=raw[i];
            for(int j=-4;j<=4;j++) w=Math.Min(w,raw[(i+n+j)%n]+0.08*Math.Abs(j));
            offsets[i]=w;
        }
        // A local contact at either extreme narrows its neighbourhood. Verify
        // each fixed lane through the bends before offering it to the planner.
        for(int pass=0;pass<12;pass++)
        {
            for(int i=0;i<n;i++)lateral[i]=track.Geometry(i*interval).Velocity.Unit.Left*offsets[i];
            var bad=new List<int>();
            for(int i=0;i<n;i++)
                foreach(double lane in new[]{-1d,1d})
                {
                    var a=Frame(i*interval,lane);
                    for(int j=1;j<=4;j++)
                    {
                        var b=Frame((i+j/4d)*interval,lane);
                        if(!OnRoad(a,b)){bad.Add(i);break;}
                        a=b;
                    }
                }
            if(bad.Count==0)break;
            foreach(int i in bad)for(int j=-2;j<=2;j++)offsets[(i+n+j)%n]*=0.5;
        }
        // Allow a wider passing line only where the whole rotated body has margin.
        var available=new double[n];
        for(int i=0;i<n;i++){
            var st=track.Sample(i*interval);
            double o=offsets[i]*1.6;
            if(Math.Abs(st.Curvature)*track.BodyLength<0.075 && offsets[i]>0.88 &&
               track.Fits(st.Position+st.Forward.Left*o,st.Forward,0.35) &&
               track.Fits(st.Position-st.Forward.Left*o,st.Forward,0.35))available[i]=1;
        }
        for(int i=0;i<n;i++){
            extension[i]=1;
            for(int j=-7;j<=7;j++)extension[i]=Math.Min(extension[i],available[(i+j+n)%n]+Math.Abs(j)/7d);
        }
        TwoWideFraction=offsets.Count(o=>2*o>track.BodyWidth+0.38)/(double)n;
        GridOrigin=gridOrigin??track.GridOrigin;
        for(double s=GridOrigin-track.BodyLength/2-0.6;Slots.Count<20 && GridOrigin-s<track.Length*0.46;s-=track.BodyLength+0.9)
        {
            double lane=(Slots.Count%2==0 ? 1 : -1);
            var pose=Frame(s,lane);
            if(!track.Fits(pose.P,pose.F) || Slots.Any(slot=>BodyContact.Swept(slot.Pose,slot.Pose,pose,pose,track.BodyWidth,track.BodyLength)))continue;
            Slots.Add((s,lane,pose));
        }
        double run=0,longest=0,bendBurden=0,passingRun=0,passingLength=0;
        for(int i=0;i<2*n;i++){
            int j=i%n;
            run=offsets[j]<0.88 ? Math.Min(track.Length,run+interval) : 0;
            longest=Math.Max(longest,run);
            passingRun=offsets[j]>=0.88?passingRun+interval:0;
            if(i>=n && passingRun>=6*track.BodyLength)passingLength+=interval;
            if(i<n && offsets[j]<0.88)bendBurden+=Math.Min(1,track.BodyLength*Math.Abs(track.Sample(j*interval).Curvature));
        }
        double usableLength=track.Length-longest*0.45;
        Recommended=Math.Min(Slots.Count,Math.Max(1,(int)Math.Floor(usableLength/(track.BodyLength*(6-TwoWideFraction-passingLength/track.Length+bendBurden/n)))));
    }

    public double Spread(double s)
    {
        double t=(s%Track.Length+Track.Length)%Track.Length/interval;
        int index=(int)t; t-=index;
        int n=offsets.Length;
        double a=offsets[(index+n-1)%n],b=offsets[index%n],c=offsets[(index+1)%n];
        return 0.5*a*(1-t)*(1-t)+b*(0.5+t-t*t)+0.5*c*t*t;
    }

    public double EffectiveLane(double s,double lane){
        if(Math.Abs(lane)<=1)return lane;
        double u=(s%Track.Length+Track.Length)%Track.Length/interval;int i=(int)u%extension.Length;
        double t=u-Math.Floor(u);t=t*t*(3-2*t);
        return Math.Sign(lane)*(1+(Math.Abs(lane)-1)*(extension[i]*(1-t)+extension[(i+1)%extension.Length]*t));
    }

    public V Point(double s,double lane)
    {
        var g=Track.Geometry(s);
        double u=(s%Track.Length+Track.Length)%Track.Length/interval;
        int i=(int)u,n=lateral.Length;
        double t=u-i,h=1-t;
        V offset=(lateral[(i+n-1)%n]*(h*h*h)+lateral[i%n]*(4-6*t*t+3*t*t*t)+
            lateral[(i+1)%n]*(1+3*t+3*t*t-3*t*t*t)+lateral[(i+2)%n]*(t*t*t))*(1d/6);
        return g.P+offset*EffectiveLane(s,lane);
    }

    public BodyPose Frame(double s,double lane) => new(Point(s,lane),(Point(s+0.025,lane)-Point(s-0.025,lane)).Unit);

    internal bool DrivingSweep(BodyPose a,BodyPose b)=>OnRoad(a,b,grazing:true);

    internal bool OnRoad(BodyPose a,BodyPose b,int depth=0,bool grazing=false)
    {
        var m=BodyPose.Mid(a,b);
        double pad=BodyContact.Bound(a,b,Math.Sqrt(Track.BodyWidth*Track.BodyWidth+Track.BodyLength*Track.BodyLength)/2);
        if(Track.Fits(m.P,m.F,pad))return true;
        if(depth==8)return grazing && Track.FitsSweep(a,b);
        return Track.Fits(m.P,m.F) && OnRoad(a,m,depth+1,grazing) && OnRoad(m,b,depth+1,grazing);
    }
}

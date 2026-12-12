using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

internal enum AnalysisLayer { Speed, Width, Braking, Bottleneck, Passing, Safety }
internal readonly record struct AnalysisMotion(BodyPose Pose,double Speed,double Throttle,double Brake,double Curvature);
internal sealed record AnalysisPoint(Station Station,double CentreRoom,AnalysisMotion? Motion,double PeakBrake,bool High,bool Narrow)
{
    internal bool Brake=>PeakBrake>=.40;
}
internal readonly record struct AnalysisSpan(int First,int Count);

internal sealed class TrackAnalysis
{
    internal readonly TrafficCourse Course;
    internal readonly AnalysisPoint[] Points;
    internal readonly AnalysisSpan[][] Regions;
    internal readonly double Step,LongestParallel,TopologyRadius;
    internal readonly double? DrivenRadius,MinimumSpeed,MaximumSpeed;
    internal readonly CarSpec[] Models;
    internal readonly double?[] Flying;
    private readonly V[] boundaries;
    internal double Length=>Points.Length*Step;
    internal Station DisplayStation(AnalysisLayer layer,int index)=>
        Points[index].Station;
    internal V Boundary(AnalysisLayer layer,int index)=>
        boundaries[index];
    internal PackExperiment Pack {get; private set;}

    internal TrackAnalysis(TrafficCourse course,CarSpec[] models)
    {
        Course=course;
        Models=models;
        var track=course.Track;
        int n=(int)Math.Ceiling(track.Length);
        var plan=RacingLine.Plan(track,models[0],LineMode.MinimumTime,2);
        Step=plan.Track.Length/n;
        Points=new AnalysisPoint[n];
        boundaries=new V[n];
        Flying=new double?[models.Length];
        var motion=new AnalysisMotion?[n];
        var peakBrake=new double[n];
        var nearest=Enumerable.Repeat(double.PositiveInfinity,n).ToArray();
        double minimum=double.PositiveInfinity,maximum=0,maxCurvature=0;
        for(int i=0;i<models.Length;i++){
            var trial=new TrackedTrial(i==0?plan:RacingLine.Plan(track,models[i],LineMode.MinimumTime,2));
            int limit=(int)(60*(60+track.Length*2));
            while(!trial.Blocked && !trial.Finished && trial.Steps<limit){
                if(i!=0 || trial.Splits.Count<3){trial.Step();continue;}
                var before=new BodyPose(trial.Position,trial.Forward);
                double speed=trial.Speed;
                double arc=Math.Clamp(trial.Distance-plan.Track.Length,0,plan.Track.Length);
                trial.Step();
                if(trial.Blocked)break;
                double travel=(trial.Position-before.P).Norm;
                double curvature=travel>1e-8
                    ? Math.Atan2(before.F.Cross(trial.Forward),before.F.Dot(trial.Forward))/travel : 0;
                int bin=Math.Min(n-1,(int)(arc/Step));
                double delta=Math.Abs(arc-(bin+.5)*Step);
                if(delta<nearest[bin]){
                    nearest[bin]=delta;
                    motion[bin]=new(before,speed,trial.Throttle,trial.Brake,curvature);
                }
                peakBrake[bin]=Math.Max(peakBrake[bin],trial.Brake);
                minimum=Math.Min(minimum,speed);
                maximum=Math.Max(maximum,speed);
                maxCurvature=Math.Max(maxCurvature,Math.Abs(curvature));
            }
            if(trial.Finished)Flying[i]=trial.Splits[5]-trial.Splits[2];
        }
        if(Flying[0].HasValue){
            MinimumSpeed=minimum;
            MaximumSpeed=maximum;
            DrivenRadius=Radius(maxCurvature);
        }

        var topology=track.OriginalTopology??track;
        int topologySteps=(int)Math.Ceiling(topology.Length/.25);
        TopologyRadius=Radius(Enumerable.Range(0,topologySteps)
            .Max(i=>Math.Abs(topology.Sample(i*topology.Length/topologySteps).Curvature)));
        for(int i=0;i<n;i++){
            boundaries[i]=plan.Track.Geometry(i*Step).P;
            var station=plan.Track.Sample((i+.5)*Step);
            double room=Reach(track,station,1)+Reach(track,station,-1);
            var reading=Flying[0].HasValue?motion[i]:null;
            Points[i]=new(station,room,reading,reading.HasValue?peakBrake[i]:0,
                reading is { } m && m.Speed>=.65*models[0].PredictedTopSpeed,room<track.BodyWidth+.38);
        }

        var parallel=Runs(i=>!Points[i].Narrow);
        LongestParallel=parallel.Length==0?0:parallel[0].Count*Step;
        double minWidth=Points.Min(p=>p.Station.Width);
        Regions=new[]{Runs(i=>Points[i].High),Runs(i=>Points[i].Station.Width<=minWidth+.5),
            Runs(i=>Points[i].Brake),Runs(i=>Points[i].Narrow),PassingRegions()};
    }

    private static double Radius(double curvature)=>curvature>1e-8?1/curvature:double.PositiveInfinity;

    // A common heading lets two rectangles share the cross-section if their
    // centres can be separated by one body width plus the lateral margin.
    private static double Reach(Circuit track,Station station,int side)
    {
        double width=(side>0?station.LeftWidth:station.RightWidth)-track.BodyWidth/2;
        double room=0;
        for(double offset=.1;offset<=width;offset+=.1){
            var centre=station.Position+station.Forward.Left*(side*offset);
            if(!track.Fits(centre,station.Forward))break;
            room=offset;
        }
        return room;
    }

    // Theoretical Sprint opportunities start at the measured flying-lap pose.
    // Only the optional pack experiment observes completed passes.
    private AnalysisSpan[] PassingRegions(){
        var model=Models[0];
        if(!Flying[0].HasValue)return Array.Empty<AnalysisSpan>();
        var reference=Course.Reference(model);
        if(reference.Final==null)return Array.Empty<AnalysisSpan>();
        var road=reference.Road??=new RacecraftRoad(Course,reference,model);
        var passing=new bool[Points.Length];
        for(int i=0;i<Points.Length;i++){
            if(Points[i].Narrow || Points[i].Motion is not { } motion)continue;
            double arc=(i+.5)*Step;
            double s=reference.Final.StationAt(arc);
            foreach(int side in new[]{-1,1}){
                var join=road.Join(s,motion.Pose,motion.Speed,side);
                if(road.Inspect(join,motion.Speed,model,true,out _)!=DecisionReason.Accepted)continue;
                // Include a reachable braking contest or enough open road for a power delta.
                double run=0;
                int window=Math.Min(Points.Length,(int)Math.Ceiling((join.Length+Math.Max(12,1.8*motion.Speed))/Step));
                for(int j=0;j<window;j++){
                    int k=(i+j)%Points.Length;
                    double at=reference.Final.StationAt((k+.5)*Step);
                    if(Points[k].Narrow || !road.Parallel(at,side))break;
                    run+=Step;
                    if(run>=Course.Track.BodyLength*2.5 && Points[k].Brake ||
                        run>=Math.Max(6*Course.Track.BodyLength,1.35*motion.Speed)){
                        passing[i]=true;break;
                    }
                }
                if(passing[i])break;
            }
        }
        return Runs(i=>passing[i]);
    }

    internal AnalysisSpan[] Runs(Func<int,bool> match)
    {
        int n=Points.Length,origin=0;
        while(origin<n && match(origin))origin++;
        if(origin==n)return new[]{new AnalysisSpan(0,n)};
        var spans=new List<AnalysisSpan>(); int length=0;
        for(int j=1;j<=n;j++){
            int i=(origin+j)%n;
            if(match(i))length++;
            else if(length>0){spans.Add(new((i+n-length)%n,length));length=0;}
        }
        return spans.OrderByDescending(s=>s.Count).ThenBy(s=>s.First).ToArray();
    }

    internal void StartPack(){
        if(Pack==null && Course.Slots.Count>=2)Pack=new PackExperiment(this);
    }
}

internal sealed class PackExperiment
{
    internal readonly PackRace Race;
    private readonly int[] delayed;
    internal readonly int[] Passes;
    internal bool Done=>Race.Finished || Race.Ticks>=36000;
    internal int Hotspot=>Array.IndexOf(delayed,delayed.Max());
    internal double DelaySeconds=>delayed.Max()*.1;
    internal double BinSize=>Race.Course.Track.Length/delayed.Length;
    internal PackExperiment(TrackAnalysis report){
        var course=report.Course;var models=report.Models;
        Race=new PackRace(course,models,Math.Min(6,course.Slots.Count),2,42);
        Passes=new int[report.Points.Length];
        var trajectory=course.Reference(models[0]).Final;
        Race.Diagnostics=new(){PassCompleted=(_,s,lapping)=>{
            if(lapping)return;
            double arc=(trajectory?.Arc(s)??s)%report.Length;
            if(arc<0)arc+=report.Length;
            Passes[Math.Min(Passes.Length-1,(int)(arc/report.Step))]++;
        }};
        delayed=new int[(int)Math.Ceiling(course.Track.Length/10)];
    }
    internal void Advance(){
        for(int i=0;i<24 && !Done;i++){
            Race.Step();
            if(Race.Ticks<=120 || Race.Ticks%6!=0)continue;
            foreach(var car in Race.Cars)
                if(!car.Inactive && car.S>=0 && car.Speed<2 &&
                    Race.Cars.Any(other=>other!=car && !other.Inactive &&
                        (other.Pose.P-car.Pose.P).Dot(car.Pose.F)>0 &&
                        (other.Pose.P-car.Pose.P).Norm<6))
                    delayed[Math.Min(delayed.Length-1,(int)((car.S%Race.Course.Track.Length)/BinSize))]++;
        }
    }
}

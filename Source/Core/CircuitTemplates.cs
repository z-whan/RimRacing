using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// Coordinates are cell centres. The first edge runs east and carries the grid.
public sealed record CircuitTemplate(string Id,bool Formula,int PreviewMetres,int RatedGrid,int Width,int Radius,int Cars,int GateX,int PitStart,int PitEnd,Cell[] Corners){
    public string VersionedId=>Id+"@2";
    // V3.2: the official Grand Prix layout with the standard safety gravel (SafetyGravel). "@2" rounds keep the
    // single legacy trap, so frozen calendars, background results and saves replay unchanged.
    public int MapSize {get;init;}=155;
    // Width is the grid straight width. Mixed layouts interpolate their controls
    // through the same DesignRibbon as an editable planner sketch.
    int[] PointWidths {get;init;}
    public string SafetyId=>Id+(PointWidths!=null?"@5":MapSize==175?"@4":"@3");
    internal CircuitTemplate PassingZones(params int[] wide){
        var widths=Enumerable.Repeat(7,Corners.Length).ToArray();
        foreach(int index in wide)widths[index]=9;
        if(widths[0]!=widths[1])throw new InvalidOperationException("Grid must have constant width: "+Id);
        return this with {Width=widths[0],PointWidths=widths};
    }
    // Preview figures baked from the same certified controls; CircuitLibraryRuns checks them.
    public string PitStyle=>(PitEnd-PitStart) switch {0=>"None",<46=>"Compact",<60=>"Standard",_=>"Long"};
    public IEnumerable<Cell> ViewingStrip(){
        for(int x=GateX-7;x<=GateX+2;x++)
            for(int depth=3;depth<=4;depth++)yield return new Cell(x,Finish.Z+Width/2+depth);
    }
    public TrackDesign Design(Func<Cell,Cell> transform=null)=>new(Id,1,true,Corners.Select((c,i)=>{
        var p=(transform?.Invoke(c)??c).Center;
        return new DesignPoint(p.X,p.Z,PointWidths?[i]??Width,Radius,CornerShape.Circular);
    }).ToArray());
    // The same layout expressed in planner terms: fixed circular corners, timing on
    // the first (east-bound) edge and a right-hand modular pit between the template arrows.
    public TrackDesign PlannerDesign(){
        var design=Design() with {Id=Id};
        var p=design.Points;
        var u=p[1].Position-p[0].Position;var v=p[2].Position-p[1].Position;
        double turn=Math.Atan2(u.Cross(v),u.Dot(v));
        double trim=DesignSolver.TrimOf(CornerShape.Circular,turn,Radius);
        int k=Corners[1].X-Finish.X;
        return design with {Timing=new(0,k-trim),
            Pit=PitEnd>PitStart?new PitSpec(-1,0){EntryBeforeFinish=Finish.X-PitStart,ExitAfterFinish=PitEnd-Finish.X}:new PitSpec(0,0){Enabled=false}};
    }
    public Cell Finish=>new(GateX+2,Corners[0].Z);
    public Cell[] Markers=>new[]{Finish,new(PitStart,Finish.Z),new((PitStart+PitEnd)/2,Finish.Z-7),new(PitEnd,Finish.Z)};
    internal HashSet<Cell> Apron(HashSet<Cell> road){
        var pit=new HashSet<Cell>();
        if(PitEnd>PitStart)for(int x=PitStart-2;x<=PitEnd+2;x++)
            for(int z=Finish.Z-11;z<=Finish.Z;z++)if(!road.Contains(new(x,z)))pit.Add(new(x,z));
        return pit;
    }
    internal HashSet<Cell> Gravel(HashSet<Cell> road){
        var c=Corners[1];var sand=new HashSet<Cell>();
        for(int x=c.X;x<=c.X+Width/2+4;x++)for(int z=c.Z-3;z<=c.Z+Radius;z++)
            if(!road.Contains(new(x,z)))sand.Add(new(x,z));
        return sand;
    }
    public (Cell[] Guides,BayModule[] Bays) Facilities(ISet<Cell> main){
        int z=Finish.Z-7;
        int first=PitStart+10,last=PitEnd-10;
        var guides=new[]{new Cell(first,z),new Cell(last,z)};
        int count=Math.Max(1,(last-first-6)/5+1);
        int x=(first+last-5*(count-1))/2;
        bool RoomBehind(BayModule bay){
            for(int across=-2;across<=2;across++)for(int back=1;back<=5;back++)
                if(main.Contains(bay.Parking.Shift(across,-back)))return false;
            return true;
        }
        return (guides,Enumerable.Range(0,count).Select(i=>new BayModule(new(x+5*i,z-2),new(1,0))).Where(RoomBehind).ToArray());
    }
    // Safety gravel for the "@3" layout: never on the pit apron, service modules, viewing strip or the map rim.
    public HashSet<Cell> SafetyTraps(Circuit track,HashSet<Cell> road,HashSet<Cell> pit){
        var blocked=new HashSet<Cell>(pit);blocked.UnionWith(ViewingStrip());
        if(PitEnd>PitStart)foreach(var bay in Facilities(road).Bays)blocked.UnionWith(bay.Cells());
        return SafetyGravel.Recommend(track,road,c=>blocked.Contains(c) || Math.Max(Math.Abs(c.X),Math.Abs(c.Z))>MapSize/2-4);
    }
    public TrafficCourse Build(out HashSet<Cell> road,out HashSet<Cell> pit,out Cell[] marks,bool modular=true,bool safety=false){
        if(!modular && Id=="training-oval" && PitEnd!=0)
            return (this with {PitStart=0,PitEnd=0}).Build(out road,out pit,out marks,false);
        var ribbon=new DesignRibbon(Design());road=ribbon.Cells;pit=Apron(road);marks=Markers;
        V east=new(1,0);
        var track=TrackBuilder.Build(road,Finish,east,1,3,ribbon.Controls);
        StartingStraight.Validate(track,Finish.Shift(-2,0),Finish,east,road.Contains);
        track.GridOrigin=-2;
        var course=new TrafficCourse(track);
        if(pit.Count>0){
            BodyPose Pose(Cell c)=>new(c.Center,east);
            var facilities=Facilities(road);
            course.Pit=modular?PitLane.BuildModular(track,road,pit,Pose(marks[1]),Pose(marks[3]),facilities.Guides.Select(Pose),facilities.Bays):new PitLane(track,road.Concat(pit),Pose(marks[1]),Pose(marks[2]),Pose(marks[3]));
        }
        course.Gravel=Runoff.Create(track,safety?SafetyTraps(track,road,pit):Gravel(road));
        return course;
    }
}
public static partial class CircuitTemplates{
    public static readonly CircuitTemplate[] Library={
        new("training-oval",false, 122, 14, 5, 8, 4, 1, -15, 14,
            [new(-23, -11), new(23, -11), new(23, 11), new(-23, 11)]),
        new("club-sprint",false, 157, 18, 5, 6, 6, 4, -17, 17,
            [new(-31, -16), new(31, -16), new(28, 2), new(6, 17), new(-24, 13)]),
        new("club-esses",false, 209, 20, 5, 6, 8, 7, -20, 17,
            [new(-36, -20), new(36, -20), new(35, 17), new(15, 19), new(3, 3), new(-15, 15), new(-34, 11)]),
        new("club-technical",false, 252, 20, 5, 6, 10, 6, -20, 20,
            [new(-38, -22), new(38, -22), new(38, 22), new(17, 22), new(12, 2), new(-9, 2), new(-11, 22), new(-36, 20)]),
        new("horizon",true, 366, 20, 7, 5, 20, 29, -40, 19,
            [new(-64, 35), new(63, 35), new(59, -39), new(9, -22), new(28, -10), new(9, 0), new(-51, 8), new(-64, 17)]),
        new("apex-gp",true, 455, 20, 7, 6, 20, 29, -26, 37,
            [new(-64, 31), new(64, 31), new(52, 12), new(55, -8), new(26, -33), new(1, -29), new(-9, -12), new(-28, -10), new(-43, -21), new(-50, -4), new(-22, 1), new(1, -7), new(22, 1), new(23, 12), new(-49, 13)])
    };
    public static readonly CircuitTemplate[] LegacyCalendar={
        new("copper-valley",true, 423, 20, 7, 6, 20, 29, -34, 16,
            [new(-65, 29), new(63, 29), new(67, -9), new(51, -29), new(19, -29), new(25, -13), new(46, -6), new(21, 9), new(-4, -22), new(-38, 4), new(-28, -30), new(-59, -14)]),
        new("north-reach",true, 349, 20, 9, 5, 20, 29, -48, 22,
            [new(-66, 26), new(62, 26), new(61, 11), new(67, -14), new(59, -46), new(44, -42), new(14, -9), new(-52, 6), new(-64, 11)]),
        new("prism-bay",true, 449, 20, 7, 5, 20, 29, -20, 27,
            [new(-64, 36), new(64, 36), new(60, 3), new(27, -36), new(-12, -32), new(-34, -15), new(-4, 0), new(11, -10), new(27, 3), new(4, 19), new(-21, 19), new(-35, 5), new(-57, 16)]),
        new("high-mesa",true, 455, 20, 7, 5, 20, 29, -43, 35,
            [new(-64, 30), new(64, 30), new(60, 13), new(32, 8), new(14, 11), new(-14, 1), new(-27, -9), new(-22, -23), new(-5, -26), new(10, -16), new(29, -29), new(32, -41), new(12, -48), new(-14, -38), new(-36, -30), new(-56, -11), new(-65, 9)]),
        new("frost-harbour",true, 304, 20, 7, 5, 20, 29, -12, 28,
            [new(-64, 18), new(63, 18), new(58, 3), new(64, -10), new(33, -22), new(10, -16), new(-17, -23), new(-56, -6), new(-66, 0)]),
        new("cinder-hills",true, 453, 20, 9, 5, 20, 29, -39, 20,
            [new(-64, 32), new(64, 32), new(51, -37), new(25, -26), new(12, -6), new(32, -6), new(39, 9), new(-28, 13), new(-22, -4), new(-9, -17), new(-24, -31), new(-56, 3)]),
        new("tern-coast",true, 354, 20, 7, 5, 20, 29, -44, 32,
            [new(-64, -32), new(64, -32), new(64, 1), new(18, 1), new(14, -13), new(-22, -13), new(-28, 16), new(-52, 17), new(-64, -5), new(-69, -15)]),
        new("orchard-park",true, 464, 20, 7, 5, 20, 29, -25, 34,
            [new(-64, -35), new(63, -35), new(58, -20), new(62, -5), new(43, 7), new(-16, 39), new(-23, 23), new(12, -9), new(0, -17), new(-26, -12), new(-13, 2), new(-38, 12), new(-52, 33), new(-65, 16), new(-60, -8)])
    };
    // Unversioned and @2 references also predate the mixed widths. Never
    // reinterpret a saved identifier as the latest geometry of the same name.
    public static CircuitTemplate Find(string id)=>CalendarV4.Concat(Official).Concat(LegacyCalendar).Concat(Library)
        .FirstOrDefault(t=>t.Id==id || t.VersionedId==id || t.SafetyId==id);
    // The layout version new official seasons are planned on.
    public static string CurrentGrandPrix(CircuitTemplate t)=>t.SafetyId;
}
public static class FormulaStandard{
    public const SimulationVersion Current=SimulationVersion.GrandPrix;
    public static int Distance(SimulationVersion version)=>version>=SimulationVersion.GrandPrix?8600:version>=SimulationVersion.Endurance?8000:4000;
    public static int Laps(double length,SimulationVersion version=Current)=>
        (int)Math.Ceiling(Distance(version)/length);
    // Itemised form of GradeOne for planner previews and validation reports.
    // GradeOne itself stays the authority; tests require both to agree.
    public static List<PlanCheck> GradeOneReport(TrafficCourse course){
        var list=new List<PlanCheck>();
        if(course==null)return list;
        var track=course.Track;
        bool pit=course.Pit!=null && !(course.Pit.Modular && course.Pit.Bays.Count==0);
        list.Add(new("Pit",pit?PlanStatus.Pass:PlanStatus.Fail,course.Pit?.Bays.Count??0,1));
        list.Add(new("Slots",course.Slots.Count==20?PlanStatus.Pass:PlanStatus.Fail,course.Slots.Count,20));
        list.Add(new("Length",track.Length is <280 or >550?PlanStatus.Fail:PlanStatus.Pass,track.Length,track.Length<280?280:550));
        if(course.Pit!=null){
            double w=Math.Min(track.Sample(course.Pit.Entry).Width,track.Sample(course.Pit.Exit).Width);
            list.Add(new("PitWidth",w<5?PlanStatus.Fail:PlanStatus.Pass,w,5));
        }else list.Add(new("PitWidth",PlanStatus.Fail,0,5));
        int sampled=(int)Math.Ceiling(track.Length);
        int wide=Enumerable.Range(0,sampled).Count(s=>track.Sample(s).Width>=5);
        list.Add(new("Width95",wide<.95*sampled?PlanStatus.Fail:PlanStatus.Pass,sampled==0?0:(double)wide/sampled,.95));
        var start=track.Sample(course.GridOrigin);
        bool WideStraight(int offset){
            var p=track.Sample(course.GridOrigin+offset);
            return p.Forward.Dot(start.Forward)>.999 && Math.Abs((p.Position-start.Position).Dot(start.Forward.Left))<.35 &&
                StartingStraight.Measure(p.Position.Cell,(int)Math.Round(start.Forward.X),(int)Math.Round(start.Forward.Z),track.Surface.Contains).Width>=7;
        }
        int rear=0,front=0;
        while(rear<150 && WideStraight(-rear))rear++;
        while(front<150 && WideStraight(front))front++;
        list.Add(new("Straight",rear+front-2>=100?PlanStatus.Pass:PlanStatus.Fail,Math.Max(0,rear+front-2),100));
        list.Add(new("Front",front-1>=20?PlanStatus.Pass:PlanStatus.Fail,Math.Max(0,front-1),20));
        double need=course.Slots.Count==0?0:course.GridOrigin-course.Slots[^1].S+track.BodyLength*.5;
        list.Add(new("Rear",course.Slots.Count>0 && rear-1>=need?PlanStatus.Pass:PlanStatus.Fail,Math.Max(0,rear-1),need));
        return list;
    }
    public static bool GradeOne(TrafficCourse course){
        if(course?.Pit==null || course.Pit.Modular && course.Pit.Bays.Count==0 || course.Slots.Count!=20 || course.Track.Length is <280 or >550)return false;
        var track=course.Track;var start=track.Sample(course.GridOrigin);
        bool WideStraight(int offset){
            var p=track.Sample(course.GridOrigin+offset);
            return p.Forward.Dot(start.Forward)>.999 && Math.Abs((p.Position-start.Position).Dot(start.Forward.Left))<.35 &&
                StartingStraight.Measure(p.Position.Cell,(int)Math.Round(start.Forward.X),(int)Math.Round(start.Forward.Z),track.Surface.Contains).Width>=7;
        }
        // Check the certified racing surface, including both pit transition stations.
        if(track.Sample(course.Pit.Entry).Width<5 || track.Sample(course.Pit.Exit).Width<5)return false;
        int sampled=(int)Math.Ceiling(track.Length);
        if(Enumerable.Range(0,sampled).Count(s=>track.Sample(s).Width>=5)<.95*sampled)return false;
        int rear=0,front=0;
        while(rear<150 && WideStraight(-rear))rear++;
        while(front<150 && WideStraight(front))front++;
        return rear+front-2>=100 && front-1>=20 && rear-1>=course.GridOrigin-course.Slots[^1].S+track.BodyLength*.5;
    }
}

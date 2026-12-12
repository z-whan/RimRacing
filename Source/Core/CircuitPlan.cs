using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public enum PlanStatus { Pass, Warn, Fail, Info }
public sealed record PlanCheck(string Code,PlanStatus Status,double Measured=0,double Limit=0,Cell? At=null){
    public string Detail {get;init;}
}
// Def names are the RimRacing buildings the integration may order. Rotation
// is a Rot4 index (0 N, 1 E, 2 S, 3 W). A service bay is anchored by its parking cell.
public sealed record PlannedFacility(string Def,Cell Cell,int Rotation);
// A straight in travel order. Start/End bound the part between the fillets.
public sealed record StraightOption(int Segment,bool Axis,double Length,V Start,V End,V Forward,int Width);

public sealed class CircuitPlan {
    public SolvedDesign Solved {get;init;}
    public TrackDesign Design=>Solved.Design;
    public TimingSpec Timing {get;init;}
    public bool TimingRecommended {get;init;}
    public Cell Finish {get;init;}
    public Cell Gate {get;init;}
    public V Forward {get;init;}
    public int GateRotation {get;init;}
    public HashSet<Cell> Road {get;init;}=new();
    public HashSet<Cell> Pit {get;init;}=new();
    public HashSet<Cell> Gravel {get;init;}=new();
    public HashSet<Cell> Viewing {get;init;}=new();
    public List<PlannedFacility> Facilities {get;init;}=new();
    public TrafficCourse Course {get;init;}
    public List<PlanCheck> Checks {get;init;}=new();
    public List<PlanCheck> Grade {get;init;}=new();
    public bool GradeOne {get;init;}
    public int PitSide {get;init;}
    public int Bays {get;init;}
    public int RecommendedBays {get;init;}
    public int TheoreticalBays {get;init;}
    public int MaxBays {get;init;}
    // Resolved lane arrows, metres along the timing straight relative to the finish line.
    public double? PitEntry {get;init;}
    public double? PitExit {get;init;}
    public StraightOption[] Straights {get;init;}=Array.Empty<StraightOption>();
    public bool Buildable=>!Checks.Any(c=>c.Status==PlanStatus.Fail);
    public int Slots=>Course?.Slots.Count??0;
    public IEnumerable<Cell> Footprint=>Road.Concat(Pit).Concat(Gravel);
}

// Turns a solved design into the full construction: timing gantry, finish line,
// modular pit lane and optional gravel and viewing strip. Every check reuses the
// certification code that the start gate runs on the finished asphalt.
public static class CircuitPlanner {
    public const int PitLateral=7,BayLateral=9,ApronDepth=11,PitRamp=10,BayPitch=5,MaxPitBays=12;
    static int RotationOf(V f)=>f.Z>.5?0:f.X>.5?1:f.Z<-.5?2:3;
    static V Axis(int rot)=>rot switch {0=>new(0,1),1=>new(1,0),2=>new(0,-1),_=>new(-1,0)};

    public static StraightOption[] Straights(SolvedDesign solved){
        var d=solved.Design;var p=d.Points;int n=p.Length;
        if(!d.Closed || solved.Corners.Count!=n)return Array.Empty<StraightOption>();
        var trim=new double[n];
        foreach(var c in solved.Corners)trim[c.Point]=Math.Abs(c.Turn)<1e-8?0:c.Trim;
        var list=new List<StraightOption>();
        for(int e=0;e<n;e++){
            int a=e,b=(e+1)%n;
            var u=(p[b].Position-p[a].Position).Unit;
            V start=p[a].Position+u*trim[a],end=p[b].Position-u*trim[b];
            if(d.Reverse){(start,end)=(end,start);u=u*(-1);}
            bool axis=Math.Abs(u.X)<1e-9 || Math.Abs(u.Z)<1e-9;
            list.Add(new(e,axis,Math.Max(0,(end-start).Dot(u)),start,end,u,p[a].Width==p[b].Width?p[a].Width:Math.Min(p[a].Width,p[b].Width)));
        }
        return list.ToArray();
    }
    // Rotate a segment's far end onto the nearest axis about its near end, keeping length.
    public static TrackDesign Straighten(TrackDesign design,int segment){
        var pts=design.Points.ToArray();int n=pts.Length;
        int a=segment,b=(segment+1)%n;
        var delta=pts[b].Position-pts[a].Position;double len=delta.Norm;
        V dir=Math.Abs(delta.X)>=Math.Abs(delta.Z)?new(Math.Sign(delta.X),0):new(0,Math.Sign(delta.Z));
        var target=pts[a].Position+dir*Math.Round(len);
        pts[b]=pts[b] with {X=target.X,Z=target.Z};
        return design with {Points=pts};
    }
    static (Cell finish,Cell gate)? Place(StraightOption s,double finishFromEnd,SolvedDesign solved){
        if(!s.Axis)return null;
        var p=solved.Design.Points;int n=p.Length;
        // The centreline of an axis edge passes through cell centres.
        V vertex=solved.Design.Reverse?p[s.Segment].Position:p[(s.Segment+1)%n].Position;
        double endTrim=(vertex-s.End).Norm;
        int k=(int)Math.Round(endTrim+Math.Max(0,finishFromEnd));
        var finish=(vertex-s.Forward*k).Cell;
        return (finish,(finish.Center-s.Forward*2).Cell);
    }
    static TrafficCourse Timed(SolvedDesign solved,Cell finish,Cell gate,V f){
        var road=solved.Ribbon.Cells;
        var track=TrackBuilder.Build(road,finish,f,1,3,solved.Ribbon.Controls);
        StartingStraight.Validate(track,gate,finish,f,road.Contains);
        track.GridOrigin=(gate.Center-finish.Center).Dot(f);
        return new TrafficCourse(track);
    }
    // Ranks every axis-aligned straight by Grade 1 timing checks, grid slots and length.
    public static TimingSpec Recommend(SolvedDesign solved,StraightOption[] straights=null){
        straights??=Straights(solved);
        TimingSpec best=null;double score=double.NegativeInfinity;
        foreach(var s in straights.Where(s=>s.Axis && s.Length>=8)){
            var offsets=new[]{22,Math.Clamp(Math.Round(.22*s.Length),4,24),4}.Distinct();
            foreach(double d in offsets){
                if(Place(s,d,solved) is not var (finish,gate))continue;
                TrafficCourse course;
                try{course=Timed(solved,finish,gate,s.Forward);}catch(TrackError){continue;}
                int passes=FormulaStandard.GradeOneReport(course).Count(c=>c.Status==PlanStatus.Pass && c.Code is "Straight" or "Front" or "Rear" or "Slots");
                double value=passes*1000+course.Slots.Count*10+s.Length*.01-d*.001;
                if(value>score){score=value;best=new(s.Segment,d);}
            }
        }
        return best;
    }

    public static CircuitPlan Plan(SolvedDesign solved,Func<Cell,bool> pitClear=null,TimingSpec resolvedTiming=null){
        var checks=new List<PlanCheck>();
        if(!solved.Valid){
            var issue=solved.Issues.FirstOrDefault(i=>i.Severity==IssueSeverity.Error);
            checks.Add(new("Route",PlanStatus.Fail,At:issue?.At.Cell){Detail=issue?.Code??"Invalid"});
            return new(){Solved=solved,Checks=checks};
        }
        checks.Add(new("Route",PlanStatus.Pass,solved.Length));
        var design=solved.Design;var road=solved.Ribbon.Cells;
        var straights=Straights(solved);
        bool recommended=design.Timing==null;
        var timing=design.Timing??resolvedTiming??Recommend(solved,straights);
        if(timing==null || timing.Segment<0 || timing.Segment>=straights.Length){
            checks.Add(new("Timing",PlanStatus.Fail){Detail=straights.Any(s=>s.Axis)?"NoStraight":"NoAxis"});
            return new(){Solved=solved,Checks=checks,Road=road,Straights=straights};
        }
        var straight=straights[timing.Segment];
        if(!straight.Axis){
            checks.Add(new("Timing",PlanStatus.Fail,At:straight.Start.Cell){Detail="NoAxis"});
            return new(){Solved=solved,Checks=checks,Road=road,Straights=straights,Timing=timing};
        }
        var (finish,gate)=Place(straight,timing.FinishFromEnd,solved).Value;
        TrafficCourse course;
        try{course=Timed(solved,finish,gate,straight.Forward);}
        catch(TrackError e){
            checks.Add(new("Timing",PlanStatus.Fail,At:e.At){Detail=e.Fault.ToString()});
            return new(){Solved=solved,Checks=checks,Road=road,Straights=straights,Timing=timing,Finish=finish,Gate=gate,Forward=straight.Forward};
        }
        checks.Add(new("Timing",PlanStatus.Pass,straight.Length,At:finish));
        int slots=course.Slots.Count;
        checks.Add(new("Slots",slots>=20?PlanStatus.Pass:slots>=2?PlanStatus.Warn:PlanStatus.Fail,slots,20));
        var facilities=new List<PlannedFacility>{new("RR_StartGate",gate,RotationOf(straight.Forward)),new("RR_FinishStripe",finish,RotationOf(straight.Forward))};
        var pit=new HashSet<Cell>();int side=0,bays=0,theoretical=0,maxBays=0,recommendedBays=0;double? pitEntry=null,pitExit=null;
        var spec=design.Pit??new PitSpec(0,0);
        if(spec.Enabled){
            theoretical=MaxBaysOn(straight,finish);
            int preferred=Math.Clamp((int)Math.Ceiling(slots/2.5),2,8);
            int outside=SignedArea(design)>0?-1:1;
            var sides=spec.Side!=0?new[]{spec.Side}:new[]{outside,-outside};
            bool pinned=spec.EntryBeforeFinish.HasValue || spec.ExitAfterFinish.HasValue;
            bool fixedEnds=spec.EntryBeforeFinish.HasValue && spec.ExitAfterFinish.HasValue;
            PitLayoutError fault=null;
            BuiltLane selected=null;
            // At most 12 sizes, 2 sides and 5 longitudinal positions. The timing
            // course is shared; only candidates surviving contact checks reach certification.
            int largest=pinned?MaxPitBays:theoretical;
            for(int count=largest;count>=1;count--){
                foreach(int sigma in sides){
                    foreach(int shift in pinned?new[]{0}:new[]{0,-1,1,-2,2}){
                        try{
                            var lane=Lane(course,road,solved.Ribbon.Edges,(design.Points[timing.Segment].Position,design.Points[(timing.Segment+1)%design.Points.Length].Position),straight,finish,sigma,count,spec,shift);
                            int actual=lane.Lane.Bays.Count;
                            if(!fixedEnds && actual!=count)continue;
                            if(pitClear!=null && (lane.Pit.Any(c=>!pitClear(c)) || lane.Marks.Any(m=>!pitClear(m.Cell)) || lane.Lane.Bays.Any(b=>b.Module.Cells().Any(c=>!pitClear(c))))){
                                fault=new PitLayoutError("Map","Site obstructed",finish);continue;
                            }
                            maxBays=Math.Max(maxBays,actual);
                            if(spec.Boxes>0?actual!=spec.Boxes:actual>preferred && !fixedEnds)break;
                            selected=lane;side=sigma;break;
                        }catch(PitLayoutError e){fault??=e;}
                    }
                    if(selected!=null || maxBays==count && count>Math.Max(preferred,spec.Boxes))break;
                }
                if(selected!=null || fixedEnds || spec.Boxes>0 && count<spec.Boxes && maxBays>0)break;
            }
            recommendedBays=Math.Min(preferred,maxBays);
            if(selected==null)checks.Add(new("Pit",PlanStatus.Fail,At:fault?.Location??finish){Detail=fault?.Code??(maxBays>0?"Bay":"Room")});
            else{
                pit=selected.Pit;course.Pit=selected.Lane;facilities.AddRange(selected.Marks);
                bays=selected.Lane.Bays.Count;pitEntry=-selected.Entry;pitExit=selected.Exit;
                checks.Add(new("Pit",PlanStatus.Pass,bays,recommendedBays));
            }
        }else checks.Add(new("Pit",PlanStatus.Warn){Detail="Disabled"});
        var viewing=new HashSet<Cell>();
        if(!design.NoViewing){
            int view=side!=0?-side:SignedArea(design)>0?-1:1;
            var across=straight.Forward.Left*view;
            int half=straight.Width/2;
            for(int u=-9;u<=0;u++)for(int depth=3;depth<=4;depth++){
                var c=(finish.Center+straight.Forward*u+across*(half+depth)).Cell;
                if(!road.Contains(c) && !pit.Contains(c))viewing.Add(c);
            }
        }
        var gravel=new HashSet<Cell>();
        if(design.Gravel){
            var track=course.Track;
            gravel.UnionWith(SafetyGravel.Recommend(track,road,c=>pit.Contains(c) || viewing.Contains(c)));
            if(gravel.Count>0)course.Gravel=Runoff.Create(track,gravel);
        }
        var grade=FormulaStandard.GradeOneReport(course);
        bool gradeOne=FormulaStandard.GradeOne(course);
        checks.Add(new("Grade",gradeOne?PlanStatus.Pass:PlanStatus.Info));
        return new(){Solved=solved,Timing=timing,TimingRecommended=recommended,Finish=finish,Gate=gate,Forward=straight.Forward,
            GateRotation=RotationOf(straight.Forward),Road=road,Pit=pit,Gravel=gravel,Viewing=viewing,Facilities=facilities,
            Course=course,Checks=checks,Grade=grade,GradeOne=gradeOne,PitSide=side,Bays=bays,RecommendedBays=recommendedBays,
            TheoreticalBays=theoretical,MaxBays=maxBays,Straights=straights,PitEntry=pitEntry,PitExit=pitExit};
    }
    static int SignedArea(TrackDesign d){
        double a=0;var p=d.Points;
        for(int i=0;i<p.Length;i++){var q=p[i].Position;var r=p[(i+1)%p.Length].Position;a+=q.X*r.Z-r.X*q.Z;}
        if(d.Reverse)a=-a;
        return Math.Sign(a);
    }
    static (double start,double end) Extent(StraightOption s,Cell finish){
        var f=s.Forward;
        return ((s.Start-finish.Center).Dot(f),(s.End-finish.Center).Dot(f));
    }
    // Lane length for n bays follows the template rule: two 10 m ramps, a 6 m
    // margin and one 5 m pitch per extra bay; the apron reaches 2 m past each arrow.
    public static int LaneLength(int bays)=>2*PitRamp+6+BayPitch*(Math.Max(1,bays)-1);
    public static int MaxBaysOn(StraightOption s,Cell finish){
        var (start,end)=Extent(s,finish);
        double room=Math.Floor(end-2)-Math.Ceiling(start+2);
        return Math.Clamp((int)Math.Floor((room-(2*PitRamp+6))/BayPitch)+1,0,MaxPitBays);
    }
    sealed record BuiltLane(HashSet<Cell> Pit,PitLane Lane,List<PlannedFacility> Marks,int Entry,int Exit);
    static BuiltLane Lane(TrafficCourse course,HashSet<Cell> road,HashSet<Cell>[] edges,(V a,V b) ends,StraightOption s,Cell finish,int sigma,int bays,PitSpec spec,int shift){
        var f=s.Forward;var across=f.Left*sigma;
        var (start,end)=Extent(s,finish);
        int lo=(int)Math.Ceiling(start+2),hi=(int)Math.Floor(end-2);
        bays=Math.Clamp(bays,1,MaxPitBays);
        int ue,ux;
        if(spec.EntryBeforeFinish.HasValue || spec.ExitAfterFinish.HasValue){
            int length=LaneLength(bays);
            ue=spec.EntryBeforeFinish.HasValue?-(int)Math.Round(spec.EntryBeforeFinish.Value):(int)Math.Round(spec.ExitAfterFinish.Value)-length;
            ux=spec.ExitAfterFinish.HasValue?(int)Math.Round(spec.ExitAfterFinish.Value):ue+length;
            // Pinned arrows are judged by the pit certification itself, as for templates.
            if(ue<start-6 || ux>end+6)throw new PitLayoutError("Room","Pit lane leaves the timing straight",(finish.Center+f*(ue<start?ue:ux)).Cell);
        }else{
            int length=LaneLength(bays);
            if(hi-lo<length)throw new PitLayoutError("Room","Timing straight too short",finish);
            int preferred=Math.Clamp(-(int)Math.Round(.7*length),lo,hi-length);
            ue=shift<0?preferred+(preferred-lo)*shift/2:preferred+(hi-length-preferred)*shift/2;
            ue=Math.Clamp(ue,lo,hi-length);ux=ue+length;
            // Keep the arrows off the gantry and finish cells.
            if(ue is 0 or -2 or -1){ue-=3;ux-=3;}
            if(ux is 0 or -2 or -1){ue+=3;ux+=3;}
            if(ue<lo || ux>hi){ue=Math.Clamp(ue,lo,hi-length);ux=ue+length;}
        }
        if(ue is 0 or -2 || ux is 0 or -2)throw new PitLayoutError("Spacing","Arrow overlaps timing facility",finish);
        if(ux-ue<2*PitRamp+6)throw new PitLayoutError("Spacing","Pit lane too short",finish);
        Cell At(int u,int r)=>(finish.Center+f*u+across*r).Cell;
        var pit=new HashSet<Cell>();
        for(int u=ue-2;u<=ux+2;u++)for(int r=0;r<=ApronDepth;r++){
            var c=At(u,r);
            if(!road.Contains(c))pit.Add(c);
        }
        // Reject an apron that would touch another stretch of the circuit. The
        // timing edge and the fillets at either end of it may adjoin the apron.
        bool Own(Cell c){
            int n=edges.Length,e=s.Segment;
            if(edges[e].Contains(c))return true;
            if(edges[(e+n-1)%n].Contains(c) && (c.Center-ends.a).Norm<=14)return true;
            return edges[(e+1)%n].Contains(c) && (c.Center-ends.b).Norm<=14;
        }
        foreach(var c in pit)
            for(int dx=-1;dx<=1;dx++)for(int dz=-1;dz<=1;dz++){
                var near=c.Shift(dx,dz);
                if(road.Contains(near) && !Own(near))throw new PitLayoutError("Contact","Pit apron touches another part of the circuit",c);
            }
        int first=ue+PitRamp,last=ux-PitRamp;
        int count=Math.Max(1,(last-first-6)/BayPitch+1);
        int x0=first+(last-first-BayPitch*(count-1))/2;
        var facing=sigma<0?f:f*(-1);
        var modules=new List<BayModule>();
        for(int i=0;i<count;i++){
            var parking=At(x0+BayPitch*i,BayLateral);
            bool clear=true;
            for(int along=-2;along<=2 && clear;along++)for(int back=1;back<=5;back++)
                if(road.Contains((parking.Center+f*along+across*back).Cell)){clear=false;break;}
            if(clear)modules.Add(new BayModule(parking,facing));
        }
        if(modules.Count==0)throw new PitLayoutError("Bay","No room behind the service bays",At(first,BayLateral));
        var entry=new BodyPose(At(ue,0).Center,f);var exit=new BodyPose(At(ux,0).Center,f);
        var guides=new[]{new BodyPose(At(first,PitLateral).Center,f),new BodyPose(At(last,PitLateral).Center,f)};
        var lane=PitLane.BuildModular(course.Track,road,pit,entry,exit,guides,modules,inspect:true);
        if(lane.BayFaults.Count>0)throw lane.BayFaults[0];
        int rot=RotationOf(f);
        var marks=new List<PlannedFacility>{new("RR_PitEntry",entry.P.Cell,rot),new("RR_PitExit",exit.P.Cell,rot)};
        marks.AddRange(guides.Select(g=>new PlannedFacility("RR_PitGuide",g.P.Cell,rot)));
        marks.AddRange(lane.Bays.Select(b=>new PlannedFacility("RR_ServiceBay",b.Module.Parking,RotationOf(facing))));
        return new(pit,lane,marks,ue,ux);
    }
}

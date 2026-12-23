using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;
public sealed partial class StartGate : TimingBuilding
{
    int viewingAreaId=-1;
    bool viewingChosen;
    internal int ViewingId=>viewingAreaId;
    internal string DesignId=>designSlot?.Layout?.Id;
    IntVec3 legacyHostStand=IntVec3.Invalid;
    internal Area_Allowed SpectatorArea {
        get{
            if(legacyHostStand.IsValid && viewingAreaId<0 && Spawned && Map.areaManager.TryMakeNewAllowed(out var migrated)){
                migrated.SetLabel("RR_LegacyView".Translate());
                foreach(var c in CellRect.CenteredOn(legacyHostStand,1).Cells)
                    if(c.InBounds(Map))migrated[c]=true;
                viewingAreaId=migrated.ID;viewingChosen=true;legacyHostStand=IntVec3.Invalid;
            }
            return ViewingArea.Resolve(Map,viewingAreaId);
        }
        set{
            if(ViewingArea.AssignmentProblem(this,value) is string problem){Messages.Message(problem.Translate(),MessageTypeDefOf.RejectInput,false);return;}
            viewingChosen=true;viewingAreaId=value?.ID??-1;legacyHostStand=IntVec3.Invalid;
        }
    }
    private bool registered, show = true, dirty = true;
    private HashSet<Cell> pavement;
    private string pitStatus;
    internal Cell? PitFaultCell {get;private set;}
    internal Func<Cell?> SuggestBox {get;private set;}
    private TerrainDef pitAsphalt;
    private bool safetyDirty;
    internal int SafetyRevision {get;private set;}
    internal Cell? AmbiguousGravel {get;private set;}
    readonly HashSet<Cell> safetyWatch=new();
    void ObserveSafetyBoundary(){
        safetyWatch.Clear();
        // Survey and runoff probes extend at most four cells past the measured road edge.
        foreach(var c in roadCells){
            if(GenAdj.CardinalDirections.All(d=>roadCells.Contains(c.Shift(d.x,d.z))))continue;
            for(int x=-Runoff.MaxDepth-1;x<=Runoff.MaxDepth+1;x++)
                for(int z=-Runoff.MaxDepth-1;z<=Runoff.MaxDepth+1;z++)
                    safetyWatch.Add(c.Shift(x,z));
        }
    }
    void RefreshSafety(){
        safetyDirty=false;
        var gravel=DefDatabase<TerrainDef>.GetNamed("RR_Gravel");
        safetyCells=safetyWatch.Where(c=>Terrain(c,gravel)).ToHashSet();
        var usable=safetyCells.Where(c=>GravelConstruction.Pos(c).GetEdifice(Map)?.def.passability!=Traversability.Impassable);
        var sand=Runoff.Create(Track,usable);
        AmbiguousGravel=null;
        if(sand!=null){
            var owned=new List<Cell>();
            foreach(var c in sand.Cells){
                int own=int.MaxValue,other=int.MaxValue;
                foreach(var d in GenRadial.RadialCellsAround(IntVec3.Zero,Runoff.MaxDepth+1.5f,true)){
                    int distance=d.x*d.x+d.z*d.z;
                    var next=c.Shift(d.x,d.z);
                    if(roadCells.Contains(next))own=Math.Min(own,distance);
                    else if(Terrain(next,asphalt))other=Math.Min(other,distance);
                    if(distance>Math.Min(own,other))break;
                }
                if(own<other)owned.Add(c);
                else if(own==other)AmbiguousGravel??=c;
            }
            if(owned.Count!=sand.Cells.Count())sand=Runoff.Create(Track,owned);
        }
        if(sand!=null || traffic?.Gravel!=null)traffic=Traffic.WithGravel(sand);
        CertifiedGeometry=CertifiedGeometry with {Gravel=sand==null?null:HostGeometry.Encode(sand.Cells)};
    }
    internal IEnumerable<Cell> Pavement=>pavement;
    public Circuit Track { get; private set; }
    private TrafficCourse traffic;
    internal TrackAnalysis Analysis {get;private set;}
    internal TrackAnalysisView AnalysisPanel {get;private set;}
    internal string PitStatus=>pitStatus??"RR_PitAbsent".Translate().ToString();
    internal CircuitDesk.Page LastPage;
    internal bool Registered=>registered;
    internal bool Dirty=>dirty || needsVerification;
    bool needsVerification;
    internal bool ShowGeometry {get=>show;set=>show=value;}
    bool analysisQueued;
    internal void EnsureAnalysis(){
        if(Track==null || Analysis!=null || analysisQueued)return;
        var requested=Track;
        analysisQueued=true;
        LongEventHandler.QueueLongEvent(()=>{
            try{
                if(!Spawned || Track!=requested)return;
                Analysis=new TrackAnalysis(Traffic,new[]{"RR_A","RR_B","RR_C"}
                    .Select(id=>DefDatabase<RacingCarDef>.GetNamed(id).Spec).ToArray());
                AnalysisPanel=new TrackAnalysisView(this,Analysis);
            }finally{analysisQueued=false;}
        },"LoadingLongEvent",false,null);
    }
    internal void BeginTrial()=>Manager.Begin(this,SelectedCar,chosenLine,driverId);
    internal RacingCarDef SelectedCar=>chosenCar??=DefDatabase<RacingCarDef>.GetNamed("RR_A");
    private int requestedField,weekendLaps=8;
    public TrafficCourse Traffic=>Track==null ? null : traffic??=new TrafficCourse(Track);
    public TrackError Error { get; private set; }

    private readonly List<(V A, V B, SimpleColor Color, float Width)> lines = new();
    private Graphic car;
    private TerrainDef asphalt;
    internal RacingCarDef chosenCar;
    internal int driverId;
    internal LineMode chosenLine=LineMode.MinimumTime;
    private SpeedPlan displayed;
    private int displayedLap;
    private readonly List<(V A,V B,Color Color,float Width)> drivingLines=new();

    private void DrawDrivingLines(TrackedTrial drive)
    {
        var plan=drive.Plan;
        int lap=Math.Min(drive.Splits.Count/3,plan.Laps-1);
        if(displayed!=plan || displayedLap!=lap)
        {
            displayed=plan;
            displayedLap=lap;
            drivingLines.Clear();
            int count=(int)Math.Ceiling(plan.Track.Length/0.65);
            for(int i=0;i<count;i++)
            {
                double s=plan.Track.Length*i/count;
                var a=plan.Track.Geometry(s);
                var b=plan.Track.Geometry(plan.Track.Length*(i+1)/count);
                var profile=drive.Profile(lap*plan.Track.Length+s);
                float fraction=(float)(Math.Round(15*profile.Speed/((plan.Car.Legacy?TrackedTrial.SpeedFraction:1)*plan.PredictedTopSpeed))/15);
                Color color=Color.Lerp(Color.blue,Color.yellow,fraction);
                drivingLines.Add((a.P,b.P,color,0.21f));
            }
            int edges=plan.Finish/plan.Laps;
            bool Braking(int edge)
            {
                if(!plan.Car.Legacy){
                    var prediction=drive.Profile(plan.Distance[edge]);
                    return prediction.Acceleration+plan.Car.DragDeceleration(prediction.Speed)<-.05;
                }
                double speed=plan.Speed[edge]*TrackedTrial.SpeedFraction;
                return plan.Acceleration(edge)*TrackedTrial.SpeedFraction*TrackedTrial.SpeedFraction+plan.Car.DragDeceleration(speed)<-0.05;
            }
            bool braking=lap>0 && Braking(lap*edges-1);
            for(int i=lap*edges;i<(lap+1)*edges;i++)
            {
                bool next=Braking(i);
                if(next && !braking)
                {
                    var a=plan.Track.Geometry(plan.Distance[i]);
                    V delta=a.Velocity.Unit.Left*0.48;
                    drivingLines.Add((a.P-delta,a.P+delta,Color.red,0.18f));
                }
                braking=next;
            }
        }
        foreach(var l in drivingLines)
            GenDraw.DrawLineBetween(World(l.A)+Vector3.up*0.06f,World(l.B)+Vector3.up*0.06f,SolidColorMaterials.SimpleSolidColorMaterial(l.Color,false),l.Width);
        V? previous=null;
        foreach(V p in drive.Trail)
        {
            if(previous.HasValue) GenDraw.DrawLineBetween(World(previous.Value)+Vector3.up*0.12f,World(p)+Vector3.up*0.12f,SimpleColor.White,0.085f);
            previous=p;
        }
    }
    internal RaceManager Manager => Map.GetComponent<RaceManager>();
    public override void SpawnSetup(Map map, bool respawningAfterLoad)
    {
        base.SpawnSetup(map, respawningAfterLoad);
        asphalt = DefDatabase<TerrainDef>.GetNamed("RR_Asphalt");
        pitAsphalt=DefDatabase<TerrainDef>.GetNamed("RR_PitAsphalt");
        map.events.TerrainChanged += TerrainChanged;
        map.events.BuildingSpawned += BuildingChanged;
        map.events.BuildingDespawned += BuildingChanged;
        dirty = true;
    }

    public override void DeSpawn(DestroyMode mode = DestroyMode.Vanish)
    {
        Manager.Cancel(this);
        ClearPaint();
        Map.events.TerrainChanged -= TerrainChanged;
        Map.events.BuildingSpawned -= BuildingChanged;
        Map.events.BuildingDespawned -= BuildingChanged;
        base.DeSpawn(mode);
    }

    HashSet<Cell> roadCells=new(),pitCells=new(),safetyCells=new();
    internal bool ContainsPit(Cell cell)=>pitCells.Contains(cell);
    internal bool OnRoad(Thing t)=>roadCells.Contains(new(t.Position.x,t.Position.z));
    internal bool OwnsFacility(Thing t)=>OnRoad(t) || pitCells.Contains(new(t.Position.x,t.Position.z));
    bool Terrain(Cell cell,TerrainDef def){
        var at=GravelConstruction.Pos(cell);
        return at.InBounds(Map) && at.GetTerrain(Map)==def;
    }
    static bool Touches(HashSet<Cell> cells,Cell c)=>cells.Contains(c) || cells.Contains(c.Shift(1,0)) ||
        cells.Contains(c.Shift(-1,0)) || cells.Contains(c.Shift(0,1)) || cells.Contains(c.Shift(0,-1));
    // Only flood support terrain reachable from this road. Keep the observed cells even on failure
    // so removing a duplicate facility or a connecting tile wakes the affected gates.
    HashSet<Cell> AdjacentSurface(TerrainDef def){
        var found=new HashSet<Cell>();
        foreach(var cell in roadCells)
            foreach(var d in GenAdj.CardinalDirections){
                var seed=cell.Shift(d.x,d.z);
                if(!roadCells.Contains(seed) && !found.Contains(seed) && Terrain(seed,def))
                    found.UnionWith(TrackBuilder.Connected(seed,c=>Terrain(c,def)));
            }
        return found;
    }
    private void TerrainChanged(IntVec3 c){
        Manager.NotifyFrozenSurface(this,c);
        var cell=new Cell(c.x,c.z);
        NoteEdgeTerrain(cell);
        var terrain=c.GetTerrain(Map);
        if(c==Position || Error?.At==cell || roadCells.Contains(cell) || pitCells.Contains(cell) ||
            (terrain==asphalt || terrain==pitAsphalt) && (Touches(roadCells,cell) || Touches(pitCells,cell))){
            if(!dirty)Invalidate();
        }else if(safetyWatch.Contains(cell) || Touches(safetyCells,cell)){
            SafetyRevision++;safetyDirty=true;
        }
    }
    private void BuildingChanged(Building b){
        if(b is TimingBuilding || HostGeometry.PitMarker(b)){
            if(b!=this && OwnsFacility(b) && !dirty)Invalidate();
            return;
        }
        if(b.def.passability!=Traversability.Impassable)return;
        foreach(var c in b.OccupiedRect()){
            Manager.NotifyFrozenSurface(this,c);
            var cell=new Cell(c.x,c.z);
            if(!dirty && (roadCells.Contains(cell) || pitCells.Contains(cell)))Invalidate();
            if(safetyWatch.Contains(cell)){safetyDirty=true;SafetyRevision++;}
        }
    }
    // Keep only actual inputs of this revision on reload. Newly driven lines
    // become candidates on a later addition, never halfway through a meeting.
    sealed record PreviousRoad(int[] Road, int FinishX, int FinishZ, double DirectionX, double DirectionZ, double Grid, double[][] Inputs, double[][] Driven,long[][] ExactInputs=null,long[][] ExactDriven=null);
    PreviousRoad priorRoad;
    void RememberRoad()
    {
        if(Track==null || Error!=null)return;
        var dir=Track.TimingPlanes[0].Normal;
        var road=Track.Surface.Cells;
        bool same=priorRoad!=null && priorRoad.Road.Length==road.Count && priorRoad.FinishX==Track.GateCell.X && priorRoad.FinishZ==Track.GateCell.Z &&
            priorRoad.DirectionX==dir.X && priorRoad.DirectionZ==dir.Z && priorRoad.Grid==Track.GridOrigin &&
            priorRoad.Road.All(v=>road.Contains(new(v>>16,v&65535)));
        var used=Track.DrivenLines().ToList();
        if(same)foreach(var line in priorRoad.Driven)if(!used.Any(existing=>existing.SequenceEqual(line)))used.Add(line);
        priorRoad=new(HostGeometry.Encode(road),Track.GateCell.X,Track.GateCell.Z,dir.X,dir.Z,Track.GridOrigin,Track.PreviousLines,used.ToArray());
    }
    void RestoreLines()
    {
        if(priorRoad==null || priorRoad.FinishX!=Track.GateCell.X || priorRoad.FinishZ!=Track.GateCell.Z || new V(priorRoad.DirectionX,priorRoad.DirectionZ)!=Track.TimingPlanes[0].Normal ||
            priorRoad.Grid!=Track.GridOrigin || !priorRoad.Road.All(v=>pavement.Contains(new(v>>16,v&65535))))return;
        Track.PreviousLines=priorRoad.Road.Length==pavement.Count ? priorRoad.Inputs : priorRoad.Driven;
    }

    private void Invalidate()
    {
        RememberRoad();
        needsVerification=registered;
        if(!Manager.CourseChanged(this))Manager.Cancel(this);
        dirty = true;
        Analysis=null;AnalysisPanel=null;
        FraVersion=null;GradeOne=false;
        Track = null;
        Error = null;
    }

    private string LayoutKey;
    internal string CourseKey {get;private set;}
    string handBuiltName;
    TrackSketches.DesignSlot designSlot;
    internal string CourseLabel{
        get{
            if(Map?.Parent is LocalMeetSite local && CircuitTemplates.Find(local.Track) is {} club)return CircuitLibrary.TemplateLabel(club);
            if(Map?.Parent is AwayVenue away && CircuitTemplates.Find(away.Track) is {} gp)return CircuitLibrary.TemplateLabel(gp);
            var name=designSlot?.Name??handBuiltName;
            if(string.IsNullOrWhiteSpace(name) && Spawned)name=Registration()?.Name;
            if(!string.IsNullOrWhiteSpace(name) && name!=LabelCap.ToString())return name;
            if(surveyedDesign!=null && CircuitTemplates.Find(surveyedDesign.Id) is {} standard)return CircuitLibrary.TemplateLabel(standard);
            return "RR_UnnamedCourse".Translate();
        }
    }
    internal string CircuitName{
        get{
            string name=designSlot?.Name??handBuiltName;
            return string.IsNullOrWhiteSpace(name)?LabelCap.ToString():name;
        }
        set{if(designSlot!=null)designSlot.Name=value;else handBuiltName=value;}
    }
    bool selectDesign;
    public void Register()
    {
        if(!Manager.CourseChanged(this))Manager.Cancel(this);
        selectDesign=true;
        needsVerification=false;
        registered = true;
        dirty = true;
        Refresh();
    }

    public void Refresh()
    {
        if(registered && !dirty && safetyDirty && CertifiedGeometry!=null)RefreshSafety();
        if (!dirty || !registered)
            return;
        RememberRoad();
        dirty = false;
        Analysis=null;AnalysisPanel=null;
        FraVersion=null;GradeOne=false;
        Track = null;
        Error = null;
        lines.Clear();
        traffic=null;CertifiedGeometry=null;Reference=null;DesignStatus=null;DesignFaults.Clear();
        pavement = new HashSet<Cell>();
        try
        {
            roadCells=TrackBuilder.Connected(new(Position.x,Position.z),c=>Terrain(c,asphalt));
            // Preserve the historical row-major input order for hand-paved circuits and replays.
            pavement=roadCells.OrderBy(c=>c.Z).ThenBy(c=>c.X).ToHashSet();
            pitCells=AdjacentSurface(pitAsphalt);
            var gates=Map.listerThings.ThingsOfDef(def);
            var conflict=gates.FirstOrDefault(g=>g!=this && OnRoad(g));
            if(conflict!=null)throw new TrackError(TrackFault.CircuitConflict,new(conflict.Position.x,conflict.Position.z));
            foreach(var c in pitCells)
                foreach(var d in GenAdj.CardinalDirections){
                    var near=c.Shift(d.x,d.z);
                    if(!roadCells.Contains(near) && Terrain(near,asphalt))throw new TrackError(TrackFault.CircuitConflict,near);
                }
            var match=Map.GetComponent<TrackSketches>().Match(roadCells);
            designSlot=match;
            if(selectDesign){
                surveyedDesign=match?.Layout;surveyedRibbon=null;selectDesign=false;
            }
            if(!viewingChosen && viewingAreaId<0 && match?.BlueprintViewingArea>=0 && ViewingArea.Resolve(Map,match.BlueprintViewingArea) is {} area)SpectatorArea=area;
            foreach (var p in pavement)
            {
                var b = new IntVec3(p.X, 0, p.Z).GetEdifice(Map);
                if (b?.def.passability == Traversability.Impassable){
                    if(surveyedDesign!=null)DesignStatus="RR_SketchBlocked".Translate(p.X,p.Z);
                    throw new TrackError(TrackFault.Obstructed,p);
                }
            }

            Track=BuildTimingCircuit();
            RestoreLines();
            long shape=0;
            foreach(var loop in Track.Boundaries)for(int i=0;i<loop.Count;i++){
                var a=loop[i];var b=loop[(i+1)%loop.Count];
                long edge=(long)(a.X*2)*73856093L+(long)(a.Z*2)*19349663L+(long)(b.X*2)*83492791L+(long)(b.Z*2)*2654435761L;
                shape=unchecked(shape+edge*edge*31+edge);
            }
            string anchor=registeredCircuitId==null?thingIDNumber.ToString():registeredCircuitId.Split('-')[^1];
            // Keep the first known familiarity key through later layout revisions.
            LayoutKey=anchor+"-"+shape.ToString("X");
            CourseKey??=LayoutKey;
            CertifyPit();
            CertifiedGeometry??=HostGeometry.Capture(this,pavement,Array.Empty<Cell>(),Array.Empty<Building>());
            ObserveSafetyBoundary();RefreshSafety();
            UpdateFraVersion();
            MakeLines();
        }
        catch (TrackError e)
        {
            Track=null;traffic=null;CertifiedGeometry=null;Reference=null;
            Error = e;
        }
    }

    private void CertifyPit(){
        pitStatus=null;PitFaultCell=null;SuggestBox=null;
        var marks=Map.listerBuildings.allBuildingsColonist.Where(b=>HostGeometry.PitMarker(b) && OwnsFacility(b)).ToArray();
        if(marks.Length==0)return;
        try{
            BodyPose Mark(string type){
                var selected=marks.Where(b=>b.def.defName=="RR_Pit"+type).ToArray();
                if(selected.Length!=1)throw new PitLayoutError(type+"Count","One entry, one box and one exit required");
                var b=selected[0];var f=b.Rotation.FacingCell;
                return new(new Cell(b.Position.x,b.Position.z).Center,new(f.x,f.z));
            }
            if(!marks.Any(b=>b.def.defName=="RR_PitBox")){
                var completed=pitCells.Where(p=>GravelConstruction.Pos(p).GetEdifice(Map)?.def.passability!=Traversability.Impassable).ToHashSet();
                var modular=HostGeometry.ModularLane(Track,pavement,completed,marks.Select(TrackMark.From).ToArray());
                CertifiedGeometry=HostGeometry.Capture(this,pavement,completed,marks);
                Traffic.Pit=modular;pavement.UnionWith(completed);pitStatus="RR_PitReady".Translate();
                return;
            }
            if(marks.Any(b=>b.def.defName=="RR_ServiceBay"))throw new PitLayoutError("Mixed","Remove the legacy box to enable modular service");
            var box=Mark("Box");
            var cells=new HashSet<Cell>();
            var open=new Queue<IntVec3>();
            open.Enqueue(new IntVec3(box.P.Cell.X,0,box.P.Cell.Z));
            while(open.Count>0){
                var at=open.Dequeue();
                if(!at.InBounds(Map) || Map.terrainGrid.TerrainAt(at)!=pitAsphalt ||
                    at.GetEdifice(Map)?.def.passability==Traversability.Impassable || !cells.Add(new(at.x,at.z)))continue;
                foreach(var delta in GenAdj.CardinalDirections)open.Enqueue(at+delta);
            }
            var entry=Mark("Entry");var exit=Mark("Exit");
            var guides=marks.Where(b=>b.def.defName=="RR_PitGuide").Select(b=>new BodyPose(
                new Cell(b.Position.x,b.Position.z).Center,new V(b.Rotation.FacingCell.x,b.Rotation.FacingCell.z))).ToArray();
            SuggestBox=()=>PitLane.NearbyBox(Track,pavement,cells,entry,box,exit,guides);
            var lane=new PitLane(Track,pavement.Concat(cells),entry,box,exit,guides);
            SuggestBox=null;
            CertifiedGeometry=HostGeometry.Capture(this,pavement,cells,marks);
            Traffic.Pit=lane;pavement.UnionWith(cells);pitStatus="RR_PitReady".Translate();
        }catch(PitLayoutError e){
            PitFaultCell=e.Location;
            if(e.Code!="Narrow" && e.Code!="BoxOff" && e.Code!="Spacing")SuggestBox=null;
            pitStatus="RR_PitUnavailable".Translate()+" · "+("RR_PitFault"+e.Code).Translate()+
                (e.Location is Cell at?$" ({at.X}, {at.Z})":"");
        }
    }

    internal PitRoute InspectPitRoute(PitLane lane)=>lane.Route(Traffic,DefDatabase<RacingCarDef>.GetNamed("RR_A").Spec);
    private void MakeLines()
    {
        foreach (var loop in Track.Boundaries)
        {
            // Merge consecutive collinear unit edges before drawing the overlay.
            int start = 0;
            while (start < loop.Count)
            {
                int end = start + 1;
                var d = loop[end % loop.Count] - loop[start];
                while (end < loop.Count && loop[(end + 1) % loop.Count] - loop[end] == d)
                    end++;
                lines.Add((loop[start], loop[end % loop.Count], SimpleColor.Cyan, 0.065f));
                start = end;
            }
        }

        if(traffic?.Pit is PitLane pit){
            var route=InspectPitRoute(pit);
            if(route.Fault!=null)pitStatus="RR_PitUnavailable".Translate()+" · "+route.Fault;
            else for(double s=route.Start;s<route.End;s+=.6)
                lines.Add((route.At(s).P,route.At(Math.Min(s+.6,route.End)).P,SimpleColor.Yellow,.12f));
        }
        var prev = Track.Sample(0);
        int count = (int)Math.Ceiling(Track.Length / 0.75);
        for (int i = 1; i <= count; i++)
        {
            var p = Track.Sample(Track.Length * i / count);
            lines.Add((prev.Position, p.Position, SimpleColor.Green, 0.085f));
            if (i % 8 == 0)
                CrossSection(p, SimpleColor.White, 0.045f);
            prev = p;
        }

        foreach (double s in Track.Checkpoints)
            CrossSection(Track.Sample(s), s == 0 ? SimpleColor.Yellow : SimpleColor.Magenta, 0.12f);
        foreach (double s in Track.Grid.Select(station=>station+Track.GridOrigin))
        {
            var p = Track.Sample(s);
            var offset = p.Forward.Left * 0.45;
            lines.Add((p.Position - offset, p.Position + offset, SimpleColor.Blue, 0.12f));
        }
    }

    private void CrossSection(Station p, SimpleColor color, float width)
    {
        lines.Add((p.Position - p.Forward.Left * p.RightWidth, p.Position + p.Forward.Left * p.LeftWidth, color, width));
    }

    private static Vector3 World(V p) => new((float)p.X, AltitudeLayer.MetaOverlays.AltitudeFor(), (float)p.Z);
    public override void DrawExtraSelectionOverlays()
    {
        base.DrawExtraSelectionOverlays();
        if(CircuitDesk.Shows(this))return;
        DrawGeometry();
    }
    internal void DrawGeometry(){
        if (!show)
            return;
        Refresh();
        if (Error != null)
        {
            var p = Error.At.Center;
            GenDraw.DrawLineBetween(World(p - new V(0.7, 0.7)), World(p + new V(0.7, 0.7)), SimpleColor.Red, 0.18f);
            GenDraw.DrawLineBetween(World(p - new V(0.7, -0.7)), World(p + new V(0.7, -0.7)), SimpleColor.Red, 0.18f);
            return;
        }

        if (Track == null)
            return;
        if(Manager.OwnsPack(this)){
            var pack=Manager.Pack;
            foreach(var entrant in pack.Cars){
                if(entrant.Inactive || Manager.Weekend!=null && !Manager.Weekend.Active)continue;
                V previous=entrant.Pose.P;
                var path=entrant.Corner;
                var color=path?.Move switch{
                    CornerMove.Inside=>SimpleColor.Red,
                    CornerMove.Switchback=>SimpleColor.Magenta,
                    CornerMove.Cover=>SimpleColor.Blue,
                    CornerMove.Outside=>SimpleColor.Cyan,
                    _=>entrant.FollowingReference ? SimpleColor.Green : SimpleColor.Yellow
                };
                int horizon=path==null ? 8 : Math.Clamp((int)Math.Ceiling(path.End-entrant.S),1,32);
                if(entrant.Join is { } join){
                    bool committed=entrant.S<join.Start+join.Length;
                    color=join.Approach!=null && committed?SimpleColor.Magenta:
                        join.Side==0?SimpleColor.Green:join.Side>0?SimpleColor.Cyan:SimpleColor.Yellow;
                    if(committed)horizon=Math.Clamp((int)Math.Ceiling(join.Start+join.Length-entrant.S),8,32);
                }
                for(int j=1;j<=horizon;j++){
                    double s=entrant.S+j;
                    V point=pack.TargetPoint(entrant,s);
                    GenDraw.DrawLineBetween(World(previous),World(point),color,0.07f);
                    previous=point;
                }
            }
        }
        foreach (var l in lines)
        {
            Color color = l.Color switch
            {
                SimpleColor.Cyan => new Color(0.15f, 0.87f, 1),
                SimpleColor.Green => new Color(0.36f, 1, 0.19f),
                SimpleColor.Blue => new Color(0.25f, 0.53f, 1),
                SimpleColor.Yellow => Color.yellow,
                SimpleColor.Magenta => Color.magenta,
                _ => Color.white
            };
            var mat = SolidColorMaterials.SimpleSolidColorMaterial(color, false);
            GenDraw.DrawLineBetween(World(l.A), World(l.B), mat, l.Width * 2.4f);
        }

        if(Manager.OwnsPack(this))return;
        if (Manager.Owns(this))
        {
            if(Manager.Trial is TrackedTrial drive) DrawDrivingLines(drive);
            return;
        }
        var pose = Track.Sample(Find.TickManager.TicksGame * 0.08);
        car ??= GraphicDatabase.Get<Graphic_Single>("RimRacing/Prototype", ShaderDatabase.Cutout, new Vector2(1, 3), Color.white);
        Graphics.DrawMesh(car.MeshAt(Rot4.North), World(pose.Position), Quaternion.AngleAxis((float)(Math.Atan2(pose.Forward.X, pose.Forward.Z) * 180 / Math.PI), Vector3.up), car.MatSingle, 0);
    }

    public override string GetInspectString()
    {
        Refresh();
        if (Error != null)
            return $"{("RR_Fault_" + Error.Fault).Translate()} ({Error.At.X}, {Error.At.Z})";
        if (Track == null)
            return "RR_Register".Translate();
        if(Manager.OwnsPack(this))
        {
            if(Manager.Clearing)return "RR_Clearing".Translate();
            if(Manager.Gathering)return "RR_Gathering".Translate();
            if(Manager.Weekend!=null)return ("RR_W_"+Manager.Weekend.Data.Phase).Translate()+" · "+Manager.Weekend.TotalTicks/60+" s"+"\n"+StandingsWindow.FlagText(Manager.Weekend);
            var race=Manager.Pack;
            return $"{"RR_Field".Translate()} {race.Cars.Length} · {race.Ticks/60d:F1} s · seed {race.Seed}\n"+
                string.Join("   ",race.Order().Take(3).Select((c,i)=>$"P{i+1} {(c.Driver==null?$"#{c.Id+1}":Manager.DriverName(c.Driver.Profile.Id))} ({Math.Min(c.Laps+1,race.Laps)}/{race.Laps})"));
        }
        if (Manager.Owns(this))
        {
            var t = Manager.Trial;
            int laps = t.Splits.Count / 3;
            string status = $"{t.Plan.Car.Id}   {RimRacingMod.SpeedKmh(t.Speed):F0} km/h   {t.Elapsed:F3} s   |   {"RR_Lap".Translate()} {Math.Min(laps+1,3)}/3";
            if (t.Finished) status = $"{t.Plan.Car.Id}   {"RR_FinishSpeed".Translate()} {RimRacingMod.SpeedKmh(t.Speed):F0} km/h   |   {t.Elapsed:F3} s";
            if(t is TrackedTrial drive)
                status += $"\n{("RR_Line"+chosenLine).Translate()} · {"RR_Target".Translate()} {RimRacingMod.SpeedKmh(drive.Target):F0} km/h" +
                    (drive.Blocked ? " · "+ "RR_Blocked".Translate() : "");
            if (laps > 0)
            {
                int i = 3 * (laps - 1);
                double start = i == 0 ? 0 : t.Splits[i-1];
                status += $"\n{"RR_LastLap".Translate()} {t.Splits[i+2]-start:F3} s   ({t.Splits[i]-start:F3} / {t.Splits[i+1]-t.Splits[i]:F3} / {t.Splits[i+2]-t.Splits[i+1]:F3})";
            }
            return status;
        }
        var p = Track.Sample(Find.TickManager.TicksGame * 0.08);
        return $"{"RR_Length".Translate()} {Track.Length:F1}   |   {"RR_Width".Translate()} {p.Width:F2}\nκ {p.Curvature:F3} / cell   |   {"RR_Grid".Translate()} {Track.Grid.Count}"+"\n"+PitStatus;
    }

    public override IEnumerable<Gizmo> GetGizmos()
    {
        if(Map?.Parent is AwayVenue venue){yield return RaceUI.Command("RR_AwayWatch".Translate(),RaceUI.Icon("Timing"),venue.Watch);yield break;}
        if(Map?.Parent is LocalMeetSite site){foreach(var g in site.GateGizmos(this))yield return g;yield break;}
        foreach (var g in base.GetGizmos())
            yield return g;
        // A gate built in god mode before the local racing stage explains the lock instead of offering racing.
        if(!RacingCareer.Local){
            var locked=RaceUI.Command("RR_CircuitDesk".Translate(),RaceUI.Icon("Monza"),null);
            locked.Disable(RacingCareer.Locked(CareerStage.Local));
            yield return locked;yield break;
        }
        yield return RaceUI.Command("FRA",RaceUI.FRA,()=>Find.WindowStack.Add(new FraWindow(this)));
        if(RacingCareer.Professional)yield return RaceUI.Command("RR_FR".Translate(),RaceUI.FR,()=>FormulaRimHub.Toggle(this));
        yield return RaceUI.Command("RR_CircuitDesk".Translate(),RaceUI.Icon("Monza"),
            ()=>CircuitDesk.Open(this,Track==null || Error!=null?CircuitDesk.Page.Cert:LastPage));
        yield return RaceUI.Command(RaceUI.T("TeamOffice"),RaceUI.Icon("Team"),()=>Find.WindowStack.Add(new TeamOffice(Manager)));
        if(Manager.Practising && Manager.Owns(this)){
            yield return RaceUI.Command("RR_EndPractice".Translate(),RaceUI.Icon("Timing"),Manager.EndPractice);yield break;
        }
        if(Track==null)yield break;
        if(!Manager.ActivityBusy)
            yield return RaceUI.Command("RR_FreePractice".Translate(),RaceUI.Icon("Timing"),()=>Manager.PracticeMenu(this));
        if(Manager.OwnsPack(this)){
            yield return RaceUI.Command("RR_Standings".Translate(),RaceUI.Icon("Timing"),Manager.ShowTiming);
            if(Manager.Weekend is RaceWeekend weekend){
                var phase=weekend.Data.Phase;
                if(phase==WeekendPhase.Preparation && weekend.Run.ModularPits)
                    yield return RaceUI.Command("RR_BayAssignments".Translate(),RaceUI.Icon("Bays"),()=>Find.WindowStack.Add(new BayAssignmentWindow(weekend)));
                if(phase is WeekendPhase.Preparation or WeekendPhase.QualifyingResults or WeekendPhase.Grid){
                    string icon=phase==WeekendPhase.Preparation?"Timing":phase==WeekendPhase.Grid?"Start":"Grid";
                    yield return RaceUI.Command(("RR_Next_"+phase).Translate(),RaceUI.Icon(icon),Manager.AdvanceWeekend);
                }
                if(phase is WeekendPhase.Complete or WeekendPhase.Aborted)
                    yield return RaceUI.Command("RR_CloseWeekend".Translate(),RaceUI.Icon("Close"),()=>Manager.Cancel(this));
                else yield return RaceUI.Command("RR_AbortWeekend".Translate(),RaceUI.Icon("Stop"),Manager.AbortWeekend);
            }else yield return RaceUI.Command("RR_EndRace".Translate(),RaceUI.Icon("Stop"),()=>Manager.Cancel(this));
        }else if(Manager.Owns(this)){
            yield return RaceUI.Command("RR_StopTrial".Translate(),RaceUI.Icon("Stop"),()=>Manager.Cancel(this));
        }else if(!Manager.ActivityBusy && Traffic.Slots.Count>=2){
            if(Prefs.DevMode && DebugSettings.godMode)
                yield return RaceUI.Command("RR_DebugTestRace".Translate(),RaceUI.Icon("Grid"),()=>Find.WindowStack.Add(new TestMeetingWindow(this)));
            int capacity=Traffic.Slots.Count;
            int recommended=Traffic.Recommended & ~1;
            int count=Math.Clamp(requestedField==0?recommended:requestedField,2,capacity) & ~1;
            yield return RaceUI.Command("RR_Weekend".Translate(),RaceUI.Icon("Series"),()=>Find.WindowStack.Add(new RaceOrganizer(this,count,weekendLaps)));
            // V3.2: the quick multi-car race is a developer test, offered in god mode only. Players race through
            // free practice, race weekends, local meets and the FR championship; the pack code stays for tests.
            if(DebugSettings.godMode)
            yield return RaceUI.Command("RR_StartRace".Translate(),RaceUI.Icon("Start"),()=>{
                var options=Enumerable.Range(1,capacity/2).Select(i=>{
                    int cars=2*i;
                    return new FloatMenuOption(cars.ToString()+(cars==recommended?" ★":""),()=>{
                        requestedField=cars;Manager.StartPack(this,cars,Rand.Int);
                    });
                }).ToList();
                Find.WindowStack.Add(new FloatMenu(options));
            });
        }
    }

    public override void ExposeData()
    {
        base.ExposeData();
        if(Scribe.mode==LoadSaveMode.Saving)RememberRoad();
        // Preserve the exact previous-line candidates as well as the authored
        // reference, including on a hand-built road that was subsequently widened.
        string old=null;
        if(Scribe.mode==LoadSaveMode.Saving && priorRoad!=null){
            var saved=priorRoad with {
                ExactInputs=HostGeometry.EncodeLines(priorRoad.Inputs),ExactDriven=HostGeometry.EncodeLines(priorRoad.Driven),
                Inputs=null,Driven=null
            };
            old=System.Text.Json.JsonSerializer.Serialize(saved);
        }
        Scribe_Values.Look(ref old,"rrCertifiedLines");
        if(Scribe.mode==LoadSaveMode.LoadingVars && old!=null){
            priorRoad=System.Text.Json.JsonSerializer.Deserialize<PreviousRoad>(old);
            if(priorRoad.ExactDriven!=null)priorRoad=priorRoad with {
                Inputs=HostGeometry.DecodeLines(priorRoad.ExactInputs),Driven=HostGeometry.DecodeLines(priorRoad.ExactDriven),
                ExactInputs=null,ExactDriven=null
            };
        }
        Scribe_Values.Look(ref handBuiltName,"rrHandBuiltName");
        Scribe_Values.Look(ref PaintMask,"rrCircuitPaint");
        var identity=CourseKey;
        Scribe_Values.Look(ref identity,"rrFamiliarityKey");
        if(Scribe.mode==LoadSaveMode.LoadingVars)CourseKey=identity;
        TrackSketches.Look(ref surveyedDesign,"rrSurveyDesign");
        Scribe_Values.Look(ref registeredCircuitId,"rrCircuitIdentity");
        Scribe_Values.Look(ref viewingChosen,"rrViewingChosen");
        Scribe_Values.Look(ref viewingAreaId,"rrViewingAreaId",-1);
        Scribe_Values.Look(ref legacyHostStand,"rrHostViewing",IntVec3.Invalid);
        Scribe_Values.Look(ref legacyTiming,"rrLegacyTiming",true,true);
        Scribe_Values.Look(ref needsVerification,"rrCircuitNeedsVerification");
        Scribe_Values.Look(ref registered, "registered", false);
        Scribe_Values.Look(ref show, "showGeometry", true);
        Scribe_Values.Look(ref driverId,"rrDriverChoice");
        Scribe_Defs.Look(ref chosenCar, "rrSelectedCar");
        Scribe_Values.Look(ref chosenLine,"rrChosenLine",LineMode.MinimumTime);
        Scribe_Values.Look(ref weekendLaps,"rrWeekendLaps",8);
        Scribe_Values.Look(ref requestedField,"rrFieldSizeChoice");
    }
}

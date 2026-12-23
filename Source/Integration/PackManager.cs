using System;
using System.Linq;
using System.Collections.Generic;
using RimRacing.Core;
using UnityEngine;
using Verse;
using RimWorld;

namespace RimRacing.Integration;
public sealed partial class RaceManager
{
    private PackRace quickPack;
    private string frozenTest;
    private TestTelemetry testLog;
    internal bool StartTestPack(StartGate gate,TestMeeting meeting){
        if(!Prefs.DevMode || !DebugSettings.godMode || ActivityBusy || !MayStart(gate))return false;
        gate.Refresh();
        var race=meeting.Start(gate.Traffic);
        var frozen=System.Text.Json.JsonSerializer.Serialize(meeting,RacePersistence.Weekend);
        StopPack();packGate=gate;quickPack=race;teamGrid=false;Array.Clear(liveries);
        frozenTest=frozen;fieldSize=race.Cars.Length;packSeed=race.Seed;modelList=null;
        FreezeCourse(gate);packSignatureVersion=2;courseSignature=race.PortableSignature;InstallClosure(ClosedPavement);
        StartTestLog();return true;
    }
    private void StartTestLog(){
        try{testLog=TestTelemetry.Open(quickPack,frozenTest);}
        catch(Exception ex) when(ex is System.IO.IOException or UnauthorizedAccessException){
            Log.Warning("[RimRacing] Test telemetry could not be opened: "+ex.Message);
        }
    }
    public PackRace Pack=>Weekend?.Run??quickPack;
    private RaceWeekend localWeekend;
    public RaceWeekend Weekend {get=>(map.Parent as AwayVenue)?.Race??localWeekend;private set=>localWeekend=value;}
    internal IntVec3 RaceOrigin=>map.Parent is AwayVenue?map.Center:IntVec3.Zero;
    private string weekendData;
    private StartGate packGate;
    internal string ActivePitStatus=>packGate?.Traffic?.Pit!=null && Pack?.Course.Pit==null
        ?"RR_PitNextWeekend".Translate().ToString():packGate?.PitStatus;
    private bool teamGrid;
    private int fieldSize,packSeed;
    private long courseSignature;
    private int packSignatureVersion;
    private string packState,modelList;
    private readonly Graphic[] liveries=new Graphic[20];
    public bool OwnsPack(StartGate gate)=>(map.Parent is AwayVenue || packGate==gate) && Pack!=null;

    public void StartPack(StartGate gate,int count,int seed,bool teams=true)
    {
        if(!MayStart(gate))return;
        gate.Refresh();
        if(gate.Traffic==null || count<2 || count>gate.Traffic.Slots.Count)return;
        if(teams && count%2!=0)return;
        var models=DefDatabase<RacingCarDef>.AllDefsListForReading.OrderBy(d=>d.defName,StringComparer.Ordinal).ToArray();
        var bases=models.Select(d=>d.Spec).ToArray();
        var race=new PackRace(gate.Traffic,teams?TeamGrid.Models(bases):bases,count,3,seed,teams);
        teamGrid=teams;Array.Clear(liveries);
        if(trialGate!=null)Cancel(trialGate);
        StopPack();packGate=gate;quickPack=race;FreezeCourse(gate);fieldSize=count;packSeed=seed;
        modelList=string.Join("|",models.Select(d=>d.defName));
        packSignatureVersion=2;courseSignature=race.PortableSignature;InstallClosure(ClosedPavement);
    }
    public void PrepareWeekend(StartGate gate,int count,int laps,int seed,GarageCar[] nominated=null){
        if(!MayStart(gate))return;
        gate.Refresh();
        if(gate.Traffic==null || count>gate.Traffic.Slots.Count)return;
        var bases=DefDatabase<RacingCarDef>.AllDefsListForReading.OrderBy(d=>d.defName,StringComparer.Ordinal).Select(d=>d.Spec).ToArray();
        var assets=nominated??Entries().Take(2).ToArray();
        if(assets.Length>2 || assets.Where(c=>c!=null).Distinct().Count()!=assets.Count(c=>c!=null) ||
            assets.Any(c=>c!=null && (!c.Spawned || c.Map!=map || c.Faction!=Faction.OfPlayer)))return;
        var sprint=DefDatabase<RacingCarDef>.GetNamed("RR_A").Spec;
        var pairSpecs=Enumerable.Range(0,2).Select(i=>assets.ElementAtOrDefault(i)?.EntrySpec??sprint).ToArray();
        var registry=TeamRegistry.Current;
        var weekend=CompetitionTeams.Weekend(gate.Traffic,registry.Rivals(bases),sprint,pairSpecs,count,laps,seed,Guid.NewGuid().ToString("N"));
        weekend.Data.Meeting=count==2?MeetingType.Club:MeetingType.Open;
        var pair=weekend.Data.Seats.OrderBy(s=>s.TeamOrder).ThenBy(s=>s.Driver.Id).Take(2).ToArray();
        foreach(var seat in pair){
            seat.TeamId=ColonyTeam.Id;seat.TeamName=registry.Name;seat.TeamCode=registry.Code;
            seat.TeamColor=registry.Color;seat.DriverLabel=RaceUI.T("LoanDriver")+" "+(seat.Driver.Id+1);
        }
        for(int i=0;i<assets.Length;i++){
            if(assets[i]==null)continue;
            pair[i].VehicleId=assets[i].VehicleId;pair[i].PaintIndex=assets[i].PaintIndex;
        }
        if(trialGate!=null)Cancel(trialGate);
        StopPack();packGate=gate;Weekend=weekend;FreezeCourse(gate);BindOdometers();teamGrid=true;Array.Clear(liveries);
    }
    public void AdvanceWeekend(){
        if(Weekend?.Data.Phase is WeekendPhase.Preparation or WeekendPhase.Grid){BeginGathering();return;}
        Weekend?.Advance();BindOdometers();Array.Clear(liveries);
    }
    private void StopPack()
    {
        testLog?.Dispose();testLog=null;frozenTest=null;
        if(Weekend!=null && Weekend.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted))AbortWeekend();
        ClearHost();odometerCars=null;ReleaseAll();Radio?.Forget();Members.Clear();packGate=null;Weekend=null;weekendData=null;quickPack=null;packState=null;
    }
    // Presentation lags the leading sample by at most .75 of a fixed step.
    // Never write interpolated position, grip or speed into the simulation.
    BodyPose[] renderHistory;
    PackRace renderRace;
    int renderTick;
    void CapturePose(RaceWeekend w){
        renderRace=null;
        if(!w.Accelerated || RaceWeekend.RenderFraction(w.Run.Ticks+1)==1)return;
        renderRace=w.Run;renderTick=w.Run.Ticks+1;
        if(renderHistory==null || renderHistory.Length!=w.Run.Cars.Length)renderHistory=new BodyPose[w.Run.Cars.Length];
        foreach(var c in w.Run.Cars)renderHistory[c.Id]=c.Pose;
    }
    // The place of a car after the last tick.
    BodyPose TickPose(RaceEntry car){
        if(Cooling && cooldown.Out(car.Id))return cooldown.Pose(car.Id);
        var current=car.Pose;
        if(renderRace==null || renderRace!=Pack || renderTick!=renderRace.Ticks ||
            Weekend?.Accelerated!=true)return current;
        var prior=renderHistory[car.Id];
        double t=RaceWeekend.RenderFraction(renderTick);
        return new(prior.P+(current.P-prior.P)*t,(prior.F+(current.F-prior.F)*t).Unit);
    }
    private void DrawPack()
    {
        if(Pack==null || Find.CurrentMap!=map)return;
        foreach(var c in Pack.Cars)
        {
            if(!Driven(c) || Weekend!=null && !Weekend.Active && Weekend.Data.Phase!=WeekendPhase.Grid && !Lingering)continue;
            int id=c.Id;
            var paint=Color.HSVToRGB((float)(((teamGrid?c.Model:id)*0.61803398875)%1),0.65f,c.Driver?.Profile.Id%2==1?0.80f:1f);
            var seat=Weekend?.Data.Seats[id];
            if(seat?.TeamColor is int rgb)paint=seat.TeamId==ColonyTeam.Id && seat.PaintIndex==1?ColonyTeam.Paint(1):TeamRegistry.Tint(rgb);
            else if(seat?.TeamId==ColonyTeam.Id)paint=ColonyTeam.Paint(seat.PaintIndex);
            var g=liveries[id]??=GraphicDatabase.Get<Graphic_Single>(seat?.VehicleId!=null?DefDatabase<RacingCarDef>.GetNamed(Pack.Models[c.Model].Id).bodyPath:"RimRacing/Sprint",ShaderDatabase.CutoutComplex,new Vector2(1,3),paint);
            var p=RenderPose(c);
            var pos=new Vector3((float)p.P.X+RaceOrigin.x,AltitudeLayer.Pawn.AltitudeFor(),(float)p.P.Z+RaceOrigin.z);
            var yaw=(float)(Math.Atan2(p.F.X,p.F.Z)*180/Math.PI);
            var sprites=StudioSprites.Current;
            var away=map.Parent as AwayVenue;
            var visiting=away!=null&&seat?.TeamId==ColonyTeam.Id?away.StudioSeat(id):default;
            var owned=visiting.car??odometerCars?.ElementAtOrDefault(id);
            var visual=seat?.TeamId==ColonyTeam.Id?(owned?.CustomPaint??TeamRegistry.Current.DefaultPaint):
                seat?.TeamId!=null?TeamRegistry.Current.External(seat.Origin?.PaintKey??seat.TeamId,seat.TeamColor??0x85919a):sprites.Rival(seat?.TeamColor??((int)(paint.r*255)<<16|(int)(paint.g*255)<<8|(int)(paint.b*255)),seat?.TeamId??c.Model.ToString());
            int? helmet=PackHelmet(c.Driver?.Profile.Id,visiting.pawn,seat?.CompetitorKey);
            string chassis=StudioPaint.Model(owned?.Chassis.defName??Pack.Models[c.Model].Id,c.Model);
            if(sprites.TimedDraw(chassis,visual,c.Tyre?.Compound??Compound.Medium,helmet,pos,Quaternion.AngleAxis(yaw,Vector3.up),owned?.SurfaceModel))continue;
            Graphics.DrawMesh(g.MeshAt(Rot4.North),pos,Quaternion.AngleAxis(yaw,Vector3.up),g.MatSingle,0);
        }
    }
    // The colony's own car behind a seat of this race, at home or away.
    internal GarageCar RacingCar(int id)=>map.Parent is AwayVenue venue?venue.StudioSeat(id).car:odometerCars?.ElementAtOrDefault(id);
    internal int? PackHelmet(int? driver,Pawn visitor,string competitor){
        if(driver==null)return null;
        if(visitor!=null)return visitor.Dead||visitor.Downed?null:visitor.TryGetComp<DriverCardCommand>()?.Helmet;
        foreach(var m in Members)
            if(m.Driver&&m.Id==driver)return m.Assigned&&Seated(m.Pawn)?m.Pawn.TryGetComp<DriverCardCommand>()?.Helmet:null;
        if(competitor?.StartsWith("Thing_",StringComparison.Ordinal)==true)return null;
        return StudioPaint.DriverColor(driver.Value);
    }
    private void ExposePack()
    {
        if(Scribe.mode==LoadSaveMode.Saving){packState=quickPack?.Save();weekendData=localWeekend?.Save();}
        ExposeHost();
        Scribe_Values.Look(ref frozenTest,"rrFrozenTestMeeting");
        Scribe_Values.Look(ref failedPack,"rrLastFailedPack");
        Scribe_Values.Look(ref weekendData,"rrWeekend1");
        Scribe_Values.Look(ref teamGrid,"rrTeamGrid");
        Scribe_References.Look(ref packGate,"rrPackGate");
        Scribe_Values.Look(ref packSeed,"rrPackSeed");
        Scribe_Values.Look(ref fieldSize,"rrFieldSize");
        Scribe_Values.Look(ref modelList,"rrPackModels");
        Scribe_Values.Look(ref packSignatureVersion,"rrPackSignatureVersion");
        Scribe_Values.Look(ref courseSignature,"rrPackSignature");
        Scribe_Values.Look(ref packState,"rrPackState");
    }
    private TrafficCourse RestoreCourse(HostGeometry saved){
        try{return saved.Build();}
        catch(Exception e) when(e is System.IO.InvalidDataException or TrackError){
            Log.Warning("RimRacing: "+e.Message);
            return null;
        }
    }
    private TrafficCourse RestoredPackCourse()=>frozenGeometry!=null?RestoreCourse(frozenGeometry):packGate.HistoricalRestoreCourse();
    private string failedPack;
    private void LoadPack(){
        if(weekendData==null && packState==null && savedHostRound==null)return;
        try{
            RestoreHost();
            if(packGate==null || (weekendData==null && homeRound!=null))
                throw new System.IO.InvalidDataException("Missing saved gate or event");
            RestorePack();
        }catch(Exception ex){
            Log.Warning($"[RimRacing] Local race on map {map.uniqueID} aborted: {ex}");
            failedPack=weekendData??packState;
            if(homeRound!=null)FraOffice.Current.Championships.GetValueOrDefault(homeYear)?.Decisions.TryAdd(homeRound.Id,"Aborted");
            Weekend=null;StopPack();
            Messages.Message("RR_TrialChanged".Translate(),MessageTypeDefOf.NeutralEvent,false);
        }finally{savedHostRound=savedGeometry=null;}
    }
    bool MatchesPack(PackRace race)=>packSignatureVersion switch {
        0=>race.Signature==courseSignature,2=>race.PortableSignature==courseSignature,_=>false
    };
    private void RestorePack()
    {
        if(weekendData!=null && packGate!=null){
            packGate.Refresh();
            var storedCourse=RestoredPackCourse();
            if(storedCourse!=null){
                Weekend=RaceWeekend.Read(storedCourse,weekendData,null,true);
                if(homeRound!=null && (Weekend.Data.EventId!=homeRound.Id || Weekend.Data.Meeting!=MeetingType.FraGrandPrix))
                    throw new System.IO.InvalidDataException("Home round identity mismatch");
                if(frozenGeometry==null){
                    FreezeCourse(packGate);
                    frozenGeometry=frozenGeometry with {Design=null};
                    // An old race can resume without a pit certified after it began. Freeze the road it
                    // really runs on, or the next save and reload no longer matches.
                    if(Weekend.Run.Course.Pit==null)frozenGeometry=frozenGeometry with {
                        Pit=Array.Empty<int>(),Service=Array.Empty<TrackMark>(),PitVersion=0,
                        Gravel=Weekend.Run.Course.Gravel==null?null:frozenGeometry.Gravel};
                }
                BindOdometers();
                return;
            }
            throw new System.IO.InvalidDataException("Unable to restore frozen weekend course");
        }
        if(packGate==null || packState==null)return;
        packGate.Refresh();
        var course=RestoredPackCourse();
        if(course!=null && frozenTest!=null){
            var meeting=System.Text.Json.JsonSerializer.Deserialize<TestMeeting>(frozenTest,RacePersistence.Weekend);
            var race=meeting.Start(course);
            if(!MatchesPack(race))throw new System.IO.InvalidDataException("Test course signature mismatch");
            race.Restore(packState);quickPack=race;if(!race.Finished)StartTestLog();return;
        }
        if(course!=null && fieldSize>=2 && modelList!=null)
        {
            var models=modelList.Split('|').Select(id=>DefDatabase<RacingCarDef>.GetNamedSilentFail(id)).ToArray();
            if(models.All(m=>m!=null))
            {
                if(!PackRace.TryReadVersion(packState,out var version))throw new System.IO.InvalidDataException("Unknown pack simulation");
                var specs=models.Select(m=>m.ForVersion(version)).ToArray();
                if(teamGrid)specs=TeamGrid.Models(specs);
                PackRace MatchingRace(TrafficCourse candidate)
                {
                    if(fieldSize>candidate.Slots.Count)return null;
                    var race=new PackRace(candidate,specs,fieldSize,3,packSeed);
                    return MatchesPack(race) ? race : null;
                }
                // Older active races signed the original traffic lanes. Only
                // restore one if its original course and model signature match.
                var race=MatchingRace(course) ??
                    MatchingRace(new TrafficCourse(course.Track,legacyLaneWidths:true));
                if(race!=null)
                {
                    race.Restore(packState);quickPack=race;return;
                }
            }
        }
        throw new System.IO.InvalidDataException("Unable to match saved pack");
    }
}

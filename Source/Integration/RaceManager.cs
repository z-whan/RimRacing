using LudeonTK;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed partial class RaceManager : MapComponent,IWeekendObserver
{
    private bool active;
    private long elapsed;
    private Graphic car;
    internal bool ActivityBusy=>Practising || Trial is {Finished:false} ||
        (Weekend!=null?Weekend.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted):Pack is {Finished:false});
    internal bool MayStart(StartGate gate){
        if(!gate.Spawned || gate.Map!=map || map.Parent is AwayVenue)return false;
        if(!ActivityBusy)return true;
        Messages.Message("RR_ActivityBusy".Translate(),gate,RimWorld.MessageTypeDefOf.RejectInput,false);
        return false;
    }
    public bool Active => active;
    public long Elapsed => elapsed;

    public RaceManager(Map map) : base(map) { }

    object towerEvent;
    bool towerShown;
    internal bool FullTower,PinTower=true;
    internal int TowerPage;
    internal WeekendPhase? TowerPagePhase;
    internal void LeaveTower(object race){if(towerEvent==race)towerShown=false;}
    void ResetTower(){FullTower=false;PinTower=true;TowerPage=0;TowerPagePhase=null;}
    object CurrentTowerEvent=>(object)Weekend??Pack;
    internal void RememberTower(){
        if(towerEvent!=CurrentTowerEvent)ResetTower();
        towerEvent=CurrentTowerEvent;towerShown=true;
    }
    public override void MapComponentUpdate(){
        ResumeAreaEditor();
        if(map!=Find.CurrentMap){displayedWeekend=null;displayedPhase=null;return;}
        UpdateWeekendWindows();
        if(towerEvent!=CurrentTowerEvent){towerEvent=CurrentTowerEvent;towerShown=false;ResetTower();}
        if(!towerShown && Pack!=null && Weekend?.Data.Phase is not (WeekendPhase.Preparation or WeekendPhase.Complete or WeekendPhase.Aborted) &&
            Find.WindowStack.WindowOfType<StandingsWindow>()==null)Find.WindowStack.Add(new StandingsWindow(this));
    }

    public void Toggle()
    {
        if (!active && (map.Size.x < 24 || map.Size.z < 16))
        {
            Messages.Message("RR_OvalMapSize".Translate(), RimWorld.MessageTypeDefOf.RejectInput, false);
            return;
        }
        active = !active;
        elapsed = 0;
    }

    public override void MapComponentTick()
    {
        if(linksDirty)RefreshPassages();
        TickCockpit();
        // R2: FR away drivers use the same gathering, cockpit and release lifecycle as home and local drivers.
        if(map.Parent is AwayVenue venue){if(!venue.PendingRestore && Venue!=null)PeopleTick();return;}
        // V1.1: the developer demo runs two laps, then the prototype leaves on its own.
        if (active && ++elapsed >= Oval.LapTicks * 2) { active = false; elapsed = 0; }
        if(Practising)PracticeTick();
        else if(Trial is {Finished:false} trial && !TrackOccupied(Find.TickManager.TicksGame%120==0)){
            trial.Step();if(trial.Finished)OpenCourse();
        }
        HostTick();PeopleTick();
        if(Weekend==null){
            if(Pack is { Finished:false } quick){
                if(TrackOccupied(Find.TickManager.TicksGame%120==0))return;
                quick.Step();
                testLog?.Sample(quick);
                if(quick.Finished){testLog?.Dispose();testLog=null;}
                if(quick.Finished){OpenCourse();Find.TickManager.Pause();}
            }
        }
        else if(Weekend.Active){
            var before=Weekend.RedLights;var signalTick=Weekend.Data.SignalElapsed;
            Weekend.SetRain(map.weatherManager.RainRate);
            Weekend.AdvanceTick(this);
            if(signalTick!=Weekend.Data.SignalElapsed && (before!=Weekend.RedLights || Weekend.Holding && Weekend.Data.FirstLightAt==0 && Weekend.Data.SignalElapsed==1))
                packGate.PlaySignal(Weekend.RedLights==0);
            if(!Weekend.Active){
                if(!Lingering && map==Find.CurrentMap && Weekend.Data.Phase is (WeekendPhase.Complete or WeekendPhase.QualifyingResults))Find.TickManager.Pause();
                if(Weekend.Data.Phase==WeekendPhase.Complete)Archive();
                if(Weekend.Data.Phase==WeekendPhase.QualifyingResults)BeginStandby();else if(!Lingering)ReleaseAll();
            }
            if(!Weekend.Active && !Lingering)Messages.Message(("RR_W_"+Weekend.Data.Phase).Translate(),packGate,RimWorld.MessageTypeDefOf.TaskCompletion,false);
            return;
        }
        if(TickCooldown())return;
        SampleTelemetry();
    }

    internal TeamRadio Radio;   // silent while no dashboard is open
    void IWeekendObserver.BeforeStep(RaceWeekend weekend){
        if(map.Parent is AwayVenue venue)venue.SampleVehiclePositions(weekend);
        else SampleVehiclePositions();
        CapturePose(weekend);
    }
    void IWeekendObserver.AfterStep(RaceWeekend weekend,int before){
        if(map.Parent is AwayVenue venue)venue.CreditVehicleMotion(weekend);
        else CreditVehicleMotion();
        CoolDown(weekend,before);
        SampleTelemetry();
        (Radio??=new(this)).AfterStep(weekend);
        if(!RimRacingMod.Audio.PitTimes || weekend.Run.Ticks==before || before!=weekend.Run.LastServiceTick)return;
        foreach(var c in weekend.Run.Cars){
            if(c.Visit is not {Service:>0} v || v.ServiceStart+v.Service!=before)continue;
            Messages.Message("RR_PitServiceTime".Translate(DriverName(weekend.Data.Seats[c.Id].Driver.Id),(v.Service/60d).ToString("F2")),RimWorld.MessageTypeDefOf.NeutralEvent,false);
        }
    }
    public override void MapComponentDraw()
    {
        if(Find.CurrentMap==map)foreach(var thing in map.listerThings.ThingsOfDef(ThingDef.Named("RR_StartGate")))if(thing is StartGate gate)gate.DrawPaint();
        if(Find.CurrentMap==map && sampledRace!=Pack)SampleTelemetry();
        DrawTrial();
        DrawPack();
        if(Find.CurrentMap==map && (Trial!=null || Pack!=null) && RimRacingMod.RaceEffects)DrawFlatRaceEffects();
        if (!active || Find.CurrentMap != map) return;
        car ??= GraphicDatabase.Get<Graphic_Single>("RimRacing/Prototype",
            ShaderDatabase.Cutout, new Vector2(1, 3), Color.white);
        Pose pose = Oval.Sample(elapsed);
        Vector3 position = map.Center.ToVector3Shifted();
        position.x += (float)pose.X;
        position.z += (float)pose.Z;
        position.y = AltitudeLayer.Pawn.AltitudeFor();
        Graphics.DrawMesh(car.MeshAt(Rot4.North), position,
            Quaternion.AngleAxis((float)pose.HeadingDegrees, Vector3.up), car.MatSingle, 0);
    }

    public override void ExposeData()
    {
        Scribe_Values.Look(ref active, "ovalActive", false);
        Scribe_Values.Look(ref elapsed, "ovalElapsedTicks", 0L);
        ExposePractice();ExposeTrial();
        ExposePack();ExposePeople();ExposePassages();
    }

    [DebugAction("RimRacing", "切换椭圆演示 / Toggle oval demo", allowedGameStates = AllowedGameStates.PlayingOnMap)]
    private static void ToggleDemo() => Find.CurrentMap.GetComponent<RaceManager>().Toggle();
}

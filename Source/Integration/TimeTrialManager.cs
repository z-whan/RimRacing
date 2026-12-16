using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed class RacingCarDef : Def
{
    public sealed class EnduranceSpec {
        public double driveForce,wheelPower,racingDrag,brakeForce,lateralGrip,downforce,maxYawRate;
    }
    public EnduranceSpec endurance,grandPrix;
    public string bodyPath="RimRacing/Sprint";
    public double mass, maximumSpeed, driveForce, brakeForce, lateralGrip, drag, downforce, maxYawRate;
    public CarSpec Spec => ForVersion(FormulaStandard.Current);
    public double wheelPower, racingDrag;
    public CarSpec ForVersion(SimulationVersion version) => version>=SimulationVersion.Endurance && (version>=SimulationVersion.GrandPrix?grandPrix??endurance:endurance) is {} e
        ? new CarSpec(defName,mass,maximumSpeed,e.driveForce,e.brakeForce,e.lateralGrip,e.racingDrag,e.downforce,e.maxYawRate){Version=version,WheelPower=e.wheelPower}
        : new CarSpec(defName, mass, maximumSpeed, driveForce, brakeForce, lateralGrip, version==SimulationVersion.Legacy || racingDrag==0 ? drag : racingDrag, downforce, maxYawRate){
        Version=version,WheelPower=wheelPower==0 || version==SimulationVersion.Legacy ? CarSpec.MigrationPower(driveForce,drag,maximumSpeed) : wheelPower
    };
    public override IEnumerable<string> ConfigErrors()
    {
        foreach (var error in base.ConfigErrors()) yield return error;
        string problem = null;
        try { ForVersion(SimulationVersion.RaceDynamics).Validate(1);ForVersion(SimulationVersion.Endurance).Validate(1);Spec.Validate(1); }
        catch (ArgumentException ex) { problem = ex.Message; }
        if (problem != null) yield return problem;
    }
}

public sealed partial class RaceManager
{
    private StartGate trialGate;
    private RacingCarDef model;
    private int savedEdge, savedSteps;
    private double savedEdgeTime;
    private long savedSignature;
    private int trialSignatureVersion;
    private SimulationVersion trialVersion;
    private string trialDriver;
    private int trialWear=-1;
    private List<double> savedSplits;
    private List<int> trialGravel;
    private HostGeometry trialGeometry;
    void ApplyTrialGravel(TrackedTrial trial){if(trialGravel!=null)trial.Gravel=Runoff.Create(trial.Plan.Track,trialGravel.Select(v=>new Cell(v>>16,v&65535)));}
    public ITrial Trial { get; private set; }
    private LineMode lineMode;
    private bool tracking, savedBlocked;
    private double savedX,savedZ,savedHeading,savedSpeed,savedProgress;
    public bool Owns(StartGate gate) => trialGate == gate && Trial != null;

    public void Begin(StartGate gate, RacingCarDef carDef, LineMode mode,int driverId=0)
    {
        if(!MayStart(gate))return;
        gate.Refresh();
        if (gate.Track == null) return;
        var trial = new TrackedTrial(RacingLine.Plan(gate.Track,carDef.Spec,mode,3),tyre:driverId<0?null:new TyreSet(),driver:driverId<0?null:DriverState.Start(DriverProfile.ForSeat(driverId),Rand.Int));
        trialGeometry=gate.CertifiedGeometry;
        trialGravel=gate.CertifiedGeometry?.Gravel?.ToList();ApplyTrialGravel(trial);
        StopPack();
        lineMode=mode;
        tracking=true;
        trialGate = gate;
        model = carDef;
        Trial = trial;
        InstallClosure(trialGeometry.Footprint());
    }

    public void Cancel(StartGate gate)
    {
        if(Practising && Owns(gate)){EndPractice();return;}
        if(OwnsPack(gate))StopPack();
        if (!Owns(gate)) return;
        OpenCourse();trialGate = null;
        trialGeometry=null;
        model = null;
        Trial = null;
    }

    private void DrawTrial()
    {
        if (Trial == null || Trial.Finished || Find.CurrentMap != map) return;
        var pose = Trial.Pose;
        var position = new Vector3((float)pose.Position.X, AltitudeLayer.Pawn.AltitudeFor(), (float)pose.Position.Z);
        car ??= GraphicDatabase.Get<Graphic_Single>("RimRacing/Prototype", ShaderDatabase.Cutout, new Vector2(1, 3), Color.white);
        var yaw = (float)(Math.Atan2(pose.Forward.X, pose.Forward.Z) * 180 / Math.PI);
        var tracked=Trial as TrackedTrial;
        if(StudioSprites.Current.Draw(StudioPaint.Model(model.defName),practiceCar?.CustomPaint??TeamRegistry.Current.DefaultPaint,tracked?.Tyre?.Compound??Compound.Medium,Practising?PackHelmet(practiceId,practiceDriver,practiceDriver?.GetUniqueLoadID()):tracked?.Driver==null?null:StudioPaint.DriverColor(tracked.Driver.Profile.Id),position,Quaternion.AngleAxis(yaw,Vector3.up),practiceCar?.SurfaceModel))return;
        Graphics.DrawMesh(car.MeshAt(Rot4.North), position, Quaternion.AngleAxis(yaw, Vector3.up), car.MatSingle, 0);
    }

    public override void FinalizeInit()
    {
        base.FinalizeInit();
        map.events.ThingDespawned+=PassageThingDespawned;
        map.events.TerrainChanged+=PassageTerrainChanged;
        map.events.BuildingSpawned+=PassageBuildingChanged;
        map.events.BuildingDespawned+=PassageBuildingChanged;
        LoadPack();
        if(quickPack is {Finished:false} || Weekend?.Active==true || gathering && clearTicks>0 && Weekend!=null)InstallClosure(ClosedPavement);
        try{RestoreTrial();}
        catch(Exception ex) when(Practising){Log.Warning("[RimRacing] Practice restore aborted: "+ex);}
        if(Practising && Trial==null)EndPractice();
    }
    void RestoreTrial(){
        if (trialGate == null || model == null) return;
        if(Practising)ValidatePracticeRestore();
        trialGate.Refresh();
        if ((trialGeometry!=null || trialGate.Track!=null) && Enum.IsDefined(trialVersion))
        {
            var spec=Practising && practiceSpec!=null?System.Text.Json.JsonSerializer.Deserialize<FrozenCar>(practiceSpec).Thaw(trialVersion):model.ForVersion(trialVersion);
            var track=trialGeometry==null?trialGate.HistoricalRestoreTrack():null;
            if(trialGeometry!=null && trialGeometry.Inspect(map,out var blocked) && !blocked)
                track=RestoreCourse(trialGeometry)?.Track;
            if(track==null){if(Practising)Log.Warning("RimRacing: practice surface unavailable during restore");trialGate=null;model=null;Messages.Message("RR_TrialChanged".Translate(),RimWorld.MessageTypeDefOf.NeutralEvent,false);return;}
            var plan = tracking ? RacingLine.Plan(track,spec,lineMode,3) : new SpeedPlan(track,spec,3);
            if (trialSignatureVersion==2?plan.TrialSignature()==savedSignature:trialSignatureVersion==0 && plan.Signature()==savedSignature)
            {
                if(tracking)
                {
                    DriverState driver=null;
                    if(trialDriver!=null){
                        try{driver=System.Text.Json.JsonSerializer.Deserialize<DriverState>(trialDriver);}
                        catch(System.Text.Json.JsonException){ }
                        if(driver?.Valid()!=true || Practising && driver.Profile.Id!=practiceId){
                            if(Practising)Log.Warning("RimRacing: invalid saved practice driver");
                            trialGate=null;model=null;
                            Messages.Message("RR_TrialChanged".Translate(),RimWorld.MessageTypeDefOf.NeutralEvent,false);
                            return;
                        }
                    }
                    var trial=new TrackedTrial(plan,driver:driver,tyre:trialWear<0?null:new TyreSet{Used=trialWear});
                    ApplyTrialGravel(trial);
                    trial.Restore(savedX,savedZ,savedHeading,savedSpeed,savedProgress,savedSteps,savedBlocked,savedSplits ?? new());
                    Trial=trial;
                }
                else
                {
                    var trial=new TimeTrial(plan);
                    trial.Restore(savedEdge,savedEdgeTime,savedSteps,savedSplits ?? new());
                    Trial=trial;
                }
                if(!Trial.Finished)InstallClosure(trialGeometry?.Footprint()??trialGate.CertifiedGeometry.Footprint());
                return;
            }
        }
        if(Practising)Log.Warning("RimRacing: practice plan signature changed during restore");
        trialGate = null;
        trialGeometry=null;
        model = null;
        Messages.Message("RR_TrialChanged".Translate(), RimWorld.MessageTypeDefOf.NeutralEvent, false);
    }

    private void ExposeTrial()
    {
        if (Scribe.mode == LoadSaveMode.Saving && Trial != null)
        {
            if(Trial is TrackedTrial drive)
            {
                trialWear=drive.Tyre?.Used??-1;
                trialDriver=drive.Driver==null?null:System.Text.Json.JsonSerializer.Serialize(drive.Driver);
                savedX=drive.Position.X; savedZ=drive.Position.Z; savedHeading=drive.Heading;
                savedSpeed=drive.Speed; savedProgress=drive.Distance; savedBlocked=drive.Blocked;
            }
            else if(Trial is TimeTrial legacy)
            {
                savedEdge=legacy.Edge; savedEdgeTime=legacy.EdgeTime;
            }
            savedSteps = Trial.Steps;
            savedSplits = Trial.Splits.ToList();
            trialVersion=Trial.Plan.Car.Version;
            trialSignatureVersion=2;
            savedSignature = Trial.Plan.TrialSignature();
        }
        string geometry=Scribe.mode==LoadSaveMode.Saving && Trial!=null && trialGeometry!=null?
            System.Text.Json.JsonSerializer.Serialize(trialGeometry):null;
        Scribe_Values.Look(ref geometry,"rrTrialHostGeometry");
        if(Scribe.mode==LoadSaveMode.LoadingVars){
            try{trialGeometry=geometry==null?null:System.Text.Json.JsonSerializer.Deserialize<HostGeometry>(geometry);}
            catch(System.Text.Json.JsonException ex) when(Practising){trialGeometry=null;Log.Warning("[RimRacing] Invalid practice geometry: "+ex.Message);}
        }
        Scribe_Values.Look(ref trialWear,"rrTrialTyreWear",-1);
        Scribe_Values.Look(ref trialDriver,"rrDriver");
        Scribe_References.Look(ref trialGate, "rrTrialGate");
        Scribe_Values.Look(ref tracking,"rrTracking");
        Scribe_Values.Look(ref lineMode,"rrLineMode");
        Scribe_Values.Look(ref savedX,"rrDriveX");
        Scribe_Values.Look(ref savedZ,"rrDriveZ");
        Scribe_Values.Look(ref savedHeading,"rrHeading");
        Scribe_Values.Look(ref savedSpeed,"rrSpeed");
        Scribe_Values.Look(ref savedProgress,"rrProgress");
        Scribe_Values.Look(ref savedBlocked,"rrBlocked");
        Scribe_Defs.Look(ref model, "rrTrialModel");
        Scribe_Values.Look(ref savedEdge, "rrTrialEdge");
        Scribe_Values.Look(ref savedEdgeTime, "rrTrialEdgeTime");
        Scribe_Values.Look(ref savedSteps, "rrTrialSteps");
        Scribe_Values.Look(ref trialVersion,"rrTrialSimulation",SimulationVersion.Legacy);
        Scribe_Values.Look(ref trialSignatureVersion,"rrTrialSignatureVersion");
        Scribe_Values.Look(ref savedSignature, "rrTrialSignature");
        Scribe_Collections.Look(ref trialGravel,"rrTrialGravel",LookMode.Value);
        Scribe_Collections.Look(ref savedSplits, "rrTrialSplits", LookMode.Value);
    }
}

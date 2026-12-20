using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using RimRacing.Core;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimRacing.Integration;

public sealed partial class RaceManager {
    GarageCar practiceCar;
    Pawn practiceDriver;
    string practiceCourse,practiceSpec;
    int practiceId=-1,practiceWait;
    double practiceDistance,practiceLearning;
    bool practiceCreditsExperience=true;
    IntVec3 practiceCell;
    internal bool Practising=>practiceId>=0;
    internal bool PracticeLock(GarageCar car)=>Practising && practiceCar==car;
    internal void PracticeMenu(StartGate gate){
        var cars=Entries().Where(c=>!c.Locked).ToArray();
        var drivers=map.mapPawns.FreeColonistsSpawned.Where(p=>Eligible(p) && ColonyDrivers.CanDrive(p) && !OnDuty(p)).ToArray();
        if(drivers.Length==0 || cars.Length==0){Messages.Message("RR_NoPracticePair".Translate(),gate,MessageTypeDefOf.RejectInput,false);return;}
        Find.WindowStack.Add(new PracticeSetup(this,gate,drivers,cars));
    }
    internal bool StartPractice(StartGate gate,Pawn pawn,GarageCar vehicle,bool fresh=false){
        if(!MayStart(gate) || !Eligible(pawn) || !ColonyDrivers.CanDrive(pawn) || OnDuty(pawn) ||
            vehicle?.Spawned!=true || vehicle.Map!=map || vehicle.TeamId!=ColonyTeam.Id || vehicle.Locked)return false;
        gate.Refresh();
        if(gate.Track==null || gate.Error!=null || gate.CertifiedGeometry==null)return false;
        var cell=HoldingCells(vehicle,gate).FirstOrDefault(c=>SafeHolding(pawn,c),IntVec3.Invalid);
        if(!cell.IsValid)return false;
        var spec=vehicle.EntrySpec;
        var profile=ColonyDrivers.Body(pawn,ColonyDrivers.Permanent(pawn,gate.CourseKey,gate.FraId),out _);
        var frozen=RestoreCourse(gate.CertifiedGeometry);
        if(frozen==null)return false;
        var trial=new TrackedTrial(RacingLine.Plan(frozen.Track,spec,LineMode.MinimumTime,3),
            driver:DriverState.Start(profile,Rand.Int),tyre:new TyreSet{Used=fresh?0:vehicle.PracticeWear});
        StopPack();
        practiceId=profile.Id;practiceDriver=pawn;practiceCar=vehicle;practiceCourse=gate.CourseKey;
        practiceSpec=JsonSerializer.Serialize(FrozenCar.From(spec));practiceLearning=ColonyDrivers.Learning(pawn);
        practiceCreditsExperience=RacePlaySettings.Current?.PracticeExperience??true;
        practiceCell=cell;practiceDistance=0;practiceWait=0;
        trialGate=gate;trialGeometry=gate.CertifiedGeometry;model=vehicle.Chassis;lineMode=LineMode.MinimumTime;tracking=true;
        trialGravel=trialGeometry.Gravel?.ToList();ApplyTrialGravel(trial);Trial=trial;
        InstallClosure(trialGeometry.Footprint());
        if(!pawn.CanReach(cell,PathEndMode.OnCell,Danger.None)){
            practiceCell=cell=HoldingCells(vehicle,gate).FirstOrDefault(c=>SafeHolding(pawn,c),IntVec3.Invalid);
            if(!cell.IsValid){EndPractice();return false;}
        }
        if(pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RR_DriveSeat"),cell)))return true;
        EndPractice();return false;
    }
    void PracticeTick(){
        if(Trial is not TrackedTrial trial || trialGate?.Spawned!=true || practiceCar?.Spawned!=true ||
            practiceCar.TeamId!=ColonyTeam.Id || !Eligible(practiceDriver) || !ColonyDrivers.CanDrive(practiceDriver) ||
            practiceDriver.CurJobDef?.defName!="RR_DriveSeat" || Find.TickManager.TicksGame%60==0 && GenHostility.AnyHostileActiveThreatToPlayer(map)){
            EndPractice();return;
        }
        if(practiceDriver.Position!=practiceCell || TrackOccupied(practiceWait%120==0)){
            if(++practiceWait>=2500)EndPractice();
            return;
        }
        practiceWait=0;
        if(!practiceDriver.health.hediffSet.HasHediff(Cockpit))practiceDriver.health.AddHediff(Cockpit);
        DrivingJoy(practiceDriver);
        var before=trial.Position;trial.Step();
        var distance=(trial.Position-before).Norm;
        practiceCar.Drive(distance,trial.Plan.Car.Crew);practiceCar.PracticeWear=trial.Tyre.Used;
        if(trial.Plan.Track.Fits(trial.Position,trial.Forward))practiceDistance+=distance;
        if(trial.Finished || trial.Blocked)EndPractice();
    }
    internal void EndPractice(){
        if(!Practising)return;
        var id=practiceId;practiceId=-1;
        if(practiceCreditsExperience){
            var book=Current.Game.GetComponent<ColonyDrivers>();
            bool matchesDriver=practiceDriver==null || book.ProfileId(practiceDriver)==id;
            if(matchesDriver && practiceCourse!=null && double.IsFinite(practiceDistance) && practiceDistance>=0 && practiceDistance<long.MaxValue &&
                double.IsFinite(practiceLearning) && practiceLearning is >=0 and <=DriverExperience.MaxLearning)
                book.Experience(id).Credit(practiceCourse,(long)Math.Round(practiceDistance),0,practiceLearning);
            else Log.Warning("[RimRacing] Discarded invalid practice mileage for driver "+id);
        }
        Release(new RaceMember{Pawn=practiceDriver,Id=id});OpenCourse();
        practiceCar=null;practiceDriver=null;practiceSpec=null;practiceCourse=null;
        Trial=null;trialGate=null;trialGeometry=null;model=null;
    }
    void ValidatePracticeRestore(){
        if(!tracking || trialGeometry==null || practiceSpec==null || practiceCourse==null || trialDriver==null ||
            !Eligible(practiceDriver) || !ColonyDrivers.Fit(practiceDriver) ||
            practiceId!=Current.Game.GetComponent<ColonyDrivers>().ProfileId(practiceDriver) ||
            practiceCar?.Spawned!=true || practiceCar.Map!=map || practiceCar.TeamId!=ColonyTeam.Id)
            throw new System.IO.InvalidDataException("Invalid practice entry");
        if(!double.IsFinite(savedX) || !double.IsFinite(savedZ) || !double.IsFinite(savedHeading) ||
            !double.IsFinite(savedSpeed) || savedSpeed<0 || !double.IsFinite(savedProgress) || savedSteps<0 ||
            !double.IsFinite(practiceDistance) || practiceDistance<0 || trialWear<0 || trialWear>TyreSet.WearLimit(trialVersion) ||
            savedSplits?.Any(t=>!double.IsFinite(t) || t<0)==true)
            throw new System.IO.InvalidDataException("Invalid practice motion");
    }
    void ExposePractice(){
        Scribe_References.Look(ref practiceCar,"rrPracticeCar");Scribe_References.Look(ref practiceDriver,"rrPracticeDriver");
        Scribe_Values.Look(ref practiceId,"rrPracticeDriverId",-1);Scribe_Values.Look(ref practiceWait,"rrPracticeWait");
        Scribe_Values.Look(ref practiceCourse,"rrPracticeCourse");Scribe_Values.Look(ref practiceCell,"rrPracticeCell");
        Scribe_Values.Look(ref practiceSpec,"rrPracticeSpec");Scribe_Values.Look(ref practiceLearning,"rrPracticeLearning");
        Scribe_Values.Look(ref practiceDistance,"rrPracticeDistance");
        Scribe_Values.Look(ref practiceCreditsExperience,"rrPracticeCreditsExperience",true);
    }
}


internal sealed class PracticeSetup : PitWallWindow {
    readonly RaceManager manager;
    readonly StartGate gate;
    readonly Pawn[] drivers;
    readonly GarageCar[] cars;
    int driver,car;
    bool fresh;
    internal PracticeSetup(RaceManager manager,StartGate gate,Pawn[] drivers,GarageCar[] cars){
        this.manager=manager;this.gate=gate;this.drivers=drivers;this.cars=cars;
        draggable=true;doCloseX=true;
    }
    public override UnityEngine.Vector2 InitialSize=>new(390,211);
    public override void DoWindowContents(UnityEngine.Rect r){
        RaceUI.WindowHeader(new(0,0,r.width,36),"RR_FreePractice".Translate());
        void Pick(int y,string label,string value,System.Action next){
            RaceUI.Label(new(12,y,102,30),label,RaceUI.Muted);
            if(RaceUI.Button(new(115,y,r.width-127,30),value))next();
        }
        Pick(43,"RR_Driver".Translate(),drivers[driver].LabelShortCap,()=>driver=(driver+1)%drivers.Length);
        Pick(79,RaceUI.T("Car"),cars[car].VehicleName,()=>{car=(car+1)%cars.Length;fresh=false;});
        Pick(115,RaceUI.T("Tyre"),fresh?"RR_FreshPracticeTyres".Translate():"RR_PracticeTyres".Translate(Math.Max(0,1-cars[car].PracticeWear/1e9).ToString("P0")),()=>fresh=!fresh && cars[car].PracticeWear>0);
        if(RaceUI.Button(new(r.width-145,164,133,32),"Confirm".Translate(),RaceUI.Style.Primary)){
            if(gate.Spawned && manager.StartPractice(gate,drivers[driver],cars[car],fresh))Close();
            else Messages.Message("RR_NoPracticePair".Translate(),MessageTypeDefOf.RejectInput,false);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimRacing.Integration;

public sealed partial class GarageCar
{
    internal const int ServiceTicks=600,FitTicks=1200;
    internal const string RepairJob="RR_ServiceCar",PowerJob="RR_FitPower",AeroJob="RR_FitAero";
    internal static ThingDef ServiceKit=>ThingDef.Named("RR_ServiceKit");
    private List<string> serviceOrders=new();
    internal IReadOnlyList<string> ServiceOrders=>serviceOrders;
    internal IEnumerable<Thing> ServiceKits=>Map.listerThings.ThingsOfDef(ServiceKit);
    internal int KitCount=>Spawned?ServiceKits.Where(t=>!t.IsForbidden(Faction.OfPlayer)).Sum(t=>t.stackCount):0;
    internal double Metres,ServicedAt;
    internal double Condition=>VehicleCare.Condition(Metres,ServicedAt);
    internal int PowerLevel;
    internal bool Power=>PowerLevel>0;
    internal bool Aero; // Legacy package until the first physical wing exchange.
    internal WingSetup Setup {get;private set;}
    internal void CycleSetup(){if(RacingGarage.CanEngineer(this))Setup=(WingSetup)(((int)Setup+1)%3);}
    internal CarSpec EntrySpec=>Configured(PowerLevel,Front,Rear,Aero);
    internal bool MayFit=>RacingGarage.CanEngineer(this) && RacingGarage.Researched(RacingGarage.PartsTech);
    internal bool Needs(string operation)=>operation switch{
        RepairJob=>Metres>ServicedAt,_=>MayFit && CanInstall(operation)
    };
    internal bool CanService=>Spawned && Faction==Faction.OfPlayer && !Locked;
    internal bool HasServiceOrder(string operation)=>serviceOrders.Contains(operation);
    internal Pawn ServiceWorker(string operation=null)=>Map?.mapPawns.AllPawnsSpawned.FirstOrDefault(p=>
        p.CurJob?.targetA.Thing==this && p.jobs.curDriver is ServiceCarJob && (operation==null || Operation(p.CurJob)==operation));
    internal int PracticeWear;
    internal bool Locked=>Map?.GetComponent<RaceManager>().PracticeLock(this)==true || Map?.GetComponent<RaceManager>().Weekend is RaceWeekend w &&
        w.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted) && w.Data.Seats.Any(s=>s.VehicleId==VehicleId) ||
        Map?.IsPlayerHome==true && (LocalMeetSite.Claim(VehicleId)!=null || AwayVenue.Claim(this)!=null);
    private string MaintenanceLabel=>"RR_Condition".Translate((Metres/1000).ToString("F2"),Condition.ToString("P1"));
    private void ExposeMaintenance(){
        Scribe_Values.Look(ref PracticeWear,"rrPracticeTyreWear");
        bool oldPower=false;
        if(Scribe.mode==LoadSaveMode.LoadingVars)Scribe_Values.Look(ref oldPower,"rrPower");
        Scribe_Values.Look(ref PowerLevel,"rrPowerLevel",-1);
        if(Scribe.mode==LoadSaveMode.LoadingVars)PowerLevel=CarDevelopment.MigratePower(PowerLevel,oldPower);
        ExposeParts();
        Scribe_Values.Look(ref Aero,"rrAero");
        var setup=Setup;Scribe_Values.Look(ref setup,"rrWing");Setup=setup;
        long distance=BitConverter.DoubleToInt64Bits(Metres),service=BitConverter.DoubleToInt64Bits(ServicedAt);
        Scribe_Values.Look(ref distance,"rrOdometerBits");Scribe_Values.Look(ref service,"rrServiceBits");
        Scribe_Collections.Look(ref serviceOrders,"rrServiceOrders",LookMode.Value);
        serviceOrders??=new();
        if(Scribe.mode==LoadSaveMode.LoadingVars){
            serviceOrders.RemoveAll(op=>op==PowerJob || op==AeroJob);
            Metres=BitConverter.Int64BitsToDouble(distance);ServicedAt=BitConverter.Int64BitsToDouble(service);
        }
    }
    internal Command_Action RepairCommand(){
        var cmd=RaceUI.Command("RR_Service".Translate(),RaceUI.Icon("Service"),()=>OrderService(RepairJob));cmd.defaultDesc="RR_ServiceHelp".Translate();
        if(HasServiceOrder(RepairJob) || ServiceWorker(RepairJob)!=null)cmd.Disable("RR_ServiceAlreadyOrdered".Translate());
        else if(!CanService || !Needs(RepairJob))cmd.Disable(Locked?"RR_CarLocked".Translate():"RR_NoWear".Translate());
        return cmd;
    }
    internal void OrderService(string operation){
        if(CanService && Needs(operation) && !serviceOrders.Any(op=>Slot(op)==Slot(operation)) && ServiceWorker(operation)==null)
            serviceOrders.Add(operation);
    }
    internal void CancelService(string operation){
        if(!serviceOrders.Remove(operation))return;
        ServiceWorker(operation)?.jobs.EndCurrentJob(JobCondition.InterruptForced,startNewJob:false);
    }
    internal void CompleteService(string operation){
        if(operation==RepairJob)ServicedAt=Metres;
        serviceOrders.Remove(operation);
    }
}

public sealed class WorkGiver_ServiceCar : WorkGiver_Scanner
{
    public override PathEndMode PathEndMode=>PathEndMode.Touch;
    public override ThingRequest PotentialWorkThingRequest=>ThingRequest.ForGroup(ThingRequestGroup.BuildingArtificial);
    public override IEnumerable<Thing> PotentialWorkThingsGlobal(Pawn pawn)=>pawn.Map.listerBuildings.allBuildingsColonist
        .OfType<GarageCar>().Where(car=>car.ServiceOrders.Count>0);
    public override bool ShouldSkip(Pawn pawn,bool forced=false)=>pawn.Map.GetComponent<RaceManager>().OnDuty(pawn);

    public override bool HasJobOnThing(Pawn pawn,Thing t,bool forced=false)=>FindWork(pawn,t).kit!=null;
    public override Job JobOnThing(Pawn pawn,Thing t,bool forced=false){
        var (operation,kit)=FindWork(pawn,t);
        if(kit==null)return null;
        var job=JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed(operation==GarageCar.RepairJob?operation:GarageCar.InstallJob),t,kit);
        job.count=1;
        job.workGiverDef=def;
        return job;
    }
    private (string operation,Thing kit) FindWork(Pawn pawn,Thing thing){
        if(thing is not GarageCar car || car.ServiceOrders.Count==0 || !car.CanService || car.IsForbidden(pawn) ||
            !pawn.CanReserveAndReach(car,PathEndMode.Touch,Danger.Some))return default;
        foreach(var op in car.ServiceOrders.Where(car.Needs)){
            var part=car.Map.listerThings.ThingsOfDef(GarageCar.Material(op))
                .Where(t=>!t.IsForbidden(pawn) && pawn.CanReserveAndReach(t,PathEndMode.ClosestTouch,Danger.Some,1,1))
                .MinBy(t=>t.Position.DistanceToSquared(pawn.Position));
            if(part!=null)return (op,part);
        }
        return default;
    }
}

public sealed class ServiceCarJob : JobDriver
{
    public override bool TryMakePreToilReservations(bool error){
        if(!pawn.Reserve(job.targetA,job,1,-1,null,error))return false;
        if(pawn.Reserve(job.targetB,job,1,1,null,error))return true;
        pawn.Map.reservationManager.Release(job.targetA,pawn,job);
        return false;
    }
    private bool CanFinish(GarageCar car)=>car.CanService && car.Map==pawn.Map && !car.IsForbidden(pawn) &&
        pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) &&
        GarageCar.Operation(job) is string op && car.Needs(op) && (car.HasServiceOrder(op) || op==GarageCar.RepairJob && job.workGiverDef==null);
    protected override IEnumerable<Toil> MakeNewToils(){
        this.FailOn(()=>job.targetA.Thing is not GarageCar car || !CanFinish(car));
        yield return Toils_Goto.GotoThing(TargetIndex.B,PathEndMode.ClosestTouch).FailOnForbidden(TargetIndex.B);
        yield return Toils_Haul.StartCarryThing(TargetIndex.B);
        yield return Toils_Goto.GotoThing(TargetIndex.A,PathEndMode.Touch);
        yield return Toils_General.Wait(job.def.defName==GarageCar.RepairJob?GarageCar.ServiceTicks:GarageCar.FitTicks,TargetIndex.A)
            .WithProgressBarToilDelay(TargetIndex.A).FailOnCannotTouch(TargetIndex.A,PathEndMode.Touch);
        var finish=ToilMaker.MakeToil();
        finish.initAction=()=>{
            var kit=pawn.carryTracker.CarriedThing;
            var op=GarageCar.Operation(job);
            if(op==null || kit!=job.targetB.Thing || kit?.def!=GarageCar.Material(op)){EndJobWith(JobCondition.Incompletable);return;}
            var car=(GarageCar)job.targetA.Thing;
            if(!CanFinish(car)){EndJobWith(JobCondition.Incompletable);return;}
            if(!car.SettlePart(op,kit,pawn)){EndJobWith(JobCondition.Incompletable);return;}
            car.CompleteService(op);
        };
        yield return finish;
    }
}

public sealed partial class RaceManager
{
    private GarageCar[] odometerCars;
    private V[] previous;
    private void BindOdometers(){
        odometerCars=null;
        if(Weekend==null)return;
        var owned=OdometerSource().ToDictionary(c=>c.VehicleId);
        odometerCars=Weekend.Data.Seats.Select(s=>s.VehicleId!=null && owned.TryGetValue(s.VehicleId,out var car)?car:null).ToArray();
        previous=new V[odometerCars.Length];
    }
    private void SampleVehiclePositions(){
        if(odometerCars==null)return;
        for(int i=0;i<odometerCars.Length;i++)if(odometerCars[i]!=null)previous[i]=Pack.Cars[i].Pose.P;
    }
    private void CreditVehicleMotion(){
        if(odometerCars==null)return;
        for(int i=0;i<odometerCars.Length;i++)if(odometerCars[i]!=null)
            odometerCars[i].Metres+=(Pack.Cars[i].Pose.P-previous[i]).Norm;
    }
}

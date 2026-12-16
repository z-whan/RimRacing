using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimRacing.Integration;

public sealed partial class GarageCar : IThingHolder
{
    internal const string InstallJob="RR_InstallComponent", Unit="RR_PowerUnitKit";
    internal static readonly string[] FrontParts={"RR_Cascade","RR_Blade","RR_Sweep"};
    internal static readonly string[] RearParts={"RR_Highline","RR_Arc"};
    internal static readonly string[] UnitParts={Unit};
    ThingOwner<Thing> parts;
    internal int Front {get;private set;}
    internal int Rear {get;private set;}
    internal string SurfaceModel {get;private set;}
    public ThingOwner GetDirectlyHeldThings()=>parts;
    public void GetChildHolders(List<IThingHolder> list)=>ThingOwnerUtility.AppendThingHoldersFromThings(list,parts);
    internal static string Slot(string op)=>Array.IndexOf(FrontParts,op)>=0?"front":Array.IndexOf(RearParts,op)>=0?"rear":op;
    internal static ThingDef Material(string op)=>op==RepairJob?ServiceKit:Conversion(op)>=0?ThingDefOf.ComponentIndustrial:ThingDef.Named(op);
    internal static string Operation(Job job)=>job?.def.defName switch {
        InstallJob=>job.targetB.Thing?.def.defName,RepairJob=>RepairJob,string op when Conversion(op)>=0=>op,_=>null
    };
    internal bool CanInstall(string op)=>Slot(op) switch {
        "front"=>op!=FrontParts[Front-1],"rear"=>op!=RearParts[Rear-1],Unit=>PowerLevel<PowerLimit,_=>CanConvert(Conversion(op))
    };
    internal CarSpec Configured(int level,int front,int rear,bool legacy)=>EngineerSpec(Chassis.Spec,level,front,rear,legacy);
    internal CarSpec Preview(string op)=>Configured(PowerLevel+(op==Unit?1:0),
        Slot(op)=="front"?Array.IndexOf(FrontParts,op)+1:Front,
        Slot(op)=="rear"?Array.IndexOf(RearParts,op)+1:Rear,Aero && op==Unit);
    internal int Available(string op)=>Map.listerThings.ThingsOfDef(Material(op)).Where(t=>!t.IsForbidden(Faction.OfPlayer)).Sum(t=>t.stackCount);
    public override void PostMake(){base.PostMake();EnsureParts();}
    void EnsureParts(){
        if(parts==null){
            var (f,r)=CarDevelopment.Standard(Chassis.defName);
            parts=new(this,false,LookMode.Deep);
            parts.TryAdd(ThingMaker.MakeThing(Material(FrontParts[f-1])),false);
            parts.TryAdd(ThingMaker.MakeThing(Material(RearParts[r-1])),false);
        }
        SyncParts();
    }
    void SyncParts(){
        Front=1+Array.FindIndex(FrontParts,id=>parts.Any(t=>t.def.defName==id));
        Rear=1+Array.FindIndex(RearParts,id=>parts.Any(t=>t.def.defName==id));
        var model=StudioPaint.Model(Chassis.defName);
        SurfaceModel=(Front,Rear)==CarDevelopment.Standard(model)?model:$"{model}-F{Front}R{Rear}";
    }
    void ExposeParts(){
        Scribe_Deep.Look(ref parts,"rrInstalledParts",this);
        if(Scribe.mode==LoadSaveMode.PostLoadInit)EnsureParts();
    }
    public override void Destroy(DestroyMode mode=DestroyMode.Vanish){
        var map=MapHeld;
        var origin=PositionHeld;
        base.Destroy(mode);
        if(parts==null || map==null || !origin.InBounds(map))return;
        if(parts.TryDropAll(origin,map,ThingPlaceMode.Near))return;
        // Near placement may reject a crowded room. The demolished chassis
        // has vacated its cell; spawn each remaining non-stackable wing there.
        foreach(var wing in parts.ToArray()){
            parts.Remove(wing);
            GenSpawn.Spawn(wing,origin,map);
        }
    }
    internal bool SettlePart(string op,Thing item,Pawn pawn){
        if(Conversion(op) is int index && index>=0){
            if(!CanConvert(index) || item.stackCount<PartsNeeded(op))return false;
            item.SplitOff(PartsNeeded(op)).Destroy();
            if(index==0)spring++;else if(index==1)brakes++;else gearbox++;
            return true;
        }
        if(op==RepairJob || op==Unit){
            item.SplitOff(1).Destroy();
            if(op==Unit)PowerLevel++;
            return true;
        }
        var old=parts.Single(t=>Slot(t.def.defName)==Slot(op));
        var carry=item.holdingOwner;
        if(carry==null || carry.TryTransferToContainer(item,parts,1,out var fitted,false)!=1)return false;
        if(!parts.TryDrop(old,pawn.Position,Map,ThingPlaceMode.Near,out _)){
            parts.TryTransferToContainer(fitted,carry,false);
            return false;
        }
        Aero=false;
        SyncParts();
        return true;
    }
}

public sealed class RacingComponent : ThingWithComps
{
    public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Pawn pawn){
        foreach(var option in base.GetFloatMenuOptions(pawn))yield return option;
        if(!Spawned || pawn.Map!=Map || !pawn.IsColonistPlayerControlled)yield break;
        string op=def.defName;
        foreach(var car in Map.listerBuildings.allBuildingsColonist.OfType<GarageCar>()){
            string label="RR_InstallOnCar".Translate(LabelCap,car.VehicleName);
            string reason=car.Locked?"RR_CarLocked".Translate():!car.MayFit?"RR_BayPartsRequired".Translate():
                !car.CanInstall(op)?"RR_Installed".Translate():
                car.ServiceOrders.Any(s=>GarageCar.Slot(s)==GarageCar.Slot(op) && s!=op) || car.ServiceWorker()!=null?"RR_ServiceAlreadyOrdered".Translate():
                pawn.WorkTypeIsDisabled(WorkTypeDefOf.Crafting) || !pawn.health.capacities.CapableOf(PawnCapacityDefOf.Manipulation) ||
                Map.GetComponent<RaceManager>().OnDuty(pawn)?"RR_WorkerUnavailable".Translate():
                this.IsForbidden(pawn) || car.IsForbidden(pawn) || !pawn.CanReserveAndReach(this,PathEndMode.ClosestTouch,Danger.Some,1,1) ||
                !pawn.CanReserveAndReach(car,PathEndMode.Touch,Danger.Some)?"RR_PartUnreachable".Translate():null;
            if(reason!=null){yield return new FloatMenuOption(label+" ("+reason+")",null);continue;}
            yield return new FloatMenuOption(label,()=>{
                if(!Spawned || !car.CanService || !car.Needs(op))return;
                car.OrderService(op);
                if(!car.HasServiceOrder(op))return;
                var job=JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed(GarageCar.InstallJob),car,this);
                job.count=1;
                var giver=DefDatabase<WorkGiverDef>.GetNamed("RR_DoCarService");
                job.workGiverDef=giver;
                pawn.jobs.TryTakeOrderedJobPrioritizedWork(job,giver.Worker,car.Position);
            });
        }
    }
}

using System;
using System.Linq;
using System.Collections.Generic;
using Verse;
using Verse.AI;
using Verse.Sound;
using RimWorld;
namespace RimRacing.Integration;

// The same ship owns its passengers and full building instances in flight and while parked.
public sealed class FraShuttle : Building,IThingHolder {
    ThingOwner<Thing> cargo;
    List<int> ids=new(),maps=new();
    List<IntVec3> berths=new();
    bool unloadFaultReported;
    internal const int ApproachTicks=90;
    int landingMap=-1,touchdown;
    IntVec3 pad=IntVec3.Invalid;
    internal bool Approaching=>landingMap>=0;
    public FraShuttle(){cargo=new(this,false,LookMode.Deep){dontTickContents=true};}
    public ThingOwner GetDirectlyHeldThings()=>cargo;
    public void GetChildHolders(List<IThingHolder> list)=>ThingOwnerUtility.AppendThingHoldersFromThings(list,cargo);
    internal T FindAsset<T>(int id) where T:Thing=>cargo.OfType<T>().FirstOrDefault(t=>t.thingIDNumber==id);
    internal AwayVenue Venue{get{
        var all=Verse.Find.WorldObjects.AllWorldObjects;
        for(int i=0;i<all.Count;i++)if(all[i] is AwayVenue v && v.Ship==this)return v;
        return null;
    }}
    public override AcceptanceReport DeconstructibleBy(Faction faction)=>false;
    public override IEnumerable<Gizmo> GetGizmos(){
        foreach(var g in base.GetGizmos())yield return g;
        if(Venue is {} v)foreach(var g in v.ShuttleGizmos())yield return g;
    }
    public override string GetInspectString(){
        var text=base.GetInspectString();var trip=Venue?.ShuttleInspect();
        return string.IsNullOrEmpty(trip)?text:string.IsNullOrEmpty(text)?trip:text+"\n"+trip;
    }
    internal void Board(Thing t){
        var map=t.Map;var pos=t.Position;
        if(t is Pawn p)p.jobs.StopAll();
        t.DeSpawn();
        if(!cargo.TryAdd(t,false)){GenSpawn.Spawn(t,pos,map,t.Rotation);throw new InvalidOperationException("FRA shuttle refused asset");}
        if(t is Pawn)SoundDef.Named("Shuttle_PawnLoaded").PlayOneShot(new TargetInfo(pos,map));
        if(!ids.Contains(t.thingIDNumber)){ids.Add(t.thingIDNumber);maps.Add(map.uniqueID);berths.Add(pos);}
    }
    internal bool HasPassenger(int id)=>cargo.Any(t=>t is Pawn p && p.thingIDNumber==id || t is Corpse c && c.InnerPawn.thingIDNumber==id);
    internal bool RecoverHeld(Thing thing)=>thing.holdingOwner!=null && cargo.TryAddOrTransfer(thing,false);
    internal void HealthTick(){
        for(int i=cargo.Count-1;i>=0;i--)if(i<cargo.Count && cargo[i] is Pawn p && !p.Dead){
            p.health.HealthTick();
            if(!p.Dead && (Verse.Find.TickManager.TicksGame+p.thingIDNumber)%15==0)p.health.HealthTickInterval(15);
        }
    }
    internal bool TryLandAtHome(){
        var home=Verse.Find.Maps.FirstOrDefault(m=>m.IsPlayerHome && maps.Contains(m.uniqueID))??Verse.Find.AnyPlayerHomeMap;
        if(home==null)return false;
        int i=maps.IndexOf(home.uniqueID);
        var origin=i>=0 && i<berths.Count && berths[i].InBounds(home)?berths[i]:home.Center;
        return TryLand(home,origin);
    }
    internal bool TryLand(Map home,IntVec3 origin){
        bool Fits(IntVec3 p)=>GenAdj.OccupiedRect(p,Rot4.North,def.size).Cells.All(c=>
            c.InBounds(home) && c.Standable(home) && c.GetEdifice(home)==null && !c.Roofed(home) && !berths.Contains(c) && c.GetTerrain(home).defName is not ("RR_Asphalt" or "RR_PitAsphalt"))
            && !GenSpawn.WouldWipeAnythingWith(p,Rot4.North,def,home,_=>true);
        pad=GenRadial.RadialCellsAround(origin,35,true).FirstOrDefault(Fits,IntVec3.Invalid);
        if(!pad.IsValid)pad=home.AllCells.FirstOrDefault(Fits,IntVec3.Invalid);
        if(!pad.IsValid)return false;
        landingMap=home.uniqueID;touchdown=Verse.Find.TickManager.TicksGame+ApproachTicks;
        SkyfallerMaker.SpawnSkyfaller(ThingDef.Named("RR_ShuttleIncoming"),pad,home);
        return true;
    }
    internal void CancelApproach()=>landingMap=-1;
    internal bool TouchDown(){
        if(Verse.Find.TickManager.TicksGame<touchdown)return false;
        var map=Verse.Find.Maps.FirstOrDefault(m=>m.uniqueID==landingMap);
        landingMap=-1;
        if(map==null)return false;
        if(GenAdj.OccupiedRect(pad,Rot4.North,def.size).Cells.Any(c=>!c.Standable(map) || c.GetEdifice(map)!=null || c.Roofed(map)) ||
            GenSpawn.WouldWipeAnythingWith(pad,Rot4.North,def,map,_=>true)){
            TryLand(map,pad);return false;
        }
        GenSpawn.Spawn(this,pad,map);return true;
    }
    internal void TakeOff(){
        var map=Map;var origin=Position;
        DeSpawn();
        SkyfallerMaker.SpawnSkyfaller(ThingDef.Named("RR_ShuttleLeaving"),origin,map);
    }
    internal bool Unload(){
        foreach(var t in cargo.ToArray()){
            var original=t is Corpse corpse?(Thing)corpse.InnerPawn:t;
            int i=ids.IndexOf(original.thingIDNumber);
            var home=i<0 || i>=maps.Count?null:Verse.Find.Maps.FirstOrDefault(m=>m.uniqueID==maps[i]);
            home??=Verse.Find.AnyPlayerHomeMap;
            if(home==null)continue;
            if(Spawned && (t is Pawn or Corpse))home=Map;
            var center=Spawned && home==Map && (t is Pawn or Corpse)?Position:i>=0 && i<berths.Count && berths[i].InBounds(home)?berths[i]:home.Center;
            bool Safe(IntVec3 p)=>GenAdj.OccupiedRect(p,t.Rotation,t.def.size).Cells.All(c=>c.InBounds(home) && c.Standable(home) && c.GetEdifice(home)==null) && !GenSpawn.WouldWipeAnythingWith(p,t.Rotation,t.def,home,_=>true);
            var cell=GenRadial.RadialCellsAround(center,40,true).FirstOrDefault(Safe,IntVec3.Invalid);
            if(!cell.IsValid)cell=home.AllCells.FirstOrDefault(Safe,IntVec3.Invalid);
            if(!cell.IsValid)continue;
            cargo.Remove(t);
            try{GenSpawn.Spawn(t,cell,home,t.Rotation);if(t is Pawn)SoundDef.Named("Shuttle_PawnExit").PlayOneShot(t);}
            catch(Exception ex){
                if(!unloadFaultReported)Log.Warning($"[RimRacing] Shuttle {thingIDNumber} could not unload {t.thingIDNumber}: {ex}");
                unloadFaultReported=true;
            }
            finally{if(!t.Spawned && !t.Destroyed && t.holdingOwner==null)cargo.TryAdd(t,false);}
        }
        return cargo.Count==0;
    }
    public override void ExposeData(){
        base.ExposeData();Scribe_Values.Look(ref unloadFaultReported,"rrUnloadFault");Scribe_Deep.Look(ref cargo,"rrFlightCargo",this);
        cargo??=new(this,false,LookMode.Deep);cargo.dontTickContents=true;
        Scribe_Values.Look(ref landingMap,"rrLandingMap",-1);Scribe_Values.Look(ref touchdown,"rrTouchdown");
        Scribe_Values.Look(ref pad,"rrLandingPad",IntVec3.Invalid);
        Scribe_Collections.Look(ref ids,"rrThings",LookMode.Value);Scribe_Collections.Look(ref maps,"rrOrigins",LookMode.Value);
        Scribe_Collections.Look(ref berths,"rrBerths",LookMode.Value);
    }
}

// The visual shell never owns passengers and cannot damage the landing site.
public sealed class ShuttleApproach : Skyfaller {
    protected override void Impact()=>Destroy();
}

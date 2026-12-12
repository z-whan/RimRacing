using System.Collections.Generic;
using Verse;
using RimWorld;
namespace RimRacing.Integration;

// R2 cockpit container: drivers seated in their race cars during a session are held here instead of standing
// on the grid. One invisible holder per map, spawned on safe ground off the track, like the FRA shuttle holds
// its passengers. Occupants are not on the ground: no pathing, no track occupancy, no red flag for a pawn.
// Only their health is ticked (hediffs, disease, bleeding, death keep running); needs, mind state and jobs are
// not, so food and rest stay at their values while seated and no mental break or work job interrupts a stint.
public sealed class RaceCockpit : Building,IThingHolder {
    ThingOwner<Thing> seats;
    // Seated pawns are not ticked as things (dontTickContents); only their health is advanced below.
    public RaceCockpit(){seats=new(this,false,LookMode.Deep){dontTickContents=true};}
    // Food and rest at the moment each occupant got in: kept, not refilled, while seated.
    Dictionary<int,(float food,float rest)> held=new();
    internal static int Corrections; // times anything else lowered a seated driver's food or rest (diagnostic)
    public ThingOwner GetDirectlyHeldThings()=>seats;
    public void GetChildHolders(List<IThingHolder> list)=>ThingOwnerUtility.AppendThingHoldersFromThings(list,seats);
    internal int Count=>seats.Count;
    internal bool Holds(Thing t)=>t!=null && seats.Contains(t);
    internal IEnumerable<Thing> Occupants=>seats;
    internal bool Seat(Pawn p){
        if(p==null || !p.Spawned || p.Dead)return false;
        var map=p.Map;var pos=p.Position;
        p.jobs.StopAll();p.pather?.StopDead();
        p.DeSpawnOrDeselect();
        if(seats.TryAdd(p,false)){held[p.thingIDNumber]=(p.needs?.food?.CurLevel??0,p.needs?.rest?.CurLevel??0);return true;}
        GenSpawn.Spawn(p,pos,map);return false;
    }
    // Leaves the cockpit for a safe cell (validated by the caller); the pawn or corpse is an ordinary thing again.
    internal bool Eject(Thing t,IntVec3 cell){
        if(!seats.Contains(t))return false;
        held.Remove(t is Corpse c?c.InnerPawn.thingIDNumber:t.thingIDNumber);
        return seats.TryDrop(t,cell,Map,ThingPlaceMode.Direct,out _);
    }
    const int IntervalTicks=15;
    internal void TickHealth(int tick){
        for(int i=seats.Count-1;i>=0;i--){
            if(i>=seats.Count || seats[i] is not Pawn p || p.Dead)continue;
            p.health.HealthTick();
            if(!p.Dead && (tick+p.thingIDNumber)%IntervalTicks==0)p.health.HealthTickInterval(IntervalTicks);
            Hold(p);
        }
    }
    // The needs are frozen at the values they had when the driver got in (never raised).
    void Hold(Pawn p){
        if(p.needs==null)return;
        if(!held.TryGetValue(p.thingIDNumber,out var v)){held[p.thingIDNumber]=(p.needs.food?.CurLevel??0,p.needs.rest?.CurLevel??0);return;}
        if(p.needs.food is {} food && food.CurLevel<v.food){food.CurLevel=v.food;Corrections++;}
        if(p.needs.rest is {} rest && rest.CurLevel<v.rest){rest.CurLevel=v.rest;Corrections++;}
    }
    public override void ExposeData(){
        base.ExposeData();Scribe_Deep.Look(ref seats,"rrCockpitSeats",this);
        seats??=new(this,false,LookMode.Deep);seats.dontTickContents=true;
        List<int> ids=null;List<float> food=null,rest=null;
        if(Scribe.mode==LoadSaveMode.Saving){ids=new(held.Keys);food=ids.ConvertAll(i=>held[i].food);rest=ids.ConvertAll(i=>held[i].rest);}
        Scribe_Collections.Look(ref ids,"rrHeldIds",LookMode.Value);Scribe_Collections.Look(ref food,"rrHeldFood",LookMode.Value);Scribe_Collections.Look(ref rest,"rrHeldRest",LookMode.Value);
        if(Scribe.mode==LoadSaveMode.LoadingVars){held=new();if(ids!=null)for(int i=0;i<ids.Count && i<food.Count && i<rest.Count;i++)held[ids[i]]=(food[i],rest[i]);}
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Unity.Collections;
using HarmonyLib;
using RimWorld;
using Verse;
using Verse.AI;

namespace RimRacing.Integration;

// Snapshot shared by path requests. The worker only reads integer indices.
internal sealed class ClosedCourse : PathRequest.IPathGridCustomizer
{
    internal readonly int[] Indices;
    private readonly int[] sides;
    internal readonly RimRacing.Core.Cell[] Pavement;
    internal readonly Dictionary<IntVec3,Underpass> Lanes=new();
    readonly Dictionary<IntVec3,List<Underpass>> intersections=new();
    internal readonly HashSet<IntVec3> LinkCells=new();
    readonly Dictionary<int,int> connected=new();
    int Root(int side){
        while(connected.TryGetValue(side,out int parent))side=parent;
        return side;
    }
    internal bool Connected(IntVec3 a,IntVec3 b)=>Root(Side(a))==Root(Side(b));
    internal Underpass Lane(IntVec3 c)=>Lanes.GetValueOrDefault(c);
    internal bool Includes(IntVec3 cell,Underpass link)=>link!=null &&
        (Lane(cell)==link || intersections.TryGetValue(cell,out var others) && others.Contains(link));
    internal Underpass EnterLane(IntVec3 bank,IntVec3 next){
        var first=Lane(next);
        if(first==null || Side(bank)<0)return null;
        if(Mouth(first,bank,next))return first;
        if(intersections.TryGetValue(next,out var others))
            foreach(var link in others)if(Mouth(link,bank,next))return link;
        return null;
    }
    // A diagonal step across the mouth is possible on the vanilla eight-neighbour grid.
    internal static bool Mouth(Underpass link,IntVec3 bank,IntVec3 lane){
        var other=link.Other;
        if(other==null)return false;
        var a=link.Position;var b=other.Position;
        var delta=b-a;var step=new IntVec3(Math.Sign(delta.x),0,Math.Sign(delta.z));
        return lane==a+step && bank.AdjacentTo8WayOrInside(a) || lane==b-step && bank.AdjacentTo8WayOrInside(b);
    }
    private readonly CellIndices cells;
    private NativeArray<ushort> offsets;
    private readonly List<CombinedGrid> combined=new();
    private readonly ConditionalWeakTable<PathRequest.IPathGridCustomizer,CombinedGrid> latest=new();
    public NativeArray<ushort> GetOffsetGrid()=>offsets;
    private sealed class CombinedGrid : PathRequest.IPathGridCustomizer{
        internal NativeArray<ushort> Data;
        public NativeArray<ushort> GetOffsetGrid()=>Data;
    }
    private sealed record Attachment(PathRequest.IPathGridCustomizer Original,PathRequest.IPathGridCustomizer Installed);
    private readonly ConditionalWeakTable<PathRequest,Attachment> attachments=new();
    internal void Attach(PathRequest request){
        var original=request.customizer;
        if(attachments.TryGetValue(request,out var prior) && ReferenceEquals(original,prior.Installed))return;
        var overlay=Overlay(original);
        attachments.AddOrUpdate(request,new(original,overlay));request.customizer=overlay;
    }
    internal void DetachRequests(){
        // ForceCompleteScheduledJobs drains scheduled work, but a PathRequest can still be waiting in the vanilla work queue.
        foreach(var (request,attachment) in attachments)
            if(ReferenceEquals(request.customizer,attachment.Installed))request.customizer=attachment.Original;
        attachments.Clear();
    }
    internal PathRequest.IPathGridCustomizer Overlay(PathRequest.IPathGridCustomizer original){
        if(original==null)return this;
        var source=original.GetOffsetGrid();
        if(source.Length==0)return this;
        if(latest.TryGetValue(original,out var prior) && Matches(prior.Data,source))return prior;
        var data=new NativeArray<ushort>(source.Length,Allocator.Persistent);
        data.CopyFrom(source);
        foreach(int i in Indices)data[i]=ushort.MaxValue;
        var grid=new CombinedGrid{Data=data};combined.Add(grid);
        latest.AddOrUpdate(original,grid);return grid;
    }
    // A customizer may mutate the same array between requests. Only reuse an
    // immutable overlay if every still-visible cost matches the current source.
    bool Matches(NativeArray<ushort> overlay,NativeArray<ushort> source){
        if(overlay.Length!=source.Length)return false;
        for(int i=0;i<source.Length;i++)
            if(overlay[i]!=source[i] && offsets[i]!=ushort.MaxValue)return false;
        return true;
    }
    internal void Dispose(){
        if(offsets.IsCreated)offsets.Dispose();
        foreach(var grid in combined)grid.Data.Dispose();
        combined.Clear();latest.Clear();
        GC.SuppressFinalize(this);
    }
    ~ClosedCourse(){Dispose();}
    internal ClosedCourse(Map map,IEnumerable<RimRacing.Core.Cell> pavement){
        cells=map.cellIndices;
        sides=new int[cells.NumGridCells];
        Pavement=pavement as RimRacing.Core.Cell[]??pavement.ToArray();
        Indices=Pavement.Select(c=>cells.CellToIndex(new IntVec3(c.X,0,c.Z))).ToArray();
        offsets=new NativeArray<ushort>(sides.Length,Allocator.Persistent);
        foreach(int i in Indices){sides[i]=-1;offsets[i]=ushort.MaxValue;}
        // Label the complement once. Vanilla still evaluates doors, fences and terrain.
        var queue=new Queue<IntVec3>();
        int side=0;
        foreach(var seed in map.AllCells){
            if(Side(seed)!=0)continue;
            sides[cells.CellToIndex(seed)]=++side;queue.Enqueue(seed);
            while(queue.TryDequeue(out var c)){
                foreach(var delta in GenAdj.AdjacentCells){
                    var n=c+delta;
                    if(!n.InBounds(map) || Side(n)!=0)continue;
                    sides[cells.CellToIndex(n)]=side;queue.Enqueue(n);
                }
            }
        }
        foreach(var entrance in Underpass.All(map).OrderBy(p=>p.thingIDNumber)){
            var exit=entrance.Other;
            if(exit==null || entrance.thingIDNumber>exit.thingIDNumber)continue;
            var a=entrance.Position;var b=exit.Position;var delta=b-a;
            var step=new IntVec3(Math.Sign(delta.x),0,Math.Sign(delta.z));
            int length=Math.Abs(delta.x)+Math.Abs(delta.z);
            if(delta.x*delta.z!=0 || length<2 || length>18)continue;
            if(Side(a)==Side(b))continue;
            for(int i=0;i<=length;i++)LinkCells.Add(a+step*i);
            if(!entrance.SpanClear(exit,this))continue;
            for(var c=a+step;c!=b;c+=step){
                if(!Lanes.TryAdd(c,entrance)){
                    if(!intersections.TryGetValue(c,out var others))intersections.Add(c,others=new());
                    others.Add(entrance);
                }
                offsets[cells.CellToIndex(c)]=0;
            }
            int first=Root(Side(a)),last=Root(Side(b));if(first!=last)connected[last]=first;
        }
        if(Lanes.Count>0)Indices=Indices.Where(i=>offsets[i]==ushort.MaxValue).ToArray();
    }
    internal int Side(IntVec3 c)=>sides[cells.CellToIndex(c)];
}

[StaticConstructorOnStartup]
internal static class TrafficHooks
{
    internal static readonly Action<PathFinder> Complete=AccessTools.Method(typeof(PathFinder),"ForceCompleteScheduledJobs").CreateDelegate<Action<PathFinder>>();
    private static readonly Action<Pawn_PathFollower> fail=AccessTools.Method(typeof(Pawn_PathFollower),"PatherFailed").CreateDelegate<Action<Pawn_PathFollower>>();
    static TrafficHooks(){
        var patch=new Harmony("deltag.rimracing.traffic");
        HarmonyMethod Hook(string name)=>new(typeof(TrafficHooks),name);
        patch.Patch(typeof(PathRequest).GetConstructors(System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic).Single(),postfix:Hook(nameof(Prepare)));
        patch.Patch(AccessTools.Method(typeof(Reachability),"CanReach",new[]{typeof(IntVec3),typeof(LocalTargetInfo),typeof(PathEndMode),typeof(TraverseParms)}),prefix:Hook(nameof(Reach)));
        patch.Patch(AccessTools.Method(typeof(Pawn_PathFollower),"TryEnterNextPathCell"),prefix:Hook(nameof(Enter)),postfix:Hook(nameof(Entered)));
        patch.Patch(AccessTools.Method(typeof(Pawn),"DynamicDrawPhaseAt"),prefix:Hook(nameof(DrawPhase)));
        patch.Patch(AccessTools.Method(typeof(Pawn),"DrawShadowAt"),prefix:Hook(nameof(DrawPawn)));
        patch.Patch(AccessTools.Method(typeof(Pawn),"DrawGUIOverlay"),prefix:Hook(nameof(DrawPawn)));
        patch.Patch(AccessTools.Method(typeof(SilhouetteUtility),"ShouldDrawSilhouette",new[]{typeof(Thing)}),prefix:Hook(nameof(Silhouette)));
        patch.Patch(AccessTools.Method(typeof(Verb),"TryStartCastOn",new[]{typeof(LocalTargetInfo),typeof(LocalTargetInfo),typeof(bool),typeof(bool),typeof(bool),typeof(bool)}),prefix:Hook(nameof(Cast)));
        patch.Patch(AccessTools.Method(typeof(Pawn),"Notify_Teleported"),prefix:Hook(nameof(Forget)));
        patch.Patch(AccessTools.Method(typeof(ReservationManager),"CanReserve"),prefix:Hook(nameof(Reserve)));
    }
    internal static bool Ordinary(Pawn p){
        if(p==null || !p.Spawned || p.Drafted || p.InMentalState || p.HostileTo(Faction.OfPlayer) ||
           p.mindState.forcedGotoPosition.IsValid)return false;
        var job=p.CurJobDef;
        if(job==null)return true;
        return job!=JobDefOf.Flee && job!=JobDefOf.FleeAndCower && job!=JobDefOf.FleeAndCowerShort &&
               job!=JobDefOf.Rescue && job!=JobDefOf.BeatFire && job!=JobDefOf.ExtinguishFiresNearby;
    }
    internal static bool Routed(Pawn p,ClosedCourse zone,IntVec3 destination)=>
        Ordinary(p) || p?.Drafted==true && zone.Lanes.Count>0 && zone.Side(destination)>=0;
    private static void Prepare(PathRequest __instance){
        var zone=__instance.map.GetComponent<RaceManager>()?.Closure;
        var p=__instance.TraverseParms.pawn??__instance.pawn;
        if(zone!=null && __instance.Start.InBounds(__instance.map) && __instance.Target.Cell.InBounds(__instance.map) &&
            Routed(p,zone,__instance.Target.Cell) && (zone.Side(__instance.Start)>=0 || zone.Lane(__instance.Start)!=null))
            zone.Attach(__instance);
    }
    private static bool Reach(IntVec3 start,LocalTargetInfo dest,TraverseParms traverseParams,Map ___map,ref bool __result){
        var zone=___map.GetComponent<RaceManager>()?.Closure;
        if(zone==null || !dest.IsValid || !dest.Cell.InBounds(___map) || !start.InBounds(___map) ||
            !Routed(traverseParams.pawn,zone,dest.Cell))return true;
        if(zone.Side(start)<0 || zone.Connected(start,dest.Cell))return true;
        __result=false;return false;
    }
    private static void Forget(Pawn __instance)=>__instance.Map?.GetComponent<RaceManager>()?.ForgetPassage(__instance);
    private static bool Silhouette(Thing __0,ref bool __result){
        if(__0 is not Pawn p || DrawPawn(p))return true;
        __result=false;return false;
    }
    private static bool Cast(Verb __instance,LocalTargetInfo __0,ref bool __result){
        if((__instance.Caster is not Pawn caster || DrawPawn(caster)) && (__0.Thing is not Pawn target || DrawPawn(target)))return true;
        __result=false;return false;
    }
    private static bool Reserve(Pawn claimant,LocalTargetInfo target,ref bool __result){
        if(claimant?.Map?.GetComponent<RaceManager>()?.Closure?.Lane(target.Cell)==null || target.Thing is Pawn)return true;
        __result=false;return false;
    }
    // Match ForbidUtility.IsForbiddenToPass: allowed areas constrain job targets,
    // but vanilla paths may cross an excluded cell between two permitted targets.
    private static bool PortalForbidden(Underpass portal,Pawn pawn)=>
        ForbidUtility.CaresAboutForbidden(pawn,false,true) && portal.IsForbidden(pawn.Faction);
    private static bool Enter(Pawn_PathFollower __instance,Pawn ___pawn,out Underpass __state){
        __state=null;
        var manager=___pawn.Map?.GetComponent<RaceManager>();var zone=manager?.Closure;
        if(zone==null)return true;
        var from=___pawn.Position;var next=__instance.nextCell;
        if(next==from || !next.InBounds(___pawn.Map))return true;
        var current=manager.PassageOf(___pawn);
        // Keep the current link at intersections. Touching open strips form one
        // pedestrian band, but it can meet the surface only at a portal mouth.
        var lane=current==null?zone.EnterLane(from,next):zone.Includes(next,current)?current:zone.Lane(next);
        if(lane!=null && !___pawn.Downed && !___pawn.InMentalState && !___pawn.HostileTo(Faction.OfPlayer) &&
           !PortalForbidden(lane,___pawn) && lane.Other is Underpass exit && !PortalForbidden(exit,___pawn) && zone.Side(__instance.Destination.Cell)>=0){
            __state=lane;return true;
        }
        if(current!=null){
            if(zone.Side(next)>=0 && zone.EnterLane(next,from)!=null)return true;
        }else if(zone.Side(from)<0 || !Routed(___pawn,zone,__instance.Destination.Cell) || zone.Side(next)>=0)return true;
        fail(__instance);return false;
    }
    private static void Entered(Pawn ___pawn,Underpass __state){
        if(__state!=null && ___pawn.Map?.GetComponent<RaceManager>() is RaceManager manager && manager.Closure?.Includes(___pawn.Position,__state)==true)
            manager.MarkPassage(___pawn,__state);
    }
    private static bool DrawPhase(Pawn __instance,DrawPhase phase)=>phase!=Verse.DrawPhase.Draw || DrawPawn(__instance);
    private static bool DrawPawn(Pawn __instance)=>__instance.Map?.GetComponent<RaceManager>() is not RaceManager m || !m.InPassage(__instance);
}

public sealed partial class RaceManager
{
    internal ClosedCourse Closure {get;private set;}
    // Save the confirmed entrance, not a guess based on standing on asphalt.
    Dictionary<Pawn,Underpass> crossing=new();
    List<Pawn> crossingPawns;
    List<Underpass> crossingLinks;
    internal void MarkPassage(Pawn p,Underpass link)=>crossing[p]=link;
    internal void ForgetPassage(Pawn p)=>crossing.Remove(p);
    internal bool InPassage(Pawn p)=>PassageOf(p)!=null;
    internal Underpass PassageOf(Pawn p)=>Closure!=null && crossing.TryGetValue(p,out var link) &&
        Closure.Includes(p.Position,link) && !p.Downed && p.pather.Moving && p.pather.Destination.IsValid &&
        Closure.Side(p.pather.Destination.Cell)>=0 && Find.TickManager.TicksGame-p.pather.LastMovedTick<300?link:null;
    bool legacyPassageData;
    void ExposePassages(){
        // Reference dictionaries request both lists again during cross-reference resolution.
        // Old saves never registered those lists during LoadingVars.
        if(Scribe.mode==LoadSaveMode.LoadingVars)
            legacyPassageData=Scribe.loader.curXmlParent["rrPedestrianCrossings"]==null;
        if(legacyPassageData && Scribe.mode!=LoadSaveMode.Saving)return;
        Scribe_Collections.Look(ref crossing,"rrPedestrianCrossings",LookMode.Reference,LookMode.Reference,ref crossingPawns,ref crossingLinks);
        crossing??=new();
    }
    bool linksDirty;
    void PassageThingDespawned(Thing thing){if(thing is Pawn p)ForgetPassage(p);}
    void PassageTerrainChanged(IntVec3 c){if(Closure?.LinkCells.Contains(c)==true)linksDirty=true;}
    void PassageBuildingChanged(Building b){
        if(Closure?.LinkCells.Count>0 && b.OccupiedRect().Any(Closure.LinkCells.Contains))linksDirty=true;
    }
    internal void RefreshPassages(){
        linksDirty=false;
        if(Closure==null)return;
        var old=Closure;
        TrafficHooks.Complete(map.pathFinder);old.DetachRequests();
        InstallClosure(old.Pavement);
        old.Dispose();
    }
    void InstallClosure(IEnumerable<RimRacing.Core.Cell> pavement){
        Closure=new ClosedCourse(map,pavement);
        // A loaded pawn can already have queued its resumed path before MapComponent.FinalizeInit.
        // Pairing and terrain edits can likewise leave a path calculated on the old grid.
        foreach(var pawn in map.mapPawns.AllPawnsSpawned){
            var f=pawn.pather;
            if(f?.Moving!=true || !f.Destination.IsValid || !f.Destination.Cell.InBounds(map) ||
               !TrafficHooks.Routed(pawn,Closure,f.Destination.Cell))continue;
            bool Closed(IntVec3 c)=>c.InBounds(map) && Closure.Side(c)<0 && Closure.Lane(c)==null;
            if(f.curPathRequest!=null || Closed(f.nextCell) || f.curPath is {} path && path.NodesReversed.Take(path.NodesLeftCount).Any(Closed))
                f.ResetToCurrentPosition();
        }
    }
    private int clearTicks;
    internal bool Clearing=>gathering && Closure!=null;
    private void OpenCourse(){
        crossing.Clear();clearTicks=0;
        if(Closure==null)return;
        TrafficHooks.Complete(map.pathFinder);
        Closure.DetachRequests();Closure.Dispose();Closure=null;
    }
    public override void MapRemoved(){
        map.events.ThingDespawned-=PassageThingDespawned;
        map.events.TerrainChanged-=PassageTerrainChanged;
        map.events.BuildingSpawned-=PassageBuildingChanged;
        map.events.BuildingDespawned-=PassageBuildingChanged;
        EndPractice();if(homeRound!=null && Weekend!=null)AbortWeekend();OpenCourse();base.MapRemoved();}
    internal void VenueTraffic(RimRacing.Core.RaceWeekend race,int tick){
        if(race==null){if(!gathering)OpenCourse();return;}
        if(Closure==null)InstallClosure(VenuePavement);
        race.Data.Control.Occupied=TrackOccupied(tick%120==0);
    }
    private bool ClearCourse(){
        if(Closure==null)InstallClosure(ClosedPavement);
        bool occupied=TrackOccupied(clearTicks%120==0) || courseObstructed || threatSince>=0;
        if(occupied && ++clearTicks>=1800){
            ReleaseAll();
            if(packGate!=null)Messages.Message("RR_ClearFailed".Translate(),packGate,MessageTypeDefOf.RejectInput,false);
            else Messages.Message("RR_ClearFailed".Translate(),MessageTypeDefOf.NegativeEvent,false);
        }
        return !occupied;
    }
    // Same cells as TrackOccupied.
    internal bool AnimalOnTrack()=>Closure!=null && map.mapPawns.AllPawnsSpawned.Any(p=>p.RaceProps.Animal && Closure.Side(p.Position)<0 && !InPassage(p));
    private bool TrackOccupied(bool directExit){
        if(Closure==null)return false;
        bool occupied=false;
        foreach(var p in map.mapPawns.AllPawnsSpawned){
            if(Closure.Side(p.Position)>=0){crossing.Remove(p);continue;}
            if(InPassage(p))continue;
            crossing.Remove(p);
            occupied=true;
            if(!directExit || p.Downed || !TrafficHooks.Ordinary(p) || p.jobs==null)continue;
            if(p.pather.Moving && p.pather.Destination.IsValid && Closure.Side(p.pather.Destination.Cell)>=0 && Find.TickManager.TicksGame-p.pather.LastMovedTick<300)continue;
            foreach(var c in GenRadial.RadialCellsAround(p.Position,32,false)){
                if(!c.InBounds(map) || Closure.Side(c)<0 || !c.Standable(map) || c.IsForbidden(p) || !p.CanReach(c,PathEndMode.OnCell,Danger.Some))continue;
                p.jobs.TryTakeOrderedJob(JobMaker.MakeJob(JobDefOf.Goto,c));break;
            }
        }
        return occupied;
    }
}

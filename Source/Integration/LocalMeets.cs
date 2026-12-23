using System;
using System.Collections.Generic;
using System.Linq;
using LudeonTK;
using RimWorld;
using RimWorld.Planet;
using RimRacing.Core;
using Verse;

namespace RimRacing.Integration;

// A local Club or Open meet on the world map. Nothing is simulated until a caravan arrives:
// the venue map is generated then, and the meet starts six hours later. Cars never travel;
// colony entries race the cars parked on their home bays.
[StaticConstructorOnStartup]
public sealed class LocalMeetSite : MapParent
{
    internal MeetingType Tier;
    internal int Cars,Pros,Seed,Serial,Expires,StartAt=-1,NextAuto=-1;
    internal string Track;
    internal bool Prepared,Started,Done,Settled,FeePaid,Completed,Cancelled;
    bool decorated;
    internal Quest Quest;
    bool questChecked;
    internal string VenueName=>CircuitTemplates.Find(Track) is {} t?CircuitLibrary.TemplateLabel(t):Track;
    internal LocalMeetPlan Plan=>new(Tier,Cars,Pros,Track,Seed);
    internal LocalRules Rules=>LocalRacing.Rules(Tier);
    internal string EventId=>$"local-{Find.World.info.Seed:X}-{Serial}";
    internal RaceManager Manager=>HasMap?Map.GetComponent<RaceManager>():null;
    internal StartGate Gate=>HasMap?Map.listerBuildings.allBuildingsColonist.OfType<StartGate>().FirstOrDefault():null;
    internal int Laps=>Gate?.Track is {} track?LocalRacing.Laps(Rules.Distance,track.Length):1;
    internal bool CanEnter=>HasMap && !Started && !Done && Manager?.Weekend==null && Gate?.Traffic!=null;
    public override string Label=>("RR_Local"+Tier).Translate();
    // V3.2: Club and Open meets share RR_LocalMeet; the Open tier shows its own (blue) icon. White tint, no faction colour.
    static UnityEngine.Material openMaterial;
    static UnityEngine.Texture2D openIcon;
    public override UnityEngine.Material Material=>Tier==MeetingType.Open?openMaterial??=MaterialPool.MatFrom("RimRacing/World/OpenMeet",ShaderDatabase.WorldOverlayTransparentLit,WorldMaterials.WorldObjectRenderQueue):base.Material;
    public override UnityEngine.Texture2D ExpandingIcon=>Tier==MeetingType.Open?openIcon??=ContentFinder<UnityEngine.Texture2D>.Get("RimRacing/World/OpenMeet"):base.ExpandingIcon;
    public override UnityEngine.Color ExpandingIconColor=>UnityEngine.Color.white;

    internal void Open(){
        if(!HasMap){Prepared=false;GetOrGenerateMapUtility.GetOrGenerateMap(Tile,new IntVec3(155,1,155),def);}
        if(Prepared)return;
        // V2: a venue map made by the developer tools was never laid out. Laying it out now would wipe
        // whatever the player built there, so the FRA calls the meet off instead.
        if(Map.listerBuildings.allBuildingsColonist.Any(b=>b.Faction==Faction.OfPlayer)){Cancel();return;}
        LocalVenue.Prepare(Map,Track);
        Prepared=true;
        StartAt=Find.TickManager.TicksGame+LocalRacing.StartDelayTicks;
    }

    // V2: the FRA calls off a meet it cannot hold safely (for example a venue map opened early by the
    // developer tools). Nothing is paid or simulated; an empty venue map is removed as usual.
    internal void Cancel(){
        if(Done)return;
        Done=true;Cancelled=true;
        Messages.Message("RR_LocalWatched".Translate(),this,MessageTypeDefOf.NeutralEvent,false);
        SyncQuest();
    }
    void SyncQuest(){
        if(!questChecked){questChecked=true;Quest??=LocalMeetQuest.Find(this);if(Quest==null && !Done)Quest=LocalMeetQuest.Create(this);}
        if(Done)LocalMeetQuest.End(Quest,Completed);
    }
    public override void PostRemove(){base.PostRemove();LocalMeetQuest.End(Quest,Completed);}
    internal string StatusLine{get{
        int tick=Find.TickManager.TicksGame;
        if(Cancelled)return "RR_LocalWatched".Translate();
        if(Done)return "RR_LocalQuestOver".Translate();
        if(Started)return "RR_LocalQuestRunning".Translate();
        // A venue that was never prepared shows how long the meet stays open, not a countdown.
        if(!HasMap || !Prepared || StartAt<0)return "RR_LocalQuestExpires".Translate(System.Math.Max(0,Expires-tick).ToStringTicksToPeriod());
        return "RR_LocalQuestStarts".Translate(System.Math.Max(0,StartAt-tick).ToStringTicksToPeriod());
    }}

    protected override void Tick(){
        base.Tick();
        int tick=Find.TickManager.TicksGame;
        if(tick%60==0)SyncQuest();
        if(!HasMap){
            if(Done || tick>=Expires){Done=true;SyncQuest();Destroy();}
            return;
        }
        // V3.2: venues laid out before decoration was standard get the circuit markings once (visual only).
        if(Prepared && !decorated && tick%250==0 && Gate is {} venueGate){decorated=true;if(venueGate.PaintMask==0){venueGate.PaintMask=StartGate.VenueMask;venueGate.ClearPaint();}}
        if(Done){if(tick%600==0)CheckRemoveMapNow();return;}
        if(!Prepared){
            // A map opened without a caravan arriving: the meet keeps its normal expiry.
            if(tick>=Expires){Done=true;SyncQuest();}
            return;
        }
        if(StartAt<0){Cancel();return;}
        if(tick%60!=0)return;
        var manager=Manager;var gate=Gate;
        if(!Started && tick>=StartAt){
            Started=true;
            if(gate?.Traffic==null || !Map.mapPawns.FreeColonistsSpawned.Any()){Done=true;SyncQuest();return;}
            if(manager.Weekend==null)manager.PrepareLocal(gate,Plan,Math.Min(Cars,gate.Traffic.Slots.Count),Laps,Array.Empty<GarageCar>(),true);
            if(manager.Weekend==null){Done=true;SyncQuest();return;}
            manager.AdvanceWeekend();
            Messages.Message("RR_LocalStarting".Translate(Label),gate,MessageTypeDefOf.PositiveEvent,false);
            return;
        }
        var w=manager.Weekend;
        if(!Started || w==null || manager.Lingering)return;
        if(w.Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted){Completed=w.Data.Phase==WeekendPhase.Complete;Done=true;SyncQuest();return;}
        // The meet moves on by itself if the player does not, and retries a gathering that failed.
        if(!w.Active && !manager.Gathering && w.Data.Phase is WeekendPhase.Preparation or WeekendPhase.QualifyingResults or WeekendPhase.Grid){
            if(NextAuto<0)NextAuto=tick+2500;
            else if(tick>=NextAuto){NextAuto=-1;manager.AdvanceWeekend();}
        }else NextAuto=-1;
    }

    public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject){
        alsoRemoveWorldObject=true;
        return HasMap && Done && !Map.mapPawns.AnyPawnBlockingMapRemoval;
    }

    public override string GetInspectString(){
        var lines=new List<string>{base.GetInspectString()};
        var r=Rules;int tick=Find.TickManager.TicksGame;
        lines.Add("RR_LocalFacts".Translate(Cars,r.Distance,r.EntryFee,string.Join(" / ",r.Prizes)));
        if(Cancelled)lines.Add("RR_LocalWatched".Translate());
        else if(Done)lines.Add("RR_LocalOver".Translate());
        else if(!HasMap || !Prepared || StartAt<0)lines.Add("RR_LocalExpires".Translate(System.Math.Max(0,Expires-tick).ToStringTicksToPeriod()));
        else if(!Started)lines.Add("RR_LocalStartsIn".Translate(System.Math.Max(0,StartAt-tick).ToStringTicksToPeriod()));
        return string.Join("\n",lines.Where(s=>!string.IsNullOrEmpty(s)));
    }

    internal IEnumerable<Gizmo> GateGizmos(StartGate gate){
        var manager=Manager;
        if(CanEnter)yield return RaceUI.Command("RR_LocalEnter".Translate(),RaceUI.Icon("Series"),()=>Find.WindowStack.Add(new RaceOrganizer(gate,this)));
        if(manager?.OwnsPack(gate)==true){
            yield return RaceUI.Command("RR_Standings".Translate(),RaceUI.Icon("Timing"),manager.ShowTiming);
            if(Started && manager.Weekend is {} w && w.Data.Phase is WeekendPhase.QualifyingResults or WeekendPhase.Grid)
                yield return RaceUI.Command(("RR_Next_"+w.Data.Phase).Translate(),RaceUI.Icon(w.Data.Phase==WeekendPhase.Grid?"Start":"Grid"),manager.AdvanceWeekend);
        }
    }

    public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Caravan caravan){
        foreach(var op in base.GetFloatMenuOptions(caravan))yield return op;
        if(Done)yield break;
        foreach(var op in CaravanArrivalActionUtility.GetFloatMenuOptions(()=>true,()=>new VisitLocalMeet(this),"RR_LocalVisit".Translate(Label),caravan,Tile,this))yield return op;
    }

    public override void ExposeData(){
        base.ExposeData();
        Scribe_Values.Look(ref Tier,"rrTier");Scribe_Values.Look(ref Cars,"rrCars");Scribe_Values.Look(ref Pros,"rrPros");
        Scribe_Values.Look(ref Seed,"rrSeed");Scribe_Values.Look(ref Serial,"rrSerial");Scribe_Values.Look(ref Track,"rrTrack");
        Scribe_Values.Look(ref Expires,"rrExpires");Scribe_Values.Look(ref StartAt,"rrStartAt",-1);Scribe_Values.Look(ref NextAuto,"rrNextAuto",-1);
        Scribe_Values.Look(ref Prepared,"rrPrepared");Scribe_Values.Look(ref Started,"rrStarted");Scribe_Values.Look(ref Done,"rrDone");
        Scribe_Values.Look(ref Settled,"rrSettled");Scribe_Values.Look(ref FeePaid,"rrFeePaid");
        Scribe_Values.Look(ref Completed,"rrCompleted");Scribe_Values.Look(ref Cancelled,"rrCancelled");
        Scribe_References.Look(ref Quest,"rrQuest");
        Scribe_Values.Look(ref decorated,"rrVenueDecor");
    }

    // Colony cars racing at a venue are locked at home until the meet ends.
    internal static LocalMeetSite Claim(string vehicleId){
        if(vehicleId==null)return null;
        foreach(var map in Find.Maps){
            if(map.Parent is not LocalMeetSite site)continue;
            var w=map.GetComponent<RaceManager>().Weekend;
            if(w!=null && w.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted) && w.Data.Seats.Any(s=>s.VehicleId==vehicleId))return site;
        }
        return null;
    }
}

public sealed class VisitLocalMeet : CaravanArrivalAction
{
    LocalMeetSite site;
    public VisitLocalMeet(){}
    internal VisitLocalMeet(LocalMeetSite target){site=target;}
    public override string Label=>"RR_LocalVisit".Translate(site?.Label??"");
    public override string ReportString=>Label;
    public override void Arrived(Caravan caravan){site.Open();CaravanEnterMapUtility.Enter(caravan,site.Map,CaravanEnterMode.Edge,CaravanDropInventoryMode.DoNotDrop);}
    public override void ExposeData(){base.ExposeData();Scribe_References.Look(ref site,"rrLocalSite");}
}

// Lays out a local venue from a circuit template and certifies its start gate like a player-built circuit.
internal static class LocalVenue
{
    internal static StartGate Prepare(Map map,string track){
        var template=CircuitTemplates.Find(track);
        var course=template.Build(out var road,out var pit,out var marks);
        IntVec3 At(Cell c)=>map.Center+new IntVec3(c.X,0,c.Z);
        foreach(var c in map.AllCells){map.terrainGrid.SetTerrain(c,TerrainDefOf.Soil);map.fogGrid.Unfog(c);}
        foreach(var t in map.listerThings.AllThings.Where(t=>t.def.category is ThingCategory.Plant or ThingCategory.Building || t.def.mineable).ToArray())t.Destroy();
        foreach(var c in road)map.terrainGrid.SetTerrain(At(c),TerrainDef.Named("RR_Asphalt"));
        foreach(var c in pit)map.terrainGrid.SetTerrain(At(c),TerrainDef.Named("RR_PitAsphalt"));
        // V3.2: local meets get no automatic gravel, whichever template they use (Open meets can borrow a Grand Prix layout).
        var rot=Rot4.East;
        Thing Build(string name,IntVec3 pos){
            var thing=ThingMaker.MakeThing(ThingDef.Named(name));thing.SetFaction(Faction.OfPlayer);
            return GenSpawn.Spawn(thing,pos,map,rot);
        }
        var gate=(StartGate)Build("RR_StartGate",At(marks[0])-rot.FacingCell*2);
        FinishStripe.Place(map,At(marks[0]),rot);
        Build("RR_PitEntry",At(marks[1]));
        if(course.Pit?.Modular==true){
            var layout=template.Facilities(road);
            foreach(var c in layout.Guides)Build("RR_PitGuide",At(c));
            foreach(var b in layout.Bays)Build("RR_ServiceBay",PlaceServiceBay.Root(At(b.Parking),rot));
        }else Build("RR_PitBox",At(marks[2]));
        Build("RR_PitExit",At(marks[3]));
        gate.PaintMask=StartGate.VenueMask;
        gate.Register();
        if(gate.Track==null)Log.Warning($"[RimRacing] Local venue {track} did not certify: {gate.Error}");
        return gate;
    }
}

// Spawns local meets while local racing is open and remembers the home Open prize year.
public sealed class LocalCircuit : GameComponent
{
    internal readonly LocalSchedule Schedule=new();
    LocalDriver[] pool;
    int poolSeed;
    public LocalCircuit(Game game){}
    internal static LocalCircuit Current=>Verse.Current.Game?.GetComponent<LocalCircuit>();
    internal LocalDriver[] Pool{get{
        int seed=Find.World.info.Seed;
        if(pool==null || poolSeed!=seed){pool=LocalRacing.Pool(seed);poolSeed=seed;}
        return pool;
    }}
    internal static IEnumerable<LocalMeetSite> Sites=>Find.WorldObjects.AllWorldObjects.OfType<LocalMeetSite>();

    public override void GameComponentTick(){
        int tick=Find.TickManager.TicksGame;
        if(tick%2500!=0 || !RacingCareer.Local || Find.AnyPlayerHomeMap==null)return;
        var open=Sites.Where(s=>!s.Done).ToArray();
        if(Schedule.Due(tick,open.Count(s=>s.Tier==MeetingType.Club),open.Count(s=>s.Tier==MeetingType.Open)) is MeetingType tier)Spawn(tier,true);
    }

    static bool InRange(PlanetTile home,PlanetTile tile,LocalRules rules){
        int d=Find.WorldGrid.TraversalDistanceBetween(home,tile);
        return d>=rules.MinTiles && d<=rules.MaxTiles;
    }
    internal LocalMeetSite Spawn(MeetingType tier,bool notify){
        var home=Find.AnyPlayerHomeMap;var rules=LocalRacing.Rules(tier);
        // Vanilla widens the search when nothing fits; keep meets within the travel range of their tier.
        if(home==null)return null;
        PlanetTile tile=default;
        for(int attempt=0;attempt<8;attempt++){
            if(TileFinder.TryFindNewSiteTile(out tile,home.Tile,rules.MinTiles,rules.MaxTiles,false) && InRange(home.Tile,tile,rules))break;
            if(attempt==7)return null;
        }
        Schedule.Serial++;
        var plan=LocalRacing.Plan(tier,Find.World.info.Seed,Schedule.Serial);
        var site=(LocalMeetSite)WorldObjectMaker.MakeWorldObject(DefDatabase<WorldObjectDef>.GetNamed("RR_LocalMeet"));
        site.Tile=tile;site.Tier=tier;site.Cars=plan.Cars;site.Pros=plan.Pros;site.Track=plan.Track;site.Seed=plan.Seed;site.Serial=Schedule.Serial;
        site.Expires=Find.TickManager.TicksGame+rules.LifetimeDays*LocalRacing.TicksPerDay;
        Find.WorldObjects.Add(site);
        site.Quest=LocalMeetQuest.Create(site);
        if(notify)Messages.Message("RR_LocalAppeared".Translate(site.Label,rules.LifetimeDays),site,MessageTypeDefOf.NeutralEvent,false);
        return site;
    }

    public override void ExposeData(){
        int club=Schedule.NextClub,open=Schedule.NextOpen,serial=Schedule.Serial,prize=Schedule.OpenPrizeYear,bonus=Schedule.ClubBonusYear,openBonus=Schedule.OpenBonusYear;
        Scribe_Values.Look(ref club,"rrNextClub",-1);Scribe_Values.Look(ref open,"rrNextOpen",-1);
        Scribe_Values.Look(ref serial,"rrLocalSerial");Scribe_Values.Look(ref prize,"rrHomeOpenPrizeYear",-1);
        Scribe_Values.Look(ref bonus,"rrClubBonusYear",-1);
        // Older saves used the same annual claim for both types of Open reward.
        Scribe_Values.Look(ref openBonus,"rrHomeOpenBonusYear",int.MinValue);
        if(Scribe.mode==LoadSaveMode.LoadingVars){
            Schedule.OpenBonusYear=openBonus==int.MinValue?prize:openBonus;
            Schedule.ClubBonusYear=bonus;Schedule.NextClub=club;Schedule.NextOpen=open;Schedule.Serial=serial;Schedule.OpenPrizeYear=prize;
        }
    }

    [DebugAction("RimRacing","生成俱乐部赛事 / Spawn local Club meet",allowedGameStates=AllowedGameStates.Playing)]
    static void DebugClub()=>Current?.Spawn(MeetingType.Club,true);
    [DebugAction("RimRacing","生成公开邀请赛 / Spawn local Open meet",allowedGameStates=AllowedGameStates.Playing)]
    static void DebugOpen()=>Current?.Spawn(MeetingType.Open,true);
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using RimWorld;
using RimWorld.Planet;
using RimRacing.Core;
using UnityEngine;
using Verse;
using Verse.AI;
using Verse.Sound;
namespace RimRacing.Integration;

public enum FlightPhase { Idle,Outbound,Parked,Returning,Boarding,Unloading,HomeApproach }

// R2: the FR timetable for an away round on race day D (hours at longitude 0, like the FRA calendar).
internal static class FraTimetable {
    internal const int LeadHours=16,HourTicks=RaceDay.HourTicks;
    internal const int ReminderTicks=2*HourTicks,RecallTicks=HourTicks,ReturnTicks=600;
    internal static RaceDay Schedule(CalendarRound r)=>RaceDay.For(r?.Rules);
    // E1: the FRA emergency supply crate holds twice what two drivers eat in a race day (8 packs x 0.9 = 7.2 nutrition).
    internal const int SupplyMeals=8;
    internal static int Hour=>GenDate.HourOfDay(Find.TickManager.TicksAbs,0);
    // TicksGame at the given hour of the given day of the current year.
    internal static int At(int day,int hour){
        long abs=Find.TickManager.TicksAbs;
        long start=abs-abs%GenDate.TicksPerDay+(long)(day-FraOffice.Day)*GenDate.TicksPerDay+hour*HourTicks;
        return (int)(Find.TickManager.TicksGame+(start-abs));
    }
    internal static int Cutoff(CalendarRound r)=>At(r.Day,Schedule(r).BoardingHour);
    internal static int Arrival(CalendarRound r)=>Cutoff(r)-LeadHours*HourTicks;
    internal static string Clock(int day,int hour)=>FraWindow.DayLabel(day)+$" {hour:00}:00";
    // The clock time of a TicksGame value in the current year.
    internal static string ClockAt(int tick){
        long abs=Find.TickManager.TicksAbs+(tick-Find.TickManager.TicksGame);
        return Clock(GenDate.DayOfYear(abs,0)+1,GenDate.HourOfDay(abs,0));
    }
}

public sealed class AwayVenue : MapParent {
    internal string Venue,Track,Title,Event;
    internal int Year;
    internal bool RetiredLayout;
    internal FlightPhase Flight;
    int due,landingRetry;
    bool prepared;
    internal FraShuttle Ship;
    internal RaceWeekend Race;
    string savedRace;
    // Keep the last failed snapshot for diagnosis, outside the live restore slot.
    string failedRace,failedEvent,restoreError;
    bool expectsRace;
    // R2 transport: FRA schedules the shuttle, drivers board by themselves, cars stay on their home bays.
    // Saves from before R2 load with scheduled=false and finish their trip (with cars aboard) the old way.
    bool scheduled,reminded;
    int cutoff=-1,recallUntil=-1;
    string flown;
    List<int> passengers=new();
    internal bool Scheduled=>scheduled;
    internal int Cutoff=>cutoff;
    internal int Due=>due;
    internal bool EarlyDeparture=>Flight==FlightPhase.Outbound && due-FraTimetable.Schedule(Round).OutboundTicks<cutoff;
    internal IReadOnlyList<int> Passengers=>passengers;
    internal bool PendingRestore=>savedRace!=null || expectsRace;
    WeekendSeat[] boundSeats;
    readonly GarageCar[] enteredCars=new GarageCar[2];
    readonly int[] carIndex=new int[2],pilotId=new int[2];
    readonly V[] previous=new V[2];
    RoundInvitation Invitation=>debugRound!=null?debugInvite:Event==null?null:FraOffice.Current.Entries.Invitations.GetValueOrDefault(Event);
    // E1 developer trip: an unofficial round under FR rules outside the calendar. It has its own invitation and season
    // copy, so it never claims, settles or archives an official round, and its result carries no points.
    CalendarRound debugRound;
    RoundInvitation debugInvite;
    ChampionshipSeason debugSeason;
    int debugPrepAt;
    internal bool Debug=>debugRound!=null;
    internal ChampionshipSeason Season=>Debug?debugSeason:FraOffice.Current.Championships.GetValueOrDefault(Year);
    // E1 FRA emergency supplies: one crate per round; its packs never keep the venue map loaded.
    string suppliedEvent;
    List<int> supplies=new();
    internal IReadOnlyList<int> Supplies=>supplies;
    internal static AwayVenue CreateDebug(CalendarRound round,RoundInvitation invite,ChampionshipSeason season){
        var near=Find.AnyPlayerHomeMap;
        if(near==null || !TileFinder.TryFindNewSiteTile(out var tile,near.Tile,4,28,false))return null;
        var venue=(AwayVenue)WorldObjectMaker.MakeWorldObject(DefDatabase<WorldObjectDef>.GetNamed("RR_GrandPrixVenue"));
        venue.Tile=tile;venue.Venue=round.Venue;venue.Track=round.Track;venue.Title=round.Name;
        venue.debugRound=round;venue.debugInvite=invite;venue.debugSeason=season;venue.Year=FraOffice.Year;venue.Event=round.Id;
        Find.WorldObjects.Add(venue);return venue;
    }
    bool Arrive(EntrySeat s)=>Debug?Invitation.Arrive(Event,Season?.Admission,s.Driver):FraOffice.Current.ConfirmArrival(Event,s.Driver,s.Vehicle);
    // The car of an entry: aboard a pre-R2 shuttle, otherwise the car on its home bay.
    internal GarageCar Car(int id)=>Ship?.FindAsset<GarageCar>(id)??FraOffice.Assets().FirstOrDefault(c=>c.thingIDNumber==id);
    internal Pawn Pilot(int id)=>Ship?.FindAsset<Pawn>(id)??(HasMap?Map.mapPawns.AllPawnsSpawned.FirstOrDefault(p=>p.thingIDNumber==id):null);
    internal void Bind(){
        boundSeats=Race.Data.Seats;Array.Clear(enteredCars);
        var invite=Invitation;
        for(int i=0;i<2;i++){
            var s=invite?.Seats?.ElementAtOrDefault(i);if(s==null)continue;
            int j=Array.FindIndex(boundSeats,e=>e.CompetitorKey==s.Driver);if(j<0)continue;
            carIndex[i]=j;pilotId[i]=s.Pawn;enteredCars[i]=Car(s.Car);
        }
    }
    internal (GarageCar car,Pawn pawn) StudioSeat(int index){
        if(boundSeats!=Race.Data.Seats)Bind();
        for(int i=0;i<enteredCars.Length;i++)
            if(enteredCars[i]!=null && carIndex[i]==index)return (enteredCars[i],Pilot(pilotId[i]));
        return default;
    }
    // A home car entered in a running away trip: locked "racing away" until the trip ends.
    internal static AwayVenue Claim(GarageCar car){
        if(car==null)return null;
        var all=Find.WorldObjects.AllWorldObjects;
        for(int i=0;i<all.Count;i++)if(all[i] is AwayVenue v && v.Holds(car))return v;
        return null;
    }
    bool Holds(GarageCar car){
        if(Event==null || Flight is FlightPhase.Idle or FlightPhase.Returning or FlightPhase.Unloading || recallUntil>=0)return false;
        if(Race!=null && Race.Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted)return false;
        var seats=Invitation?.Seats;if(seats==null)return false;
        foreach(var s in seats)if(s!=null && s.Car==car.thingIDNumber)return Ship?.FindAsset<GarageCar>(car.thingIDNumber)==null;
        return false;
    }
    // R2: the home car was destroyed or removed. Before the trip's race starts the seat does not start (DNS),
    // during a session it retires (DNF); also between qualifying and the race.
    internal void CarLost(GarageCar car){
        var seat=Invitation?.Seats?.FirstOrDefault(s=>s!=null && s.Car==car.thingIDNumber);
        if(seat==null)return;
        if(Race!=null){
            int j=Array.FindIndex(Race.Data.Seats,e=>e.CompetitorKey==seat.Driver);
            if(j>=0)Race.Withdraw(j);
        }
        Messages.Message("RR_AwayCarLost".Translate(car.VehicleName),MessageTypeDefOf.NegativeEvent,false);
    }
    TrafficCourse course;
    public override string Label=>!Debug && CircuitTemplates.Find(Track) is {MapSize:175} t
        ?CircuitLibrary.TemplateLabel(t)+" GP":Title??base.Label;
    public override UnityEngine.Color ExpandingIconColor=>UnityEngine.Color.white;
    internal CalendarRound Round=>debugRound??FraOffice.Current.Book.Seasons.GetValueOrDefault(Year)?.FirstOrDefault(r=>r.Id==Event);
    internal void Replan(CalendarRound round){
        if(HasMap || Ship!=null || PendingRestore || Race!=null || Flight!=FlightPhase.Idle)return;
        Track=round.Track;Title=round.Name+" GP";course=null;decorRoad=null;decorFailed=false;prepared=false;
    }
    internal void Open(){
        if(!HasMap){int size=CircuitTemplates.Find(Track)?.MapSize??155;prepared=false;GetOrGenerateMapUtility.GetOrGenerateMap(Tile,new IntVec3(size,1,size),def);}
        if(prepared)return;
        course=ChampionshipTracks.Build(Track,out var road,out var pit,out var marks);decorRoad=road;
        IntVec3 At(Cell c)=>Map.Center+new IntVec3(c.X,0,c.Z);
        // This map generator contains no structures or population. Prepare the infield and apron as well.
        foreach(var c in Map.AllCells){Map.terrainGrid.SetTerrain(c,TerrainDefOf.Soil);Map.fogGrid.Unfog(c);}
        foreach(var c in road)Map.terrainGrid.SetTerrain(At(c),TerrainDef.Named("RR_Asphalt"));
        foreach(var c in pit)Map.terrainGrid.SetTerrain(At(c),TerrainDef.Named("RR_PitAsphalt"));
        // V3.2: pave exactly the gravel the race physics enrols, so the picture and the runoff always agree.
        if(course.Gravel!=null)foreach(var c in course.Gravel.Cells)if(At(c).InBounds(Map))Map.terrainGrid.SetTerrain(At(c),TerrainDef.Named("RR_Gravel"));
        var rot=Track=="fr-stadium"?Rot4.North:Rot4.East;
        void Build(string name,IntVec3 pos)=>GenSpawn.Spawn(ThingMaker.MakeThing(ThingDef.Named(name)),pos,Map,rot);
        Build("RR_StartGate",At(marks[0])-rot.FacingCell*2);Build("RR_FinishStripe",At(marks[0]));
        Build("RR_PitEntry",At(marks[1]));if(course.Pit.Modular){
            var layout=CircuitTemplates.Find(Track).Facilities(road);
            foreach(var c in layout.Guides)Build("RR_PitGuide",At(c));
            foreach(var b in layout.Bays)Build("RR_ServiceBay",PlaceServiceBay.Root(At(b.Parking),rot));
        }else Build("RR_PitBox",At(marks[2]));Build("RR_PitExit",At(marks[3]));
        prepared=true;
    }
    // V3.2: the venue's own layout for the circuit decoration, in template coordinates around Map.Center.
    // Visual only; the race keeps its frozen course. Built on demand after loading.
    HashSet<Cell> decorRoad;
    bool decorFailed;
    internal (TrafficCourse course,HashSet<Cell> road) Decor{get{
        if(Track==null || decorFailed)return default;
        if(course==null || decorRoad==null){
            try{var built=ChampionshipTracks.Build(Track,out var road,out _,out _);course??=built;decorRoad=road;}
            catch(Exception e){Log.Warning($"[RimRacing] No decoration for venue {Track}: {e.Message}");decorFailed=true;return default;}
        }
        return (course,decorRoad);
    }}
    // Where arriving drivers wait: next to the pit lane, else next to the start gate (R2 4.1).
    internal IntVec3 PaddockCell=>HasMap?Paddock():IntVec3.Invalid;
    IntVec3 Paddock(){
        var pit=Map.listerThings.AllThings.FirstOrDefault(t=>t.def.defName is "RR_PitBox" or "RR_ServiceBay" or "RR_PitEntry");
        var gate=Map.listerThings.ThingsOfDef(ThingDef.Named("RR_StartGate")).FirstOrDefault();
        return (pit??gate)?.Position??Map.Center;
    }

    // ---- R2 FRA transport ----------------------------------------------------------------------------------
    // The FRA lands a shuttle at the colony 16 h before the round's boarding cutoff. Nobody is moved
    // into it at confirmation: listed drivers walk aboard (BoardShuttleJob).
    internal bool Schedule(CalendarRound round,RoundInvitation invitation,int boardingCutoff){
        if(round.Home || Flight!=FlightPhase.Idle || Race!=null || PendingRestore || invitation.Closed || invitation.Reply!=RoundReply.Confirmed)return false;
        var office=FraOffice.Current;
        var drivers=invitation.Seats.Where(s=>s!=null).Select(s=>FraOffice.Candidates().FirstOrDefault(p=>p.thingIDNumber==s.Pawn)).Where(p=>p!=null).ToArray();
        var home=drivers.FirstOrDefault(p=>p.Map.IsPlayerHome)?.Map??Find.AnyPlayerHomeMap;
        if(home==null)return false;
        var ship=(FraShuttle)ThingMaker.MakeThing(ThingDef.Named("RR_FraShuttle"));
        var origin=drivers.FirstOrDefault(p=>p.Map==home)?.Position??home.Center;
        if(!ship.TryLand(home,origin))return false;
        Year=FraOffice.Year;Event=round.Id;Ship=ship;scheduled=true;reminded=false;cutoff=boardingCutoff;recallUntil=-1;flown=round.Id;
        passengers.Clear();Flight=FlightPhase.HomeApproach;
        return true;
    }
    void OpenBoarding(){
        Flight=FlightPhase.Boarding;var round=Round;
        Find.LetterStack.ReceiveLetter("RR_ShuttleArrivedTitle".Translate(),"RR_ShuttleArrived".Translate(Label,
            FraTimetable.ClockAt(cutoff),PrepClock(round),Roster()),LetterDefOf.NeutralEvent,Ship);
    }
    public override IEnumerable<IncidentTargetTagDef> IncidentTargetTags(){yield return DefDatabase<IncidentTargetTagDef>.GetNamed("RR_RaceVenue");}
    internal bool Flew(string eventId)=>flown==eventId;
    string PrepClock(CalendarRound round){
        var schedule=FraTimetable.Schedule(round);
        return Debug?FraTimetable.ClockAt(cutoff+schedule.OutboundTicks+FraTimetable.HourTicks):
            FraTimetable.Clock(round.Day,schedule.PreparationHour);
    }
    IEnumerable<EntrySeat> Listed=>Invitation?.Seats?.Where(s=>s!=null)??Enumerable.Empty<EntrySeat>();
    internal bool Aboard(int pawn)=>pawn< -1?FraOffice.Current.Contract(pawn,Year)!=null:Ship?.FindAsset<Pawn>(pawn)!=null;
    Pawn ListedPawn(EntrySeat s)=>s.Pawn<0?null:Aboard(s.Pawn)?Ship.FindAsset<Pawn>(s.Pawn):Find.Maps.SelectMany(m=>m.mapPawns.AllPawnsSpawned).FirstOrDefault(p=>p.thingIDNumber==s.Pawn);
    internal bool MayBoard(Pawn p){
        if(Ship==null || !Ship.Spawned || p.Map!=Ship.Map || p.Faction!=Faction.OfPlayer)return false;
        if(Flight==FlightPhase.Boarding)return scheduled && ColonyDrivers.OfAge(p) && Listed.Any(s=>s.Pawn==p.thingIDNumber);
        return Flight==FlightPhase.Parked && recallUntil>=0 && passengers.Contains(p.thingIDNumber);
    }
    bool CanWalk(Pawn p)=>p!=null && p.Spawned && !p.Dead && !p.Downed && !p.Drafted && !p.InMentalState && p.Faction==Faction.OfPlayer &&
        p.health.capacities.CapableOf(PawnCapacityDefOf.Moving);
    static JobDef boardJob;
    static JobDef BoardJob=>boardJob??=DefDatabase<JobDef>.GetNamed("RR_BoardShuttle");
    static bool AvailableForCall(Pawn p){
        if(p.CurJob?.playerForced==true || p.health.HasHediffsNeedingTend() || EmergencyJob(p))return false;
        var job=p.CurJobDef;
        // The four-hour call falls before dawn. Ordinary sleep is interruptible for a confirmed trip.
        if(job==JobDefOf.LayDown || job==JobDefOf.LayDownAwake || job==JobDefOf.LayDownResting)
            return !HealthAIUtility.ShouldSeekMedicalRest(p);
        return job==null || job.casualInterruptible || job.isIdle;
    }
    static bool EmergencyJob(Pawn p){
        var job=p.CurJobDef;
        return p.IsBurning() || job==JobDefOf.Rescue || job==JobDefOf.TendPatient || job==JobDefOf.FeedPatient ||
            job==JobDefOf.BeatFire || job==JobDefOf.ExtinguishFiresNearby || job==JobDefOf.ExtinguishSelf ||
            job==JobDefOf.Flee || job==JobDefOf.FleeAndCower || job==JobDefOf.FleeAndCowerShort;
    }
    internal void OrderBoarding()=>OrderBoarding(false);
    void OrderBoarding(bool automatic){
        if(Ship==null || !Ship.Spawned)return;
        IEnumerable<Pawn> who=Flight==FlightPhase.Boarding?Listed.Select(ListedPawn):Ship.Map.mapPawns.AllPawnsSpawned.Where(p=>passengers.Contains(p.thingIDNumber));
        foreach(var p in who.ToArray()){
            if(!CanWalk(p) || p.Map!=Ship.Map || p.CurJobDef==BoardJob || !MayBoard(p))continue;
            if(automatic && !AvailableForCall(p))continue;
            if(!p.CanReach(Ship,PathEndMode.Touch,automatic?Danger.Some:Danger.Deadly))continue;
            p.jobs.TryTakeOrderedJob(JobMaker.MakeJob(BoardJob,Ship),JobTag.Misc);
        }
    }
    internal bool AllAboard=>Ship!=null && Listed.Any() && Listed.All(s=>Aboard(s.Pawn));
    internal bool Launch(){
        if(Flight!=FlightPhase.Boarding || !scheduled)return false;
        var aboard=Listed.Count(s=>Aboard(s.Pawn));
        if(aboard==0){
            // Nobody boarded: the colony is absent from this round; no empty trip is flown.
            Flight=FlightPhase.Unloading;due=Find.TickManager.TicksGame;cutoff=-1;
            Messages.Message("RR_ShuttleEmpty".Translate(Label),MessageTypeDefOf.NegativeEvent,false);
            return true;
        }
        foreach(var s in Listed.Where(s=>!Aboard(s.Pawn)))
            Messages.Message("RR_ShuttleMissed".Translate(s.Name,Label),MessageTypeDefOf.NegativeEvent,false);
        passengers=Listed.Where(s=>s.Pawn>=0 && Aboard(s.Pawn)).Select(s=>s.Pawn).ToList();
        Ship.TakeOff();Flight=FlightPhase.Outbound;due=Find.TickManager.TicksGame+FraTimetable.Schedule(Round).OutboundTicks;return true;
    }
    // Ticks left for boarding, for the alert on the right; -1 when the shuttle is not waiting. On the way home it can
    // reach 0 and stay there: the last drivers may still be walking to it.
    internal int LeavesIn(out bool home){
        home=recallUntil>=0;
        if(Ship==null || !Ship.Spawned)return -1;
        int until=Flight==FlightPhase.Boarding && scheduled?cutoff:Flight==FlightPhase.Parked && home?recallUntil:-1;
        return until<0?-1:Math.Max(0,until-Find.TickManager.TicksGame);
    }
    internal string BoardingRoster()=>Roster();
    string Roster()=>string.Join("\n",Listed.Select(s=>"· "+s.Name+" — "+(Aboard(s.Pawn)?s.Pawn< -1?"RR9_Independent":"RR_ShuttleAboard":"RR_ShuttleNotAboard").Translate()));
    internal string ShuttleInspect(){
        var round=Round;if(round==null)return null;int tick=Find.TickManager.TicksGame;
        var lines=new List<string>{"RR_ShuttleTo".Translate(Label,PrepClock(round)).ToString()};
        if(Flight==FlightPhase.Boarding && scheduled){
            lines.Add("RR_ShuttleCutoff".Translate(FraTimetable.ClockAt(cutoff),Math.Max(0,cutoff-tick).ToStringTicksToPeriod()));
            lines.Add(Roster());
        }else if(recallUntil>=0)lines.Add("RR_ReturnRoster".Translate(passengers.Count(Ship.HasPassenger),passengers.Count));
        return string.Join("\n",lines);
    }
    Texture2D ShuttleIcon=>Ship.def.uiIcon;
    internal IEnumerable<Gizmo> ShuttleGizmos(){
        if(!scheduled || Ship==null || !Ship.Spawned)yield break;
        // V3: vanilla art for the shuttle commands: the shuttle's own texture and the vanilla launch icon.
        if(Flight==FlightPhase.Boarding)
            yield return new Command_Toggle{defaultLabel="RR_AutoBoard".Translate(),defaultDesc="RR_AutoBoardHelp".Translate(),
                icon=ShuttleIcon,iconProportions=new(ShuttleIcon.width,ShuttleIcon.height),isActive=()=>RacePlaySettings.Current.AutoBoard,toggleAction=()=>RacePlaySettings.Current.AutoBoard=!RacePlaySettings.Current.AutoBoard};
        if(Flight==FlightPhase.Boarding || recallUntil>=0)
            yield return new Command_Action{defaultLabel="RR_ShuttleBoard".Translate(),defaultDesc="RR_ShuttleBoardDesc".Translate(),icon=RaceUI.Icon("Board"),action=OrderBoarding};
        if(Flight==FlightPhase.Boarding){
            var launch=new Command_Action{defaultLabel="RR_ShuttleLaunch".Translate(),defaultDesc="RR_ShuttleLaunchDesc".Translate(),icon=VanillaArt.Launch,action=()=>Launch()};
            if(!AllAboard)launch.Disable("RR_ShuttleWaiting".Translate());
            yield return launch;
        }
    }
    // Drivers leave the shuttle at the venue and wait next to the pit lane.
    void Disembark(){
        var office=FraOffice.Current;var inv=Invitation;var manager=Map.GetComponent<RaceManager>();
        manager.ReleaseVenue();
        foreach(var p in Ship.GetDirectlyHeldThings().OfType<Pawn>().ToArray()){
            Ship.GetDirectlyHeldThings().Remove(p);
            var cell=CellFinder.RandomClosewalkCellNear(Ship.Position,Map,5);
            GenSpawn.Spawn(p,cell,Map);SoundDef.Named("Shuttle_PawnExit").PlayOneShot(p);
        }
        foreach(var s in inv.Seats.Where(s=>s!=null)){
            var p=Map.mapPawns.AllPawnsSpawned.FirstOrDefault(x=>x.thingIDNumber==s.Pawn);
            var car=Car(s.Car);
            if(s.Pawn< -1 && office.Contract(s.Pawn,Year)?.Key==s.Driver && car?.TeamId==ColonyTeam.Id && RaceManager.OnBay(car)){
                Arrive(s);continue;
            }
            if(ColonyDrivers.CanDrive(p) && p.Faction==Faction.OfPlayer && office.Book.Licences.ContainsKey(s.Driver) &&
                car?.TeamId==ColonyTeam.Id && RaceManager.OnBay(car) && Arrive(s))
                manager.AddVenueDriver(p,s.Profile.Id,s.Name);
        }
        Supply();
        if(Debug)debugPrepAt=Find.TickManager.TicksGame+FraTimetable.HourTicks;
    }
    // E1: teams bring their own food. The FRA leaves one closed emergency crate near the start gate for each round;
    // drivers open it with the vanilla Open order if they run short. Nothing goes into their inventories.
    void Supply(){
        if(Event==null || suppliedEvent==Event)return;
        suppliedEvent=Event;
        var def=ThingDef.Named("RR_FraSupplyCrate");
        var origin=Map.listerThings.ThingsOfDef(ThingDef.Named("RR_StartGate")).FirstOrDefault()?.Position??Paddock();
        bool Fits(IntVec3 c){
            var rect=GenAdj.OccupiedRect(c,Rot4.North,def.size);
            return rect.ExpandedBy(1).Cells.All(x=>ViewingArea.Safe(Map,x) && x.GetEdifice(Map)==null) &&
                rect.Cells.All(x=>x.GetThingList(Map).Count==0) && !GenSpawn.WouldWipeAnythingWith(c,Rot4.North,def,Map,_=>true);
        }
        var cell=GenRadial.RadialCellsAround(origin,25,false).FirstOrDefault(Fits,IntVec3.Invalid);
        if(!cell.IsValid){Log.Warning($"[RimRacing] No safe ground for the FRA supply crate at {Venue}/{Event}");return;}
        var crate=(Building_Crate)ThingMaker.MakeThing(def);
        var food=ThingMaker.MakeThing(ThingDefOf.MealSurvivalPack);food.stackCount=FraTimetable.SupplyMeals;
        supplies=new(){food.thingIDNumber};
        crate.TryAcceptThing(food,false);
        GenSpawn.Spawn(crate,cell,Map,Rot4.North);
    }
    // After the round: arrivals walk back aboard; whoever cannot (downed, dead) is carried, so nobody is stranded.
    void Recall(){
        if(recallUntil>=0)return;
        recallUntil=Find.TickManager.TicksGame+FraTimetable.RecallTicks;
        Messages.Message("RR_ShuttleRegroup".Translate(),Ship,MessageTypeDefOf.NeutralEvent,false);
        OrderBoarding();
    }
    void TickRecall(int tick){
        var here=Map.mapPawns.AllPawnsSpawned.Where(p=>passengers.Contains(p.thingIDNumber)).ToArray();
        if(tick%250==0)OrderBoarding();
        if(tick<recallUntil && here.Any(p=>!p.Downed && !p.Dead))return;
        // A reachable walker may already be on the way when the assistance deadline expires.
        if(here.Any(p=>CanWalk(p) && p.CurJobDef==BoardJob && p.pather.Moving && tick<recallUntil+FraTimetable.RecallTicks))return;
        foreach(var p in here)if(!p.Dead)Ship.Board(p);
        foreach(var corpse in Map.listerThings.ThingsInGroup(ThingRequestGroup.Corpse).OfType<Corpse>().Where(c=>passengers.Contains(c.InnerPawn.thingIDNumber)).ToArray())Ship.Board(corpse);
        if(passengers.Any(id=>!Ship.HasPassenger(id))){
            if(tick<recallUntil || tick%60!=0)return;
            // A rescuer or another map container may hold the passenger. Transfer that exact pawn or corpse.
            var bodies=new List<Corpse>();
            ThingOwnerUtility.GetAllThingsRecursively(Map,ThingRequest.ForGroup(ThingRequestGroup.Corpse),bodies);
            var held=new List<Pawn>();
            ThingOwnerUtility.GetAllThingsRecursively(Map,ThingRequest.ForGroup(ThingRequestGroup.Pawn),held);
            var missing=passengers.Where(id=>!Ship.HasPassenger(id)).ToArray();
            foreach(int id in missing){
                Thing found=bodies.FirstOrDefault(c=>c.InnerPawn.thingIDNumber==id)??(Thing)held.FirstOrDefault(p=>!p.Dead && p.thingIDNumber==id);
                if(found?.holdingOwner!=null && !Ship.RecoverHeld(found))return;
            }
        }
        recallUntil=-1;DepartForHome();
    }

    internal void StartRound(int year,CalendarRound round,ChampionshipSeason season,RoundInvitation invite){
        Year=year;Event=round.Id;course??=ChampionshipTracks.Build(Track);
        Race=season.StartVenue(round,course,unchecked(Find.World.info.Seed*397 ^ year*61+round.Day),invite);
        BayAssignmentWindow.OpenOfficial(Race);
        foreach(var seat in Race.Data.Seats.Where(s=>s.TeamId==ColonyTeam.Id)){
            seat.TeamColor=TeamRegistry.Current.Color;
            var entry=invite?.Seats?.FirstOrDefault(s=>s!=null && s.Driver==seat.CompetitorKey);
            seat.PaintIndex=(entry==null?null:Car(entry.Car))?.PaintIndex??0;
        }
    }
    void Return(){
        if(Ship==null){Flight=FlightPhase.Idle;return;}
        if(Flight is FlightPhase.Returning or FlightPhase.Unloading)return;
        // Seated drivers leave their cockpits first, so that the recall sees everybody on the ground.
        if(HasMap && !Map.GetComponent<RaceManager>().ReleaseVenue())return;
        if(scheduled && Flight==FlightPhase.Parked && Ship.Spawned && HasMap && recallUntil<0 &&
            passengers.Any(id=>!Ship.HasPassenger(id))){Recall();return;}
        DepartForHome();
    }
    void DepartForHome(){
        if(Ship.Spawned)Ship.TakeOff();else Ship.CancelApproach();
        Flight=FlightPhase.Returning;landingRetry=0;due=Find.TickManager.TicksGame+FraTimetable.ReturnTicks;cutoff=-1;
    }
    void FinishUnloading(){
        Ship.Destroy();Ship=null;Flight=FlightPhase.Idle;passengers.Clear();
    }
    void RestoreRace(){
        string snapshot=savedRace;
        savedRace=null;expectsRace=false;
        try{
            if(snapshot==null)throw new System.IO.InvalidDataException("Missing active away snapshot");
            var season=Season;
            if(!HasMap || Round==null || season==null || season.Decisions.ContainsKey(Event))
                throw new System.IO.InvalidDataException("Missing venue or closed calendar round");
            var restored=RaceWeekend.Read(course??=ChampionshipTracks.Build(Track),snapshot,null,true);
            if(restored.Data.EventId!=Event || restored.Data.Meeting!=MeetingType.FraGrandPrix ||
                restored.Data.Seats.Any(s=>s.TeamId==ColonyTeam.Id) && (Flight!=FlightPhase.Parked || Ship==null))
                throw new System.IO.InvalidDataException("Away round identity mismatch");
            Race=restored;
        }catch(Exception ex){AbortFailedRound(snapshot,ex);}
    }
    void AbortFailedRound(string snapshot,Exception ex){
        failedRace=snapshot;failedEvent=Event;restoreError=ex.ToString();
        Log.Warning($"[RimRacing] Aborting away round {Year}/{Event} at {Venue}/{Track}: {ex}");
        if(Event!=null)Season?.Decisions.TryAdd(Event,"Aborted");
        Race=null;boundSeats=null;Array.Clear(enteredCars);
        Return();
        if(HasMap)Map.GetComponent<RaceManager>().VenueTraffic(null,Find.TickManager.TicksGame);
        Messages.Message("RR_AwayInvalid".Translate(),MessageTypeDefOf.NegativeEvent,false);
    }
    protected override void Tick(){
        base.Tick();
        var office=FraOffice.Current;int tick=Find.TickManager.TicksGame;
        var season=Season;
        bool lostClaim=Race==null && Event!=null && season?.OnSite.GetValueOrDefault(Event)==true && !season.Decisions.ContainsKey(Event);
        if(PendingRestore || lostClaim)RestoreRace();
        if(Ship==null && Flight!=FlightPhase.Idle){
            Log.Warning($"[RimRacing] Missing shuttle reference at {Venue}/{Event} during {Flight}");
            Flight=FlightPhase.Idle;
        }
        Ship?.HealthTick();
        if(Flight==FlightPhase.HomeApproach){
            if(Ship.TouchDown())OpenBoarding();
            else if(!Ship.Approaching){Ship.Destroy();Ship=null;Flight=FlightPhase.Idle;flown=null;}
            return;
        }
        if(Flight==FlightPhase.Boarding){
            if(!scheduled){if(tick>=due){Ship.TakeOff();Flight=FlightPhase.Outbound;due=tick+600;}}
            else if(Round==null || season==null || season.Decisions.ContainsKey(Event) || Invitation==null || Invitation.Closed){
                // The round went away while the shuttle waited: everyone aboard gets off again at home.
                Flight=FlightPhase.Unloading;due=tick;cutoff=-1;
            }else{
                if(!reminded && tick>=cutoff-FraTimetable.ReminderTicks){
                    reminded=true;
                    if(!AllAboard){
                        Find.LetterStack.ReceiveLetter("RR_ShuttleReminderTitle".Translate(),"RR_ShuttleReminder".Translate(Label,Roster()),LetterDefOf.NeutralEvent,Ship);
                    }
                }
                bool auto=RacePlaySettings.Current.AutoBoard;
                if(auto && tick>=cutoff-4*FraTimetable.HourTicks && tick%250==0)OrderBoarding(true);
                if(tick>=cutoff || auto && tick%30==0 && AllAboard)Launch();
            }
        }
        if(Flight==FlightPhase.Returning && tick>=due-FraShuttle.ApproachTicks && tick>=landingRetry){
            if(!Ship.Approaching && !Ship.TryLandAtHome()){
                if(tick<due){landingRetry=due;return;}
                // No landing site remains. Recover the manifest using its saved home map and retry unfinished drops.
                if(Ship.Unload())FinishUnloading();else landingRetry=tick+600;
                return;
            }
            if(Ship.TouchDown()){Flight=FlightPhase.Unloading;due=tick+1;}
        }
        if(Flight==FlightPhase.Unloading && tick>=due){
            if(Ship.Unload())FinishUnloading();else due=tick+600;
        }
        if(Flight==FlightPhase.Outbound && tick>=due-FraShuttle.ApproachTicks){
            if(Year!=FraOffice.Year || Round==null || season==null || season.Decisions.ContainsKey(Event) || Invitation==null){Return();return;}
            Open();if(!Ship.Approaching && !Ship.TryLand(Map,scheduled?Paddock():Map.Center)){Return();return;}
            if(!Ship.TouchDown())return;
            Flight=FlightPhase.Parked;
            var inv=Invitation;
            if(scheduled)Disembark();
            else foreach(var s in inv.Seats.Where(s=>s!=null)){
                var p=Ship.FindAsset<Pawn>(s.Pawn);
                if(ColonyDrivers.OfAge(p) && !p.Dead && !p.Downed && p.Faction==Faction.OfPlayer && office.Book.Licences.ContainsKey(s.Driver) && Ship.FindAsset<GarageCar>(s.Car)?.TeamId==ColonyTeam.Id)
                    office.ConfirmArrival(Event,s.Driver,s.Vehicle);
            }
            if(inv.Arrived.Length==0)Return();
        }
        if(Flight==FlightPhase.Parked && recallUntil>=0 && HasMap && Race==null){TickRecall(tick);return;}
        // A developer trip starts an hour after arrival. Official rounds use their published schedule.
        if(Debug && Race==null && Flight==FlightPhase.Parked && tick>=debugPrepAt && season!=null && !season.Decisions.ContainsKey(Event) &&
            !season.OnSite.ContainsKey(Event) && Invitation.Arrived.Length>0){
            Invitation.Closed=true;season.OnSite[Event]=true;StartRound(Year,Round,season,Invitation);
        }
        if(Race==null){
            if(Flight==FlightPhase.Parked && (Year<FraOffice.Year || Round==null || season?.Decisions.ContainsKey(Event)!=false))Return();
            if(HasMap && tick%600==0 && Flight==FlightPhase.Idle)CheckRemoveMapNow();
            return;
        }
        try{TickRace(office,tick);}
        catch(Exception ex){AbortFailedRound(null,ex);}
    }
    // A pre-R2 trip keeps its drivers aboard the shuttle; an R2 trip seats them through the shared lifecycle.
    Pawn Resolve(WeekendSeat seat)=>scheduled?Map.GetComponent<RaceManager>().Members.FirstOrDefault(m=>m.Id==seat.Driver.Id)?.Pawn:
        Ship?.GetDirectlyHeldThings().OfType<Pawn>().FirstOrDefault(p=>ColonyDrivers.Key(p)==seat.CompetitorKey);
    internal void SampleVehiclePositions(RaceWeekend w){
        for(int i=0;i<enteredCars.Length;i++)if(enteredCars[i]!=null)
            previous[i]=w.Run.Cars[carIndex[i]].Pose.P;
    }
    internal void CreditVehicleMotion(RaceWeekend w){
        for(int i=0;i<enteredCars.Length;i++)if(enteredCars[i]!=null && !enteredCars[i].Destroyed)
            enteredCars[i].Drive((w.Run.Cars[carIndex[i]].Pose.P-previous[i]).Norm,w.Run.Models[w.Run.Cars[carIndex[i]].Model].Crew);
    }
    void TickRace(FraOffice office,int tick){
        var w=Race;var manager=Map.GetComponent<RaceManager>();
        if(w.Active){
            if(boundSeats!=w.Data.Seats)Bind();
            for(int i=0;i<2;i++)if(enteredCars[i]!=null){
                int j=carIndex[i];
                if(enteredCars[i].Destroyed)w.Withdraw(j);
                if(!scheduled){var p=Ship.FindAsset<Pawn>(pilotId[i]);if(p==null || p.Dead || p.Downed)w.Retire(j);}
            }
            manager.VenueTraffic(w,tick);
            w.SetRain(Map.weatherManager.RainRate);
            w.AdvanceTick(manager);
            if(!w.Active && !manager.Lingering && Map==Find.CurrentMap && w.Data.Phase is (WeekendPhase.QualifyingResults or WeekendPhase.Complete))
                Find.TickManager.Pause();
            if(!w.Active && !manager.Lingering)manager.VenueSessionEnded();
        }else if(manager.TickCooldown()){
        }else if(w.Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted){
            if(Debug){
                Season.Decisions.TryAdd(Event,w.Data.Phase.ToString());
                Messages.Message("RR_DebugGPOver".Translate(Label),MessageTypeDefOf.NeutralEvent,false);
            }else if(office.FinishAway(this))Verse.Current.Game.GetComponent<ColonyDrivers>().Credit(w,w.Run.Version>=SimulationVersion.DriverCareers?Venue:Venue+"/"+Track);
            else if(!office.Championships[Year].Decisions.ContainsKey(Event)){
                office.Championships[Year].Decisions[Event]="Aborted";
                Messages.Message("RR_AwayInvalid".Translate(),MessageTypeDefOf.NegativeEvent,false);
            }
            manager.ReleaseVenue();
            Race=null;boundSeats=null;Array.Clear(enteredCars);Return();
        }else if(scheduled){
            // The R2 lifecycle: drivers walk to their grid cells and sit in their cars before each session.
            if(boundSeats!=w.Data.Seats)Bind();
            for(int i=0;i<2;i++)if(enteredCars[i]!=null && enteredCars[i].Destroyed)w.Withdraw(carIndex[i]);
            manager.RequestVenueSession(w);
        }else RaceManager.StartSession(w,Resolve);
        if(!w.Active && !manager.Gathering && !manager.Lingering)manager.VenueTraffic(null,tick);
    }
    public override void GetChildHolders(List<IThingHolder> holders){base.GetChildHolders(holders);if(Ship!=null && !Ship.Spawned)holders.Add(Ship);}
    public override void ExposeData(){
        base.ExposeData();Scribe_Values.Look(ref Venue,"rrVenue");Scribe_Values.Look(ref Title,"rrTitle");Scribe_Values.Look(ref Track,"rrLayout");
        Scribe_Values.Look(ref Event,"rrEvent");Scribe_Values.Look(ref Year,"rrYear");Scribe_Values.Look(ref prepared,"rrPrepared");
        Scribe_Values.Look(ref Flight,"rrFlight");Scribe_Values.Look(ref due,"rrDue");
        if(Flight is FlightPhase.Parked or FlightPhase.Boarding or FlightPhase.Unloading)Scribe_References.Look(ref Ship,"rrParkedShip");else Scribe_Deep.Look(ref Ship,"rrFlyingShip");
        Scribe_Values.Look(ref RetiredLayout,"rrRetiredLayout");
        Scribe_Values.Look(ref scheduled,"rrScheduledTrip");Scribe_Values.Look(ref reminded,"rrBoardingReminded");
        Scribe_Values.Look(ref cutoff,"rrBoardingCutoff",-1);Scribe_Values.Look(ref recallUntil,"rrRecallUntil",-1);
        Scribe_Values.Look(ref flown,"rrFlownEvent");
        Scribe_Collections.Look(ref passengers,"rrPassengers",LookMode.Value);passengers??=new();
        Scribe_Values.Look(ref failedEvent,"rrFailedEvent");Scribe_Values.Look(ref failedRace,"rrFailedRace");
        Scribe_Values.Look(ref restoreError,"rrRestoreError");
        Scribe_Values.Look(ref suppliedEvent,"rrSuppliedEvent");Scribe_Values.Look(ref debugPrepAt,"rrDebugPrepAt");
        Scribe_Collections.Look(ref supplies,"rrSupplies",LookMode.Value);supplies??=new();
        string dr=Scribe.mode==LoadSaveMode.Saving && debugRound!=null?JsonSerializer.Serialize(debugRound):null;
        string di=Scribe.mode==LoadSaveMode.Saving && debugInvite!=null?JsonSerializer.Serialize(debugInvite):null;
        string ds=Scribe.mode==LoadSaveMode.Saving && debugSeason!=null?JsonSerializer.Serialize(debugSeason):null;
        Scribe_Values.Look(ref dr,"rrDebugRound");Scribe_Values.Look(ref di,"rrDebugInvite");Scribe_Values.Look(ref ds,"rrDebugSeason");
        if(Scribe.mode==LoadSaveMode.LoadingVars && dr!=null){
            debugRound=JsonSerializer.Deserialize<CalendarRound>(dr);
            debugInvite=di==null?null:JsonSerializer.Deserialize<RoundInvitation>(di);
            debugSeason=ds==null?null:JsonSerializer.Deserialize<ChampionshipSeason>(ds);
        }
        if(Scribe.mode==LoadSaveMode.Saving)savedRace=Race?.Save()??savedRace;
        bool active=savedRace!=null || expectsRace;
        Scribe_Values.Look(ref active,"rrAwayActive");
        if(Scribe.mode==LoadSaveMode.LoadingVars)expectsRace=active;
        Scribe_Values.Look(ref savedRace,"rrRace");
        if(Scribe.mode==LoadSaveMode.Saving && Race!=null)savedRace=null;
    }
    public override bool ShouldRemoveMapNow(out bool alsoRemoveWorldObject){
        alsoRemoveWorldObject=Debug;
        if(!HasMap || Race!=null || Flight!=FlightPhase.Idle || PendingRestore)return false;
        // Leave the world object and its coordinates intact. Vanilla may
        // unload an empty map once no one references or occupies it.
        if(RetiredLayout)return !FraOffice.PreserveSite(this);
        bool failedHere=restoreError!=null && failedEvent==Event;
        if(!failedHere && (Round==null || Season?.Decisions.ContainsKey(Event)!=true))return false;
        // Player things keep the map; unclaimed FRA emergency packs (by thing ID) do not.
        if(Map.mapPawns.AnyPawnBlockingMapRemoval || Map.listerThings.AllThings.Any(t=>t.Faction==Faction.OfPlayer ||
            t.def.category==ThingCategory.Item && !supplies.Contains(t.thingIDNumber)))return false;
        return true;
    }
    internal void Watch(){
        if(Race==null && Event!=null && FraOffice.Current.Round?.Id==Event){
            Messages.Message("RR_AwayBackground".Translate(),MessageTypeDefOf.NeutralEvent,false);return;
        }
        Open();var pos=Race?.Run.Cars.FirstOrDefault(c=>!c.Inactive)?.Pose.P??(CircuitTemplates.Find(Track)?.Finish.Center??(Track=="fr-stadium"?new V(20,0):TestCircuit.Gate.Center));
        CameraJumper.TryJump(Map.Center+new IntVec3((int)pos.X,0,(int)pos.Z),Map);
        if(Race!=null && Find.WindowStack.WindowOfType<StandingsWindow>()==null)Find.WindowStack.Add(new StandingsWindow(Map.GetComponent<RaceManager>()));
    }
    public override IEnumerable<Gizmo> GetGizmos(){
        foreach(var g in base.GetGizmos())yield return g;
        yield return RaceUI.Command("RR_AwayWatch".Translate(),RaceUI.Icon("Timing"),Watch);
        if(Race!=null && Race.Data.Control.Occupied)yield return new Command_Action{defaultLabel="RR_AwayStop".Translate(),icon=RaceUI.Icon("Stop"),
            action=()=>Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("RR_AwayStop".Translate(),()=>Race?.Abort()))};
    }
    public override IEnumerable<FloatMenuOption> GetFloatMenuOptions(Caravan caravan){
        foreach(var op in base.GetFloatMenuOptions(caravan))yield return op;
        foreach(var op in CaravanArrivalActionUtility.GetFloatMenuOptions(()=>true,()=>new VisitGrandPrix(this),"RR_AwayVisit".Translate(),caravan,Tile,this))yield return op;
    }
}
public sealed class VisitGrandPrix : CaravanArrivalAction {
    AwayVenue venue;
    public VisitGrandPrix(){}
    internal VisitGrandPrix(AwayVenue target){venue=target;}
    public override string Label=>"RR_AwayVisit".Translate();
    public override string ReportString=>Label;
    public override void Arrived(Caravan caravan){venue.Open();CaravanEnterMapUtility.Enter(caravan,venue.Map,CaravanEnterMode.Edge,CaravanDropInventoryMode.DoNotDrop);}
    public override void ExposeData(){base.ExposeData();Scribe_References.Look(ref venue,"rrVenue");}
}

// R2: a listed driver walks to the FRA shuttle and climbs aboard (vanilla EnterTransporter style).
public sealed class BoardShuttleJob : JobDriver
{
    FraShuttle Ship=>job.targetA.Thing as FraShuttle;
    public override bool TryMakePreToilReservations(bool errorOnFailed)=>true;
    protected override IEnumerable<Toil> MakeNewToils(){
        this.FailOn(()=>Ship==null || !Ship.Spawned || Ship.Venue?.MayBoard(pawn)!=true);
        yield return Toils_Goto.GotoThing(TargetIndex.A,PathEndMode.Touch);
        var enter=ToilMaker.MakeToil("BoardShuttle");
        enter.initAction=()=>{var ship=Ship;if(ship?.Venue?.MayBoard(pawn)==true)ship.Board(pawn);};
        enter.defaultCompleteMode=ToilCompleteMode.Instant;
        yield return enter;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;
using RimRacing.Core;

namespace RimRacing.Integration;

public class RaceDutyJob : JobDriver
{
    public override bool TryMakePreToilReservations(bool error)=>pawn.Reserve(job.targetA,job,1,-1,null,error);
    protected override IEnumerable<Toil> MakeNewToils(){
        yield return Toils_Goto.GotoCell(TargetIndex.A,PathEndMode.OnCell);
        var wait=ToilMaker.MakeToil();wait.defaultCompleteMode=ToilCompleteMode.Never;
        this.FailOn(()=>!pawn.Spawned || !pawn.Map.GetComponent<RaceManager>().OnDuty(pawn));
        yield return wait;
    }
}

public sealed class RaceMember : IExposable
{
    public Pawn Pawn;
    public int Id=-1;
    public string Name;
    public IntVec3 Cell;
    public bool Assigned;
    public bool Driver=>Id>=0;
    public void ExposeData(){
        Scribe_References.Look(ref Pawn,"pawn");Scribe_Values.Look(ref Id,"driver",-1);
        Scribe_Values.Look(ref Name,"name");Scribe_Values.Look(ref Cell,"cell");Scribe_Values.Look(ref Assigned,"assigned");
    }
}

public sealed partial class RaceManager
{
    internal List<RaceMember> Members=new();
    // rrView was the 3x3 centre in existing live weekend saves.
    private IntVec3 viewing=IntVec3.Invalid;
    private int viewingAreaId=-1;
    Area_Allowed ActiveViewing=>ViewingArea.Resolve(map,viewingAreaId);
    bool ViewingContains(IntVec3 cell)=>viewingAreaId>=0?ActiveViewing?[cell]==true:viewing.IsValid && CellRect.CenteredOn(viewing,1).Contains(cell);
    IEnumerable<IntVec3> ViewingCells()=>viewingAreaId>=0?ActiveViewing?.ActiveCells??Enumerable.Empty<IntVec3>():
        viewing.IsValid?CellRect.CenteredOn(viewing,1).Cells:Enumerable.Empty<IntVec3>();
    void UseArea(Area_Allowed area){viewingAreaId=area?.ID??-1;viewing=IntVec3.Invalid;}
    private bool gathering;
    private int gatherTicks,standbyUntil;
    // R2: an FR away round is owned by its venue; the venue lends it to this map for the shared driver lifecycle.
    internal RaceWeekend Venue=>(map.Parent as AwayVenue)?.Race;
    internal RaceWeekend Live=>Weekend??Venue;
    bool StandingBy=>standbyUntil>Find.TickManager.TicksGame && Live?.Data.Phase is WeekendPhase.QualifyingResults or WeekendPhase.Grid;
    bool FitToWait(Pawn p)=>Eligible(p) && ColonyDrivers.CanDrive(p) && !p.health.HasHediffsNeedingTend() &&
        p.needs.food?.CurLevelPercentage>=.25f && (p.needs.rest==null || p.needs.rest.CurLevelPercentage>=.25f);
    internal float ViewerWeight(Pawn p)=>(RacePlaySettings.Current?.SpectatorWeight??1f)*(Members.Any(m=>!m.Driver && m.Pawn==p)?2:1);
    bool CanWatch(Pawn p)=>Live?.Active==true && !Live.Data.Control.Red && Eligible(p) && p.needs.joy!=null &&
        p.GetTimeAssignment().allowJoy && p.needs.food?.CurLevelPercentage>=.3f && (p.needs.rest==null || p.needs.rest.CurLevelPercentage>=.25f) &&
        !Members.Any(m=>m.Driver && m.Pawn==p);
    internal bool MayWatch(Pawn p,IntVec3 c,bool guest)=>ViewingContains(c) && ViewingArea.Safe(map,c) &&
        (guest?GuestWatching(p):CanWatch(p) && ViewerWeight(p)>0 && !c.IsForbidden(p) && c.GetDangerFor(p,map)==Danger.None);
    internal Job WatchJob(Pawn p,JobDef job){
        if(!CanWatch(p) || ViewerWeight(p)<=0)return null;
        foreach(var c in ViewingCells())
            if(ViewingArea.Safe(map,c) && !c.IsForbidden(p) && c.GetDangerFor(p,map)==Danger.None && p.CanReserveAndReach(c,PathEndMode.OnCell,Danger.None))
                return JobMaker.MakeJob(job,c);
        return null;
    }
    static readonly JoyKindDef Dexterity=DefDatabase<JoyKindDef>.GetNamed("Gaming_Dexterity");
    internal static void DrivingJoy(Pawn p)=>p.needs.joy?.GainJoy(.36f/2500f*(RacePlaySettings.Current?.DrivingJoyFactor??.5f),Dexterity);
    IEnumerable<IntVec3> HoldingCells(GarageCar car,StartGate gate){
        if(car!=null && RacingGarage.Home(car) is {Available:true} home && home.Map==map)
            foreach(var c in GenRadial.RadialCellsAround(home.Position,5,true))yield return c;
        foreach(var c in GenRadial.RadialCellsAround(gate.Position,14,true))yield return c;
    }
    bool SafeHolding(Pawn p,IntVec3 c)=>ViewingArea.Safe(map,c) && c.GetEdifice(map)==null && !c.IsForbidden(p) &&
        c.GetDangerFor(p,map)==Danger.None && p.CanReserveAndReach(c,PathEndMode.OnCell,Danger.None);

    internal bool Gathering=>gathering;
    // What a round away from home is waiting for between qualifying and the race.
    internal int RestLeft=>StandingBy?standbyUntil-Find.TickManager.TicksGame:0;
    internal int GatherLeft=>gathering?Math.Max(0,2500-gatherTicks):0;
    private static HediffDef Cockpit=>DefDatabase<HediffDef>.GetNamed("RR_InCockpit");
    internal bool Eligible(Pawn p)=>p!=null && p.Spawned && p.Map==map && p.IsFreeColonist && !p.Dead && !p.Downed &&
        !p.InMentalState && !p.Drafted && p.health.capacities.CapableOf(PawnCapacityDefOf.Moving);
    private static JobDef Duty(RaceMember m)=>DefDatabase<JobDef>.GetNamed(m.Driver?"RR_DriveSeat":"RR_Spectate");
    // An away venue restores its race in the world tick after loading; until then its saved duties stay valid.
    internal bool OnDuty(Pawn p)=>Practising && p==practiceDriver || GuestWatching(p) ||
        (Live!=null && (gathering || Live.Active || StandingBy) || map.Parent is AwayVenue{PendingRestore:true}) && Members.Any(m=>m.Assigned && m.Pawn==p);
    static JobDef seatJob;
    static JobDef SeatJob=>seatJob??=DefDatabase<JobDef>.GetNamed("RR_DriveSeat");
    // R2 cockpit: a driver who walked to the grid cell of their own car for the session being gathered or run
    // gets in: the pawn moves into the map's cockpit container (RaceCockpit) and is no longer on the ground.
    // Walking to the car, between sessions and after leaving it they are ordinary pawns. Every way out of the
    // cockpit (session end, retirement, medical evacuation, abort, recovery) goes through Eject to safe ground.
    static ThingDef cockpitDef;
    static ThingDef CockpitDef=>cockpitDef??=ThingDef.Named("RR_RaceCockpit");
    RaceCockpit cockpit;
    RaceCockpit Cabin(bool create){
        if(cockpit!=null && cockpit.Spawned && cockpit.Map==map)return cockpit;
        cockpit=map.listerThings.ThingsOfDef(CockpitDef).OfType<RaceCockpit>().FirstOrDefault();
        if(cockpit!=null || !create)return cockpit;
        var origin=SafeOrigin(null);
        bool Free(IntVec3 c)=>SafeGround(c) && !GenSpawn.WouldWipeAnythingWith(c,Rot4.North,CockpitDef,map,_=>true);
        var cell=GenRadial.RadialCellsAround(origin,30,true).FirstOrDefault(Free,IntVec3.Invalid);
        if(!cell.IsValid)cell=map.AllCells.FirstOrDefault(Free,IntVec3.Invalid);
        if(!cell.IsValid)return null;
        return cockpit=(RaceCockpit)GenSpawn.Spawn(ThingMaker.MakeThing(CockpitDef),cell,map);
    }
    internal bool Seated(Pawn p)=>p!=null && Cabin(false) is {} c && (c.Holds(p) || p.Dead && c.Holds(p.Corpse));
    bool AtSeat(RaceMember m)=>m.Assigned && m.Pawn is {Spawned:true} p && p.Map==map && p.Position==m.Cell && p.CurJobDef==SeatJob &&
        !p.pather.Moving && !p.Downed;
    // Ready to drive: present, fit, not urgently hungry or exhausted, no wound needing a doctor.
    // A driver who is not ready eats, sleeps or is treated first, or misses the session.
    bool ReadyToDrive(Pawn p)=>FitToWait(p);
    bool SeatNow(RaceMember m){
        var c=Cabin(true);if(c==null || !c.Seat(m.Pawn))return false;
        if(m.Pawn.health.hediffSet.GetFirstHediffOfDef(Cockpit) is Hediff legacy)m.Pawn.health.RemoveHediff(legacy);
        return true;
    }
    bool SafeGround(IntVec3 c)=>ViewingArea.Safe(map,c) && c.GetEdifice(map)==null && !c.Fogged(map) && (Closure==null || Closure.Side(c)>=0);
    // Home: next to the garage of the driver's car (or the start gate); away: next to the pit lane.
    IntVec3 SafeOrigin(RaceMember m){
        if(map.Parent is AwayVenue v)return v.PaddockCell;
        var seat=m==null?null:Live?.Data.Seats.FirstOrDefault(s=>s.Driver.Id==m.Id);
        var car=seat?.VehicleId==null?null:map.listerThings.AllThings.OfType<GarageCar>().FirstOrDefault(x=>x.VehicleId==seat.VehicleId);
        if(car!=null && RacingGarage.Home(car) is {} home && home.Map==map)return home.Position;
        if(packGate!=null && packGate.Spawned && packGate.Map==map)return packGate.Position;
        return map.listerBuildings.allBuildingsColonist.OfType<RacingGarage>().FirstOrDefault()?.Position??map.Center;
    }
    // Once the course opens, healthy drivers can use their grid. Medical exits stay off the course.
    IntVec3 SafeCell(RaceMember m){
        bool normalExit=m?.Assigned==true && Live?.Active!=true && Closure==null && ColonyDrivers.Fit(m.Pawn) &&
            !m.Pawn.health.HasHediffsNeedingTend() && !HealthAIUtility.ShouldSeekMedicalRest(m.Pawn);
        var origin=normalExit?(m.Cell.InBounds(map)?m.Cell:packGate?.Position??(map.Parent as AwayVenue)?.PaddockCell??map.Center):SafeOrigin(m);
        if(normalExit){
            foreach(var grid in GenRadial.RadialCellsAround(origin,8,true))
                if(grid.InBounds(map) && grid.Standable(map) && grid.GetEdifice(map)==null &&
                    !grid.Fogged(map) && grid.GetFirstPawn(map)==null && grid.GetDangerFor(m.Pawn,map)==Danger.None)return grid;
        }
        bool reach=origin.InBounds(map) && origin.Standable(map);
        foreach(var c in GenRadial.RadialCellsAround(origin,25,true))
            if(c.InBounds(map) && SafeGround(c) && c.GetFirstPawn(map)==null &&
                (!reach || map.reachability.CanReach(origin,c,PathEndMode.OnCell,TraverseParms.For(TraverseMode.PassDoors))))return c;
        foreach(var c in map.AllCells)if(SafeGround(c))return c;
        return IntVec3.Invalid;
    }
    int ejectFaultTick=-1;
    // Transfers the original pawn or corpse to the validated exit cell. Returns false only when the map
    // has no safe ground at all: the occupant stays held (not lost) and the next tick retries, with one warning.
    bool Eject(RaceMember m){
        var c=Cabin(false);if(c==null)return true;
        Thing t=m.Pawn!=null && c.Holds(m.Pawn)?m.Pawn:m.Pawn?.Corpse is Corpse body && c.Holds(body)?body:null;
        if(t==null){
            // A driver who died in the cockpit and whose corpse was left in no container is placed on safe ground.
            if(m.Pawn is {Dead:true,Corpse:{Spawned:false,Destroyed:false,holdingOwner:null} lost} && SafeCell(m) is {IsValid:true} spot)GenSpawn.Spawn(lost,spot,map);
            return true;
        }
        var cell=SafeCell(m);
        if(cell.IsValid && c.Eject(t,cell))return true;
        // Last resort when the map has no safe ground at all and no session is running: any standable cell.
        if(Live?.Active!=true && map.AllCells.FirstOrDefault(x=>x.Standable(map) && x.GetFirstPawn(map)==null,IntVec3.Invalid) is {IsValid:true} any && c.Eject(t,any))return true;
        if(ejectFaultTick<0){ejectFaultTick=Find.TickManager.TicksGame;Log.Warning($"[RimRacing] No safe ground to leave the cockpit for {m.Name} on {map}");}
        return false;
    }
    void ClearEmptyCockpit(){if(Cabin(false) is {Count:0} c && !Members.Any(x=>x.Assigned)){c.Destroy();cockpit=null;}}
    // A seated driver who lost the ability to drive (injury, illness, death): out of this session, carried by the
    // FRA to safe ground next to the pit or garage. No treatment is given; vanilla rescue and doctors take over.
    void Evacuate(RaceMember m,RaceWeekend w){
        var car=Car(w,m.Id);
        if(car!=null){
            int slot=car.Id;
            if(w.Active){if(!car.Inactive)w.Retire(slot);}
            else w.Withdraw(slot);
        }
        Messages.Message("RR_CockpitEvacuated".Translate(m.Name),new LookTargets(m.Pawn?.Corpse??(Thing)m.Pawn),MessageTypeDefOf.NegativeEvent,false);
        Release(m);
    }
    internal void TickCockpit(){Cabin(false)?.TickHealth(Find.TickManager.TicksGame);}
    static RaceEntry Car(RaceWeekend w,int id){
        foreach(var c in w.Run.Cars)if(w.Data.Seats[c.Id].Driver.Id==id)return c;
        return null;
    }
    // The grid cell of the member's car at the start of the session being gathered (qualifying start or race grid).
    IntVec3 SeatCell(RaceMember m,HashSet<IntVec3> taken){
        var car=Car(Live,m.Id);if(car==null)return IntVec3.Invalid;
        var origin=RaceOrigin;var p=car.Pose.P;
        var cell=new UnityEngine.Vector3((float)p.X+origin.x,0,(float)p.Z+origin.z).ToIntVec3();
        foreach(var c in GenRadial.RadialCellsAround(cell,2.9f,true))
            if(c.InBounds(map) && !taken.Contains(c) && c.Standable(map) && c.GetEdifice(map)==null && m.Pawn.CanReserveAndReach(c,PathEndMode.OnCell,Danger.Deadly))return c;
        return IntVec3.Invalid;
    }
    public string DriverName(int id){
        var seat=Live?.Data.Seats.FirstOrDefault(s=>s.Driver.Id==id);
        return DriverText.Show(seat?.CompetitorKey,seat?.DriverLabel)??Members.FirstOrDefault(m=>m.Id==id)?.Name??TeamGrid.DriverCode(id);
    }
    internal void Bind(IEnumerable<Pawn> drivers,IEnumerable<Pawn> viewers,Area_Allowed area){
        UseArea(area);
        var seats=Weekend.Data.Seats.OrderBy(s=>s.TeamOrder).ThenBy(s=>s.Driver.Id).ToArray();
        int i=0;
        foreach(var p in drivers){
            var seat=seats[i++];if(p==null)continue;int index=Array.IndexOf(Weekend.Data.Seats,seat);
            if(!ColonyDrivers.OfAge(p)){Weekend.Withdraw(index);continue;}
            seat.DriverLabel=p.LabelShortCap.ToString();seat.CompetitorKey=ColonyDrivers.Key(p);
            seat.Driver=seat.Permanent=ColonyDrivers.Permanent(p,packGate.CourseKey,packGate.FraId);
            int id=seat.Driver.Id; // F2.1: a former professional keeps the professional's ID
            Pack.Cars[index].Driver=DriverState.Start(seat.Driver,Pack.Seed);
            Members.Add(new(){Pawn=p,Id=id,Name=p.LabelShortCap.ToString()});
        }
        foreach(var p in viewers)Members.Add(new(){Pawn=p});
    }
    private void Release(RaceMember m){
        var p=m.Pawn;
        if(!Eject(m))return; // stays assigned and held until safe ground is found
        m.Assigned=false;
        if(p==null || p.Destroyed)return;
        if(m.Driver && p.health?.hediffSet.GetFirstHediffOfDef(Cockpit) is Hediff mark)p.health.RemoveHediff(mark);
        if(p.Spawned && p.CurJobDef==Duty(m))p.jobs.EndCurrentJob(JobCondition.InterruptForced);
    }
    void EndVoluntaryViewing(){
        // Ending a job can synchronously despawn a colonist or assign another job.
        foreach(var p in map.mapPawns.FreeColonistsSpawned.ToArray())
            if(p.Map==map && p.CurJobDef?.defName=="RR_WatchRace")p.jobs.EndCurrentJob(JobCondition.Succeeded);
    }
    private void ReleaseAll(){
        cooldown=null;OpenCourse();gathering=false;standbyUntil=0;
        foreach(var m in Members.ToArray())Release(m);
        EndVoluntaryViewing();ClearEmptyCockpit();
    }
    internal void AbortWeekend(){
        var w=Weekend;
        if(w==null || w.Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted)return;
        w.Abort();
        try{Archive();}finally{ReleaseAll();}
    }
    // R2: a destroyed or removed car does not take part in the rest of the weekend (DNS before a session, DNF in one).
    internal void WithdrawVehicle(string vehicleId){
        var w=Live;if(w==null || vehicleId==null)return;
        for(int i=0;i<w.Data.Seats.Length;i++)if(w.Data.Seats[i].VehicleId==vehicleId)w.Withdraw(i);
    }
    private void BeginGathering(){
        if(gathering)return;
        gathering=true;gatherTicks=0;
        AssignSeats(true);
    }
    bool Withdrawn(RaceMember m)=>Live.Data.Seats.FirstOrDefault(s=>s.Driver.Id==m.Id)?.Withdrawn!=false;
    // Every driver who is ready walks to the grid cell of their own car (R2: replaces holding cells). Drivers who
    // are not ready yet (hungry, tired, wounded) are left to vanilla needs and asked again while the gathering lasts.
    void AssignSeats(bool fresh){
        var taken=new HashSet<IntVec3>(Members.Where(m=>m.Driver && m.Assigned && !fresh).Select(m=>m.Cell));
        foreach(var m in Members){
            if(!m.Driver)continue;
            if(Seated(m.Pawn)){if(Withdrawn(m))Release(m);else taken.Add(m.Cell);continue;}
            if(!Eligible(m.Pawn) || !ReadyToDrive(m.Pawn) || Withdrawn(m)){if(m.Assigned)Release(m);continue;}
            if(!fresh && m.Assigned)continue;
            var cell=SeatCell(m,taken);
            if(!cell.IsValid){if(m.Assigned)Release(m);continue;}
            taken.Add(cell);
            if(m.Assigned && m.Cell==cell && m.Pawn.CurJobDef==Duty(m))continue;
            if(m.Assigned)Release(m);
            m.Cell=cell;m.Assigned=true;
            if(!m.Pawn.jobs.TryTakeOrderedJob(JobMaker.MakeJob(Duty(m),m.Cell)))m.Assigned=false;
        }
    }
    // An FR away venue asks for the next session: gather its drivers, or start at once when none is present.
    internal void RequestVenueSession(RaceWeekend w){
        if(gathering || w.Active)return;
        if(w.Data.Phase is not (WeekendPhase.Preparation or WeekendPhase.Grid)){
            // Between qualifying and the race the drivers stand by (rest allowed) before the grid is gathered.
            if(standbyUntil>Find.TickManager.TicksGame)return;
            w.Advance();return;
        }
        if(!Members.Any(m=>m.Driver && Eligible(m.Pawn))){StartSession(w,s=>Members.FirstOrDefault(m=>m.Id==s.Driver.Id)?.Pawn);return;}
        BeginGathering();
    }
    internal void VenueSessionEnded(){
        if(Venue==null)return;
        if(Venue.Data.Phase==WeekendPhase.QualifyingResults)BeginStandby();else ReleaseAll();
    }
    internal bool ReleaseVenue(){
        ReleaseAll();
        Members.RemoveAll(m=>!Seated(m.Pawn));
        return Members.Count==0;
    }
    internal void AddVenueDriver(Pawn p,int id,string name){if(!Members.Any(m=>m.Pawn==p))Members.Add(new(){Pawn=p,Id=id,Name=name});}
    internal static void StartSession(RaceWeekend w,Func<WeekendSeat,Pawn> resolve){
        bool grid=w.Data.Phase==WeekendPhase.Grid;
        bool sample=grid || w.Data.Phase==WeekendPhase.Preparation;
        // R2: a driver who cannot take the seat does not start this session (DNS), also between qualifying and the race.
        if(sample && w.Run.Version>=SimulationVersion.DriverCareers)
            for(int i=0;i<w.Data.Seats.Length;i++)
                if(w.Data.Seats[i].Permanent!=null && !w.Data.Seats[i].Withdrawn && !ColonyDrivers.CanDrive(resolve(w.Data.Seats[i])))w.Withdraw(i);
        w.Advance();
        if(!sample || w.Run.Version<SimulationVersion.DriverCareers)return;
        foreach(var car in w.Run.Cars){
            var seat=w.Data.Seats[car.Id];
            if(seat.Permanent==null || seat.Withdrawn)continue;
            var pawn=resolve(seat);
            if(!ColonyDrivers.CanDrive(pawn)){w.Retire(car.Id);continue;}
            seat.Driver=ColonyDrivers.Body(pawn,seat.Permanent,out _);
            car.Driver=DriverState.Start(seat.Driver,w.Run.Seed);
            if(grid){
                seat.RaceLearning=ColonyDrivers.Learning(pawn);
                car.Launch=car.Driver.ReactionTicks(seat.GridDraw.Value);
            }else seat.QualifyingLearning=ColonyDrivers.Learning(pawn);
        }
    }
    // After qualifying every driver leaves the cockpit for safe ground and may rest; the race grid is gathered later
    // from the qualifying result.
    void BeginStandby(){
        OpenCourse();EndVoluntaryViewing();
        standbyUntil=Find.TickManager.TicksGame+(RacePlaySettings.Current?.StandbyTicks??1250);
        foreach(var m in Members.Where(m=>m.Assigned).ToArray())Release(m);
        ClearEmptyCockpit();
    }
    private void PeopleTick(){
        var Weekend=Live;
        if(Weekend==null){
            if(Members.Count>0){ReleaseAll();Members.Clear();}
            return;
        }
        if(!gathering && !Weekend.Active && standbyUntil!=0){
            // Standing by between qualifying and the grid: nobody is held; release duties left by older saves.
            foreach(var m in Members.Where(m=>m.Assigned && !Seated(m.Pawn)).ToArray())Release(m);
            if(!StandingBy)standbyUntil=0;
        }
        if(gathering){
            foreach(var m in Members.Where(x=>x.Driver && Seated(x.Pawn)).ToArray())
                if(m.Pawn.Dead || !ColonyDrivers.Fit(m.Pawn))Evacuate(m,Weekend);
            foreach(var m in Members.Where(x=>x.Driver && AtSeat(x)).ToArray())SeatNow(m);
            if(Find.TickManager.TicksGame%60==0)AssignSeats(false);
            // Waiting for every driver who is here and able to drive, including those still eating or resting.
            bool waiting=Members.Any(x=>x.Driver && !Seated(x.Pawn) && !Withdrawn(x) && Eligible(x.Pawn) && ColonyDrivers.CanDrive(x.Pawn));
            if(waiting){
                if(++gatherTicks<2500)return;
                if(Venue==null){ReleaseAll();Messages.Message("RR_GatherFailed".Translate(),packGate,MessageTypeDefOf.RejectInput,false);return;}
                // An FR round keeps its schedule: drivers who are not seated in time do not start this session.
                if(gatherTicks==2500)Messages.Message("RR_GatherFailed".Translate(),MessageTypeDefOf.NegativeEvent,false);
            }
            if(!ClearCourse())return;
            // R2: only drivers seated in their own car start; the others do not start this session (DNS).
            foreach(var m in Members.Where(x=>x.Driver && !Seated(x.Pawn)).ToArray()){
                int slot=Array.FindIndex(Weekend.Data.Seats,s=>s.Driver.Id==m.Id);
                if(slot>=0)Weekend.Withdraw(slot);
                if(m.Assigned)Release(m);
            }
            gathering=false;standbyUntil=0;StartSession(Weekend,s=>Members.FirstOrDefault(m=>m.Id==s.Driver.Id)?.Pawn);Array.Clear(liveries);
        }
        if(!Weekend.Active){
            // Loaded from a save made during the cool-down lap: straight to the results.
            if(Weekend.Data.Phase==WeekendPhase.Complete && !Lingering && Members.Any(m=>m.Assigned))ReleaseAll();
            return;
        }
        Weekend.SetOccupied(TrackOccupied(Find.TickManager.TicksGame%120==0) || courseObstructed || threatSince>=0);
        foreach(var m in Members.ToArray()){
            var p=m.Pawn;
            if(!m.Driver){if(m.Assigned)Release(m);continue;} // a forced spectator restored from an older save
            var c=Car(Weekend,m.Id);
            if(c==null)continue;
            // A driver standing on the grid cell (a save from before the cockpit container) gets in now.
            if(!Seated(p) && AtSeat(m))SeatNow(m);
            bool seated=Seated(p);
            // Health keeps running in the cockpit: a driver who can no longer drive is retired and evacuated.
            if(seated && (p.Dead || !ColonyDrivers.Fit(p))){Evacuate(m,Weekend);continue;}
            if(c.Inactive){
                // A finished qualifying run: the car is parked with its driver aboard until the session ends.
                if(m.Assigned && !seated)Release(m);
                continue;
            }
            if(!seated){Weekend.Retire(c.Id);if(m.Assigned)Release(m);continue;}
            if(!Weekend.Data.Control.Red)DrivingJoy(p);
        }
    }
    private void ExposePeople(){
        Scribe_Collections.Look(ref Members,"rrMembers",LookMode.Deep);
        Members??=new();
        Scribe_Values.Look(ref viewing,"rrView",IntVec3.Invalid);
        Scribe_Values.Look(ref viewingAreaId,"rrActiveViewingArea",-1);
        Scribe_Values.Look(ref clearTicks,"rrClearTicks");
        Scribe_Values.Look(ref standbyUntil,"rrDriverStandbyUntil");
        Scribe_Values.Look(ref gathering,"rrGathering");Scribe_Values.Look(ref gatherTicks,"rrGatherTicks");
    }
}

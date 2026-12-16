using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json;
using RimWorld;
using RimRacing.Core;
using Verse;
using Verse.AI;
using Verse.AI.Group;

namespace RimRacing.Integration;

public sealed partial class FraOffice {
    internal StartGate HostGate(CalendarRound r){
        var c=Book.Circuits.GetValueOrDefault(r.Venue)??Book.FormerCertificates.GetValueOrDefault(r.Venue);
        if(c==null)return null;
        return Find.Maps.FirstOrDefault(m=>m.uniqueID==c.Map)?.listerBuildings.allBuildingsColonist.OfType<StartGate>().FirstOrDefault(g=>g.FraId==c.Id);
    }
    internal bool HostStillRunning(CalendarRound r){
        var w=HostGate(r)?.Map.GetComponent<RaceManager>().Weekend;
        return w!=null && w.Data.EventId==r.Id && w.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted);
    }
    internal void HostNotices(){
        if(!Book.Seasons.TryGetValue(Year,out var rounds) || !Championships.TryGetValue(Year,out var season))return;
        foreach(var r in rounds.Where(r=>r.Home && season.OnSite.GetValueOrDefault(r.Id) && !season.Decisions.ContainsKey(r.Id))){
            if(!HostStillRunning(r)){season.Decisions[r.Id]="Aborted";HostMessage(r,"MissingRace");}
        }
        foreach(var r in rounds.Where(r=>r.Home && r.Day>=season.FirstDay && !season.Decisions.ContainsKey(r.Id) && !season.OnSite.ContainsKey(r.Id))){
            if(Day>r.Day){season.Decisions[r.Id]="NotHeld";HostMessage(r,"Expired");}
            else if(Day>=r.Day-2 && Book.HostNotices.Add(r.Id))HostMessage(r,"Notice");
        }
    }
    static void HostMessage(CalendarRound r,string key)=>Find.LetterStack.ReceiveLetter(r.Name+" GP",
        ("RR_Host"+key).Translate(r.Day),LetterDefOf.NeutralEvent);
    internal string HostStatus(CalendarRound r){
        var g=HostGate(r);if(g==null)return "Missing";
        g.Refresh();if(!HostCertificate(g,r))return "Review";
        if(GenHostility.AnyHostileActiveThreatToPlayer(g.Map))return "Threat";
        var m=g.Map.GetComponent<RaceManager>();
        if(m.ActivityBusy)return "Busy";
        return "Ready";
    }
    internal bool HostCertificate(StartGate g,CalendarRound r)=>g!=null && g.GradeOne && !g.Dirty &&
        g.CertifiedGeometry!=null && g.FraVersion==r.Track && (g.CurrentRegistration ||
        r.Home && Book.FormerCertificates.GetValueOrDefault(r.Venue)?.Version==r.Track && r.Venue==g.FraId);
    internal bool StartHost(CalendarRound r,Area_Allowed area){
        if(!r.Home || Day!=r.Day || !Book.Seasons.TryGetValue(Year,out var calendar) || !calendar.Contains(r) || HostStatus(r)!="Ready" || !Championships.TryGetValue(Year,out var season) || season.Final!=null || r.Day<season.FirstDay || season.Decisions.ContainsKey(r.Id) || season.OnSite.ContainsKey(r.Id))return false;
        var gate=HostGate(r);var manager=gate.Map.GetComponent<RaceManager>();
        if(!ViewingArea.Usable(gate.Map,area) || ViewingArea.AssignmentProblem(gate,area)!=null)return false;
        ViewingArea.Warn(gate,area);
        var invite=Entries.Invitations.GetValueOrDefault(r.Id);
        var members=new List<RaceMember>();
        foreach(var s in invite?.Seats??Array.Empty<EntrySeat>()){
            if(s==null)continue;
            var pawn=gate.Map.mapPawns.FreeColonistsSpawned.FirstOrDefault(p=>ColonyDrivers.Key(p)==s.Driver);
            var car=manager.Entries().FirstOrDefault(c=>c.VehicleId==s.Vehicle);
            if(s.Pawn< -1 && Contract(s.Pawn,Year)?.Key==s.Driver && CarReady(car)=="Ready"){
                ConfirmArrival(r.Id,s.Driver,s.Vehicle);continue;
            }
            if(Readiness(pawn,car)=="Ready" && ConfirmArrival(r.Id,s.Driver,s.Vehicle))
                members.Add(new(){Id=s.Profile.Id,Pawn=pawn,Name=s.Name});
        }
        if(!ClaimVenue(Year,r,true))return false;
        try{
            var w=season.StartVenue(r,gate.Traffic,unchecked(Find.World.info.Seed*397 ^ Year*61+r.Day),invite);
            manager.BeginHost(gate,r,w,members,area);
        }catch{
            manager.Cancel(gate);season.Decisions.TryAdd(r.Id,"Aborted");throw;
        }
        return true;
    }
    internal bool SettleHost(int year,CalendarRound r,RaceWeekend w){
        var season=Championships[year];
        var absent=new RoundInvitation{EventId=r.Id,Closed=true};
        bool settled=season.Admission!=null && Entries.Invitations.ContainsKey(r.Id)
            ?SettleVenue(year,r,w)
            :season.Confirm(r,w,()=>Verse.Current.Game.GetComponent<RaceArchive>().Store(w,r.Venue+"/"+r.Track,absent.Absences(r.Id,season.Admission)),true);
        if(settled && w.Data.Phase==WeekendPhase.Complete)Sport.Track(r.Venue).GrandsPrix.Add(r.Id);
        return settled;
    }
}

public sealed partial class RaceManager {
    int homeYear,homeStart;
    CalendarRound homeRound;
    HostGeometry frozenGeometry;
    string savedHostRound,savedGeometry;
    string frozenKey;
    HashSet<Cell> frozenCells;
    int threatSince=-1;
    bool geometryDirty,courseObstructed;
    void FreezeCourse(StartGate gate){
        frozenGeometry=gate.CertifiedGeometry;frozenKey=gate.CourseKey;frozenCells=null;geometryDirty=true;
    }
    internal void NotifyFrozenSurface(StartGate gate,IntVec3 c){
        if(Practising && gate==trialGate && Closure?.Side(c)<0 &&
            (c.GetTerrain(map).defName is not ("RR_Asphalt" or "RR_Gravel" or "RR_PitAsphalt") || c.GetEdifice(map)?.def.passability==Traversability.Impassable)){EndPractice();return;}
        if(gate==trialGate && Trial is TrackedTrial trial && trial.Gravel?.Contains(new(c.x,c.z))==true &&
            (c.GetTerrain(map).defName!="RR_Gravel" || c.GetEdifice(map)?.def.passability==Traversability.Impassable))Cancel(gate);
        if(frozenGeometry==null || gate!=packGate || Weekend?.Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted)return;
        frozenCells??=frozenGeometry.Footprint().ToHashSet();
        if(frozenCells.Contains(new(c.x,c.z)))geometryDirty=true;
    }
    List<Pawn> guests=new();
    internal int ProtectionEnd=>homeRound!=null && Weekend?.Data.Phase is not (WeekendPhase.Aborted or WeekendPhase.Complete)?homeStart+(homeRound.Rules>=SimulationVersion.GrandPrix?42000:30000):0;
    internal IEnumerable<Cell> ClosedPavement=>map.Parent is AwayVenue?VenuePavement:frozenGeometry?.Footprint()??packGate.Pavement;
    IEnumerable<Cell> VenuePavement=>map.AllCells.Where(c=>c.GetTerrain(map).defName is "RR_Asphalt" or "RR_PitAsphalt").Select(c=>new Cell(c.x,c.z));
    internal bool CourseChanged(StartGate g){
        if(frozenGeometry==null || packGate!=g)return false;
        geometryDirty=true;return true;
    }
    internal void BeginHost(StartGate gate,CalendarRound r,RaceWeekend w,List<RaceMember> drivers,Area_Allowed area){
        if(!MayStart(gate))throw new InvalidOperationException("Circuit is busy");
        if(trialGate!=null)Cancel(trialGate);
        StopPack();
        packGate=gate;Weekend=w;BayAssignmentWindow.OpenOfficial(w);FreezeCourse(gate);homeRound=r;homeYear=FraOffice.Year;
        homeStart=Find.TickManager.TicksGame;geometryDirty=true;teamGrid=true;Members.AddRange(drivers);UseArea(area);
        foreach(var s in w.Data.Seats.Where(s=>s.TeamId==ColonyTeam.Id)){
            s.TeamColor=TeamRegistry.Current.Color;s.PaintIndex=Entries().Single(c=>c.VehicleId==s.VehicleId).PaintIndex;
        }
        BindOdometers();Array.Clear(liveries);WelcomeGuests();
    }
    void WelcomeGuests(){
        var available=ViewingCells().Where(c=>ViewingArea.Safe(map,c)).ToList();
        if(available.Count==0)return;

        var faction=Find.FactionManager.AllFactionsVisible.FirstOrDefault(f=>!f.IsPlayer && !f.defeated && f.def.humanlikeFaction && !f.HostileTo(Faction.OfPlayer) && f.def.pawnGroupMakers?.Any(g=>g.kindDef==PawnGroupKindDefOf.Peaceful && g.options.Count>0)==true);
        if(faction==null)return;
        var edges=CellRect.WholeMap(map).EdgeCells.Where(c=>c.Standable(map)).ToArray();
        var transit=TraverseParms.For(TraverseMode.NoPassClosedDoors);
        var area=available.FirstOrDefault(c=>map.reachability.CanReachMapEdge(c,transit),IntVec3.Invalid);
        if(!area.IsValid)return;
        var edge=edges.OrderBy(c=>c.DistanceToSquared(area)).FirstOrDefault(c=>map.reachability.CanReach(c,area,PathEndMode.OnCell,transit),IntVec3.Invalid);
        if(!edge.IsValid)return;
        for(int i=0;i<3;i++){
            var kind=faction.def.pawnGroupMakers.First(g=>g.kindDef==PawnGroupKindDefOf.Peaceful && g.options.Count>0).options.RandomElementByWeight(o=>o.selectionWeight).kind;
            var pawn=PawnGenerator.GeneratePawn(kind,faction);
            GenSpawn.Spawn(pawn,CellFinder.RandomClosewalkCellNear(edge,map,3),map);guests.Add(pawn);
        }
        LordMaker.MakeNewLord(faction,new LordJob_VisitColony(faction,area,52000),map,guests);

        foreach(var p in guests){
            var spot=available.FirstOrDefault(c=>p.CanReserveAndReach(c,PathEndMode.OnCell,Danger.Some),IntVec3.Invalid);
            if(spot.IsValid && p.jobs.TryTakeOrderedJob(JobMaker.MakeJob(DefDatabase<JobDef>.GetNamed("RR_Spectate"),spot)))available.Remove(spot);
        }
    }
    bool GuestWatching(Pawn p)=>homeRound!=null && guests.Contains(p) && p.Spawned && (p.CurJobDef?.defName!="RR_Spectate" || ViewingContains(p.CurJob.targetA.Cell) && ViewingArea.Safe(map,p.CurJob.targetA.Cell)) && !p.Downed && !p.InMentalState &&
        !p.HostileTo(Faction.OfPlayer) && threatSince<0 && p.needs.food?.CurLevelPercentage>=.2f &&
        (p.needs.rest==null || p.needs.rest.CurLevelPercentage>=.18f) && Weekend?.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted);
    void SendGuestsHome(){
        foreach(var group in guests.Where(p=>p?.Spawned==true && p.Map==map && !p.Dead && p.GetLord()?.LordJob is LordJob_VisitColony).GroupBy(p=>p.Faction).ToArray()){
            var leaving=group.ToList();
            foreach(var p in leaving){
                if(p.CurJobDef?.defName=="RR_Spectate")p.jobs.EndCurrentJob(JobCondition.InterruptForced);
                p.GetLord()?.Notify_PawnLost(p,PawnLostCondition.LeftVoluntarily);
            }
            LordMaker.MakeNewLord(group.Key,new LordJob_ExitMapBest(LocomotionUrgency.Jog,true,false),map,leaving);
        }
        guests.Clear();
    }
    void HostTick(){
        if(Weekend==null && quickPack!=null && geometryDirty && frozenGeometry!=null){
            geometryDirty=false;
            if(!frozenGeometry.Inspect(map,out var blocked) || blocked)StopPack();
        }
        if(Weekend==null || Weekend.Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted)return;
        if(geometryDirty){
            geometryDirty=false;
            if(!frozenGeometry.Inspect(map,out courseObstructed)){AbortWeekend();Messages.Message("RR_HostBroken".Translate(),packGate,MessageTypeDefOf.NegativeEvent,false);return;}
        }
        if(homeRound==null)return;
        int tick=Find.TickManager.TicksGame;
        if(tick%120==0){
            if(!GenHostility.AnyHostileActiveThreatToPlayer(map))threatSince=-1;
            else if(threatSince<0)threatSince=tick;
        }
        if(tick-homeStart>=60000 || threatSince>=0 && tick-threatSince>=1800){
            AbortWeekend();Messages.Message("RR_HostInterrupted".Translate(),packGate,MessageTypeDefOf.NegativeEvent,false);return;
        }
        if(Weekend.Data.Phase==WeekendPhase.Preparation && tick-homeStart<6000 && guests.Any(p=>p?.Spawned==true && p.CurJobDef?.defName=="RR_Spectate" && !ViewingContains(p.Position)))return;
        if(!Weekend.Active && !Gathering)AdvanceWeekend();
    }
    void FinishHost(){
        // A developer Grand Prix leaves no official decision, archive row, points or experience.
        if(DebugGrandPrix.Is(homeRound)){
            Messages.Message("RR_DebugGPOver".Translate(homeRound.Name),packGate,MessageTypeDefOf.NeutralEvent,false);
            SendGuestsHome();return;
        }
        if(FraOffice.Current.SettleHost(homeYear,homeRound,Weekend) && Weekend.Data.Phase==WeekendPhase.Complete){
            Verse.Current.Game.GetComponent<ColonyDrivers>().Credit(Weekend,Weekend.Run.Version>=SimulationVersion.DriverCareers?frozenKey:homeRound.Venue+"/"+homeRound.Track);
            RacingMoods.Hosted(MeetingType.FraGrandPrix);
        }
        SendGuestsHome();
    }
    void ClearHost(){SendGuestsHome();homeRound=null;frozenGeometry=null;frozenCells=null;frozenKey=null;threatSince=-1;geometryDirty=courseObstructed=false;}
    void RestoreHost(){
        homeRound=savedHostRound==null?null:JsonSerializer.Deserialize<CalendarRound>(savedHostRound);
        frozenGeometry=savedGeometry==null?null:JsonSerializer.Deserialize<HostGeometry>(savedGeometry)??throw new System.IO.InvalidDataException("Empty frozen geometry");
        geometryDirty=frozenGeometry!=null;
    }
    void ExposeHost(){
        Scribe_Values.Look(ref homeYear,"rrHostYear");Scribe_Values.Look(ref homeStart,"rrHostStart");
        Scribe_Values.Look(ref frozenKey,"rrFrozenCourseKey");Scribe_Values.Look(ref threatSince,"rrHostThreat",-1);
        Scribe_Collections.Look(ref guests,"rrHostGuests",LookMode.Reference);guests??=new();
        string geometry=Scribe.mode==LoadSaveMode.Saving && frozenGeometry!=null?JsonSerializer.Serialize(frozenGeometry):null;
        string round=Scribe.mode==LoadSaveMode.Saving && homeRound!=null?JsonSerializer.Serialize(homeRound):null;
        Scribe_Values.Look(ref geometry,"rrHostGeometry");Scribe_Values.Look(ref round,"rrHomeGP");
        if(Scribe.mode==LoadSaveMode.LoadingVars){
            savedHostRound=round;savedGeometry=geometry;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using LudeonTK;
using RimRacing.Core;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

// E1 developer shortcuts. They skip waiting time only: the story commands send the normal letters through the normal
// stage logic (no second gift car, nothing unlocked twice), and the Grand Prix commands keep the licence, car, bay,
// track certificate, boarding, flight and cockpit checks. The game date never changes. An official round is used only
// when it is due anyway; otherwise the command runs an unofficial round under FR rules that is not on the calendar,
// claims no official round, and leaves no archive row, points or driver experience.
internal static class DebugGrandPrix
{
    internal const string Prefix="debug-gp-";
    internal static bool Is(CalendarRound r)=>r?.Id?.StartsWith(Prefix,StringComparison.Ordinal)==true;
    static void Reject(string key,params NamedArgument[] args)=>Messages.Message(("RR_Debug"+key).Translate(args),MessageTypeDefOf.RejectInput,false);

    [DebugAction("RimRacing","立即触发 FRA 首次联系 / FRA first contact now",allowedGameStates=AllowedGameStates.Playing)]
    internal static void FirstContact(){
        var career=RacingCareer.Current;
        if(career==null)return;
        if(career.Progress.Contact==FraContact.Accepted){Reject("ContactDone");return;}
        if(Find.LetterStack.LettersListForReading.OfType<FraInvitationLetter>().Any()){Reject("ContactPending");return;}
        // A declined offer is renewed as a fresh invitation; accepting still goes through FraWelcome.Accept once.
        if(career.Progress.Contact==FraContact.None)career.Progress.Invite();
        else career.Progress.Contact=FraContact.Invited;
        FraWelcome.Invite(FraWelcome.Console(Find.CurrentMap));
    }

    [DebugAction("RimRacing","立即触发 FRA 第二次联系 / FRA second contact now",allowedGameStates=AllowedGameStates.Playing)]
    internal static void SecondContact(){
        var career=RacingCareer.Current;
        if(career==null)return;
        if(career.Progress.Stage>=CareerStage.Professional){Reject("SecondDone");return;}
        if(career.Progress.Stage<CareerStage.Local){Reject("SecondNeedsLocal");return;}
        career.SecondContact("RR_DebugSecondContact".Translate());
    }

    // The colony's regular lineup as entry seats, checked like an official nomination.
    static EntrySeat[] Lineup(FraOffice office,CalendarRound round){
        var t=TeamRegistry.Current;
        var seats=Enumerable.Range(0,2).Select(i=>t.Pilots[i]==-1 || t.Vehicles[i]<0?null:office.NominateForRound(t.Pilots[i],t.Vehicles[i],round)).ToArray();
        office.Tune(seats,round);
        return seats;
    }
    static ChampionshipSeason Copy(ChampionshipSeason s)=>new(){Teams=s.Teams,Packages=s.Packages,Admission=s.Admission,FirstDay=s.FirstDay};
    static int Seed(CalendarRound r)=>unchecked(Find.World.info.Seed*397 ^ FraOffice.Year*61+r.Day ^ r.Id.GetHashCode());

    [DebugAction("RimRacing","立即举行主场大奖赛 / FR home Grand Prix now",allowedGameStates=AllowedGameStates.PlayingOnMap)]
    internal static void HomeNow()=>StartHome(Find.CurrentMap);
    internal static bool StartHome(Map map){
        var office=FraOffice.Current;
        if(map==null || !map.IsPlayerHome){Reject("HomeMap");return false;}
        var gates=map.listerBuildings.allBuildingsColonist.OfType<StartGate>().ToArray();
        foreach(var g in gates)g.Refresh();
        var gate=gates.Where(g=>g.GradeOne && !g.Dirty && g.CertifiedGeometry!=null && g.FraVersion!=null && g.Track!=null)
            .OrderByDescending(g=>g.CurrentRegistration).FirstOrDefault();
        if(gate==null){Reject("HomeTrack");return false;}
        if(!office.Championships.TryGetValue(FraOffice.Year,out var season) || season.Final!=null || season.Teams==null){Reject("NoSeason");return false;}
        // A home round due today on this circuit starts the normal way.
        var due=office.Calendar(FraOffice.Year).FirstOrDefault(r=>r.Home && r.Day==FraOffice.Day && office.HostGate(r)==gate);
        if(due!=null && office.StartHost(due,gate.SpectatorArea)){Find.WindowStack.Add(new StandingsWindow(map.GetComponent<RaceManager>()));return true;}
        var manager=map.GetComponent<RaceManager>();
        if(GenHostility.AnyHostileActiveThreatToPlayer(map)){Reject("Threat");return false;}
        if(!manager.MayStart(gate)){Reject("Busy");return false;}
        var area=gate.SpectatorArea;
        if(!ViewingArea.Usable(map,area) || ViewingArea.AssignmentProblem(gate,area)!=null){Reject("HomeArea");return false;}
        var rules=office.Calendar(FraOffice.Year).FirstOrDefault()?.Rules??(season.Teams[0].Specification.Endurance?FormulaStandard.Current:SimulationVersion.DriverCareers);
        var round=new CalendarRound(Prefix+Find.TickManager.TicksGame,gate.FraId,"RR_DebugGP".Translate(),gate.FraVersion,FraOffice.Day,FormulaStandard.Laps(gate.Track.Length,rules),true,rules);
        var invite=new RoundInvitation{EventId=round.Id};
        var members=new List<RaceMember>();
        if(season.Admission!=null){
            invite.Respond(Lineup(office,round).Select(s=>s!=null && office.Readiness(Pawn(s),Car(manager,s),s.Pawn)=="Ready"?s:null).ToArray());
            foreach(var s in invite.Seats??Array.Empty<EntrySeat>()){
                if(s==null || !invite.Arrive(round.Id,season.Admission,s.Driver))continue;
                if(s.Pawn>=0)members.Add(new(){Id=s.Profile.Id,Pawn=Pawn(s),Name=s.Name});
            }
        }
        invite.Closed=true;
        var copy=Copy(season);
        ViewingArea.Warn(gate,area);
        manager.BeginHost(gate,round,copy.StartVenue(round,gate.Traffic,Seed(round),invite),members,area);
        Log.Message($"[RimRacing] Developer home Grand Prix {round.Id} at {gate.FraId}: {members.Count} colony drivers, not counted.");
        Find.WindowStack.Add(new StandingsWindow(manager));
        return true;
    }
    static Pawn Pawn(EntrySeat s)=>FraOffice.Candidates().FirstOrDefault(p=>p.thingIDNumber==s.Pawn);
    static GarageCar Car(RaceManager manager,EntrySeat s)=>manager.Entries().FirstOrDefault(c=>c.thingIDNumber==s.Car);

    [DebugAction("RimRacing","立即派遣客场穿梭机 / FRA shuttle to an away Grand Prix now",allowedGameStates=AllowedGameStates.PlayingOnMap)]
    internal static void AwayNow()=>StartAway();
    internal static AwayVenue StartAway(){
        var office=FraOffice.Current;int tick=Find.TickManager.TicksGame;
        if(!office.Championships.TryGetValue(FraOffice.Year,out var season) || season.Final!=null || season.Teams==null){Reject("NoSeason");return null;}
        if(season.Admission==null){Reject("AwayEntry");return null;}
        if(Find.WorldObjects.AllWorldObjects.OfType<AwayVenue>().Any(v=>v.Flight!=FlightPhase.Idle || v.Race!=null || v.PendingRestore)){Reject("AwayBusy");return null;}
        var calendar=office.Calendar(FraOffice.Year);
        // A confirmed official round of today or tomorrow: land its shuttle now instead of 16 h before the cutoff.
        foreach(var r in calendar.Where(r=>!r.Home && r.Day>=FraOffice.Day && r.Day<=FraOffice.Day+1 && !season.Decisions.ContainsKey(r.Id) && !season.OnSite.ContainsKey(r.Id))){
            if(!office.Entries.Invitations.TryGetValue(r.Id,out var inv) || inv.Closed || inv.Reply!=RoundReply.Confirmed || inv.Arrived.Length>0 || tick>=FraTimetable.Cutoff(r))continue;
            var official=office.GetVenue(r,true);
            if(official!=null && !official.Flew(r.Id) && official.Schedule(r,inv,FraTimetable.Cutoff(r)))return official;
        }
        // Otherwise an unofficial round on the next away layout of the calendar (any away layout late in the year).
        var layout=calendar.Where(r=>!r.Home).OrderBy(r=>r.Day<FraOffice.Day?1:0).ThenBy(r=>r.Day).FirstOrDefault();
        if(layout==null){Reject("NoSeason");return null;}
        var round=new CalendarRound(Prefix+tick,"debug-"+tick,"RR_DebugGP".Translate(),layout.Track,FraOffice.Day,layout.Laps,false,layout.Rules);
        var seats=Lineup(office,round);
        if(seats.All(s=>s==null)){Reject("AwayDrivers");return null;}
        var invite=new RoundInvitation{EventId=round.Id};
        if(!invite.Respond(seats)){Reject("AwayDrivers");return null;}
        var venue=AwayVenue.CreateDebug(round,invite,Copy(season));
        if(venue==null){Reject("AwayTile");return null;}
        // Boarding stays real: drivers walk aboard, with the usual reminder two hours before the cutoff.
        if(!venue.Schedule(round,invite,tick+4*FraTimetable.HourTicks)){venue.Destroy();Reject("AwayLanding");return null;}
        Log.Message($"[RimRacing] Developer away Grand Prix {round.Id} on {round.Track}: {seats.Count(s=>s!=null)} colony drivers, not counted.");
        return venue;
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using RimWorld;
using Verse;
using RimRacing.Core;

namespace RimRacing.Integration;

public sealed partial class FraOffice {
    internal SortedDictionary<int,ChampionshipSeason> Championships=new();
    internal WorldEvolution Evolution=new();
    int initializedYear,initializedDay,activeYear;
    internal CalendarRound Round;
    string savedMotion,failedMotion,failedRound;
    RaceWeekend motion;
    Task<RaceWeekend> job;
    Task<double[]> planning;
    internal int PublishedTicks {get;private set;}
    internal string PublishedPhase {get;private set;}
    long nextCheck;

    void ObserveJob(){
        if(job==null)return;
        try{
            motion=job.GetAwaiter().GetResult();
            savedMotion=null;PublishedTicks=motion.TotalTicks;PublishedPhase=motion.Data.Phase.ToString();
        }catch(Exception ex){
            failedMotion=savedMotion;failedRound=Round.Id;
            Championships.GetValueOrDefault(activeYear)?.Decisions.TryAdd(Round.Id,"Aborted");
            Log.Warning("[RimRacing] Background round "+Round.Id+" aborted: "+ex);
            Round=null;motion=null;savedMotion=null;PublishedPhase=null;PublishedTicks=0;
        }finally{job=null;}
    }
    void WorldTick(){
        if(initializedYear==0){initializedYear=Year;initializedDay=Day;}
        if(job!=null){
            if(!job.IsCompleted)return;
            ObserveJob();
        }
        if(Round!=null && motion?.Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted){
            var archive=Verse.Current.Game.GetComponent<RaceArchive>();
            var seasonDone=Championships[activeYear];
            var invitation=Entries.Invitations.GetValueOrDefault(Round.Id)??new RoundInvitation{EventId=Round.Id,Closed=true};
            seasonDone.Confirm(Round,motion,()=>archive.Store(motion,Round.Venue+"/"+Round.Track,invitation.Absences(Round.Id,seasonDone.Admission)));
            Round=null;motion=null;PublishedTicks=0;PublishedPhase=null;
        }
        if(Round==null){
            if(Find.TickManager.TicksGame<nextCheck)return;
            nextCheck=(long)Find.TickManager.TicksGame+60;
            int worldSeed=Find.World.info.Seed;
            if(Championships.Count==0){
                if(Calendar(initializedYear).Length==0)return;
                Championships[initializedYear]=new(){Teams=TeamRegistry.Current.Rivals(ModelsFor(initializedYear)),FirstDay=initializedDay};
            }
            for(int y=Championships.Keys.First();y<=Year;y++){
                var seasonAt=Championships[y];
                if(seasonAt.Final!=null)continue;
                var rounds=Calendar(y);
                if(rounds.Length==0)return;
                if(seasonAt.Packages==null)Evolution.Prepare(seasonAt,y,worldSeed);
                var due=seasonAt.Due(rounds,y==Year?Day:60);
                if(due!=null){
                    var invite=Entries.Invitations.GetValueOrDefault(due.Id);
                    if(TryVenue(y,due,seasonAt,invite) || !seasonAt.Claim(due,invite,false))return;
                    Round=due;activeYear=y;break;
                }
                if(y==Year || rounds.Any(r=>r.Home && seasonAt.OnSite.GetValueOrDefault(r.Id) && !seasonAt.Decisions.ContainsKey(r.Id) && HostStillRunning(r)))break;
                var models=ModelsFor(y+1);
                var results=Verse.Current.Game.GetComponent<RaceArchive>().History().ToArray();
                int rookieStart=Evolution.NextDriver;
                var next=Evolution.Close(y,worldSeed,seasonAt,rounds,results,models,Championships.ContainsKey(y+1),Market,
                    seasonAt.Teams.All(t=>t.Owner!=null)?FactionSeats.Investors():null);
                AnnualPayment(y,seasonAt);
                if(seasonAt.Final!=null)Verse.Current.Game.GetComponent<RaceArchive>().QueueAnnual(y,y==Year-1);
                if(next!=null){
                    next.Teams=FactionSeats.Rebrand(next.Teams,seasonAt.Final);
                    NameNewEngineers(next.Teams,y+1);
                    Sport.PendingSilver+=Market.Open(y+1,next);
                    ClearExpiredPilots();
                    var app=Entries.Applications.GetValueOrDefault(y+1);
                    bool eligible=TravelAvailable && app!=null && Book.Teams.Contains(app.Team) && app.Regulars.All(s=>Nominate(s.Pawn,s.Car,contractYear:y+1)!=null);
                    next.Admission=Entries.Allocate(y+1,next.Teams.Select(t=>t.Id).ToArray(),seasonAt.Final,TravelAvailable,eligible);
                    foreach(var t in next.Teams)
                        if(t.Id!=next.Admission?.Replaced)
                            foreach(var d in t.Drivers)
                                if(d.Talent.Id>=rookieStart && d.Talent.Id<Evolution.NextDriver)
                                    BindRookie(t,d,y+1);
                    Championships.Add(y+1,next);TeamRegistry.Current.SetRivals(next.Teams);
                }
            }
            if(Round==null)return;
        }
        // Only this job owns the live physics objects. UI reads published summaries.
        var r=Round;var w=motion;var snapshot=savedMotion;var season=Championships.GetValueOrDefault(activeYear);
        int seed=unchecked(Find.World.info.Seed*397 ^ activeYear*61+r.Day);
        bool unavailable=season==null || season.Decisions.ContainsKey(r.Id);
        job=Task.Run(()=>{
            if(unavailable)
                throw new System.IO.InvalidDataException("Missing or closed championship season");
            if(w==null){
                var course=ChampionshipTracks.Build(r.Track);
                w=snapshot==null?season.Start(r,course,seed):RaceWeekend.Read(course,snapshot,null,true);
                if(w.Data.EventId!=r.Id || w.Data.Meeting!=MeetingType.FraGrandPrix)
                    throw new System.IO.InvalidDataException("World round identity mismatch");
            }
            ChampionshipSeason.Advance(w,32);
            return w;
        });
    }
    // A team whose faction was defeated or removed becomes an FRA team: same ID, roster and history.
    internal void CheckOwners(){
        var registry=TeamRegistry.Current;var known=registry.Known;
        // The background round job is replaced every tick while a round runs, so do not wait for it: it reads
        // season.Teams once when the weekend starts, and swapping the array reference is atomic.
        if(known==null || known.All(t=>t.Owner==null || t.Owner==FactionTeams.Fra))return;
        var fictional=FactionSeats.Fictional(FactionSeats.Models);
        var next=FactionTeams.Orphans(known,FactionSeats.Alive,fictional,out var lost);
        if(lost.Length==0)return;
        registry.SetRivals(next);
        foreach(var season in Championships.Values.Where(s=>s.Final==null && s.Teams!=null))
            TeamLineage.Change(season,FactionTeams.Orphans(season.Teams,FactionSeats.Alive,fictional,out _),Day,OwnershipReason.Custody);
        foreach(var id in lost){
            var before=known.First(t=>t.Id==id);var after=next.First(t=>t.Id==id);
            Log.Message("[RimRacing] Team "+id+" lost its faction "+before.Owner+"; now FRA "+after.Code);
            Messages.Message("RR_FactionTeamLost".Translate(before.Name,after.Name),MessageTypeDefOf.NeutralEvent,false);
        }
    }
    CarSpec[] ModelsFor(int year){
        var rules=Book.Seasons.TryGetValue(year,out var rounds) && rounds.Length>0?
            rounds[0].Rules??SimulationVersion.DriverCareers:FormulaStandard.Current;
        return new[]{"RR_A","RR_B","RR_C"}.Select(k=>DefDatabase<RacingCarDef>.GetNamed(k).ForVersion(rules)).ToArray();
    }
    internal static readonly System.Collections.Concurrent.ConcurrentDictionary<string,CircuitTraits> Traits=new();
    static double[] PlanTemplates()=>CircuitTemplates.Official.Select(t=>{
        var course=ChampionshipTracks.Build(CircuitTemplates.CurrentGrandPrix(t));
        if(!FormulaStandard.GradeOne(course))throw new InvalidOperationException("Grade 1: "+t.Id);
        Traits[t.Id]=CircuitTraits.Measure(course.Track);
        return course.Track.Length;
    }).ToArray()[..CircuitTemplates.Calendar.Length];
    void ExposeWorld(){
        if(Scribe.mode==LoadSaveMode.Saving)ObserveJob();
        string careers=Scribe.mode==LoadSaveMode.Saving?JsonSerializer.Serialize(Evolution):null;
        Scribe_Values.Look(ref careers,"rrWorldEvolution");
        if(Scribe.mode==LoadSaveMode.LoadingVars)Evolution=careers==null?new():JsonSerializer.Deserialize<WorldEvolution>(careers);
        string seasons=Scribe.mode==LoadSaveMode.Saving?JsonSerializer.Serialize(Championships):null;
        string round=Scribe.mode==LoadSaveMode.Saving && Round!=null?JsonSerializer.Serialize(Round):null;
        string state=Scribe.mode==LoadSaveMode.Saving?motion?.Save()??savedMotion:null;
        Scribe_Values.Look(ref initializedYear,"rrWorldFirstYear");Scribe_Values.Look(ref initializedDay,"rrWorldFirstDay");
        Scribe_Values.Look(ref activeYear,"rrWorldRoundYear");Scribe_Values.Look(ref seasons,"rrWorldSeasons");
        Scribe_Values.Look(ref failedMotion,"rrFailedWorldPhysics");Scribe_Values.Look(ref failedRound,"rrFailedWorldRound");
        Scribe_Values.Look(ref round,"rrWorldRound");Scribe_Values.Look(ref state,"rrWorldPhysics");
        if(Scribe.mode==LoadSaveMode.LoadingVars){
            Championships=seasons==null?new():JsonSerializer.Deserialize<SortedDictionary<int,ChampionshipSeason>>(seasons);
            Round=round==null?null:JsonSerializer.Deserialize<CalendarRound>(round);savedMotion=Round==null?null:state??string.Empty;
        }
    }
}

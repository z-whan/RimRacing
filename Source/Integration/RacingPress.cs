using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using RimRacing.Core;
using RimRacing.Presentation;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

public sealed partial class RaceArchive
{
    // Only a classification stored in play can schedule a notice. The save keeps event IDs and cooldowns,
    // never text, and nothing is written to the results. The decision is committed *after* Store, so publish on the next tick.
    List<string> pendingEvents=new();
    int pendingYear;
    long nextBulletin;
    Dictionary<string,long> repeatAfter=new(StringComparer.Ordinal);
    long latestUntil;
    internal int Notices {get;private set;}
    string latest;
    internal string LastNotice=>Annuals.Alerts && Find.TickManager.TicksGame<latestUntil?latest:null;
    internal string FeaturedEvent {get;private set;}
    internal int FeaturedYear {get;private set;}

    internal readonly AnnualCollection Annuals=new();
    bool pressInitialized;

    void ExposePress()
    {
        var delivery=Annuals.Delivery;
        List<int> years=Scribe.mode==LoadSaveMode.Saving?Annuals.Years.ToList():null;
        Scribe_Values.Look(ref delivery,"rrPressDelivery",PressDelivery.Notify);
        Scribe_Values.Look(ref pressInitialized,"rrPressInitialized");
        Scribe_Collections.Look(ref years,"rrAnnualIssues",LookMode.Value);
        Scribe_Values.Look(ref nextBulletin,"rrPressNext");
        Scribe_Values.Look(ref pendingYear,"rrPressPendingYear");
        Scribe_Collections.Look(ref repeatAfter,"rrPressRepeat",LookMode.Value,LookMode.Value);
        Scribe_Collections.Look(ref pendingEvents,"rrPressPending",LookMode.Value);
        repeatAfter??=new(StringComparer.Ordinal);pendingEvents??=new();
        if(Scribe.mode==LoadSaveMode.LoadingVars)Annuals.Restore(delivery,years??new());
    }

    public override void StartedNewGame()=>pressInitialized=true;
    public override void LoadedGame()
    {
        if(events.Count>0)Careers();
        if(pressInitialized)return;
        // Only installations predating the catalog receive legacy annuals. Deleted issues never return.
        var closed=FraOffice.Current.Championships.Where(p=>p.Value.Final!=null).Select(p=>p.Key);
        Annuals.Restore(PressDelivery.Notify,closed);
        pressInitialized=true;
    }
    internal void Subscribe(PressDelivery choice)
    {
        Annuals.Select(choice);
        if(!Annuals.Alerts){
            latest=null;pendingYear=0;pendingEvents.Clear();FeaturedYear=0;FeaturedEvent=null;
        }
    }
    internal void QueueNews(string id,MeetingType type)
    {
        if(Annuals.Alerts && type is (MeetingType.Club or MeetingType.Open or MeetingType.FraGrandPrix) && !pendingEvents.Contains(id))
            pendingEvents.Add(id);
    }
    internal void QueueAnnual(int year,bool announce=true)
    {
        if(FraOffice.Current.Championships.GetValueOrDefault(year)?.Final!=null &&
            Annuals.Collect(year) && Annuals.Alerts && announce)pendingYear=year;
    }

    internal PressEdition Edition(int year)
    {
        var office=FraOffice.Current;
        var season=office.Championships.GetValueOrDefault(year);
        if(season?.Final!=null && !Annuals.Contains(year))return null;
        var rounds=office.Book.Seasons.GetValueOrDefault(year)??Array.Empty<CalendarRound>();
        return new PressEdition(year,season,rounds,ClassificationRows,ColonyTeam.Id,
            office.Championships.GetValueOrDefault(year-1)?.Final,Careers());
    }

    // Career facts are derived from the archive and follow it. They are never saved. Loading a game reads the whole
    // archive once, so that no race has to wait for it.
    PressLedger careers;
    int booked;
    bool careersFailed;
    internal PressLedger Careers()
    {
        if(careersFailed)return null;
        try{
            var office=FraOffice.Current;
            careers??=new(office.Championships,y=>office.Book.Seasons.GetValueOrDefault(y),key=>office.ProfessionalOf(key)?.Born,
                def=>DefDatabase<FactionDef>.GetNamedSilentFail(def)!=null,()=>FraOffice.Current.Evolution.Drivers,
                // The archive keeps the game day only. Its last tick decides, so a result never moves back over New Year.
                day=>GenDate.Year(day*60000L-1+Find.TickManager.gameStartAbsTick,0));
            if(booked!=events.Count){
                foreach(string id in events.Keys.Skip(booked).ToArray())
                    careers.Add(id,decoded.TryGetValue(id,out var rows)?rows:JsonSerializer.Deserialize<FinishRow[]>(events[id]));
                booked=events.Count;
            }
            careers.Close();
            return careers;
        }catch(Exception ex){
            careersFailed=true;careers=null;
            Log.WarningOnce("[RimRacing] Career stories unavailable: "+ex,0x44f3ab);
            return null;
        }
    }

    internal IEnumerable<PressRace> LocalReports()
    {
        foreach(var id in events.Keys.Reverse()){
            var rows=ClassificationRows(id);
            if(rows.Length==0 || rows[0].Meeting is not (MeetingType.Club or MeetingType.Open))continue;
            var race=PressRace.Read(rows,ColonyTeam.Id);
            if(race!=null)yield return race;
        }
    }

    // A matched circuit includes layout and timing-plane identity. Restrict this record to classified
    // race laps in the same class and to classifications available when this article went to press.
    internal double? EarlierLap(PressRace race)
    {
        if(race.Fastest?.Circuit==null)return null;
        double? best=null;
        foreach(var id in events.Keys){
            if(id==race.Id)break;
            foreach(var row in ClassificationRows(id))
                if(row.Meeting==race.Winner.Meeting && row.Circuit==race.Fastest.Circuit && PressRace.Classified(row) &&
                   PressRace.Timed(row) && (best==null || row.Best<best))best=row.Best;
        }
        return best;
    }

    public override void GameComponentTick()
    {
        Find.CurrentMap?.GetComponent<RaceManager>()?.KeepPoses();
        if(RacingTalk.Available)RefreshTalk();
        if(pendingEvents.Count==0 && pendingYear==0)return;
        int annual=pendingYear;var queue=pendingEvents.ToArray();
        pendingEvents.Clear();pendingYear=0;
        if(!RacingCareer.Local || !Annuals.Alerts)return;
        try{
            int now=Find.TickManager.TicksGame;
            if(annual>0){
                var edition=Edition(annual);
                if(edition?.Closed==true && edition.Champions.Length>0){
                    FeaturedYear=annual;FeaturedEvent=null;
                    var notice=PressText.AnnualNotice(edition,out var banner);
                    Publish(notice,banner);
                    nextBulletin=now+60000L;
                    return;
                }
            }
            // Several maps can finish on one tick. Judge each race and print one flash, a
            // Grand Prix before a local meeting. The race that settles the title comes first and never waits.
            var story=queue.Select(Story).Where(x=>x.Race!=null && (x.Race.Title!=null ||
                now>=nextBulletin && now>=repeatAfter.GetValueOrDefault(Subject(x.Race))))
                .OrderBy(x=>x.Race.Title==null).ThenBy(x=>x.Race.Local).FirstOrDefault();
            var race=story.Race;
            if(race==null)return;
            string subject=Subject(race);
            FeaturedEvent=race.Id;FeaturedYear=story.Year;
            Publish(PressText.L("Flash",PressText.Venue(race),PressText.RaceTitle(race)));
            nextBulletin=now+180000L;
            foreach(var key in repeatAfter.Where(p=>p.Value<=now).Select(p=>p.Key).ToArray())repeatAfter.Remove(key);
            repeatAfter[subject]=now+600000L;
        }catch(Exception ex){
            Log.WarningOnce("[RimRacing] News unavailable for this result: "+ex,0x44f3aa);
        }
    }

    (PressRace Race,int Year) Story(string id)
    {
        var rows=ClassificationRows(id);
        if(rows.Length==0)return default;
        int year=0;PressRace race;
        if(rows[0].Meeting==MeetingType.FraGrandPrix){
            year=FraOffice.Year;
            race=Edition(year)?.Races.FirstOrDefault(r=>r.Id==id);
            if(race==null || FraOffice.Day-race.Round.Day is <0 or >1)return default;
        }else race=PressRace.Read(rows,ColonyTeam.Id);
        return race?.Newsworthy==true?(race,year):default;
    }
    static string Subject(PressRace race)=>race.Angle+"-"+(race.Angle switch{
        RaceAngle.TitleEarly or RaceAngle.TitleFinal=>race.Title.Champion.CompetitorKey,
        RaceAngle.OneTwo=>race.Winner.TeamId,
        RaceAngle.Home=>race.Home.CompetitorKey,
        _=>race.Winner.CompetitorKey
    });

    void Publish(string text,string banner=null)
    {
        latest=text;latestUntil=Find.TickManager.TicksGame+300000L;Notices++;
        Messages.Message(banner??text,MessageTypeDefOf.NeutralEvent,false);
    }
}

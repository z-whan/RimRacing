using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimRacing.Presentation;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

public sealed partial class RaceArchive
{
    // Only transitions in this session can schedule a notice. No replay at load, saved copies of text,
    // or writes to the results. The decision is committed *after* Store, so publish on the next tick.
    string pendingEvent;
    int pendingYear;
    long nextBulletin;
    readonly Dictionary<string,long> repeatAfter=new(StringComparer.Ordinal);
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
        if(Scribe.mode==LoadSaveMode.LoadingVars)Annuals.Restore(delivery,years??new());
    }

    public override void StartedNewGame()=>pressInitialized=true;
    public override void LoadedGame()
    {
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
            latest=null;pendingYear=0;pendingEvent=null;FeaturedYear=0;FeaturedEvent=null;
        }
    }
    internal void QueueNews(string id,MeetingType type)
    {
        if(Annuals.Alerts && type is (MeetingType.Club or MeetingType.Open or MeetingType.FraGrandPrix))
            pendingEvent=id;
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
            office.Championships.GetValueOrDefault(year-1)?.Final);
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
        if(RacingTalk.Available)RefreshTalk();
        if(pendingEvent==null && pendingYear==0)return;
        int annual=pendingYear;string id=pendingEvent;
        pendingEvent=null;pendingYear=0;
        if(!RacingCareer.Local || !Annuals.Alerts)return;
        try{
            int now=Find.TickManager.TicksGame;
            if(annual>0){
                var edition=Edition(annual);
                if(edition?.Closed==true && edition.Champions.Length>0){
                    FeaturedYear=annual;FeaturedEvent=null;
                    Publish(PressText.L("Issued",annual,PressText.SeasonTitle(edition)));
                    nextBulletin=now+60000L;
                    return;
                }
            }
            if(id==null || now<nextBulletin)return;
            var rows=ClassificationRows(id);
            if(rows.Length==0)return;
            int year=0;PressRace race;
            if(rows[0].Meeting==MeetingType.FraGrandPrix){
                year=FraOffice.Year;
                race=Edition(year)?.Races.FirstOrDefault(r=>r.Id==id);
                if(race==null || FraOffice.Day-race.Round.Day is <0 or >1)return;
            }else race=PressRace.Read(rows,ColonyTeam.Id);
            if(race==null || !Newsworthy(race))return;
            string subject=race.Angle+"-"+(race.Angle switch{
                RaceAngle.Gain=>race.Climber.CompetitorKey,
                RaceAngle.OneTwo=>race.Winner.TeamId,
                RaceAngle.Home=>race.Home.CompetitorKey,
                _=>race.Winner.CompetitorKey
            });
            if(now<repeatAfter.GetValueOrDefault(subject))return;
            FeaturedEvent=id;FeaturedYear=year;
            Publish(PressText.L("Flash",PressText.Venue(race),PressText.RaceTitle(race)));
            nextBulletin=now+180000L;
            foreach(var key in repeatAfter.Where(p=>p.Value<=now).Select(p=>p.Key).ToArray())repeatAfter.Remove(key);
            repeatAfter[subject]=now+600000L;
        }catch(Exception ex){
            Log.WarningOnce("[RimRacing] News unavailable for this result: "+ex,0x44f3aa);
        }
    }

    internal static bool Newsworthy(PressRace race)=>
        race.Margin is >0 and <=.2 || race.Winner.Grid is >=7 and <=20 || race.Home?.Rank==1 ||
        !race.Local && (race.Streak==3 || race.Angle==RaceAngle.FirstPodiumWin || race.Home?.Rank<=3);

    void Publish(string text)
    {
        latest=text;latestUntil=Find.TickManager.TicksGame+300000L;Notices++;
        Messages.Message(text,MessageTypeDefOf.NeutralEvent,false);
    }
}

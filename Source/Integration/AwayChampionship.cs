using System.Linq;
using RimWorld;
using RimWorld.Planet;
using RimRacing.Core;
using Verse;
namespace RimRacing.Integration;
public sealed partial class FraOffice {
    internal AwayVenue GetVenue(CalendarRound round,bool create){
        if(round.Home)return null;
        var venue=Find.WorldObjects.AllWorldObjects.OfType<AwayVenue>().FirstOrDefault(v=>!v.Debug && !v.RetiredLayout && v.Venue==round.Venue && v.Track==round.Track);
        if(venue!=null || !create)return venue;
        var near=Find.AnyPlayerHomeMap;
        if(near==null)return null;
        // A search can miss nearby land on coastal or fragmented worlds.
        // Retry at increasing range, retaining vanilla's tile validation.
        PlanetTile tile=PlanetTile.Invalid;
        bool found=false;
        for(int i=0;i<6 && !found;i++)
            found=TileFinder.TryFindNewSiteTile(out tile,near.Tile,4,i<3?28:42,false);
        if(!found)return null;
        venue=(AwayVenue)WorldObjectMaker.MakeWorldObject(DefDatabase<WorldObjectDef>.GetNamed("RR_GrandPrixVenue"));
        venue.Tile=tile;venue.Venue=round.Venue;venue.Track=round.Track;venue.Title=round.Name+" GP";
        Find.WorldObjects.Add(venue);return venue;
    }
    bool TryVenue(int year,CalendarRound r,ChampionshipSeason season,RoundInvitation invitation){
        var venue=GetVenue(r,false);
        if(venue==null)return false;
        if(venue.PendingRestore || venue.Race!=null || venue.Flight is FlightPhase.HomeApproach or FlightPhase.Outbound or FlightPhase.Boarding)return true;
        if(!venue.HasMap || year!=Year || Day!=r.Day)return false;
        if(FraTimetable.Hour<FraTimetable.Schedule(r).PreparationHour)return true;
        if(ClaimVenue(year,r,spectators:true))venue.StartRound(year,r,season,invitation);
        return true;
    }
    internal bool FinishAway(AwayVenue venue){
        var season=Championships[venue.Year];var round=venue.Round;
        if(season.Admission!=null && Entries.Invitations.ContainsKey(round.Id))return SettleVenue(venue.Year,round,venue.Race);
        var invitation=new RoundInvitation{EventId=round.Id,Closed=true};
        return season.Confirm(round,venue.Race,()=>Verse.Current.Game.GetComponent<RaceArchive>().Store(venue.Race,
            venue.Venue+"/"+venue.Track,invitation.Absences(round.Id,season.Admission)),true);
    }
    // R2: the FRA lands the team shuttle 16 h before the boarding cutoff of race day. A lineup confirmed
    // later still gets it, up to the cutoff. The player never calls or times the shuttle.
    void ScheduleShuttles(){
        if(!Championships.TryGetValue(Year,out var season) || season.Admission==null || season.Final!=null)return;
        int tick=Find.TickManager.TicksGame;
        foreach(var r in Calendar(Year)){
            if(r.Home || r.Day<FraOffice.Day || r.Day>FraOffice.Day+1 || season.Decisions.ContainsKey(r.Id) || season.OnSite.ContainsKey(r.Id))continue;
            if(!Entries.Invitations.TryGetValue(r.Id,out var inv) || inv.Closed || inv.Reply!=RoundReply.Confirmed || inv.Arrived.Length>0)continue;
            int cutoff=FraTimetable.Cutoff(r);
            if(tick<FraTimetable.Arrival(r) || tick>=cutoff)continue;
            var venue=GetVenue(r,true);
            if(venue==null || venue.Flew(r.Id) || venue.Flight!=FlightPhase.Idle || venue.Race!=null || venue.PendingRestore)continue;
            venue.Schedule(r,inv,cutoff);
        }
    }
    internal string TripPlan(CalendarRound r){
        var day=FraTimetable.Schedule(r);
        return "RR_ShuttlePlan".Translate(FraTimetable.Clock(r.Day-1,(24+day.BoardingHour-FraTimetable.LeadHours)%24),
            FraTimetable.Clock(r.Day,day.BoardingHour),FraTimetable.Clock(r.Day,day.PreparationHour));
    }
    // Away GP viewing sites appear from the professional stage on; the season itself runs regardless.
    void PublishVenue(){
        if(!RacingCareer.Professional)return;
        foreach(var r in Calendar(Year)){
            if(r.Home || Day<r.Day-2 || Day>r.Day)continue;
            var v=GetVenue(r,true);
            if(v!=null && v.Flight==FlightPhase.Idle && v.Race==null && !v.PendingRestore){v.Year=Year;v.Event=r.Id;}
        }
    }
}

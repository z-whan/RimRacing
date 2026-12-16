using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimRacing.Integration;

public sealed partial class FraOffice {
    const int CalendarSchema=1;
    internal int calendarSchema;
    int retryAfter;
    bool upgradePending=>calendarSchema<CalendarSchema && Find.TickManager.TicksGame>=retryAfter;
    internal int Reputation(StartGate gate){
        if(gate?.Spawned!=true)return 0;
        gate.RestoreRegistration();
        if(!Sport.Reputation.TryGetValue(gate.FraId,out var value) && !gate.CurrentRegistration)return 0;
        value??=Sport.Track(gate.FraId);
        value.Certified=gate.CurrentRegistration;
        return value.Score;
    }
    void SyncCertificates(){
        var certified=new HashSet<string>();
        foreach(var map in Find.Maps)
            foreach(var gate in map.listerBuildings.allBuildingsColonist.OfType<StartGate>()){
                gate.RestoreRegistration();
                if(gate.CurrentRegistration)certified.Add(gate.FraId);
            }
        foreach(var id in certified)Sport.Track(id).Certified=true;
        foreach(var (id,record) in Sport.Reputation)
            if(!certified.Contains(id))record.Certified=false;
    }

    // A reference that outlives a season must still point to the old map
    // and world object. This inspection is not on the race tick path.
    internal static bool PreserveSite(AwayVenue site){
        if(site.Ship!=null || site.Flight!=FlightPhase.Idle || site.Race!=null || site.PendingRestore)return true;
        if(site.HasMap && (site.Map.mapPawns.AnyPawnBlockingMapRemoval ||
            site.Map.listerThings.AllThings.Any(t=>t.Faction==Faction.OfPlayer || t is Pawn or Corpse || t.def.category==ThingCategory.Item)))return true;
        if(Find.WorldObjects.AllWorldObjects.Any(v=>v!=site && v.Tile==site.Tile) ||
           Find.WorldObjects.Caravans.Any(c=>c.pather.Moving && c.pather.Destination==site.Tile) ||
           Find.WorldObjects.TravellingTransporters.Any(t=>t.destinationTile==site.Tile) ||
           site.HasMap && Find.TransportShipManager.AllTransportShips.Any(t=>t.shipThing?.MapHeld==site.Map))return true;
        if(site.questTags?.Count>0)return true;
        return Find.QuestManager.QuestsListForReading.Any(q=>!q.Historical &&
            q.QuestLookTargets.Concat(q.QuestSelectTargets).Any(t=>t.IsValid && (t.WorldObject==site || t.Tile==site.Tile)));
    }

    // Calendar and roster changes are published together on the game thread,
    // before shuttle scheduling, background claims or market transactions.
    void UpgradeCalendars(){
        if(!upgradePending || templateLengths==null)return;
        var sites=Find.WorldObjects.AllWorldObjects.OfType<AwayVenue>().Where(v=>!v.Debug).ToArray();
        bool retry=false;
        SyncCertificates();
        foreach(var (year,rounds) in Book.Seasons.OrderBy(k=>k.Key)){
            if(year<Year)continue;
            var season=Championships.GetValueOrDefault(year);
            if(season?.Final!=null)continue;
            for(int i=0;i<rounds.Length;i++){
                var old=rounds[i];
                if(old.Rules>=SimulationVersion.GrandPrix || year==Year && old.Day<Day || i>=templateLengths.Length)continue;
                var site=sites.FirstOrDefault(v=>v.Venue==old.Venue && v.Track==old.Track);
                var invite=Entries.Invitations.GetValueOrDefault(old.Id);
                bool locked=Round?.Id==old.Id || invite is {Closed:true} || invite?.Arrived?.Length>0 ||
                    site!=null && site.Event==old.Id && (site.Ship!=null || site.Flight!=FlightPhase.Idle || site.Race!=null || site.PendingRestore);
                double length=old.Home?HostGate(old)?.Track?.Length??0:templateLengths[i];
                var fresh=SeasonUpgrade.Pending(old,i,length,season,locked);
                if(fresh==old){
                    if((locked || length<=0) && season?.Decisions.ContainsKey(old.Id)!=true)retry=true;
                    continue;
                }
                if(site!=null && (site.Event==old.Id || site.Event==null)){
                    bool referenced=PreserveSite(site);
                    if(site.HasMap || referenced){
                        // Keep the map, contents, world object, quest targets and
                        // caravan destination intact. A new venue gets its own tile.
                        var replacement=GetVenue(fresh,true);
                        if(replacement==null){
                            retry=true;
                            Log.Warning("[RimRacing] Retaining "+old.Id+" on its original site. No safe new tile.");
                            continue;
                        }
                        replacement.Year=year;replacement.Event=fresh.Id;
                        // Generate on the usual venue visit, never synchronously
                        // during load. Keep even apparently empty old maps intact.
                        site.Event=null;
                        site.RetiredLayout=true;
                        if(referenced)Messages.Message("RR9_Preserved".Translate(site.Label,replacement.Label),site,MessageTypeDefOf.NeutralEvent,false);
                        Log.Message($"[RimRacing] Preserved venue {site.Tile} (references or cargo: {referenced}) and prepared {replacement.Tile}");
                    }else if(site.Flight==FlightPhase.Idle && site.Race==null && !site.PendingRestore){
                        site.Replan(fresh);
                    }
                }
                if(invite?.Seats!=null){
                    for(int j=0;j<invite.Seats.Length;j++)if(invite.Seats[j] is {} e){
                        var vehicle=Assets().FirstOrDefault(v=>v.thingIDNumber==e.Car && v.VehicleId==e.Vehicle);
                        if(vehicle!=null)invite.Seats[j]=e with {Spec=FrozenCar.From(vehicle.EntrySpec)};
                    }
                }
                rounds[i]=fresh;
            }
        }
        foreach(var (year,season) in Championships){
            if(year<Year || season.Final!=null)continue;
            SeasonUpgrade.Teams(season,Evolution,FactionSeats.Models,year,Find.World.info.Seed);
            if(year==Year)TeamRegistry.Current.SetRivals(season.Teams);
        }
        if(retry)retryAfter=Find.TickManager.TicksGame+6000;
        else calendarSchema=CalendarSchema;
    }
}

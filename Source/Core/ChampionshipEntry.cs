using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Integration;

namespace RimRacing.Core;

public sealed record EntrySeat(string Driver,string Name,int Pawn,int Car,string Vehicle,DriverProfile Profile,FrozenCar Spec){
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public DriverProfile Permanent {get;init;}
}
public sealed record TeamApplication(string Team,string Name,string Code,EntrySeat[] Regulars);
public sealed record SeasonAdmission(TeamApplication Application,string Replaced);
// A1 (Q14-Q18): the colony buys an FR seat. Only the entry is bought: the old team leaves with its history, drivers and cars.
// Immediate seats (Q17 B) race from the next unfrozen round of the purchase year, otherwise from the next season.
// Legacy marks a save whose admission predates purchases (Q27 A): it counts as bought, and a null Team means the seat is
// still chosen the old way (last in the standings) when the pending entry is allocated.
public sealed record SeatPurchase(string Team,int Year,int Day,int Price,bool Immediate){
    [System.Text.Json.Serialization.JsonIgnore] public int Effective=>Immediate?Year:Year+1;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? Sold {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool Legacy {get;init;}
}
public enum RoundReply { Invited,Confirmed,Declined }
public sealed class RoundInvitation {
    public string EventId {get;set;}
    public RoundReply Reply {get;set;}
    public EntrySeat[] Seats {get;set;}
    public string[] Arrived {get;set;}=Array.Empty<string>();
    public bool Closed {get;set;}
    public bool Respond(EntrySeat[] seats){
        if(Closed || Arrived.Length!=0 || seats==null || seats.Length!=2 || !EntryOffice.Unique(seats))return false;
        Seats=seats.ToArray();Reply=Seats.Any(s=>s!=null)?RoundReply.Confirmed:RoundReply.Declined;return true;
    }
    // Transport calls only after verifying physical arrival and rechecking ownership and availability.
    public bool Arrive(string eventId,SeasonAdmission admission,string driver){
        if(eventId!=EventId || admission==null || Closed || Reply!=RoundReply.Confirmed || !Seats.Any(s=>s?.Driver==driver) || driver==null || Arrived.Contains(driver))return false;
        Arrived=Arrived.Append(driver).ToArray();return true;
    }
    public IEnumerable<FinishRow> Absences(string eventId,SeasonAdmission admission){
        if(eventId!=EventId || admission==null || !Closed)yield break;
        var team=admission.Application;
        var selected=Seats??new EntrySeat[2];
        var assigned=selected.Where(s=>s!=null).Select(s=>s.Driver).ToHashSet();
        for(int i=0;i<2;i++){
            var s=selected[i]??team.Regulars[i];
            if(selected[i]==null && assigned.Contains(s.Driver))s=team.Regulars.FirstOrDefault(r=>!assigned.Contains(r.Driver));
            if(s==null || Arrived.Contains(s.Driver))continue;
            assigned.Add(s.Driver);
            yield return new FinishRow(eventId,s.Profile.Id,s.Vehicle,team.Team,0,null,null,EntryStatus.DNS,
                CompetitorKey:s.Driver,DriverName:s.Name,TeamName:team.Name,TeamCode:team.Code,Meeting:MeetingType.FraGrandPrix);
        }
    }
}
public sealed class EntryOffice {
    public const int SeatPrice=5000,SeatRefund=2500;
    public Dictionary<int,TeamApplication> Applications {get;set;}=new();
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public SeatPurchase Seat {get;set;}
    // The colony holds a seat it has not sold.
    public bool Holds=>Seat!=null && Seat.Sold==null;
    // The seat the colony races in that season, if any. A seat sold in a season is kept to the end of that season.
    public string Owned(int year)=>Seat==null || year<Seat.Effective || Seat.Sold<year?null:Seat.Team;
    // The designated FRA seat is unique even when several teams share its resource tier.
    // An untiered save's fallback offer must not lock a different team every season.
    internal static RivalTeam AcquisitionSeat(RivalTeam[] teams)=>teams?.LastOrDefault(t=>t.Tier==0);
    // The seat on sale: the FRA's back-of-grid team (K1 tier 0). Untiered rosters offer the last team of the last standings.
    public static string Target(RivalTeam[] teams,AnnualResult last){
        if(teams==null || teams.Length==0)return null;
        var bottom=AcquisitionSeat(teams);
        if(bottom!=null)return bottom.Id;
        var order=last?.Teams;
        return order!=null && order.Any(s=>s.Places.Any(n=>n>0)) && order.Any(s=>teams.Any(t=>t.Id==s.Id))?
            order.Last(s=>teams.Any(t=>t.Id==s.Id)).Id:teams.Select(t=>t.Id).OrderBy(s=>s,StringComparer.Ordinal).Last();
    }
    public bool Buy(string team,int year,int day,bool immediate){
        if(Holds || string.IsNullOrEmpty(team))return false;
        Seat=new(team,year,day,SeatPrice,immediate);return true;
    }
    // Selling ends the seat after the current season; entries filed for later seasons are withdrawn.
    public bool Sell(int year){
        if(!Holds)return false;
        Seat=Seat with {Sold=year};
        foreach(var y in Applications.Keys.Where(y=>y>year).ToArray())Applications.Remove(y);
        return true;
    }
    // Q17 B: enter the purchase season directly. A weekend already started keeps its field.
    public bool EnterNow(int year,TeamApplication team,ChampionshipSeason season,bool registered){
        if(season==null || season.Final!=null || season.Admission!=null || Owned(year) is not string seat || !season.Teams.Any(t=>t.Id==seat))return false;
        if(!registered || team.Regulars.Length!=2 || team.Regulars.Any(s=>s==null) || !Unique(team.Regulars) || !Applications.TryAdd(year,team))return false;
        season.Admission=new(team,seat);return true;
    }
    // Q27 A: a save that already raced in FR or filed an entry counts as having bought its seat.
    public bool MigrateSeat(IEnumerable<KeyValuePair<int,ChampionshipSeason>> seasons,int year,int day){
        if(Seat!=null)return false;
        var admitted=seasons.Where(p=>p.Value.Admission!=null).OrderBy(p=>p.Key).ToArray();
        if(admitted.Length>0){Seat=new(admitted.Last().Value.Admission.Replaced,admitted[0].Key,1,0,true){Legacy=true};return true;}
        if(Applications.Count>0){Seat=new(null,year,day,0,false){Legacy=true};return true;}
        return false;
    }
    public Dictionary<string,RoundInvitation> Invitations {get;set;}=new();
    internal static bool Unique(EntrySeat[] seats){
        var used=seats.Where(s=>s!=null).ToArray();
        return used.All(s=>!string.IsNullOrEmpty(s.Driver) && !string.IsNullOrEmpty(s.Vehicle) && s.Spec!=null && s.Profile!=null)
            && used.Select(s=>s.Driver).Distinct().Count()==used.Length && used.Select(s=>s.Vehicle).Distinct().Count()==used.Length;
    }
    public bool Apply(int year,TeamApplication team,bool registered,bool update=false){
        if(!registered || team.Regulars.Length!=2 || team.Regulars.Any(s=>s==null) || !Unique(team.Regulars))return false;
        if(!update)return Applications.TryAdd(year+1,team);
        if(!Applications.TryGetValue(year+1,out var saved) || saved.Team!=team.Team)return false;
        Applications[year+1]=team;return true;
    }
    // Invoked only while creating a new season, before its roster is published.
    public SeasonAdmission Allocate(int year,string[] rivals,AnnualResult last,bool canTravel,bool stillEligible){
        if(!canTravel || !stillEligible || rivals.Length!=10 || !Applications.TryGetValue(year,out var team))return null;
        if(Seat?.Legacy==true && Seat.Team==null && Seat.Sold==null){
            var order=last?.Teams;
            string pick=order!=null && order.Any(s=>s.Places.Any(n=>n>0))?
                order.Last(s=>rivals.Contains(s.Id)).Id:rivals.OrderBy(s=>s,StringComparer.Ordinal).Last();
            Seat=Seat with {Team=pick,Year=year,Immediate=true};
        }
        string drop=Owned(year);
        return drop==null || !rivals.Contains(drop)?null:new(team,drop);
    }
    public bool Invite(int year,int day,CalendarRound round){
        return Applications.ContainsKey(year) && day>=round.Day-2 && day<round.Day &&
            Invitations.TryAdd(round.Id,new RoundInvitation{EventId=round.Id});
    }
}

using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public sealed record Licence(string Number,int Year,int Day);
public sealed record RegisteredCircuit(string Id,int Map,string Name,string Version,int Laps);
public sealed record CalendarRound(string Id,string Venue,string Name,string Track,int Day,int Laps,bool Home=false,
    [property:System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    SimulationVersion? Rules=null);
// X1 quick start: from Year on, FR rounds run back to back. The first season starts two days after the game
// (its invitation window opens at once); later seasons start on day 3. Spacing is days between rounds.
public sealed record CompactCalendar(int Year,int FirstDay,int Spacing){
    public const int Rounds=8,DaysPerYear=60,LaterFirstDay=3,LaterSpacing=2;
    public static CompactCalendar Plan(int year,int startDay){
        int first=startDay+2;
        foreach(int spacing in new[]{2,1})
            if(first+(Rounds-1)*spacing<=DaysPerYear)return new(year,first,spacing);
        // Too late in the year: this season keeps its normal calendar and the compact one starts next year.
        return new(year+1,LaterFirstDay,LaterSpacing);
    }
    public int? Day(int year,int index){
        if(year<Year)return null;
        return year==Year?FirstDay+index*Spacing:LaterFirstDay+index*LaterSpacing;
    }
}
public sealed class Authority {
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public CompactCalendar Compact {get;set;}
    public EntryOffice ChampionshipEntries {get;set;}=new();
    public Dictionary<string,Licence> Licences {get;set;}=new();
    public HashSet<string> Teams {get;set;}=new();
    public Dictionary<string,RegisteredCircuit> Circuits {get;set;}=new();
    // R1 could issue two certificates to gates on the same start straight. Keep the
    // displaced certificates for historical lookup and already-awarded calendar rounds.
    public Dictionary<string,RegisteredCircuit> FormerCertificates {get;set;}=new();
    public SortedDictionary<int,CalendarRound[]> Seasons {get;set;}=new();

    public HashSet<string> HostNotices {get;set;}=new();
    internal void MigrateMapSlots(Func<RegisteredCircuit,int> priority){
        foreach(var group in Circuits.Values.GroupBy(c=>c.Map).Where(g=>g.Count()>1).ToList()){
            foreach(var old in group.OrderByDescending(priority).ThenBy(c=>c.Id,StringComparer.Ordinal).Skip(1)){
                FormerCertificates[old.Id]=old;
                Circuits.Remove(old.Id);
            }
        }
    }
    public bool SlotAvailable(int map,string id)=>Circuits.Values.All(c=>c.Map!=map || c.Id==id);
    public bool CanUnregister(string id,int year,int day,Func<int,string,bool> unfinished,Func<int,string,bool> settled){
        if(!Circuits.ContainsKey(id))return false;
        foreach(var (season,rounds) in Seasons)
            foreach(var round in rounds)
                if(round.Home && round.Venue==id && (unfinished(season,round.Id) ||
                    (season>year || season==year && round.Day>=day) && !settled(season,round.Id)))return false;
        return true;
    }
    public bool Unregister(string id,int year,int day,Func<int,string,bool> unfinished,Func<int,string,bool> settled)=>
        CanUnregister(id,year,day,unfinished,settled) && Circuits.Remove(id);
    static CalendarRound HomeRound(CalendarRound round,RegisteredCircuit circuit,double length)=>
        round with {Home=true,Venue=circuit.Id,Name=circuit.Name,Track=circuit.Version,
            Laps=length>0?FormulaStandard.Laps(length,round.Rules??SimulationVersion.DriverCareers):circuit.Laps};
    public void Register(RegisteredCircuit circuit,int year,int day,Func<int,string,bool> frozen=null,double length=0)=>
        TryRegister(circuit,year,day,frozen,length);
    public bool TryRegister(RegisteredCircuit circuit,int year,int day,Func<int,string,bool> frozen=null,double length=0){
        if(!SlotAvailable(circuit.Map,circuit.Id) || Circuits.TryGetValue(circuit.Id,out var old) && old.Map!=circuit.Map)return false;
        Circuits[circuit.Id]=circuit;
        foreach(var (season,rounds) in Seasons){
            for(int i=0;i<rounds.Length;i++){
                var r=rounds[i];
                if(r.Home && r.Venue==circuit.Id && frozen?.Invoke(season,r.Id)!=true && (season>year || season==year && r.Day>day))
                    rounds[i]=HomeRound(r,circuit,length);
            }
        }
        return true;
    }
    static readonly string[] venues={"Copper Valley","North Reach","Prism Bay","High Mesa","Frost Harbour","Cinder Hills","Tern Coast","Orchard Park"};
    public static int Distance(double lapSeconds)=>Math.Clamp((int)Math.Round(240/lapSeconds),3,24);
    // C3, Q12: both thresholds are save settings; a change applies only to later applications.
    public const int DefaultFinishes=3;
    public const long DefaultMetres=3000;
    public static bool Eligible(int classified,long metres,bool fit,int finishes=DefaultFinishes,long minMetres=DefaultMetres)=>
        classified>=finishes && metres>=minMetres && fit;
    public bool Apply(string driver,int classified,long metres,bool fit,int year,int day,int finishes=DefaultFinishes,long minMetres=DefaultMetres){
        return Eligible(classified,metres,fit,finishes,minMetres) && Licences.TryAdd(driver,new($"FR-{Licences.Count+1:D5}",year,day));
    }
    public CalendarRound[] Season(int year,(int circuit,int stadium) templateLaps){
        if(!Seasons.TryGetValue(year,out var rounds))
            Seasons[year]=rounds=venues.Select((name,i)=>new CalendarRound($"FRA-{year}-{i+1}",$"venue-{i+1}",name,i%2==0?"fr-test-circuit":"fr-stadium",4+i*7,i%2==0?templateLaps.circuit:templateLaps.stadium)).ToArray();
        return rounds;
    }
    public CalendarRound[] OfficialSeason(int year,int[] laps,SimulationVersion rules=FormulaStandard.Current){
        if(!Seasons.TryGetValue(year,out var rounds)){
            if(laps.Length!=venues.Length)throw new ArgumentException("Missing circuit plan");
            Seasons[year]=rounds=venues.Select((name,i)=>new CalendarRound($"FRA-{year}-{i+1}",$"venue-{i+1}",CircuitTemplates.VenueNames[i],CircuitTemplates.CurrentGrandPrix(CircuitTemplates.Calendar[i]),Compact?.Day(year,i)??4+i*7,laps[i],Rules:rules)).ToArray();
        }
        return rounds;
    }
    // The finale's promoter may award its venue once before that season begins.
    public bool Award(int currentYear,RegisteredCircuit circuit,(int circuit,int stadium) templateLaps,double length=0){
        var rounds=Season(currentYear+1,templateLaps);
        if(rounds[^1].Home || !Circuits.TryGetValue(circuit.Id,out var current) || current!=circuit)return false;
        rounds[^1]=HomeRound(rounds[^1],circuit,length);
        return true;
    }
    public Dictionary<string,string[]> Entries {get;set;}=new();
    public bool Admit(int year,int day,string roundId,string venue,string version,IReadOnlyList<(string Team,string Driver)> seats,ISet<string> professionals){
        if(!Seasons.TryGetValue(year,out var rounds) || !rounds.Any(r=>r.Id==roundId && r.Day==day && r.Venue==venue && r.Track==version))return false;
        bool ok=seats.Count>=2 && seats.Select(s=>s.Driver).Distinct().Count()==seats.Count &&
            seats.All(s=>Teams.Contains(s.Team) && (Licences.ContainsKey(s.Driver)||professionals.Contains(s.Driver))) && !Entries.ContainsKey(roundId);
        if(ok)Entries.Add(roundId,seats.Select(s=>s.Driver).ToArray());
        return ok;
    }
}

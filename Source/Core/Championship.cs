using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Integration;

namespace RimRacing.Core;

public sealed class ChampionshipSeason {
    public RivalTeam[] Teams {get;set;}
    public AnnualResult Final {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public List<OwnershipChange> Ownership {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public FreeAgent[] Applicants {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public List<DriverMove> Moves {get;set;}
    // Original six agency drivers already represented by persistent careers, in opening list order.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int AgencyJoined {get;set;}
    public TeamPackage[] Packages {get;set;}
    public SeasonAdmission Admission {get;set;}
    public Dictionary<string,bool> OnSite {get;set;}=new();
    public bool Claim(CalendarRound round,RoundInvitation invitation,bool onsite,bool spectators=false){
        if(round.Home && !onsite || invitation!=null && invitation.EventId!=round.Id)return false;
        if(Final!=null || Decisions.ContainsKey(round.Id) || onsite!=(spectators || Admission!=null && invitation?.Arrived.Length>0) || !OnSite.TryAdd(round.Id,onsite))return false;
        if(invitation!=null)invitation.Closed=true;
        return true;
    }
    public int FirstDay {get;set;}
    public Dictionary<string,string> Decisions {get;set;}=new();
    public CalendarRound Due(CalendarRound[] rounds,int day)=>rounds.FirstOrDefault(r=>!r.Home && r.Day>=FirstDay && r.Day<=day && !Decisions.ContainsKey(r.Id));
    public bool Confirm(CalendarRound round,RaceWeekend weekend,Action store,bool onsite=false){
        if(Final!=null || (round.Home && !onsite) || OnSite.GetValueOrDefault(round.Id)!=onsite || Decisions.ContainsKey(round.Id) || weekend.Data.EventId!=round.Id ||
            weekend.Data.Meeting!=MeetingType.FraGrandPrix || weekend.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted))return false;
        store();Decisions.Add(round.Id,weekend.Data.Phase.ToString());
        if(round.Rules>=SimulationVersion.GrandPrix && weekend.Data.Phase==WeekendPhase.Complete){
            for(int i=0;i<Teams.Length;i++)if(Teams[i].Id!=Admission?.Replaced && Teams[i].Department is {} d){
                int distance=(int)Math.Round(weekend.Run.Course.Track.Length*round.Laps);
                Teams[i]=Teams[i] with {Department=d.FinishRound(distance)};
            }
        }
        return true;
    }
    public RaceWeekend Start(CalendarRound round,TrafficCourse course,int seed){
        if(round.Home || course.Pit==null || course.Slots.Count<20)throw new ArgumentException("Invalid background venue");
        var field=Teams.Where(t=>t.Id!=Admission?.Replaced).ToArray();
        var traits=CircuitTraits.Measure(course.Track);
        var w=new RaceWeekend(course,field.Select(t=>CompetitionTeams.RaceCar(t,round.Rules??SimulationVersion.DriverCareers,traits)).ToArray(),field.Length*2,round.Laps,seed,round.Id);
        w.Data.Meeting=MeetingType.FraGrandPrix;
        foreach(var c in w.Run.Cars){
            var seat=w.Data.Seats[c.Id];var t=field[seat.Model];int slot=seat.Driver.Id%2;
            seat.TeamId=t.Id;seat.TeamName=t.Name;seat.TeamCode=t.Code;seat.TeamColor=t.Color;seat.Origin=t.Origin();
            seat.VehicleId=t.Cars[slot].Id;seat.Driver=t.Drivers[slot].Talent;seat.DriverLabel=t.Drivers[slot].Name;
            seat.CompetitorKey="rr-driver-"+seat.Driver.Id;c.Driver=DriverState.Start(seat.Driver,w.Run.Seed);
        }
        if(!round.Home)w.Film=new(round.Track); // a home circuit is the player's own
        w.PrepareBays();return w;
    }
    public RaceWeekend StartVenue(CalendarRound round,TrafficCourse course,int seed,RoundInvitation invite){
        if(!round.Home && (invite==null || invite.Arrived.Length==0))return Start(round,course,seed);
        var traits=CircuitTraits.Measure(course.Track);
        var field=new List<(WeekendSeat seat,CarSpec spec)>();
        foreach(var t in Teams.Where(t=>t.Id!=Admission?.Replaced)){
            for(int i=0;i<2;i++)field.Add((new WeekendSeat{TeamId=t.Id,TeamCode=t.Code,TeamName=t.Name,TeamColor=t.Color,Origin=t.Origin(),
                TeamModel=Array.IndexOf(Teams,t)+1,Driver=t.Drivers[i].Talent,DriverLabel=t.Drivers[i].Name,VehicleId=t.Cars[i].Id,
                CompetitorKey="rr-driver-"+t.Drivers[i].Talent.Id,Automatic=true},CompetitionTeams.RaceCar(t,round.Rules??SimulationVersion.DriverCareers,traits)));
        }
        if(Admission!=null && invite?.Seats!=null){
            var t=Admission.Application;
            foreach(var s in invite.Seats.Where(s=>s!=null && invite.Arrived.Contains(s.Driver)))
                field.Add((new WeekendSeat{TeamId=t.Team,TeamCode=t.Code,TeamName=t.Name,TeamModel=0,Driver=s.Profile,Permanent=s.Permanent,
                    DriverLabel=s.Name,VehicleId=s.Vehicle,CompetitorKey=s.Driver,Automatic=true},s.Spec.Thaw(round.Rules??SimulationVersion.DriverCareers)));
        }
        var grid=field.ToArray();new Random(seed).Shuffle(grid);
        var specs=grid.Select(e=>e.spec).Distinct().ToArray();
        var w=new RaceWeekend(course,specs,grid.Length,round.Laps,seed,round.Id,individualField:true);
        w.Data.Meeting=MeetingType.FraGrandPrix;
        foreach(var c in w.Run.Cars){
            var e=grid[c.Id];var s=w.Data.Seats[c.Id]=e.seat;
            s.Model=c.Model=Array.IndexOf(specs,e.spec);c.Driver=DriverState.Start(s.Driver,w.Run.Seed);
        }
        if(!round.Home)w.Film=new(round.Track); // a home circuit is the player's own
        w.PrepareBays();return w;
    }
    public static void Advance(RaceWeekend w,int steps){
        for(int i=0;i<steps;i++){
            if(w.Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted)return;
            if(w.Active)w.Step();else w.Advance();
        }
    }
    static readonly int[] points={25,18,15,12,10,8,6,4,2,1};
    internal static int RoundPoints(FinishRow r)=>r.Status is EntryStatus.Finished or EntryStatus.Lapped && r.Rank>=1 && r.Rank<=points.Length?points[r.Rank.Value-1]:0;
    public record Standing(string Id,string Name,int Points,int[] Places){
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string Brand {get;init;}
        [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool Mixed {get;init;}
    }
    public Standing[] Table(IEnumerable<FinishRow> rows,bool teams){
        var entries=Teams.Where(t=>t.Id!=Admission?.Replaced).SelectMany(t=>teams?new[]{(t.Id,t.Name)}:t.Drivers.Select(d=>("rr-driver-"+d.Talent.Id,d.Name))).ToArray();
        if(Admission!=null){
            var a=Admission.Application;
            var extra=teams?new[]{(a.Team,a.Name)}:a.Regulars.Select(s=>(s.Driver,s.Name)).Concat(rows.Where(r=>Decisions.ContainsKey(r.EventId) && r.TeamId==a.Team).Select(r=>(r.CompetitorKey,r.DriverName)));
            entries=entries.Concat(extra).DistinctBy(e=>e.Item1).ToArray();
        }
        // A1: under Q17 B the bought team keeps the points it scored before the colony took the seat.
        if(teams && Admission?.Replaced is string gone && rows.Any(r=>r.Meeting==MeetingType.FraGrandPrix && r.TeamId==gone && Decisions.ContainsKey(r.EventId)))
            entries=entries.Append((gone,Teams.First(t=>t.Id==gone).Name)).DistinctBy(e=>e.Item1).ToArray();
        // F2: a driver replaced mid-season keeps the points already scored.
        if(!teams)entries=entries.Concat(rows.Where(r=>r.Meeting==MeetingType.FraGrandPrix && r.CompetitorKey!=null && Decisions.ContainsKey(r.EventId) && Teams.Any(t=>t.Id==r.TeamId))
            .Select(r=>(r.CompetitorKey,r.DriverName))).DistinctBy(e=>e.Item1).ToArray();
        var places=entries.ToDictionary(e=>e.Item1,e=>new int[20]);
        foreach(var r in rows.Where(r=>r.Meeting==MeetingType.FraGrandPrix && Decisions.GetValueOrDefault(r.EventId)=="Complete" &&
                r.Status is EntryStatus.Finished or EntryStatus.Lapped && r.Rank is >=1 and <=20)){
            if(places.TryGetValue(teams?r.TeamId:r.CompetitorKey,out var counts))counts[r.Rank.Value-1]++;
        }
        var table=entries.Select(e=>new Standing(e.Item1,e.Name,places[e.Item1].Zip(points,(n,p)=>n*p).Sum(),places[e.Item1]));
        var sorted=table.OrderByDescending(r=>r.Points);
        for(int i=0;i<20;i++){int pos=i;sorted=sorted.ThenByDescending(r=>r.Places[pos]);}
        return sorted.ThenBy(r=>r.Id,StringComparer.Ordinal).ToArray();
    }
}
public static class ChampionshipTracks {
    public static TrafficCourse Build(string id)=>Build(id,out _,out _,out _);
    public static TrafficCourse Build(string id,out HashSet<Cell> road,out HashSet<Cell> pit,out Cell[] markers){
        if(CircuitTemplates.Find(id) is {} template)return template.Build(out road,out pit,out markers,id==template.VersionedId || id==template.SafetyId,id==template.SafetyId);
        bool stadium=id=="fr-stadium";
        if(!stadium && id!="fr-test-circuit")throw new ArgumentException("Unknown venue template");
        var cells=stadium?new HashSet<Cell>():TestCircuit.Pavement();
        if(stadium)for(int x=-23;x<=23;x++)for(int z=-54;z<=54;z++){
            double dz=z-Math.Clamp(z,-31,31);
            if(Math.Abs(Math.Sqrt(x*x+dz*dz)-20)<=3)cells.Add(new(x,z));
        }
        var gate=stadium?new Cell(20,0):TestCircuit.Gate;
        V forward=stadium?new(0,1):new(1,0);
        var course=new TrafficCourse(TrackBuilder.Build(cells,gate,forward));
        Cell Offset(int along,int outward)=>new(gate.X+(stadium?outward:along),gate.Z+(stadium?along:-outward));
        BodyPose Mark(int along,int outward)=>new(Offset(along,outward).Center,forward);
        road=new(cells);
        int start=stadium?-18:0;
        markers=new[]{gate,Offset(start,0),Offset(start+19,7),Offset(start+39,0)};
        for(int a=start-3;a<=start+43;a++)for(int b=0;b<=11;b++)cells.Add(Offset(a,b));
        pit=new(cells);pit.ExceptWith(road);
        course.Pit=new PitLane(course.Track,cells,Mark(start,0),Mark(start+19,7),Mark(start+39,0));
        return course;
    }
}

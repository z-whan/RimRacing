using System.Linq;
using RimRacing.Core;
namespace RimRacing.Integration;

public sealed record FinishRow(string EventId,int DriverId,string VehicleId,string TeamId,int Grid,int? Rank,double? Best,EntryStatus Status,Compound? StartingTyre=null,Compound[] Stints=null,int Stops=0,string CompetitorKey=null,string DriverName=null,string TeamName=null,string TeamCode=null,int? TeamColor=null,MeetingType Meeting=MeetingType.Legacy,string Circuit=null,double? QualifyingBest=null,int? CompletedLaps=null,double? Flag=null,int? Day=null,long? PracticeMetres=null,long? RaceMetres=null,PitStopTime[] PitTimes=null){
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public TeamOrigin Origin {get;init;}
    // Colonists only, on the day of the race. Professionals have a birth year. Older results have no value.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? Age {get;init;}
    // A driver withdrawn between qualifying and lights out keeps their grid slot in the archive.
    internal bool Started=>Grid>0 && Status!=EntryStatus.DNS;
}
internal sealed record CareerTotals(int Starts,int Wins,int Poles,int Podiums,int Fastest,int Retired){
    internal static CareerTotals Calculate(FinishRow[] all,FinishRow[] entries){
        var official=entries.Where(r=>r.Meeting is MeetingType.Club or MeetingType.Open or MeetingType.FraGrandPrix).ToArray();
        var classified=official.Where(r=>r.Rank.HasValue).ToArray();
        var fastest=all.Where(r=>r.Rank.HasValue && r.Best.HasValue)
            .GroupBy(r=>r.EventId).Select(g=>g.OrderBy(r=>r.Best).ThenBy(r=>r.Rank).First()).ToHashSet();
        return new(official.Where(r=>r.Started).Select(r=>r.EventId).Distinct().Count(),
            classified.Count(r=>r.Rank==1 && r.Status==EntryStatus.Finished),
            classified.Count(r=>r.Grid==1 && r.QualifyingBest.HasValue),
            classified.Count(r=>r.Rank<=3 && r.Status is EntryStatus.Finished or EntryStatus.Lapped),
            classified.Count(fastest.Contains),official.Count(r=>r.Status==EntryStatus.Retired));
    }
}

internal static class Classification {
    internal static FinishRow[] Capture(RaceWeekend w,string course,int day){
        int rank=0;
        return w.Order().Select(c=>{
            var s=w.Data.Seats[c.Id];rank++;
            return new FinishRow(w.Data.EventId,s.Driver.Id,s.VehicleId??(w.Data.EventId+"-loan-"+s.Driver.Id),
                s.TeamId??w.Data.Models[s.Model].Id,s.Grid,w.Data.Phase==WeekendPhase.Complete?rank:null,
                s.Best(false)?.Seconds,s.Status,w.Data.RaceSession && c.Tyre!=null?s.StartingTyre:null,
                  c.Stints?.ToArray(),c.PitStops,s.CompetitorKey,s.DriverLabel,s.TeamName,s.TeamCode,s.TeamColor,w.Data.Meeting,course==null?null:course+"@"+w.Run.Course.Track.TimingPlanes[0].Point.Cell+"-"+w.Run.Course.Track.TimingPlanes[0].Normal,s.Best(true)?.Seconds,s.Race.Count,s.Flag>=0?s.Flag:null,day,
                (long)System.Math.Round(w.Run.Course.Track.Length*s.Qualifying.Count(l=>l.Valid)),(long)System.Math.Round(w.Run.Course.Track.Length*s.Race.Count),c.PitHistory?.ToArray()){Origin=s.Origin};
        }).ToArray();
    }
}

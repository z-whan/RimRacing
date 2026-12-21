using System;
using System.Linq;
using System.Collections.Generic;
using RimRacing.Core;
using RimRacing.Integration;
using Standing=RimRacing.Core.ChampionshipSeason.Standing;

namespace RimRacing.Presentation;

// A report is a projection of the classification, never a second race simulation. It can be rebuilt for
// old games. In particular, an ordinal in the archive alone doesn't mean its holder finished.
internal enum RaceAngle { Finish, FirstPodiumWin, Recovery, OneTwo, Streak, Home, Gain, Win }

internal sealed class PressRace
{
    internal readonly FinishRow[] Rows;
    internal readonly CalendarRound Round;
    internal readonly int Number;
    internal readonly FinishRow Winner,Second,Climber,Fastest,Home;
    internal readonly double? Margin;
    internal readonly int EarlierStarts,Streak,PreviousBest;
    internal readonly bool FirstSeasonWin;
    internal readonly RaceAngle Angle;
    internal string Id=>Winner.EventId;
    internal bool Local=>Round==null;
    internal bool Close=>Margin is >0 and <=.5;
    internal bool Double=>Second!=null && !string.IsNullOrEmpty(Winner.TeamId) && Second.TeamId==Winner.TeamId;
    internal static bool Classified(FinishRow row)=>row?.Rank is >=1 and <=20 && row.Status is EntryStatus.Finished or EntryStatus.Lapped;
    internal static int Gain(FinishRow row)=>row.Grid is >=1 and <=20 && Classified(row)?row.Grid-row.Rank.Value:0;
    internal static bool Timed(FinishRow row)=>row.Best is >0 && double.IsFinite(row.Best.Value);

    internal static PressRace Read(FinishRow[] rows,string home,CalendarRound round=null,int number=0,List<PressRace> earlier=null)
    {
        if(rows==null || rows.Length==0)return null;
        var winner=rows.FirstOrDefault(r=>r is {Rank:1,Status:EntryStatus.Finished});
        if(winner==null || string.IsNullOrEmpty(winner.EventId) ||
            (round==null?winner.Meeting is not (MeetingType.Club or MeetingType.Open):
            winner.Meeting!=MeetingType.FraGrandPrix || winner.EventId!=round.Id))return null;
        var field=rows.Where(r=>r!=null && r.EventId==winner.EventId && r.Meeting==winner.Meeting)
            .OrderBy(r=>r.Rank??int.MaxValue).ToArray();
        if(field.Count(r=>r.Rank==1)!=1)return null;
        return new PressRace(field,home,round,number,earlier);
    }

    PressRace(FinishRow[] rows,string home,CalendarRound round,int number,List<PressRace> earlier)
    {
        Rows=rows;Round=round;Number=number;
        Winner=rows.Single(r=>r.Rank==1);
        Second=rows.FirstOrDefault(r=>r.Rank==2 && Classified(r));
        Home=rows.FirstOrDefault(r=>home!=null && r.TeamId==home && Classified(r));
        Climber=rows.Where(r=>Gain(r)>=2).OrderByDescending(Gain).FirstOrDefault();
        Fastest=rows.Where(r=>Classified(r) && Timed(r)).OrderBy(r=>r.Best).FirstOrDefault();
        if(Second is {Status:EntryStatus.Finished} && Winner.CompletedLaps is >0 && Second.CompletedLaps==Winner.CompletedLaps &&
            Winner.Flag is >=0 && Second.Flag>Winner.Flag && double.IsFinite(Second.Flag.Value))
            Margin=Second.Flag-Winner.Flag;
        Streak=1;
        if(earlier!=null && !string.IsNullOrEmpty(Winner.CompetitorKey)){
            if(earlier.Count==number-1){
                var previous=earlier.SelectMany(e=>e.Rows).Where(r=>r.CompetitorKey==Winner.CompetitorKey).ToArray();
                EarlierStarts=previous.Count(r=>r.Grid>0);
                FirstSeasonWin=EarlierStarts>0 && !previous.Any(r=>r.Rank==1 && r.Status==EntryStatus.Finished);
                PreviousBest=previous.Where(Classified).Select(r=>r.Rank.Value).DefaultIfEmpty(0).Min();
            }
            for(int i=earlier.Count-1;i>=0 && earlier[i].Number==number-Streak && earlier[i].Winner.CompetitorKey==Winner.CompetitorKey;i--)Streak++;
        }
        Angle=Close?RaceAngle.Finish:
            EarlierStarts>=3 && PreviousBest>3?RaceAngle.FirstPodiumWin:
            Winner.Grid is >=5 and <=20?RaceAngle.Recovery:
            Double?RaceAngle.OneTwo:
            Streak>=2?RaceAngle.Streak:
            Home?.Rank<=3?RaceAngle.Home:
            Climber!=null && Gain(Climber)>=5?RaceAngle.Gain:RaceAngle.Win;
    }
}

internal readonly record struct PointsStep(PressRace Race,int Leader,int Challenger);
internal readonly record struct FrontPair(FinishRow Leader,FinishRow Other,int Points,int Gap,bool Changed);
internal readonly record struct GridRecord(FinishRow Driver,int Starts,int Wins);
internal readonly record struct Rise(Standing Driver,int From,int To);
internal sealed class PressEdition
{
    internal readonly int Year,Scheduled;
    internal readonly bool Closed,Partial,CompleteLedger;
    internal readonly PressRace[] Races;
    internal readonly Standing[] Drivers,Teams,Champions,Constructors;
    internal readonly PointsStep[] Chart;
    internal readonly int Deficit,Changes,HeadWins,HeadLosses;
    internal readonly PressRace Closest,Turn;
    internal readonly Rise? Breakthrough;
    internal readonly GridRecord? FrontRow;
    internal readonly PressRace Clinched;
    internal readonly int Cushion,Available;
    readonly Dictionary<string,FrontPair> front=new(StringComparer.Ordinal);
    internal readonly Standing Home;
    internal readonly bool Retained;
    internal readonly int HomeRank;
    internal bool Duel=>Chart.Length>1;
    internal bool Joint=>Champions.Length>1;
    internal bool PerfectPodiums=>Closed && !Partial && Scheduled>=4 && Champions.Length==1 && Chart.Length==Scheduled &&
        Races.All(r=>r.Rows.Any(f=>f.CompetitorKey==Champions[0].Id && PressRace.Classified(f) && f.Rank<=3));
    internal bool Countback=>Closed && !Joint && Champions.Length==1 && Drivers.Length>=2 && Drivers[0].Points==Drivers[1].Points;
    internal bool LastRoundSwing=>Closed && !Partial && !Joint && Duel && Chart[^2].Leader<Chart[^2].Challenger && Chart[^1].Leader>Chart[^1].Challenger;

    internal PressEdition(int year,ChampionshipSeason season,CalendarRound[] rounds,Func<string,FinishRow[]> read,
        string colony,AnnualResult previous=null)
    {
        Year=year;Scheduled=rounds.Length;Closed=season?.Final!=null;
        var home=season?.Admission?.Application?.Team??colony;
        var results=new List<PressRace>();
        int received=0;
        var ordered=rounds.OrderBy(r=>r.Day).ToArray();
        for(int i=0;i<ordered.Length;i++){
            var round=ordered[i];
            if(season?.Decisions?.GetValueOrDefault(round.Id)!="Complete")continue;
            received++;
            var race=PressRace.Read(read(round.Id),home,round,i+1,results);
            if(race!=null)results.Add(race);
        }
        Races=results.ToArray();
        CompleteLedger=received==results.Count && received==(season?.Decisions?.Values.Count(d=>d=="Complete")??0);
        Partial=season?.Final?.Partial==true || !CompleteLedger || Closed && received!=Scheduled;
        var rows=Races.SelectMany(r=>r.Rows).ToArray();
        // Use frozen honours even if old per-round detail is missing. Do not silently rebuild a closed title.
        Standing[] Table(bool teams){
            if(Closed)return (teams?season.Final.Teams:season.Final.Drivers)??Array.Empty<Standing>();
            if(season?.Teams==null || rows.Length==0 || !CompleteLedger || rows.Any(r=>PressRace.Classified(r) &&
                (r.CompetitorKey==null || r.TeamId==null)))return Array.Empty<Standing>();
            return season.Table(rows,teams);
        }
        Drivers=Table(false);Teams=Table(true);
        Champions=Closed?AnnualResult.Champions(Drivers).ToArray():Array.Empty<Standing>();
        Constructors=Closed?AnnualResult.Champions(Teams).ToArray():Array.Empty<Standing>();
        Retained=Champions.Length==1 && previous?.Drivers!=null && AnnualResult.Champions(previous.Drivers).Any(s=>s.Id==Champions[0].Id);
        Home=Teams.FirstOrDefault(t=>t.Id==home && t.Places.Any(p=>p>0));
        HomeRank=Home==null?0:Place(Teams,Home);
        Closest=Races.Where(r=>r.Margin.HasValue).OrderBy(r=>r.Margin).FirstOrDefault();
        if(Closed && !Partial && previous is {Partial:false,Drivers:not null}){
            foreach(var now in Drivers.Where(s=>s.Places.Any(p=>p>0))){
                var old=previous.Drivers.FirstOrDefault(s=>s.Id==now.Id && s.Places.Any(p=>p>0));
                if(old==null)continue;
                var rise=new Rise(now,Place(previous.Drivers,old),Place(Drivers,now));
                if(rise.From-rise.To>=2 && (Breakthrough==null || rise.From-rise.To>Breakthrough.Value.From-Breakthrough.Value.To))
                    Breakthrough=rise;
            }
        }
        Chart=Array.Empty<PointsStep>();
        if(!CompleteLedger || Drivers.Length<2 || Races.Length==0 ||
            Drivers.Any(s=>string.IsNullOrEmpty(s.Id)) || rows.Any(r=>PressRace.Classified(r) && string.IsNullOrEmpty(r.CompetitorKey)))return;
        var scores=new Dictionary<string,int>(StringComparer.Ordinal);
        var names=new Dictionary<string,FinishRow>(StringComparer.Ordinal);
        var byRound=new Dictionary<string,FrontPair>(StringComparer.Ordinal);
        string prior=null;
        int lastSign=0;
        var chart=new List<PointsStep>();
        foreach(var race in Races){
            var finished=race.Rows.Where(PressRace.Classified).ToArray();
            if(finished.DistinctBy(f=>f.CompetitorKey).Count()!=finished.Length ||
                finished.DistinctBy(f=>f.Rank).Count()!=finished.Length)return;
            foreach(var f in finished){
                scores[f.CompetitorKey]=scores.GetValueOrDefault(f.CompetitorKey)+ChampionshipSeason.RoundPoints(f);
                names[f.CompetitorKey]=f;
            }
            var top=scores.OrderByDescending(q=>q.Value).ThenBy(q=>q.Key,StringComparer.Ordinal).Take(2).ToArray();
            int gap=top.Length==2?top[0].Value-top[1].Value:0;
            if(top.Length==2 && top[0].Value>0)
                byRound[race.Id]=new(names[top[0].Key],names[top[1].Key],top[0].Value,gap,
                    gap>0 && prior!=null && prior!=top[0].Key);
            prior=gap>0?top[0].Key:null;
            int leader=scores.GetValueOrDefault(Drivers[0].Id);
            int rival=scores.GetValueOrDefault(Drivers[1].Id);
            chart.Add(new(race,leader,rival));
        }
        // Reconcile every scorer, not just the top two. Incomplete or legacy points rules
        // must never create a spurious lead change or clinching date.
        if(Drivers.Any(d=>scores.GetValueOrDefault(d.Id)!=d.Points) ||
            scores.Any(q=>q.Value>0 && !Drivers.Any(d=>d.Id==q.Key)))return;
        front=byRound;
        Chart=chart.ToArray();
        if(Closed && !Partial){
            var starts=Races.Where(r=>r.Rows.Count(f=>f.Grid==1)==1)
                .Select(r=>r.Rows.Single(f=>f.Grid==1))
                .Where(f=>!string.IsNullOrEmpty(f.CompetitorKey) && PressRace.Classified(f))
                .GroupBy(f=>f.CompetitorKey).OrderByDescending(g=>g.Count()).FirstOrDefault();
            if(starts!=null && starts.Count()>=3 && starts.Count(f=>f.Rank==1)<starts.Count())
                FrontRow=new GridRecord(starts.First(),starts.Count(),starts.Count(f=>f.Rank==1));
            if(Champions.Length==1){
                int perWin=ChampionshipSeason.RoundPoints(Races[0].Winner);
                foreach(var race in Races){
                    int left=(Scheduled-race.Number)*perWin;
                    if(left>0 && front.TryGetValue(race.Id,out var table) &&
                        table.Leader.CompetitorKey==Champions[0].Id && table.Gap>left){
                        Clinched=race;Cushion=table.Gap;Available=left;break;
                    }
                }
            }
        }
        foreach(var point in Chart){
            var race=point.Race;
            var a=race.Rows.FirstOrDefault(r=>r.CompetitorKey==Drivers[0].Id);
            var b=race.Rows.FirstOrDefault(r=>r.CompetitorKey==Drivers[1].Id);
            if(PressRace.Classified(a) && PressRace.Classified(b) && a.Rank!=b.Rank){
                if(a.Rank<b.Rank)HeadWins++;else HeadLosses++;
            }
            Deficit=Math.Max(Deficit,point.Challenger-point.Leader);
            int sign=Math.Sign(point.Leader-point.Challenger);
            if(sign==0)continue;
            if(lastSign!=0 && sign!=lastSign){Changes++;Turn=race;}
            lastSign=sign;
        }
    }
    // Points at the time of this round, not the final standings retroactively applied to the article.
    // Only call a change on strict points leads on both sides of the round.
    internal FrontPair? LeadAfter(PressRace race)=>race!=null && !race.Local && front.TryGetValue(race.Id,out var pair)?pair:null;
    // Same place for an exact countback tie. Table ordering by ID does not decide championships.
    internal static int Place(Standing[] table,Standing entry)=>
        Array.FindIndex(table,s=>s.Points==entry.Points && s.Places.SequenceEqual(entry.Places))+1;
}

using System;
using System.Linq;
using System.Collections.Generic;
using RimRacing.Core;
using RimRacing.Integration;
using Standing=RimRacing.Core.ChampionshipSeason.Standing;

namespace RimRacing.Presentation;

// A report is a projection of the classification, never a second race simulation. It can be rebuilt for
// old games. In particular, an ordinal in the archive alone doesn't mean its holder finished.
// In order of priority. The two colony stories are only used as notes.
internal enum RaceAngle {
    TitleEarly, TitleFinal,
    DebutWin, YoungestWin, RookieWin, FirstWin, WinsRecord, FactionFirstWin, ChampionLowerTeamWin, TeamFirstWin, DriverDrought, TeamDrought,
    Finish, FirstPodiumWin, Recovery, OneTwo, Streak, Home, Win,
    ColonyPodium, ColonyPath }
internal enum SeasonAngle {
    RookieCrown, YoungestCrown, TitlesRecord, EraEnds, ReignEnds, FirstAfterSeconds, Regained, LateFirst, ZeroWins,
    Countback, Finale, Again, Return, By, Podiums, Crown, First, FirstOnRecord, Nth }
internal enum SeasonExtra { Era, MostWinsLost, SplitTitles, TeammatesOneTwo, ChampionSlump }

// Editorial thresholds in one place. They only select stories.
internal static class PressRules
{
    internal const double CloseFinish=.5,FlashFinish=.2;
    internal const int WinPoints=25,Comeback=25,NarrowTitle=5;
    internal const int RecordSeasons=5;         // full seasons on file before a record is news
    internal const int Drought=40,LowerTeam=7;  // races without a win, place of a team in the lower ranks
    internal const int LongGap=5,LateSeason=10; // years between two titles, season of a late first title
    internal const int EraSeasons=4,EraAnniversary=5,Reign=3; // two drivers sharing the titles, titles in a row that end
    internal const int SecondPlaces=2,Slump=8;  // earlier runner-up seasons, last year's champion far down
    internal const int Uncrowned=8,Pairings=2,Exits=3; // wins without a title, seasons in the top two together, winter stories
    internal const int MoreStories=2;           // notes besides the one of the headline
}

// The one round that settles the drivers' title. Rounds left are the later dates in the calendar, cancelled or not.
internal sealed record TitleCall(FinishRow Champion,FinishRow Rival,int Points,int RivalPoints,int Left)
{
    internal int Lead=>Points-RivalPoints;
    internal int Available=>Left*PressRules.WinPoints;
}

internal sealed class PressRace
{
    internal readonly FinishRow[] Rows;
    internal readonly CalendarRound Round;
    internal readonly int Number;
    internal readonly FinishRow Winner,Second,Climber,Fastest,Home;
    internal readonly double? Margin;
    internal readonly int EarlierStarts,Streak,PreviousBest;
    internal readonly bool FirstSeasonWin;
    internal RaceAngle Angle {get;private set;}
    internal TitleCall Title {get;private set;}
    internal string Id=>Winner.EventId;
    internal bool Local=>Round==null;
    internal bool Close=>Margin is >0 and <=PressRules.CloseFinish;
    // Whether the result is worth a message as well as a report.
    internal bool Newsworthy=>Title!=null || Margin is >0 and <=PressRules.FlashFinish || Winner.Grid is >=7 and <=20 ||
        Home?.Rank==1 || !Local && (Streak==3 || Home?.Rank<=3) || Stories.Any(s=>
        s.Kind<=RaceAngle.DriverDrought && s.Kind!=RaceAngle.FactionFirstWin);
    internal bool Double=>Second!=null && !string.IsNullOrEmpty(Winner.TeamId) && Second.TeamId==Winner.TeamId;
    internal static bool Classified(FinishRow row)=>row?.Rank is >=1 and <=20 && row.Status is EntryStatus.Finished or EntryStatus.Lapped;
    internal static int Gain(FinishRow row)=>row.Grid is >=1 and <=20 && Classified(row)?row.Grid-row.Rank.Value:0;
    internal static bool Timed(FinishRow row)=>row.Best is >0 && double.IsFinite(row.Best.Value);

    internal PressStory[] Stories {get;private set;}=Array.Empty<PressStory>();
    internal void Attach(PressStory[] stories)
    {
        Stories=stories;
        if(stories.Length>0 && stories[0].Kind<RaceAngle.Finish)Angle=stories[0].Kind;
    }
    // The story of the headline, then two more at most. A colonist's milestones take these places first.
    internal IEnumerable<PressStory> StoryNotes()
    {
        var lead=Stories.FirstOrDefault(s=>s.Kind==Angle);
        var others=Stories.Where(s=>s!=lead).OrderBy(s=>s.Kind<RaceAngle.Win).Take(PressRules.MoreStories);
        return lead==null?others:others.Prepend(lead);
    }
    internal void Decide(TitleCall call)
    {
        Title=call;Angle=call.Left>0?RaceAngle.TitleEarly:RaceAngle.TitleFinal;
    }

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
                EarlierStarts=previous.Count(r=>r.Started);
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
            Home?.Rank is 2 or 3?RaceAngle.Home:RaceAngle.Win;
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
    // The deciding race, during the season as well. After the last round the table must have one winner.
    internal readonly PressRace Clinched;
    internal int Cushion=>Clinched?.Title.Lead??0;
    internal int Available=>Clinched?.Title.Available??0;
    readonly Dictionary<string,FrontPair> front=new(StringComparer.Ordinal);
    internal readonly Standing Home;
    internal readonly bool Retained;
    // The champion's career. Null without a ledger, or without a single champion.
    internal readonly SeasonFacts Facts;
    internal int TitleRun=>Facts?.Run??2;
    internal readonly int HomeRank;
    internal bool Duel=>Chart.Length>1;
    internal bool Joint=>Champions.Length>1;
    internal bool PerfectPodiums=>Closed && !Partial && Scheduled>=4 && Champions.Length==1 && Chart.Length==Scheduled &&
        Races.All(r=>r.Rows.Any(f=>f.CompetitorKey==Champions[0].Id && PressRace.Classified(f) && f.Rank<=3));
    internal bool Countback=>Closed && !Joint && Champions.Length==1 && Drivers.Length>=2 && Drivers[0].Points==Drivers[1].Points;
    internal bool LastRoundSwing=>Closed && !Partial && !Joint && Duel && Chart[^2].Leader<Chart[^2].Challenger && Chart[^1].Leader>Chart[^1].Challenger;

    // Every headline that fits a closed season with one champion. The first one is printed.
    internal IEnumerable<SeasonAngle> Angles()
    {
        if(!Closed || Champions.Length!=1)yield break;
        bool career=Facts?.Complete==true;
        int titles=Facts?.Titles.Length??0;
        if(career){
            if(Facts.Known && Facts.FirstYear==Year)yield return SeasonAngle.RookieCrown;
            if(Facts.Youngest!=null)yield return SeasonAngle.YoungestCrown;
            if(Facts.MostTitles!=null)yield return SeasonAngle.TitlesRecord;
            if(Facts.EraEnds)yield return SeasonAngle.EraEnds;
            if(Facts.ReignEnds)yield return SeasonAngle.ReignEnds;
            if(titles==0 && Facts.Seconds>=PressRules.SecondPlaces)yield return SeasonAngle.FirstAfterSeconds;
            if(titles>0 && Year-Facts.Titles[^1]>=PressRules.LongGap)yield return SeasonAngle.Regained;
            if(titles==0 && Facts.Known && Facts.Seasons>=PressRules.LateSeason)yield return SeasonAngle.LateFirst;
            if(Facts.SeasonWins==0)yield return SeasonAngle.ZeroWins;
        }
        if(Countback)yield return SeasonAngle.Countback;
        if(LastRoundSwing)yield return SeasonAngle.Finale;
        if(Retained)yield return SeasonAngle.Again;
        if(Duel && !Partial && !LastRoundSwing && Deficit>=PressRules.Comeback)yield return SeasonAngle.Return;
        if(career){
            yield return titles>0?SeasonAngle.Nth:Facts.Known?SeasonAngle.First:SeasonAngle.FirstOnRecord;
            yield break;
        }
        // Without a complete archive only this season is certain.
        if(Drivers.Length>1 && Drivers[0].Points-Drivers[1].Points<=PressRules.NarrowTitle)yield return SeasonAngle.By;
        if(PerfectPodiums)yield return SeasonAngle.Podiums;
        yield return SeasonAngle.Crown;
    }

    // The team of a driver's last start this season.
    internal FinishRow LastStart(string driver)=>Races.SelectMany(r=>r.Rows).LastOrDefault(r=>r.CompetitorKey==driver && r.Started);
    internal (Standing driver,int wins) MostWins {get;private set;}
    // Notes on the season besides the headline, in order. The page prints two.
    internal IEnumerable<SeasonExtra> Extras()
    {
        if(!Closed || Facts?.Complete!=true || Drivers.Length<2)yield break;
        if(Facts.EraNote)yield return SeasonExtra.Era;
        if(MostWins.wins>Facts.SeasonWins)yield return SeasonExtra.MostWinsLost;
        string team=LastStart(Champions[0].Id)?.TeamId;
        if(team!=null && Constructors.Length==1 && Constructors[0].Id!=team)yield return SeasonExtra.SplitTitles;
        if(team!=null && LastStart(Drivers[1].Id)?.TeamId==team)yield return SeasonExtra.TeammatesOneTwo;
        if(Facts.Last!=null && LastStart(Facts.Last.Id)!=null && PlaceOf(Facts.Last.Id)>=PressRules.Slump)yield return SeasonExtra.ChampionSlump;
    }
    internal int PlaceOf(string driver)=>Drivers.FirstOrDefault(d=>d.Id==driver) is {} s?Place(Drivers,s):0;

    internal PressEdition(int year,ChampionshipSeason season,CalendarRound[] rounds,Func<string,FinishRow[]> read,
        string colony,AnnualResult previous=null,PressLedger ledger=null)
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
            if(race==null)continue;
            if(ledger!=null)race.Attach(ledger.Race(race.Id));
            results.Add(race);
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
        if(Champions.Length==1)Facts=ledger?.Season(year);
        if(Closed && Drivers.Length>0)
            MostWins=Drivers.Select(d=>(d,d.Places.FirstOrDefault())).OrderByDescending(d=>d.Item2).First();
        Retained=Facts!=null?Facts.Run>1:Champions.Length==1 && previous?.Drivers!=null && AnnualResult.Champions(previous.Drivers).Any(s=>s.Id==Champions[0].Id);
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
        }
        foreach(var race in Races){
            int left=Scheduled-race.Number;
            if(left==0){
                var table=AnnualResult.Champions(Drivers).ToArray();
                if(table.Length==1 && table[0]==Drivers[0] && names.ContainsKey(Drivers[1].Id))
                    race.Decide(new(names[Drivers[0].Id],names[Drivers[1].Id],Drivers[0].Points,Drivers[1].Points,0));
            }else if(front.TryGetValue(race.Id,out var pair) && pair.Gap>left*PressRules.WinPoints)
                race.Decide(new(pair.Leader,pair.Other,pair.Points,pair.Points-pair.Gap,left));
            if(race.Title==null)continue;
            Clinched=race;break;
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

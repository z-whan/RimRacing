using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimRacing.Integration;

namespace RimRacing.Presentation;

// Somebody who held a record before the race or season that is being reported.
internal sealed record PressPerson(string Id,string Name);

// One career fact about one race. Only earlier results were known when it was written.
internal sealed record PressStory(RaceAngle Kind,FinishRow Subject)
{
    internal int Count {get;init;}          // starts, wins, titles or races without a win
    internal int Rank {get;init;}           // last year's place of the new team
    internal int Since {get;init;}          // first season, first year on file or year of the last win
    internal int Age {get;init;}
    internal PressPerson Holder {get;init;}
    internal int Previous {get;init;}
    internal CalendarRound Last {get;init;}
    internal int LocalStarts {get;init;}
    internal int LocalWins {get;init;}
    internal bool OnFile {get;init;}        // raced in the first year on file, so earlier results may be missing
}

// Titles shared by the same two drivers over consecutive seasons, the later champion first.
internal sealed record PressEra(int From,int To,PressPerson First,int FirstTitles,PressPerson Second,int SecondTitles,int Races,int OtherWins)
{
    internal int Seasons=>To-From+1;
    internal bool Has(string id)=>First.Id==id || Second.Id==id;
}

// The champion's career at the end of a season, and the records as they stood before it.
internal sealed record SeasonFacts(string Champion,string Name)
{
    internal bool Complete {get;init;}
    internal bool Colonist {get;init;}
    internal int FileYear {get;init;}
    internal int FirstYear {get;init;}
    internal int[] Titles {get;init;}       // earlier years
    internal int Run {get;init;}            // titles in a row, this one included
    internal int Seasons {get;init;}
    internal int Wins {get;init;}
    internal int Podiums {get;init;}
    internal int SeasonWins {get;init;}
    internal int? Age {get;init;}
    internal PressPerson Youngest {get;init;}   // only when the age record falls
    internal int YoungestAge {get;init;}
    internal PressPerson MostTitles {get;init;} // only when the title record passes to somebody else
    internal int MostCount {get;init;}
    internal int LocalStarts {get;init;}
    internal int LocalWins {get;init;}
    internal int Seconds {get;init;}            // earlier seasons as runner-up
    internal PressPerson Last {get;init;}       // single champion of the year before
    internal int LastRun {get;init;}            // titles in a row up to then
    internal PressEra Before {get;init;}        // era that stood until last year
    internal PressEra Era {get;init;}           // era that stands with this title
    internal bool EraEnds=>Before?.Has(Champion)==false;
    internal bool ReignEnds=>Last!=null && Last.Id!=Champion && LastRun>=PressRules.Reign;
    // A new pair, a different pair, or every fifth season.
    internal bool EraNote=>Era!=null && (Before?.Has(Champion)!=true || Era.Seasons%PressRules.EraAnniversary==0);
    internal bool Known=>Colonist || FirstYear>FileYear;
}

// Walks the archive once, in the order in which results were stored, and leaves immutable facts for each
// race and each sealed season. Nothing is saved. The rules match reference/press_rules.py, see docs/PRESS_STORIES.md.
internal sealed partial class PressLedger
{
    sealed class Career
    {
        internal int First,Starts,Contests,Wins,  // contests: starts in races with a winner
            LastWin,LastWinYear,Seasons,LastSeason,Podiums,Seconds,LocalStarts,LocalWins,AgeYear;
        internal string Name;
        internal int Best;                  // best place in a final table
        internal int? Age;                  // as written in the latest classification
        internal int FirstWinYear;
        internal CalendarRound FirstWinRound,LastWinRound;
        internal string Seat,Before;        // team of the current and of the previous season
        internal readonly List<int> Titles=new();
    }
    sealed class Marque
    {
        internal int Races,LastWin,LastWinYear;
        internal CalendarRound LastWinRound;
    }

    readonly IReadOnlyDictionary<int,ChampionshipSeason> seasons;
    readonly Func<int,CalendarRound[]> calendar;
    readonly Func<string,int?> born;
    readonly Func<string,bool> namedFaction;
    readonly Func<IReadOnlyDictionary<int,Professional>> people;
    readonly Func<int,int> yearOf;      // season of a game day, for local events
    readonly List<(int? year,FinishRow[] rows)> locals=new();
    readonly Dictionary<string,PressStory[]> races=new(StringComparer.Ordinal);
    readonly Dictionary<int,SeasonFacts> annuals=new();
    readonly Dictionary<string,Career> careers=new(StringComparer.Ordinal);
    readonly Dictionary<string,Marque> marques=new(StringComparer.Ordinal);
    readonly Dictionary<string,(int year,CalendarRound round)> rounds=new(StringComparer.Ordinal);
    readonly HashSet<string> read=new(StringComparer.Ordinal),clans=new(StringComparer.Ordinal),mapped=new(StringComparer.Ordinal);
    readonly Dictionary<string,int> seasonWins=new(StringComparer.Ordinal);
    readonly Dictionary<string,int> places=new(StringComparer.Ordinal);
    int fileYear,open,settled,mappedYears;
    bool complete=true,agesKnown=true,crownAgesKnown=true,originsKnown=true;
    PressPerson youngest,youngestCrown,mostWins,mostTitles;
    int youngestAge,youngestCrownAge,winRecord,titleRecord;
    int run;
    // Single champions of consecutive seasons. A shared title or a missing season starts the list again.
    readonly List<(int year,PressPerson who)> line=new();
    readonly Dictionary<int,List<string>> winners=new();

    internal PressLedger(IReadOnlyDictionary<int,ChampionshipSeason> seasons,Func<int,CalendarRound[]> calendar,
        Func<string,int?> born,Func<string,bool> namedFaction=null,Func<IReadOnlyDictionary<int,Professional>> people=null,Func<int,int> yearOf=null)
    {
        this.seasons=seasons;this.calendar=calendar;this.born=born;this.namedFaction=namedFaction??(_=>true);this.people=people;this.yearOf=yearOf;
    }

    internal PressStory[] Race(string id)=>races.GetValueOrDefault(id)??Array.Empty<PressStory>();
    internal SeasonFacts Season(int year)=>annuals.GetValueOrDefault(year);

    internal static bool Professional(string key)=>key?.StartsWith("rr-driver-",StringComparison.Ordinal)==true;
    static bool ColonyTeam(string team)=>team?.StartsWith("colony",StringComparison.Ordinal)==true;
    static string Brand(FinishRow row)=>row.Origin?.Brand??(ColonyTeam(row.TeamId)?row.TeamId:null);
    static bool Won(FinishRow row)=>row is {Rank:1,Status:EntryStatus.Finished};
    static PressPerson Person(FinishRow row)=>new(row.CompetitorKey,row.DriverName);
    int? Age(string key,int year,FinishRow row)=>born(key) is int b?year-b:row?.Age;

    Career Of(string key)
    {
        if(!careers.TryGetValue(key,out var c))careers[key]=c=new();
        return c;
    }

    // Rounds only ever gain years. Look a missing event up once more before giving up on it.
    bool Find(string id,out (int year,CalendarRound round) at)
    {
        if(rounds.TryGetValue(id,out at))return true;
        if(mappedYears==seasons.Count && !mapped.Add(id))return false;
        mappedYears=seasons.Count;
        foreach(int year in seasons.Keys)
            foreach(var round in calendar(year)??Array.Empty<CalendarRound>())rounds[round.Id]=(year,round);
        return rounds.TryGetValue(id,out at);
    }

    // A completed round whose classification is not on file leaves every later career number in doubt.
    void Audit(int year,int beforeDay=int.MaxValue)
    {
        if(!complete || !seasons.TryGetValue(year,out var season) || season.Decisions==null)return;
        foreach(var (id,state) in season.Decisions)
            if(state=="Complete" && !read.Contains(id) && (!Find(id,out var at) || at.round.Day<beforeDay)){complete=false;return;}
    }

    internal void Add(string id,FinishRow[] rows)
    {
        var first=rows?.FirstOrDefault(r=>r!=null);
        if(first==null || races.ContainsKey(id))return;
        if(first.Meeting is MeetingType.Club or MeetingType.Open){
            // A local event after the turn of the year must not enter the season that is about to be sealed,
            // whether the archive is read as it grows or all at once after loading.
            locals.Add((first.Day is int day && yearOf!=null?yearOf(day):null,rows));
            if(open>0)CountLocals(open);
            return;
        }
        if(first.Meeting!=MeetingType.FraGrandPrix)return;
        if(!Find(id,out var at)){complete=false;return;}
        if(at.year<open)return; // a closed year cannot gain a race
        if(at.year!=open)Open(at.year);
        Audit(at.year,at.round.Day);
        read.Add(id);
        var race=PressRace.Read(rows,null,at.round);
        races[id]=race!=null && complete?Stories(race,at.year).ToArray():Array.Empty<PressStory>();
        Count(race,rows,at.year,at.round);
        foreach(var r in rows)
            if(r.Started && r.CompetitorKey!=null && !ColonyTeam(r.TeamId))lastStarts[r.CompetitorKey]=(r,Of(r.CompetitorKey).Wins);
    }

    void CountLocals(int year)
    {
        foreach(var (_,rows) in locals.Where(l=>!(l.year>year)))
            foreach(var row in rows.Where(r=>r.CompetitorKey!=null && r.Started)){
                var c=Of(row.CompetitorKey);c.LocalStarts++;if(Won(row))c.LocalWins++;
            }
        locals.RemoveAll(l=>!(l.year>year));
    }

    void Open(int year)
    {
        if(open>0){
            Settle(open);
            for(int gap=open+1;gap<year;gap++)Settle(gap);
        }else{
            fileYear=year;
            foreach(int earlier in seasons.Keys.Where(y=>y<year).OrderBy(y=>y))Settle(earlier);
        }
        CountLocals(year);
        open=year;seasonWins.Clear();places.Clear();lastStarts.Clear();
        points.Clear();beforeLast.Clear();lastRound=null;
        foreach(var c in careers.Values){c.Before=c.LastSeason==year-1?c.Seat:null;c.Seat=null;}
        if(seasons.GetValueOrDefault(year-1)?.Final?.Teams is {} table)
            foreach(var team in table)places[team.Id]=PressEdition.Place(table,team);
    }

    IEnumerable<PressStory> Stories(PressRace race,int year)
    {
        var row=race.Winner;
        foreach(var story in Winner(row,year,year-fileYear))yield return story;
        // A colonist's first Grand Prix podium and first win, with the way there.
        var colony=race.Rows.Where(r=>r.Rank<=3 && PressRace.Classified(r) && r.CompetitorKey!=null && !Professional(r.CompetitorKey))
            .Select(r=>(row:r,career:careers.GetValueOrDefault(r.CompetitorKey)??new Career())).ToArray();
        foreach(var (r,c) in colony)
            if(c.Podiums==0 && r.Rank>1)yield return new(RaceAngle.ColonyPodium,r);
        foreach(var (r,c) in colony)
            if((c.Podiums==0 || c.Wins==0 && Won(r)) && c.LocalStarts>0)
                yield return new(RaceAngle.ColonyPath,r){Since=c.Starts==0?year:c.First,LocalStarts=c.LocalStarts,LocalWins=c.LocalWins};
    }

    IEnumerable<PressStory> Winner(FinishRow row,int year,int age)
    {
        string key=row.CompetitorKey;
        if(string.IsNullOrEmpty(key))yield break;
        var c=careers.GetValueOrDefault(key)??new Career{First=year};
        if(c.Starts==0)c.First=year;
        bool known=!Professional(key) || c.First>fileYear,records=age>=PressRules.RecordSeasons;
        int titles=c.Titles.Count,place=places.GetValueOrDefault(row.TeamId??"");
        int? years=Age(key,year,row);
        if(known && c.Starts==0)yield return new(RaceAngle.DebutWin,row);
        if(records && agesKnown && youngest!=null && years<youngestAge)
            yield return new(RaceAngle.YoungestWin,row){Age=years.Value,Holder=youngest,Previous=youngestAge};
        if(known && c.Wins==0 && c.Starts>0)
            yield return new(c.First==year?RaceAngle.RookieWin:RaceAngle.FirstWin,row){Count=c.Starts+1,Since=c.First};
        if(records && c.Wins+1>winRecord && mostWins!=null && mostWins.Id!=key)
            yield return new(RaceAngle.WinsRecord,row){Count=c.Wins+1,Holder=mostWins,Previous=winRecord,Since=fileYear,
                OnFile=Professional(key) && c.First==fileYear};
        string clan=Clan(row);
        if(clan!=null && originsKnown && age>0 && !clans.Contains(clan) && namedFaction(clan))
            yield return new(RaceAngle.FactionFirstWin,row){Since=fileYear};
        if(titles>0 && c.Before!=row.TeamId && place>=PressRules.LowerTeam && !seasonWins.ContainsKey(key))
            yield return new(RaceAngle.ChampionLowerTeamWin,row){Count=titles,Rank=place};
        string brand=Brand(row);
        var marque=brand==null || !originsKnown?null:marques.GetValueOrDefault(brand)??new Marque();
        if(marque is {LastWin:0} && age>0)
            yield return new(RaceAngle.TeamFirstWin,row){Count=marque.Races+1,Since=fileYear};
        if(c.Wins>0 && c.Contests-c.LastWin>=PressRules.Drought)
            yield return new(RaceAngle.DriverDrought,row){Count=c.Contests-c.LastWin,Since=c.LastWinYear,Last=c.LastWinRound};
        if(marque is {LastWin:>0} && marque.Races-marque.LastWin>=PressRules.Drought)
            yield return new(RaceAngle.TeamDrought,row){Count=marque.Races-marque.LastWin,Since=marque.LastWinYear,Last=marque.LastWinRound};
    }
    static string Clan(FinishRow row)=>row.Origin?.Owner is string owner && owner!=FactionTeams.Fra?row.Origin.OwnerDef:null;

    void Count(PressRace race,FinishRow[] rows,int year,CalendarRound round)
    {
        foreach(var r in rows.Where(r=>r.Started && r.CompetitorKey!=null)){
            var c=Of(r.CompetitorKey);
            if(c.Starts++==0)c.First=year;
            if(race!=null)c.Contests++;
            if(c.LastSeason!=year){c.LastSeason=year;c.Seasons++;}
            c.Seat=r.TeamId;c.Age=r.Age;c.AgeYear=year;c.Name=r.DriverName;
            if(PressRace.Classified(r) && r.Rank<=3)c.Podiums++;
        }
        foreach(string brand in rows.Where(r=>r.Started).Select(Brand).Where(b=>b!=null).Distinct()){
            if(!marques.TryGetValue(brand,out var m))marques[brand]=m=new();
            if(race!=null)m.Races++;
        }
        Tally(race,rows,year,round);
        // Rosters older than the ownership records cannot prove a first win for a team or a faction.
        if(rows.Any(r=>r.Started && Brand(r)==null))originsKnown=false;
        if(race==null)return; // stopped without a classification
        if(!winners.TryGetValue(year,out var log))winners[year]=log=new();
        log.Add(race.Winner.CompetitorKey);
        Share(race);
        var row=race.Winner;
        if(Clan(row) is string clan)clans.Add(clan);
        if(Brand(row) is string badge && marques.TryGetValue(badge,out var team)){
            team.LastWin=team.Races;team.LastWinYear=year;team.LastWinRound=round;
        }
        if(string.IsNullOrEmpty(row.CompetitorKey))return;
        if(Age(row.CompetitorKey,year,row) is not int age)agesKnown=false;
        else if(youngest==null || age<youngestAge){
            youngest=Person(row);youngestAge=age;
        }
        if(Age(row.CompetitorKey,year,row) is int young)
            Keep(new(RecordKind.YoungWin,Person(row),young){From=year,Last=round,Row=row,Starts=Of(row.CompetitorKey).Starts});
        var winner=Of(row.CompetitorKey);
        if(winner.Wins==0){winner.FirstWinYear=year;winner.FirstWinRound=round;}
        winner.Wins++;winner.LastWin=winner.Contests;winner.LastWinYear=year;winner.LastWinRound=round;
        seasonWins[row.CompetitorKey]=seasonWins.GetValueOrDefault(row.CompetitorKey)+1;
        if(winner.Wins>winRecord){winRecord=winner.Wins;mostWins=Person(row);}
    }

    PressEra Era()
    {
        var pair=new List<PressPerson>();
        int n=0;
        for(;n<line.Count;n++){
            var who=line[line.Count-1-n].who;
            if(pair.Any(p=>p.Id==who.Id))continue;
            if(pair.Count==2)break;
            pair.Add(who);
        }
        if(pair.Count<2 || n<PressRules.EraSeasons)return null;
        var span=line.Skip(line.Count-n).ToArray();
        int Titles(PressPerson p)=>span.Count(s=>s.who.Id==p.Id);
        if(pair.Any(p=>Titles(p)<2))return null;
        var races=span.SelectMany(s=>winners.GetValueOrDefault(s.year)??new()).ToArray();
        return new(span[0].year,span[^1].year,pair[0],Titles(pair[0]),pair[1],Titles(pair[1]),races.Length,races.Count(w=>pair.All(p=>p.Id!=w)));
    }

    // Seals the open year as soon as its table is final. Later years are never needed.
    internal void Close()
    {
        if(open>0 && seasons.GetValueOrDefault(open)?.Final!=null)Settle(open);
    }

    void Settle(int year)
    {
        if(year<=settled)return;
        settled=year;Audit(year);CountLocals(year);
        if(people!=null)Lose(year);
        var table=seasons.GetValueOrDefault(year)?.Final?.Drivers;
        var champions=table is {Length:>0}?AnnualResult.Champions(table).Where(s=>!string.IsNullOrEmpty(s.Id)).ToArray():
            Array.Empty<ChampionshipSeason.Standing>();
        var only=champions.Length==1?champions[0]:null;
        if(only==null || line.Count>0 && line[^1].year!=year-1)line.Clear();
        var last=line.Count>0?line[^1].who:null;
        int lastRun=last==null?0:run;
        var before=Era();
        if(only!=null)line.Add((year,new(only.Id,only.Name)));
        var era=Era();
        run=only!=null && only.Id==last?.Id?run+1:1;
        Record(year,table,line.Count>0 && only!=null?line[^1].who:null,last);
        bool records=fileYear>0 && year-fileYear>=PressRules.RecordSeasons;
        foreach(var s in champions){
            var c=Of(s.Id);
            int? age=born(s.Id) is int b?year-b:c.AgeYear==year?c.Age:null;
            int total=c.Titles.Count+1;
            if(only!=null)annuals[year]=new(s.Id,s.Name){
                Complete=complete && open==year,Colonist=!Professional(s.Id),FileYear=fileYear,FirstYear=c.First,Titles=c.Titles.ToArray(),Run=run,
                Seasons=c.Seasons,Wins=c.Wins,Podiums=c.Podiums,SeasonWins=open==year?seasonWins.GetValueOrDefault(s.Id):0,Age=age,
                Youngest=records && crownAgesKnown && youngestCrown!=null && age<youngestCrownAge?youngestCrown:null,YoungestAge=youngestCrownAge,
                MostTitles=records && total>titleRecord && mostTitles!=null && mostTitles.Id!=s.Id?mostTitles:null,MostCount=titleRecord,
                LocalStarts=c.LocalStarts,LocalWins=c.LocalWins,Seconds=c.Seconds,Last=last,LastRun=lastRun,Before=before,Era=era
            };
            if(age is not int years)crownAgesKnown=false;
            else{
                Keep(new(RecordKind.YoungCrown,new(s.Id,s.Name),years){From=year,Seasons=c.Seasons,Wins=open==year?seasonWins.GetValueOrDefault(s.Id):0});
                if(youngestCrown==null || years<youngestCrownAge){youngestCrown=new(s.Id,s.Name);youngestCrownAge=years;}
            }
            if(total>titleRecord){titleRecord=total;mostTitles=new(s.Id,s.Name);}
            c.Titles.Add(year);
        }
        // A tie for second place has no single runner-up.
        if(only!=null && table.Length>1 && table[1].Places.Any(p=>p>0) && !string.IsNullOrEmpty(table[1].Id) &&
            (table.Length==2 || table[1].Points!=table[2].Points || !table[1].Places.SequenceEqual(table[2].Places))){
            Of(table[1].Id).Seconds++;
            var pair=Pair(only.Id,table[1].Id);pairings[pair]=pairings.GetValueOrDefault(pair)+1;
        }
        foreach(var s in table??Array.Empty<ChampionshipSeason.Standing>())
            if(!string.IsNullOrEmpty(s.Id) && s.Places.Any(p=>p>0)){
                var c=Of(s.Id);int place=PressEdition.Place(table,s);
                c.Name??=s.Name;if(c.Best==0 || place<c.Best)c.Best=place;
            }
        if(people!=null)File(year);
    }
}

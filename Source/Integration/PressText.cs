using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimRacing.Core;
using RimRacing.Presentation;
using Verse;
using Standing=RimRacing.Core.ChampionshipSeason.Standing;

namespace RimRacing.Integration;

// Assemble localized text when a page changes, not once per GUI event.
internal static class PressText
{
    internal static string L(string key,params NamedArgument[] args)=>("RR_Press"+key).Translate(args);
    internal static string Driver(FinishRow r)=>DriverText.Show(r)??L("Unknown");
    internal static string Driver(Standing s)=>DriverText.Show(s.Id,s.Name)??L("Unknown");
    internal static string Driver(PressPerson p)=>DriverText.Show(p.Id,p.Name)??L("Unknown");
    static string Clan(FinishRow r)=>DefDatabase<RimWorld.FactionDef>.GetNamedSilentFail(r.Origin?.OwnerDef??"")?.label??Team(r);
    internal static string Team(FinishRow r)=>r.TeamName??r.TeamCode??L("Privateer");
    internal static string Venue(PressRace race)=>race.Local?HistoryWindow.TypeName(race.Winner.Meeting):FraWindow.RoundName(race.Round);
    internal static string Gap(double value)=>value<.0005?"＜0.001":value.ToString("F3",CultureInfo.InvariantCulture);
    internal static string Names(Standing[] table,bool team=false)=>string.Join(" / ",table.Select(t=>team?t.Name:Driver(t)));

    internal static string RaceTitle(PressRace race)
    {
        var w=race.Winner;string name=Driver(w);
        return race.Angle switch{
            RaceAngle.TitleEarly=>L("HeadTitleEarly",Driver(race.Title.Champion),race.Title.Left),
            RaceAngle.TitleFinal=>L("HeadTitleFinal",Driver(race.Title.Champion)),
            RaceAngle.WinsRecord=>L("HeadWinsRecord",name,race.Stories[0].Count),
            RaceAngle.FactionFirstWin=>L("HeadFactionFirstWin",Team(w),Clan(w)),
            RaceAngle.ChampionLowerTeamWin=>L("HeadChampionLowerTeamWin",name,Team(w)),
            RaceAngle.TeamFirstWin=>L("HeadTeamFirstWin",Team(w)),
            RaceAngle.DriverDrought=>L("HeadDriverDrought",name,race.Stories[0].Count),
            RaceAngle.TeamDrought=>L("HeadTeamDrought",Team(w),race.Stories[0].Count),
            <RaceAngle.Finish=>L("Head"+race.Angle,name),
            RaceAngle.Finish when race.Margin<=.10=>L("Photo",Gap(race.Margin.Value),name),
            RaceAngle.Finish when w.Grid is >=4 and <=20=>L("CloseRecovery",w.Grid,name,Gap(race.Margin.Value)),
            RaceAngle.Finish=>L("Close",name,Driver(race.Second),Gap(race.Margin.Value)),
            RaceAngle.FirstPodiumWin=>L("Upset",name,race.PreviousBest),
            RaceAngle.Recovery=>L("Recovery",w.Grid,name),
            RaceAngle.OneTwo=>L("Double",Team(w)),
            RaceAngle.Streak=>L("Streak",name,race.Streak),
            RaceAngle.Home=>L("HeadColonyPodium",name,Driver(race.Home),race.Home.Rank.Value),
            _ when w.Grid==1 && w.QualifyingBest>0=>L("Pole",name),
            _ when race.FirstSeasonWin=>L("First",name),
            _ when w.Grid is >1 and <=20=>L("StartWin",name,w.Grid),
            _=>L("Win",name)
        };
    }

    internal static string SeasonTitle(PressEdition book)
    {
        if(book.Drivers.Length==0)return L(book.Closed?"Vacant":"EmptyTitle");
        if(!book.Closed)return book.Drivers[0].Points==0?L("Open"):
            book.Drivers.Length>1 && book.Drivers[0].Points==book.Drivers[1].Points?L("Even",book.Drivers[0].Points):
            L("Leading",Driver(book.Drivers[0]),book.Drivers[0].Points);
        if(book.Champions.Length==0)return L("Vacant");
        string name=Names(book.Champions);
        if(book.Joint)return L("Joint",name);
        return book.Angles().First() switch{
            SeasonAngle.Countback=>L("Tiebreak",name),
            SeasonAngle.Finale=>L("Finale",name),
            SeasonAngle.Again=>L("YearAgain",name,book.TitleRun),
            SeasonAngle.RookieCrown=>L("YearRookie",name),
            SeasonAngle.YoungestCrown=>L("YearYoungest",name),
            SeasonAngle.TitlesRecord=>L("YearTitlesRecord",name,book.Facts.Titles.Length+1),
            SeasonAngle.EraEnds=>L("YearEraEnds",name,Driver(book.Facts.Before.First),Driver(book.Facts.Before.Second),book.Facts.Before.Seasons),
            SeasonAngle.ReignEnds=>L("YearReignEnds",name,Driver(book.Facts.Last),book.Facts.LastRun),
            SeasonAngle.FirstAfterSeconds=>L("YearFirstAfterSeconds",name,book.Facts.Seconds),
            SeasonAngle.Regained=>L("YearRegained",name,book.Year-book.Facts.Titles[^1]),
            SeasonAngle.LateFirst=>L("YearLateFirst",name,book.Facts.Seasons),
            SeasonAngle.ZeroWins=>L("YearZeroWins",name),
            SeasonAngle.First=>L("YearFirst",name),
            SeasonAngle.FirstOnRecord=>L("YearFirstOnRecord",name),
            SeasonAngle.Nth=>L("YearNth",name,book.Facts.Titles.Length+1),
            SeasonAngle.Return=>L("Return",name,book.Deficit),
            SeasonAngle.By=>L("By",name,book.Drivers[0].Points-book.Drivers[1].Points),
            SeasonAngle.Podiums=>L("Podiums",book.Scheduled,name),
            _=>L("Crown",name,book.Drivers[0].Points)
        };
    }

    internal static string Ownership(OwnershipChange sale){
        string before=sale.Before.Name,after=sale.After.Name;
        string investor=sale.After.Origin?.Investor;
        string line=sale.Reason switch {
            OwnershipReason.Custody=>L("Custody",before,after),
            OwnershipReason.Management=>L("Management",before,after),
            OwnershipReason.Revival=>L("Revival",before,after),
            OwnershipReason.Investment=>L("Investment",after,sale.Capital),
            _ when before==after=>L("KeptBadge",investor??L("Unknown"),before),
            _=>L("Buyout",before,after)
        };
        return sale.Capital>0 && sale.Reason!=OwnershipReason.Investment?line+" "+L("Capital",sale.Capital):line;
    }

    static PressLedger Careers=>Verse.Current.Game.GetComponent<RaceArchive>().Careers();
    internal static string Story(PaddockHistory.Fact fact){
        if(fact.Change!=null)return Ownership(fact.Change);
        if(fact.Engineer!=null)return L("EngineerMove",DriverText.Engineer(fact.Engineer),fact.From,fact.Team);
        if(fact.Exit is {} exit)return Exit(fact,exit);
        if(fact.Move is {} move){
            var name=DriverText.Show("rr-driver-"+move.Driver,fact.Name);
            if(fact.ChampionYear>0)name=L("TitleHolder",fact.ChampionYear,name);
            return move.Kind switch {
                MoveKind.Retired=>L("Retired",name),
                MoveKind.Debut=>L("Signed",fact.Team,name),
                MoveKind.FreeSigning=>L("FreeSigning",fact.Team,name),
                MoveKind.Return=>L("Rejoined",name,fact.Team),
                _ when move.Compensation>0=>L("PaidMove",name,fact.From,fact.Team,move.Compensation),
                _=>L("Transfer",name,fact.From,fact.Team)
            };
        }
        return fact.Record=="Drought"?L("Drought",fact.Team,fact.Since):L(fact.Record,fact.Team,fact.Since,fact.Rank);
    }

    static string Exit(PaddockHistory.Fact fact,PressExit e){
        var who=e.Who;string name=DriverText.Show(who.Id,who.Name);
        string fee=e.Move?.Compensation>0?" "+L("MoveFee",e.Move.Compensation):"";
        return e.Kind switch{
            ExitKind.ChampionToLowerTeam=>L("MoveChampionLower",who.Titles,name,fact.From,e.FromRank,fact.Team,e.ToRank)+fee,
            ExitKind.ChampionMove=>L("MoveChampion",who.Titles,name,fact.From,fact.Team)+fee,
            ExitKind.ChampionOut=>L("MoveChampionOut",who.Titles,name,fact.From),
            ExitKind.ChampionRetired=>L(e.Move==null?"MoveChampionGone":"MoveChampionRetired",who.Titles,name,who.First,who.Starts,who.Wins,who.Podiums),
            ExitKind.Uncrowned=>L(e.Move==null?"MoveUncrownedGone":"MoveUncrowned",name,who.Starts,who.Wins,who.Best),
            _=>L("MoveRivalLeaves",name,DriverText.Show(e.Rival.Id,e.Rival.Name),e.Pairings,e.Shared,who.Titles,e.Rival.Titles)
        };
    }
    static string Loss(PressLoss l){
        string line=L("Mid"+l.Reason,DriverText.Show(l.Who.Id,l.Who.Name),Team(l.Last));
        if(!l.Counted || l.Wins+l.Titles==0)return line;
        return line+" "+(l.Wins==0?L("MidTitles",l.Titles):l.Titles==0?L("MidWins",l.Wins):L("MidRecord",l.Wins,l.Titles));
    }

    // The notice is a single line on the screen. The career summary is in the annual.
    static string FirstSentence(string text){
        int end=text.IndexOf('。');
        if(end<0 && (end=text.IndexOf(". ",StringComparison.Ordinal))<0)return text;
        return text.Substring(0,end+1);
    }

    // Record book: the name of the record, holder and number, and how it was set.
    internal static (string tag,string value,string body) Entry(PressRecord r){
        string name=Driver(r.Holder);
        string At(CalendarRound round)=>FraWindow.RoundName(round);
        string body=r.Kind switch{
            RecordKind.Titles=>L("RecordTitlesNote",string.Join(L("RecordAnd"),r.Years),r.Seasons,r.Wins,r.Podiums),
            RecordKind.Reign=>r.Other==null?L("RecordReignNote",r.From,r.To):L("RecordReignEnded",r.From,r.To,Driver(r.Other),r.To+1),
            RecordKind.Wins=>L("RecordWinsNote",r.Starts,r.From,At(r.First),r.To,At(r.Last)),
            RecordKind.Uncrowned=>L("RecordUncrownedNote",r.Starts,r.Podiums)+(r.Best>0?" "+L("RecordBest",r.Best):""),
            RecordKind.Comeback=>L("RecordComebackNote",r.From,At(r.Last),Driver(r.Other))+" "+(r.Lead>0?L("RecordComebackWon",name,r.Lead):L("RecordComebackTied",name)),
            RecordKind.LowGrid=>(r.Margin is double gap && r.Other!=null?L("RecordGridWon",r.From,At(r.Last),Team(r.Row),Gap(gap),Driver(r.Other)):
                L("RecordGridNote",r.From,At(r.Last),Team(r.Row))),
            RecordKind.YoungCrown=>L("RecordYoungCrownNote",r.From,r.Seasons,r.Wins),
            _=>L("RecordYoungWinNote",r.From,At(r.Last),Team(r.Row),r.Starts)
        };
        string Names(PressPerson[] all){
            string few=string.Join(L("RecordAnd"),all.Take(3).Select(Driver));
            return all.Length>3?L("RecordMore",few,all.Length):few;
        }
        if(r.Level.Length>0)body+=" "+L("RecordLevel",Names(r.Level));
        else if(r.Next.Length>0)body+=" "+L("RecordNext",L("Record"+r.Kind+"Value",Names(r.Next),r.NextValue));
        return (L("Record"+r.Kind),L("Record"+r.Kind+"Value",name,r.Value),body);
    }

    internal static string AnnualNotice(PressEdition book)=>AnnualNotice(book,out _);
    // Keep the full item for the FR hub. The native notification is a single line
    // starting to the right of the resource list, even when the UI is scaled up.
    internal static string AnnualNotice(PressEdition book,out string banner){
        var report=L("Issued",book.Year,SeasonTitle(book));
        var item=PaddockHistory.Stories(book.Year+1,FraOffice.Current.Championships,true,Careers).FirstOrDefault();
        string opening=item==null?"":"  "+L("Opening",book.Year+1,item.Exit==null?Story(item):FirstSentence(Story(item)));
        string full=report+opening;
        float width=Math.Max(120,UI.screenWidth-180);
        var font=Text.Font;
        try{
            Text.Font=GameFont.Small;
            banner=full;
            if(Text.CalcSize(full).x>width){
                string brief=L("Brief",book.Year,Names(book.Champions));
                banner=Text.CalcSize(brief+opening).x<=width?brief+opening:report.Truncate(width);
            }
        }finally{Text.Font=font;}
        return full;
    }

    internal static List<(string tag,string body)> SeasonNotes(PressEdition book)
    {
        var result=new List<(string,string)>();
        void Add(string tag,string text)=>result.Add((L(tag),text));
        if(book.Partial)Add("Archive",L("Partial",book.Races.Length,book.Scheduled));
        var facts=PaddockHistory.Stories(book.Year,FraOffice.Current.Championships,careers:Careers);
        void Paddock(){
            foreach(var fact in facts)Add("Desk"+fact.Topic,Story(fact));
            if(book.Closed)foreach(var loss in Careers?.Losses(book.Year)??[])Add("TagMidseason",Loss(loss));
        }
        if(book.Drivers.Length==0){Paddock();return result;}
        var first=book.Drivers[0];var next=book.Drivers.ElementAtOrDefault(1);
        if(book.Closed && book.Champions.Length>0){
            if(book.Joint)Add("Title",L("Shared",first.Points));
            else if(next!=null){
                var line=L("Duel",Driver(first),first.Places.FirstOrDefault(),first.Points,Driver(next),next.Points);
                if(book.Countback)line+=" "+L("Counts");
                if(book.LastRoundSwing)line+=" "+L("Swing",Venue(book.Chart[^1].Race),book.Chart[^2].Challenger-book.Chart[^2].Leader,first.Points-next.Points);
                else if(book.Turn!=null)line+=" "+L("Change",book.Changes,Venue(book.Turn));
                Add("Title",line);
            }
            result.AddRange(Career(book));
            var extras=book.Extras().Take(PressRules.MoreStories).ToArray();
            result.AddRange(Titles(book));
            result.AddRange(extras.Select(e=>Extra(book,e)));
            // The note on the two drivers' era already tells the story of the same pair.
            bool told=extras.Contains(SeasonExtra.Era) && next!=null && book.Facts.Era.Has(first.Id) && book.Facts.Era.Has(next.Id);
            result.AddRange(Legacy(book,y=>FraOffice.Current.Championships.GetValueOrDefault(y)?.Final,!told));
            if(!book.Partial && book.Clinched is {Title.Left:>0} race)
                Add("Decided",L("Clinch",Venue(race),Driver(first),book.Cushion,book.Available));
            if(book.Constructors.Length>0){
                var team=book.Constructors[0];
                string text=book.Constructors.Length>1?L("TeamsShare",Names(book.Constructors,true),team.Points):
                    L("TeamTitle",team.Name,team.Points,team.Places.FirstOrDefault());
                if(book.Teams.Length>1 && book.Constructors.Length==1)
                    text+=" "+L("Runner",book.Teams[1].Name,book.Teams[1].Points);
                Add("Teams",text);
            }
        }else if(!book.Closed && next!=null && first.Points>0){
            Add("Table",L("InPlay",Driver(first),first.Points,Driver(next),next.Points,book.Races.Length));
        }
        Paddock();
        if(book.Duel && book.HeadWins+book.HeadLosses>=2)
            Add("DuelTag",L("Versus",Driver(first),Driver(next),book.HeadWins+book.HeadLosses,book.HeadWins,book.HeadLosses));
        if(book.FrontRow is {} grid)
            Add("GridStory",L("Front",Driver(grid.Driver),grid.Starts,grid.Wins));
        if(book.Closest is {} brief)
            Add("Wire",L("Tight",Venue(brief),Driver(brief.Winner),Driver(brief.Second),Gap(brief.Margin.Value)));
        if(book.Breakthrough is {} move)
            Add("Riser",L("Rise",Driver(move.Driver),move.From,move.To));
        if(book.Home is {} home)
            Add("Colony",L("OurTeam",home.Name,home.Points,book.HomeRank));
        return result;
    }

    static IEnumerable<(string tag,string body)> Career(PressEdition book)
    {
        if(book.Facts is not {Complete:true} f)yield break;
        string name=Driver(book.Champions[0]);
        string subject=f.Age is int age?L("NoteChampionAge",name,age):name;
        string line=L("NoteChampionCareer",subject,f.Seasons,f.Wins,f.Podiums,f.Titles.Length+1);
        if(!f.Known)line+=" "+L("NoteOnRecord",f.FileYear);
        yield return (L("TagCareer"),line);
        if(f.Youngest is {} young)yield return (L("TagRecord"),L("NoteYoungestCrown",Driver(young),f.YoungestAge));
        if(f.MostTitles is {} most)yield return (L("TagRecord"),L("NoteTitlesRecord",Driver(most),f.MostCount));
        if(f.Colonist && f.Titles.Length==0 && f.LocalStarts>0)
            yield return (L("TagCareer"),L("NoteColonyPath",name,f.LocalStarts,f.LocalWins,f.FirstYear));
    }

    static string Era(PressEra e)=>L("NoteEra",e.From,e.To,e.Seasons,Driver(e.First),e.FirstTitles,Driver(e.Second),e.SecondTitles,e.Races,e.OtherWins);
    // What ended with this title. Printed with its headline only.
    static IEnumerable<(string tag,string body)> Titles(PressEdition book)
    {
        var f=book.Facts;var angle=book.Angles().First();
        if(angle==SeasonAngle.EraEnds)yield return (L("TagEra"),Era(f.Before));
        if(angle!=SeasonAngle.ReignEnds)yield break;
        int from=book.Year-f.LastRun;
        yield return (L("TagEra"),book.LastStart(f.Last.Id)==null?L("NoteReignLeft",Driver(f.Last),from,book.Year-1,f.LastRun):
            L("NoteReignEnds",Driver(f.Last),from,book.Year-1,f.LastRun,book.PlaceOf(f.Last.Id)));
    }
    static (string tag,string body) Extra(PressEdition book,SeasonExtra kind)
    {
        var champion=book.Champions[0];string name=Driver(champion);
        string TeamName()=>Team(book.LastStart(champion.Id));
        return kind switch{
            SeasonExtra.Era=>(L("TagEra"),Era(book.Facts.Era)),
            SeasonExtra.MostWinsLost=>(L("TagSeason"),L("NoteMostWinsLost",Driver(book.MostWins.driver),book.MostWins.wins,
                book.PlaceOf(book.MostWins.driver.Id),name,book.Facts.SeasonWins)),
            SeasonExtra.SplitTitles=>(L("TagSeason"),L("NoteSplitTitles",name,TeamName(),book.Constructors[0].Name)),
            SeasonExtra.TeammatesOneTwo=>(L("TagSeason"),L("NoteTeammatesOneTwo",name,Driver(book.Drivers[1]),TeamName())),
            _=>(L("TagSeason"),L("NoteChampionSlump",Driver(book.Facts.Last),book.PlaceOf(book.Facts.Last.Id)))
        };
    }

    static (string tag,string body) Story(PressStory s)
    {
        var r=s.Subject;string name=Driver(r);
        return s.Kind switch{
            RaceAngle.DebutWin=>(L("TagCareer"),L("NoteDebutWin",name)),
            RaceAngle.RookieWin or RaceAngle.FirstWin=>(L("TagCareer"),L("NoteFirstWin",name,s.Count,s.Since)),
            RaceAngle.YoungestWin=>(L("TagRecord"),L("NoteYoungestWin",name,s.Age,Driver(s.Holder),s.Previous)),
            RaceAngle.WinsRecord=>(L("TagRecord"),L("NoteWinsRecord",name,s.Count,Driver(s.Holder),s.Previous)+
                (s.OnFile?" "+L("NoteOnRecord",s.Since):"")),
            RaceAngle.FactionFirstWin=>(L("TagTeam"),L("NoteFactionFirstWin",Clan(r),s.Since)),
            RaceAngle.ChampionLowerTeamWin=>(L("TagCareer"),L("NoteChampionLowerTeamWin",name,s.Count,Team(r),s.Rank)),
            RaceAngle.TeamFirstWin=>(L("TagTeam"),L("NoteTeamFirstWin",Team(r),s.Count,s.Since)),
            RaceAngle.DriverDrought=>(L("TagCareer"),L("NoteDrought",name,s.Since,FraWindow.RoundName(s.Last),s.Count)),
            RaceAngle.TeamDrought=>(L("TagTeam"),L("NoteDrought",Team(r),s.Since,FraWindow.RoundName(s.Last),s.Count)),
            RaceAngle.ColonyPodium=>(L("TagCareer"),L("NoteColonyPodium",name,r.Rank.Value)),
            _=>(L("TagCareer"),L("NoteColonyPath",name,s.LocalStarts,s.LocalWins,s.Since))
        };
    }

    // Only compare consecutive, settled tables. A tie for second is not a unique rivalry.
    internal static IEnumerable<(string tag,string body)> Legacy(PressEdition book,Func<int,AnnualResult> history,bool rivals=true)
    {
        if(!book.Closed)yield break;
        static bool Pair(Standing[] t)=>t is {Length:>=2} && t[1].Points>0 &&
            !string.IsNullOrEmpty(t[0].Id) && !string.IsNullOrEmpty(t[1].Id) && t[0].Id!=t[1].Id &&
            AnnualResult.Champions(t).Count()==1 && (t.Length==2 || t[1].Points!=t[2].Points || !t[1].Places.SequenceEqual(t[2].Places));
        if(rivals && Pair(book.Drivers)){
            var a=book.Drivers[0];var b=book.Drivers[1];
            int start=book.Year,wins=1;
            bool reversed=false;
            while(history(start-1)?.Drivers is {} d && Pair(d)){
                bool swap=d[0].Id==b.Id && d[1].Id==a.Id;
                if(!swap && !(d[0].Id==a.Id && d[1].Id==b.Id))break;
                if(start==book.Year)reversed=swap;
                if(!swap)wins++;
                start--;
            }
            if(start<book.Year){
                int span=book.Year-start+1;
                yield return (L("Rivals"),L("RivalsLine",start,Driver(a),Driver(b),span,wins,span-wins)
                    +" "+L(reversed?"Reversal":"Defence",Driver(a),Driver(b)));
            }
        }
        if(book.Constructors.Length!=1)yield break;
        Standing Winner(int y)=>history(y)?.Teams is {} t && AnnualResult.Champions(t).Count()==1?t[0]:null;
        var current=book.Constructors[0];var previous=Winner(book.Year-1);
        if(string.IsNullOrEmpty(previous?.Id) || string.IsNullOrEmpty(current.Id))yield break;
        int since=book.Year-1;
        if(current.Mixed || previous.Mixed)yield break;
        while(TeamLineage.SameBrand(Winner(since-1),previous))since--;
        int run=book.Year-since;
        bool retained=TeamLineage.SameBrand(previous,current);
        if(retained && run>=2)
            yield return (L("Era"),L("Reign",current.Name,since,run+1,current.Points));
        else if(!retained && previous.Id!=current.Id && run>=2)
            yield return (L("Era"),L("Dethroned",previous.Name,since,run,current.Name,current.Points));
        else if(!retained && previous.Id!=current.Id && TeamLineage.SameBrand(Winner(book.Year-2),current))
            yield return (L("Era"),L("Reclaim",current.Name,previous.Name,book.Year-2));
    }

    internal static List<(string tag,string body)> RaceNotes(PressRace race,PressEdition book,RaceArchive archive)
    {
        var w=race.Winner;
        var result=new List<(string,string)>();
        void Add(string tag,string text)=>result.Add((L(tag),text));
        string lead=w.Grid is >0 and <=20?L("Winner",Team(w),Driver(w),w.Grid):L("Classified",Team(w),Driver(w));
        if(race.Second!=null){
            lead+=" "+(race.Margin is double gap?L("SecondGap",Driver(race.Second),Gap(gap)):
                race.Second.Status==EntryStatus.Lapped?L("SecondLap",Driver(race.Second)):L("Second",Driver(race.Second)));
        }
        if(w.CompletedLaps>0 && w.Flag is >0 && double.IsFinite(w.Flag.Value))
            lead+=" "+L("Clock",w.CompletedLaps.Value,Gap(w.Flag.Value));
        Add("Finish",lead);
        if(race.Title is {} call)
            Add("TagTitle",call.Left>0?L("NoteTitleEarly",Venue(race),Driver(call.Champion),Driver(call.Rival),call.Lead,call.Left,call.Available):
                call.Lead==0?L("NoteTitleTie",Driver(call.Champion),Driver(call.Rival),call.Points):
                L("NoteTitleFinal",Driver(call.Champion),call.Points,Driver(call.Rival),call.RivalPoints));
        result.AddRange(race.StoryNotes().Select(Story));
        if(race.EarlierStarts>=3 && race.PreviousBest>3)
            Add("Riser",L("Surprise",Driver(w),race.EarlierStarts,race.PreviousBest));
        else if(race.Streak>=2)
            Add("Form",L("Run",Driver(w),race.Streak));
        if(race.Climber is {} c && c!=w)
            Add("Grid",L("Climb",Driver(c),c.Grid,c.Rank.Value,PressRace.Gain(c)));
        if(race.Fastest is {} f){
            var old=archive.EarlierLap(race);
            string line=L("Lap",Driver(f),Gap(f.Best.Value));
            if(old is {} time && time-f.Best>=.0005)line+=" "+L("Faster",Gap(time-f.Best.Value));
            Add("Pace",line);
        }
        if(race.Home is {} home)
            Add("Colony",L("HomeResult",Team(home),Driver(home),home.Rank.Value));
        // The title note already gives this table.
        if(race.Title==null && book?.LeadAfter(race) is {} pair)
            Add("Table",pair.Gap==0?L("Level",Driver(pair.Leader),Driver(pair.Other),pair.Points):
                L(pair.Changed?"Ahead":"Points",Driver(pair.Leader),pair.Points,Driver(pair.Other),pair.Gap));
        return result;
    }
}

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
    internal static string Team(FinishRow r)=>r.TeamName??r.TeamCode??L("Privateer");
    internal static string Venue(PressRace race)=>race.Local?HistoryWindow.TypeName(race.Winner.Meeting):FraWindow.RoundName(race.Round);
    internal static string Gap(double value)=>value<.0005?"＜0.001":value.ToString("F3",CultureInfo.InvariantCulture);
    internal static string Names(Standing[] table,bool team=false)=>string.Join(" / ",table.Select(t=>team?t.Name:Driver(t)));

    internal static string RaceTitle(PressRace race)
    {
        var w=race.Winner;string name=Driver(w);
        return race.Angle switch{
            RaceAngle.Finish when race.Margin<=.10=>L("Photo",Gap(race.Margin.Value),name),
            RaceAngle.Finish when w.Grid is >=4 and <=20=>L("CloseRecovery",w.Grid,name,Gap(race.Margin.Value)),
            RaceAngle.Finish=>L("Close",name,Driver(race.Second),Gap(race.Margin.Value)),
            RaceAngle.FirstPodiumWin=>L("Upset",name,race.PreviousBest),
            RaceAngle.Recovery=>L("Recovery",w.Grid,name),
            RaceAngle.OneTwo=>L("Double",Team(w)),
            RaceAngle.Streak=>L("Streak",name,race.Streak),
            RaceAngle.Home=>L("Home",Driver(race.Home),race.Home.Rank.Value),
            RaceAngle.Gain=>L("Gain",Driver(race.Climber),PressRace.Gain(race.Climber)),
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
        if(book.Countback)return L("Tiebreak",name);
        if(book.LastRoundSwing)return L("Finale",name);
        if(book.Retained)return L("Again",name);
        if(book.Duel && book.Deficit>0 && !book.Partial)return L("Return",name,book.Deficit);
        if(book.Drivers.Length>1 && book.Drivers[0].Points-book.Drivers[1].Points<=5)
            return L("By",name,book.Drivers[0].Points-book.Drivers[1].Points);
        if(book.PerfectPodiums)return L("Podiums",book.Scheduled,name);
        return L("Crown",name,book.Drivers[0].Points);
    }

    internal static List<(string tag,string body)> SeasonNotes(PressEdition book)
    {
        var result=new List<(string,string)>();
        void Add(string tag,string text)=>result.Add((L(tag),text));
        if(book.Partial)Add("Archive",L("Partial",book.Races.Length,book.Scheduled));
        if(book.Drivers.Length==0)return result;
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
            result.AddRange(Legacy(book,y=>FraOffice.Current.Championships.GetValueOrDefault(y)?.Final));
            if(book.Clinched is {} race)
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

    // Only compare consecutive, settled tables. A tie for second is not a unique rivalry.
    internal static IEnumerable<(string tag,string body)> Legacy(PressEdition book,Func<int,AnnualResult> history)
    {
        if(!book.Closed)yield break;
        static bool Pair(Standing[] t)=>t is {Length:>=2} && t[1].Points>0 &&
            !string.IsNullOrEmpty(t[0].Id) && !string.IsNullOrEmpty(t[1].Id) && t[0].Id!=t[1].Id &&
            AnnualResult.Champions(t).Count()==1 && (t.Length==2 || t[1].Points!=t[2].Points || !t[1].Places.SequenceEqual(t[2].Places));
        if(Pair(book.Drivers)){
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
        while(Winner(since-1)?.Id==previous.Id)since--;
        int run=book.Year-since;
        if(previous.Id==current.Id && run>=2)
            yield return (L("Era"),L("Reign",current.Name,since,run+1,current.Points));
        else if(previous.Id!=current.Id && run>=2)
            yield return (L("Era"),L("Dethroned",previous.Name,since,run,current.Name,current.Points));
        else if(previous.Id!=current.Id && Winner(book.Year-2)?.Id==current.Id)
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
        if(book?.LeadAfter(race) is {} pair)
            Add("Table",pair.Gap==0?L("Level",Driver(pair.Leader),Driver(pair.Other),pair.Points):
                L(pair.Changed?"Ahead":"Points",Driver(pair.Leader),pair.Points,Driver(pair.Other),pair.Gap));
        return result;
    }
}

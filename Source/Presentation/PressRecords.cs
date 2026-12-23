using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimRacing.Integration;

namespace RimRacing.Presentation;

internal enum RecordKind { Titles, Reign, Wins, Uncrowned, Comeback, LowGrid, YoungCrown, YoungWin }

// One entry of the record book. Which fields are filled depends on the kind.
internal sealed record PressRecord(RecordKind Kind,PressPerson Holder,int Value)
{
    internal PressPerson[] Level {get;init;}=Array.Empty<PressPerson>(); // others on the same number
    internal PressPerson[] Next {get;init;}=Array.Empty<PressPerson>();  // second best, when nobody is level
    internal int NextValue {get;init;}
    internal int[] Years {get;init;}=Array.Empty<int>();
    internal int Seasons {get;init;}
    internal int Starts {get;init;}
    internal int Wins {get;init;}
    internal int Podiums {get;init;}
    internal int Best {get;init;}
    internal int From {get;init;}
    internal int To {get;init;}
    internal CalendarRound First {get;init;}
    internal CalendarRound Last {get;init;}     // the race itself for records set in one race
    internal FinishRow Row {get;init;}
    internal PressPerson Other {get;init;}      // beaten leader, runner-up of the race, or who ended the run
    internal double? Margin {get;init;}
    internal int Lead {get;init;}
}

// The record book follows the archive like the career facts do. Nothing is saved.
internal sealed partial class PressLedger
{
    readonly Dictionary<string,int> points=new(StringComparer.Ordinal);
    Dictionary<string,int> beforeLast=new(StringComparer.Ordinal);
    CalendarRound lastRound;
    // The best entry of every driver, in the order in which it was reached.
    readonly Dictionary<RecordKind,List<PressRecord>> marks=new();
    static bool Lowest(RecordKind kind)=>kind is RecordKind.YoungCrown or RecordKind.YoungWin;
    void Keep(PressRecord r)
    {
        if(!marks.TryGetValue(r.Kind,out var list))marks[r.Kind]=list=new();
        int i=list.FindIndex(o=>o.Holder.Id==r.Holder.Id);
        if(i>=0){
            if(Lowest(r.Kind)?r.Value>=list[i].Value:r.Value<=list[i].Value)return;
            list.RemoveAt(i);
        }
        list.Add(r);
    }

    internal int RecordsSince=>fileYear;
    internal bool RecordsComplete=>complete;

    void Tally(PressRace race,FinishRow[] rows,int year,CalendarRound round)
    {
        if(race==null)return;
        beforeLast=new(points,StringComparer.Ordinal);lastRound=round;
        foreach(var r in rows)if(r.CompetitorKey!=null)
            points[r.CompetitorKey]=points.GetValueOrDefault(r.CompetitorKey)+ChampionshipSeason.RoundPoints(r);
        var row=race.Winner;
        if(string.IsNullOrEmpty(row.CompetitorKey) || row.Grid<1)return;
        Keep(new(RecordKind.LowGrid,Person(row),row.Grid){From=year,Last=round,Row=row,Margin=race.Margin,
            Other=race.Second is {} second?Person(second):null});
    }

    // Called when a season with a single champion is sealed.
    void Record(int year,ChampionshipSeason.Standing[] table,PressPerson champion,PressPerson last)
    {
        if(last!=null && champion!=null && champion.Id!=last.Id && marks.TryGetValue(RecordKind.Reign,out var reigns)){
            int i=reigns.FindIndex(r=>r.Holder.Id==last.Id && r.To==year-1);
            if(i>=0)reigns[i]=reigns[i] with {Other=champion};
        }
        if(champion==null)return;
        if(run>=2)Keep(new(RecordKind.Reign,champion,run){From=year-run+1,To=year});
        // As in the annual: every round of the calendar was held, and the archived rounds add up to the sealed points of every scorer.
        if(!complete || open!=year || seasons[year].Final.Partial ||
            calendar(year).Any(r=>seasons[year].Decisions.GetValueOrDefault(r.Id)!="Complete") || table.Any(s=>points.GetValueOrDefault(s.Id??"")!=s.Points) ||
            points.Any(p=>p.Value>0 && table.All(s=>s.Id!=p.Key)))return;
        var top=table.Where(s=>!string.IsNullOrEmpty(s.Id) && s.Id!=champion.Id).OrderByDescending(s=>beforeLast.GetValueOrDefault(s.Id)).FirstOrDefault();
        if(top==null)return;
        int gap=beforeLast.GetValueOrDefault(top.Id)-beforeLast.GetValueOrDefault(champion.Id);
        if(gap>0)Keep(new(RecordKind.Comeback,champion,gap){From=year,Last=lastRound,Other=new(top.Id,top.Name),
            Lead=table.Length>1?table[0].Points-table[1].Points:0});
    }

    internal PressRecord[] Records()
    {
        var book=new List<PressRecord>();
        // Sorted best first. Whoever got there first leads.
        void Enter(PressRecord[] order)
        {
            if(order.Length==0)return;
            var level=order.Skip(1).TakeWhile(r=>r.Value==order[0].Value).Select(r=>r.Holder).ToArray();
            var rest=level.Length>0?Array.Empty<PressRecord>():order.Skip(1).ToArray();
            book.Add(order[0] with {Level=level,NextValue=rest.Length==0?0:rest[0].Value,
                Next=rest.TakeWhile(r=>r.Value==rest[0].Value).Select(r=>r.Holder).ToArray()});
        }
        void Most(RecordKind kind,Func<Career,int> number,Func<Career,(int,int)> reached,Func<Career,bool> who)=>
            Enter(careers.Where(c=>number(c.Value)>0 && who(c.Value)).OrderByDescending(c=>number(c.Value)).ThenBy(c=>reached(c.Value))
                .ThenBy(c=>c.Key,StringComparer.Ordinal).Select(p=>{
                    var c=p.Value;
                    return new PressRecord(kind,new(p.Key,c.Name),number(c)){Years=c.Titles.ToArray(),Seasons=c.Seasons,Starts=c.Starts,Wins=c.Wins,
                        Podiums=c.Podiums,Best=c.Best,From=c.FirstWinYear,To=c.LastWinYear,First=c.FirstWinRound,Last=c.LastWinRound};
                }).ToArray());
        void Mark(RecordKind kind)
        {
            if(marks.TryGetValue(kind,out var list))Enter(list.OrderBy(r=>Lowest(kind)?r.Value:-r.Value).ToArray());
        }
        (int,int) LastWin(Career c)=>(c.LastWinYear,c.LastWinRound?.Day??0);
        Most(RecordKind.Titles,c=>c.Titles.Count,c=>(c.Titles[^1],0),c=>true);
        Mark(RecordKind.Reign);
        Most(RecordKind.Wins,c=>c.Wins,LastWin,c=>true);
        Most(RecordKind.Uncrowned,c=>c.Wins,LastWin,c=>c.Titles.Count==0);
        Mark(RecordKind.Comeback);Mark(RecordKind.LowGrid);
        if(crownAgesKnown)Mark(RecordKind.YoungCrown);
        if(agesKnown)Mark(RecordKind.YoungWin);
        return book.ToArray();
    }
}

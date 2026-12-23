using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimRacing.Integration;

namespace RimRacing.Presentation;

internal enum ExitKind { Uncrowned, RivalLeaves, ChampionMove, ChampionRetired, ChampionOut, ChampionToLowerTeam }

// A driver's career as it stood when the last season ended.
internal sealed record PressVeteran(string Id,string Name,int Titles,int First,int Starts,int Wins,int Podiums,int Best);

// Why a former champion, a rival or a race winner is in the winter news.
internal sealed record PressExit(ExitKind Kind,PressVeteran Who,DriverMove Move)
{
    internal PressVeteran Rival {get;init;}
    internal int Pairings {get;init;}       // seasons in which both filled the top two
    internal int Shared {get;init;}         // podiums together
    internal int FromRank {get;init;}
    internal int ToRank {get;init;}
    internal int Importance=>Kind switch{ExitKind.ChampionToLowerTeam=>100,ExitKind.ChampionOut=>99,ExitKind.ChampionRetired=>98,
        ExitKind.ChampionMove=>97,ExitKind.RivalLeaves=>95,_=>92};
}

// A driver who left while the season was running, with the team of the last start.
internal sealed record PressLoss(PressPerson Who,string Reason,FinishRow Last,int Wins,int Titles,bool Counted);

// Winter news about drivers. Each winter only knows the seasons before it and never changes afterwards.
internal sealed partial class PressLedger
{
    sealed record Winter(bool Complete,Dictionary<string,PressVeteran> Drivers,(string a,string b,int seasons,int podiums)[] Pairs);

    readonly Dictionary<int,Winter> winters=new();
    readonly Dictionary<int,PressExit[]> exits=new();
    readonly Dictionary<int,PressLoss[]> losses=new();
    readonly Dictionary<(string,string),int> podiums=new(),pairings=new(),told=new();
    readonly Dictionary<string,(FinishRow row,int wins)> lastStarts=new(StringComparer.Ordinal); // open season, professional teams only

    static (string,string) Pair(string a,string b)=>string.CompareOrdinal(a,b)<0?(a,b):(b,a);
    static string Key(int driver)=>"rr-driver-"+driver;
    static int? Left(Professional p)=>p.Left switch{"Died"=>p.Died,WorldEvolution.Joined=>p.Departed,"Unfit"=>p.Retired,_=>null};

    void Share(PressRace race)
    {
        var top=race.Rows.Where(r=>r.Rank<=3 && PressRace.Classified(r) && r.CompetitorKey!=null).Select(r=>r.CompetitorKey).ToArray();
        for(int i=0;i<top.Length;i++)for(int j=0;j<i;j++){
            var key=Pair(top[i],top[j]);podiums[key]=podiums.GetValueOrDefault(key)+1;
        }
    }

    // Before this season's title is counted.
    void Lose(int year)
    {
        if(open!=year)return;
        losses[year]=(people?.Invoke()).Where(p=>Left(p.Value)==year && lastStarts.ContainsKey(Key(p.Key))).OrderBy(p=>p.Key).Select(p=>{
            // Later starts for the colony belong to the new life, and so do wins there.
            var (row,wins)=lastStarts[Key(p.Key)];
            return new PressLoss(Person(row),p.Value.Left,row,wins,Of(row.CompetitorKey).Titles.Count,complete);
        }).ToArray();
    }

    void File(int year)
    {
        var pairs=pairings.Where(p=>p.Value>=PressRules.Pairings).Select(p=>(p.Key.Item1,p.Key.Item2,p.Value,podiums.GetValueOrDefault(p.Key))).ToArray();
        var both=pairs.SelectMany(p=>new[]{p.Item1,p.Item2}).ToHashSet();
        winters[year+1]=new(complete && open==year,careers.Where(c=>c.Value.Titles.Count>0 || c.Value.Wins>=PressRules.Uncrowned || both.Contains(c.Key))
            .ToDictionary(c=>c.Key,c=>new PressVeteran(c.Key,c.Value.Name,c.Value.Titles.Count,c.Value.First,c.Value.Starts,c.Value.Wins,c.Value.Podiums,c.Value.Best)),pairs);
    }

    internal PressLoss[] Losses(int year)=>losses.GetValueOrDefault(year)??Array.Empty<PressLoss>();

    // At most three, or none. Winters are read in order because a pair of rivals is reported once.
    internal PressExit[] Exits(int year)
    {
        if(people==null)return Array.Empty<PressExit>();
        foreach(int y in winters.Keys.Where(y=>y<=year && !exits.ContainsKey(y) && seasons.ContainsKey(y)).OrderBy(y=>y).ToArray())
            exits[y]=Leave(y,winters[y]);
        return exits.GetValueOrDefault(year)??Array.Empty<PressExit>();
    }

    PressExit[] Leave(int year,Winter known)
    {
        var season=seasons[year];var last=seasons.GetValueOrDefault(year-1)?.Final?.Teams??Array.Empty<ChampionshipSeason.Standing>();
        var staff=people();
        var seats=(season.Teams??Array.Empty<RivalTeam>()).SelectMany(t=>t.Drivers).Select(d=>Key(d.Talent.Id)).ToHashSet();
        foreach(var (id,p) in staff)if(Left(p)==year)seats.Add(Key(id)); // still had a seat in the winter
        int Rank(string team)=>last.FirstOrDefault(t=>t.Id==team) is {} s?PressEdition.Place(last,s):0;
        bool Gone(int id)=>staff.TryGetValue(id,out var p) && Left(p)<year; // already in the annual
        var found=new List<PressExit>();
        foreach(var m in season.Moves??new()){
            string key=Key(m.Driver);
            if(!known.Drivers.TryGetValue(key,out var who) || Gone(m.Driver))continue;
            if(m.Kind==MoveKind.Transfer && who.Titles>0){
                int from=Rank(m.From),to=Rank(m.To);
                found.Add(new(to>=PressRules.LowerTeam && from>0 && from<to?ExitKind.ChampionToLowerTeam:ExitKind.ChampionMove,who,m){FromRank=from,ToRank=to});
            }else if(m.Kind==MoveKind.Released && who.Titles>0)found.Add(new(ExitKind.ChampionOut,who,m));
            else if(m.Kind==MoveKind.Retired && Farewell(who,known) is ExitKind kind)found.Add(new(kind,who,m));
            if(m.Kind is not (MoveKind.Released or MoveKind.Retired) || !known.Complete)continue;
            var rival=known.Pairs.Where(p=>(p.a==key || p.b==key) && !told.ContainsKey(Pair(p.a,p.b)))
                .Select(p=>(other:p.a==key?p.b:p.a,p.seasons,p.podiums)).Where(p=>seats.Contains(p.other))
                .OrderByDescending(p=>p.seasons).ThenByDescending(p=>p.podiums).ThenBy(p=>Number(p.other)).FirstOrDefault();
            if(rival.other==null)continue;
            told[Pair(key,rival.other)]=year;
            found.Add(new(ExitKind.RivalLeaves,who,m){Rival=known.Drivers[rival.other],Pairings=rival.seasons,Shared=rival.podiums});
        }
        // Years without a seat end on the list of former drivers, without a move.
        foreach(var (id,p) in staff)
            if(p.Inactive==year && p.Retired==null && p.Departed==null && known.Drivers.TryGetValue(Key(id),out var who) && Farewell(who,known) is ExitKind kind)
                found.Add(new(kind,who,null));
        return found.OrderByDescending(f=>f.Importance).ThenByDescending(f=>f.Kind==ExitKind.RivalLeaves?f.Pairings:f.Who.Titles)
            .ThenByDescending(f=>f.Kind==ExitKind.RivalLeaves?f.Shared:f.Who.Wins).ThenBy(f=>Number(f.Who.Id))
            .DistinctBy(f=>(f.Who.Id,f.Kind==ExitKind.RivalLeaves)).Take(PressRules.Exits).ToArray();
    }
    // The summary needs every result.
    static ExitKind? Farewell(PressVeteran who,Winter known)=>!known.Complete?null:who.Titles>0?ExitKind.ChampionRetired:
        who.Wins>=PressRules.Uncrowned?ExitKind.Uncrowned:null;
    static int Number(string key)=>Professional(key) && int.TryParse(key["rr-driver-".Length..],out int id)?id:int.MaxValue;
}

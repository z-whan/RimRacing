using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimRacing.Integration;
using Standing=RimRacing.Core.ChampionshipSeason.Standing;

namespace RimRacing.Presentation;

// Only the season at issue and earlier observations are available to the editor.
// Text is localized at read time. No second timeline or generated stories are saved.
internal static class PaddockHistory {
    internal enum Topic { Ownership,Drivers,Engineering,Form }
    internal sealed record Fact(Topic Topic,int Importance,string Team,string From=null,
        DriverMove Move=null,string Name=null,int ChampionYear=0,OwnershipChange Change=null,
        RaceDepartment Engineer=null,string Record=null,int Since=0,int Rank=0,PressExit Exit=null);

    internal static int Place(Standing[] table,Standing entry){
        int index=Array.IndexOf(table,entry);
        if(index<0)return 0;
        while(index>0 && table[index-1].Points==entry.Points && table[index-1].Places.SequenceEqual(entry.Places))index--;
        return index+1;
    }
    // Transfers use the closing employer and the next season's opening badge.
    // A subsequent custody change (even on the same date) cannot rename the destination.
    static string Arrival(ChampionshipSeason season,string id){
        var changes=season.Ownership?.Where(o=>o.Team==id).ToArray();
        if(changes is {Length:>0}){
            var first=changes[0];
            if(first.Day>1 || first.Reason==OwnershipReason.Custody &&
                season.Teams?.FirstOrDefault(t=>t.Id==id)?.Board?.Since==0)
                return first.Before.Name;
            return first.After.Name;
        }
        return season.Teams?.FirstOrDefault(t=>t.Id==id)?.Name;
    }
    static IEnumerable<Standing> Winners(Standing[] table)=>table is {Length:>0}?AnnualResult.Champions(table):[];
    static IEnumerable<Fact> Facts(int year,IReadOnlyDictionary<int,ChampionshipSeason> history,bool opening){
        if(!history.TryGetValue(year,out var current))yield break;
        var previous=history.GetValueOrDefault(year-1);
        string Left(string id)=>previous?.Teams?.FirstOrDefault(t=>t.Id==id)?.Name;
        foreach(var sale in current.Ownership??[]){
            if(opening && sale.Day>1)continue;
            int weight=sale.Reason switch {OwnershipReason.Revival=>96,OwnershipReason.Investment=>45,_=>90};
            yield return new(Topic.Ownership,weight,sale.After.Name,sale.Before.Name,Change:sale);
        }
        var earlier=history.Where(e=>e.Key<year && e.Value.Final!=null).OrderByDescending(e=>e.Key).ToArray();
        var champions=earlier.SelectMany(e=>Winners(e.Value.Final.Drivers).Select(w=>(w.Id,e.Key)))
            .Where(w=>w.Id!=null).DistinctBy(w=>w.Id).ToDictionary(w=>w.Id,w=>w.Key);
        foreach(var move in current.Moves??[]){
            if(move.Kind==MoveKind.Released)continue;
            string key="rr-driver-"+move.Driver;
            int title=champions.GetValueOrDefault(key);
            string name=current.Teams?.SelectMany(t=>t.Drivers).FirstOrDefault(d=>d.Talent.Id==move.Driver)?.Name
                ??current.Final?.Drivers?.FirstOrDefault(d=>d.Id==key)?.Name
                ??earlier.Select(e=>e.Value.Final.Drivers?.FirstOrDefault(d=>d.Id==key)?.Name).FirstOrDefault(n=>n!=null);
            string from=Left(move.From),to=Arrival(current,move.To);
            if(name==null || move.Kind!=MoveKind.Retired && to==null || move.Kind==MoveKind.Transfer && from==null)continue;
            int importance=move.Kind switch {
                MoveKind.Transfer=>title>0?100:move.Compensation>0?84:61,
                MoveKind.Retired=>title>0?98:60,MoveKind.Return=>title>0?94:58,_=>53
            };
            yield return new(Topic.Drivers,importance,to,from,move,name,title);
        }
        foreach(var t in current.Teams??[]){
            var d=t.Department;
            if(d?.Since!=year || d.Chief?.From is not string from || Left(from) is not string name)continue;
            yield return new(Topic.Engineering,55+d.Grade*6,Arrival(current,t.Id),name,Engineer:d);
        }
        if(opening || current.Final is not {Partial:false,Teams:{Length:>0} teams})yield break;
        foreach(var team in teams.Where(t=>!t.Mixed && t.Places.Any(p=>p>0))){
            int now=Place(teams,team);
            var prior=new List<(int year,int rank,bool title)>();
            for(int y=year-1;history.GetValueOrDefault(y)?.Final is {Partial:false,Teams:{Length:>0} table};y--){
                var then=table.FirstOrDefault(t=>TeamLineage.SameBrand(t,team));
                if(then==null || !then.Places.Any(p=>p>0))break;
                prior.Add((y,Place(table,then),Winners(table).Contains(then)));
            }
            var last=prior.FirstOrDefault(p=>p.title);
            if(now==1 && last.year>0 && year-last.year>=4)
                yield return new(Topic.Form,99,team.Name,Record:"Drought",Since:last.year,Rank:now);
            else if(now<=3 && prior.Count>=3 && prior.Take(3).All(p=>p.rank>=7))
                yield return new(Topic.Form,88,team.Name,Record:"Rally",Since:year-3,Rank:now);
            else if(now>=7 && last.year>0 && prior.Count>=3 && prior.Take(2).All(p=>p.rank>=7) && prior[2].rank<7)
                yield return new(Topic.Form,80,team.Name,Record:"Slump",Since:last.year,Rank:now);
        }
    }

    // Careers that end or change (with a ledger) replace the routine driver news. A former champion's return still fits in.
    static IEnumerable<Fact> Market(int year,IReadOnlyDictionary<int,ChampionshipSeason> history,PressLedger careers,Fact[] routine){
        var current=history.GetValueOrDefault(year);
        string Left(string id)=>history.GetValueOrDefault(year-1)?.Teams?.FirstOrDefault(t=>t.Id==id)?.Name;
        var exits=(careers?.Exits(year)??[]).Select(e=>new Fact(Topic.Drivers,e.Importance,e.Move?.To==null?null:Arrival(current,e.Move.To),
            Left(e.Move?.From),e.Move,e.Who.Name,Exit:e)).Where(f=>f.Exit.Kind switch{
                ExitKind.ChampionMove or ExitKind.ChampionToLowerTeam=>f.Team!=null && f.From!=null,
                ExitKind.ChampionOut=>f.From!=null,_=>true}).ToArray();
        if(exits.Length==0)return routine.Take(1);
        return exits.Concat(routine.Where(f=>f.Move?.Kind==MoveKind.Return && f.ChampionYear>0).Take(1)).Take(PressRules.Exits)
            .OrderByDescending(f=>f.Importance);
    }

    // One item per subject area in the issue, up to three about drivers, and at most one high-priority line with the annual notice.
    internal static Fact[] Stories(int year,IReadOnlyDictionary<int,ChampionshipSeason> history,bool opening=false,PressLedger careers=null){
        var facts=Facts(year,history,opening).OrderByDescending(f=>f.Importance).ThenBy(f=>f.Move?.Driver).ThenBy(f=>f.Team,StringComparer.Ordinal).ToArray();
        return facts.Where(f=>f.Topic!=Topic.Drivers).DistinctBy(f=>f.Topic)
            .Concat(Market(year,history,careers,facts.Where(f=>f.Topic==Topic.Drivers).ToArray()))
            .Where(f=>!opening || f.Importance>=84).OrderByDescending(f=>f.Importance).ThenBy(f=>f.Move?.Driver)
            .ThenBy(f=>f.Team,StringComparer.Ordinal).Take(opening?1:int.MaxValue).ToArray();
    }

    internal sealed record YearEntry(int Year,RivalTeam Team,TeamPackage Package,Standing Standing,int Rank,bool Champion,
        FinishRow[] Starts,OwnershipChange[] Changes){
        // Never borrow the current owner or paint for a different recorded name.
        internal TeamBadge LastBadge(){
            var last=Starts.LastOrDefault();
            string name=last?.TeamName??Standing?.Name??Team.Name;
            bool same=name==Team.Name && (Standing?.Brand==null || Standing.Brand==Team.Origin().Brand);
            return new(name,last?.TeamCode??(same?Team.Code:"—"),last?.TeamColor??(same?Team.Color:0x777777),
                last==null && same?Team.Origin():last?.Origin);
        }
    }
    internal sealed record Record(YearEntry[] Years,int SeatTitles,int BrandTitles,int SeatWins,int BrandWins);
    internal static Record Entry(string id,IReadOnlyDictionary<int,ChampionshipSeason> history,IEnumerable<FinishRow> results){
        var years=new List<YearEntry>();
        var rows=results.Where(r=>r.Meeting==MeetingType.FraGrandPrix && r.Started).ToLookup(r=>r.EventId);
        int seats=0,brands=0,wins=0,brandWins=0;
        Standing badge=null;
        foreach(var (year,season) in history.OrderByDescending(p=>p.Key)){
            var team=season.Teams?.FirstOrDefault(t=>t.Id==id);
            if(badge==null && team!=null)badge=new(id,team.Name,0,[]){Brand=team.Origin().Brand};
            var table=season.Final?.Teams??[];
            var position=table.FirstOrDefault(t=>t.Id==id);
            var titles=Winners(table).ToArray();
            var starts=season.Decisions.Where(d=>d.Value=="Complete").SelectMany(d=>rows[d.Key]).ToArray();
            foreach(var w in starts.Where(r=>r.Status==EntryStatus.Finished && r.Rank==1)){
                if(w.TeamId==id)wins++;
                if(TeamLineage.SameBrand(badge,new(w.TeamId,w.TeamName,0,[]){Brand=w.Origin?.Brand}))brandWins++;
            }
            bool won=titles.Any(t=>t.Id==id);
            if(won)seats++;
            if(titles.Any(t=>TeamLineage.SameBrand(t,badge)))brands++;
            if(team==null)continue;
            var here=starts.Where(r=>r.TeamId==id).OrderBy(r=>r.Day).ToArray();
            if(season.Admission?.Replaced==id && here.Length==0 && position==null)continue;
            years.Add(new(year,team,season.Packages?.ElementAtOrDefault(Array.IndexOf(season.Teams,team)),
                position,position==null?0:Place(table,position),won,here,
                season.Ownership?.Where(o=>o.Team==id).ToArray()??[]));
        }
        return new(years.ToArray(),seats,brands,wins,brandWins);
    }
}

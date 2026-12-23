using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using RimRacing.Integration;

namespace RimRacing.Core;

// TeamId remains the sporting entry. These are immutable observations, never live faction references.
public sealed record TeamOrigin(string Brand,string Owner,string OwnerDef,string Investor){
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string PaintKey {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public ControlKind Control {get;init;}
}
public sealed record TeamBadge(string Name,string Code,int Color,TeamOrigin Origin);
public enum OwnershipReason { Custody, Investment, Buyout, Management, Revival }
public sealed record OwnershipChange(string Team,int Day,TeamBadge Before,TeamBadge After,OwnershipReason Reason,int Capital);

public static class TeamLineage {
    // Opening and pre-ECO1 rosters need no migration. Freeze the original key before changing only the investor.
    internal static string Original(string seat)=>"independent/"+seat;
    internal static string Manufacturer(string faction)=>"faction/"+faction;
    public static TeamOrigin Origin(this RivalTeam t){
        bool factory=t.Owner!=null && t.Owner!=FactionTeams.Fra;
        return new(t.BrandId??(factory?Manufacturer(t.Owner):Original(t.Id)),t.Owner,t.OwnerDef,
            t.Investor??(factory?t.Name:null)){PaintKey=t.PaintKey,Control=t.Board?.Control??ControlKind.Regular};
    }
    internal static TeamBadge Badge(this RivalTeam team)=>new(team.Name,team.Code,team.Color,team.Origin());

    // Publish a replacement array. Weekend jobs retain their frozen names, colours and ownership.
    internal static void Change(ChampionshipSeason season,RivalTeam[] updated,int day,OwnershipReason reason,int capital=0){
        if(season.Final!=null || season.Teams.Length!=updated.Length ||
            !season.Teams.Select(t=>t.Id).SequenceEqual(updated.Select(t=>t.Id)))
            throw new InvalidOperationException("Cannot change closed or mismatched entries");
        for(int i=0;i<updated.Length;i++){
            var before=season.Teams[i].Badge();var after=updated[i].Badge();
            if(before==after && !(reason==OwnershipReason.Investment && capital>0 && updated[i].Department?.Development?.Accounts.Capital>0 &&
                updated[i].Department.Funds-season.Teams[i].Department.Funds==capital))continue;
            (season.Ownership??=new()).Add(new(updated[i].Id,day,before,after,reason,capital));
        }
        season.Teams=updated;
    }

    // Award the entry once. Never give a whole mixed-brand season to its last owner.
    internal static ChampionshipSeason.Standing[] Attribute(ChampionshipSeason.Standing[] table,FinishRow[] rows){
        var starts=rows.Where(r=>r.TeamId!=null && r.Started).ToLookup(r=>r.TeamId);
        return table.Select(t=>{
            var entries=starts[t.Id];
            var brands=entries.Select(r=>r.Origin?.Brand).Distinct().ToArray();
            if(brands.Length==1 && brands[0]!=null){
                var last=entries.Last();
                return t with {Brand=brands[0],Name=last.TeamName??t.Name};
            }
            if(brands.Length>1 || entries.Select(r=>r.TeamName).Distinct().Skip(1).Any())
                return t with {Mixed=true};
            // Before origin snapshots the classified name is still authoritative. The entry may
            // already have changed hands after its last start, before the year-end table is made.
            return entries.LastOrDefault()?.TeamName is string name && name!=t.Name?t with {Name=name}:t;
        }).ToArray();
    }

    // Unknown archives can support a continuous named entry, never a cross-seat brand inference.
    internal static bool SameBrand(ChampionshipSeason.Standing a,ChampionshipSeason.Standing b)=>
        a!=null && b!=null && !a.Mixed && !b.Mixed &&
        (a.Brand!=null && b.Brand!=null?a.Brand==b.Brand:a.Id==b.Id && a.Name==b.Name);
}

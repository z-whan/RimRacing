using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public enum ControlKind { Regular, Management, Trust }
public sealed record TeamBoard(int Since,int Target,int Misses,ControlKind Control);

// The game supplies an immutable, once-per-winter snapshot. No factions are created or modified here.
internal static class OwnershipMarket {
    static bool Factory(RivalTeam t)=>t.Owner!=null && t.Owner!=FactionTeams.Fra;
    static int Resources(FactionInfo f)=>Math.Clamp(f.Tech,0,7)*140+Math.Clamp(f.Settlements,0,8)*55;

    internal static void Review(ChampionshipSeason season,int year,int seed,string offer,FactionInfo[] factions,
        CarSpec[] cars,Dictionary<string,int> brands){
        if(season.Final!=null || brands==null)return;
        // A seller cannot buy a second entry at the same review. Entries and owners have stable tie breaks.
        var occupied=new HashSet<string>(season.Teams.Where(Factory).Select(t=>t.Owner),StringComparer.Ordinal);
        var candidates=factions.Where(FactionTeams.Eligible).Where(f=>!occupied.Contains(f.Key))
            .OrderBy(f=>f.Key,StringComparer.Ordinal).ThenBy(f=>f.Def,StringComparer.Ordinal).ThenBy(f=>f.Name,StringComparer.Ordinal)
            .DistinctBy(f=>f.Key).ToList();
        RivalTeam[] stock=null;
        foreach(int i in Enumerable.Range(0,season.Teams.Length).OrderBy(i=>season.Teams[i].Id,StringComparer.Ordinal)){
            var t=season.Teams[i];var d=t.Department;var p=d?.Development;
            if(t.Id==offer || p==null || p.Accounts.Year!=year-1 || p.Accounts.Capital!=0)continue;
            var board=t.Board??new TeamBoard(year-1,32+p.Heritage/3,0,ControlKind.Regular);
            if(board.Since==0)board=board with {Since=year-1,Target=36};
            // A sustained shortfall is judged against the board's original objectives, not championship quotas.
            int deficit=board.Target-p.Form;
            int misses=deficit>=10 || p.Stress>=2?Math.Min(10,board.Misses+1):Math.Max(0,board.Misses-1);
            board=board with {Misses=misses};
            season.Teams[i]=t=t with {Board=board};
            var r=Paddock.Draw(seed,year,t.Id,"owners");
            bool trust=board.Control==ControlKind.Trust;
            bool exit=trust || year-board.Since>=3 && (misses>=3 || p.Stress>=3) &&
                r.Next(100)<Math.Min(70,9+misses*4+p.Stress*6);
            if(!exit){
                if((p.Stress>=2 || p.Accounts.Relief>0) && p.Accounts.Support>=460 && board.Control==ControlKind.Regular &&
                    r.Next(100)<40)Publish(t,OwnershipReason.Investment,p.Accounts.Support+r.Next(240,720));
                continue;
            }
            var others=season.Teams.Where(x=>x.Id!=t.Id).ToArray();
            var bid=candidates.Where(f=>!others.Any(x=>x.Origin().Brand==TeamLineage.Manufacturer(f.Key)))
                .Select(f=>(f,offer:Resources(f)+Paddock.Draw(seed,year,t.Id+"/"+f.Key,"bid").Next(0,881)))
                .Where(b=>b.offer>=600+p.Heritage*4).OrderByDescending(b=>b.offer).FirstOrDefault();
            var codes=others.Select(x=>x.Code);
            if(bid.f!=null && (trust || !Factory(t) || r.Next(100)<76)){
                var f=bid.f;candidates.Remove(f);
                string brand=TeamLineage.Manufacturer(f.Key);
                bool keep=t.Origin().Brand!=brand && r.Next(100)<16+p.Heritage/3;
                var updated=t with {Owner=f.Key,OwnerDef=f.Def,Investor=f.Name,BrandId=t.Origin().Brand};
                bool revival=!keep && t.Origin().Brand!=brand && brands.ContainsKey(brand);
                if(!keep)updated=updated with {Name=f.Name,Code=FactionTeams.Code(f.Name,codes),
                    Color=f.Color is >=0 and <=0xffffff?f.Color:t.Color,BrandId=brand,
                    PaintKey=brand==t.Origin().Brand?t.PaintKey:brand};
                var target=28+Math.Clamp(f.Tech,0,7)*3+bid.offer/130;
                updated=updated with {Board=new(year,target,0,ControlKind.Regular)};
                Publish(updated,revival?OwnershipReason.Revival:OwnershipReason.Buyout,bid.offer+200);
            }else if(Factory(t) || trust && year-board.Since>=2){
                // With no buyer the old organisation can trade under its independent name again.
                bool management=trust || r.Next(100)<60;
                var updated=FactionTeams.Independent(t,stock??=CompetitionTeams.Create(cars,seed));
                if(codes.Contains(updated.Code))updated=updated with {Code=FactionTeams.Code(updated.Name,codes)};
                updated=updated with {Board=new(year,management?32:36,0,management?ControlKind.Management:ControlKind.Trust)};
                Publish(updated,management?OwnershipReason.Management:OwnershipReason.Custody,management?r.Next(180,481):0);
            }

            void Publish(RivalTeam updated,OwnershipReason reason,int amount){
                int capital=Math.Min(12000-d.Funds,amount);
                var accounts=p.Accounts with {Capital=capital};
                var policy=p.Policy;
                var key=updated.Origin().Brand;
                int prestige=p.Heritage;
                if(reason!=OwnershipReason.Investment){
                    policy=Paddock.Policy(updated,unchecked(seed+year*117));
                    prestige=brands.GetValueOrDefault(key,key==t.Origin().Brand?p.Heritage:24);
                    brands.TryAdd(key,prestige);
                }
                var plan=p with {Policy=policy,Accounts=accounts,Heritage=prestige};
                var teams=season.Teams.ToArray();
                teams[i]=updated with {Department=d with {Development=plan,Funds=accounts.Closing}};
                TeamLineage.Change(season,teams,1,reason,capital);
            }
        }
    }
}

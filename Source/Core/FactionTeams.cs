using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// A world faction as the seat draw sees it. Tech follows RimWorld TechLevel (Industrial 4, Spacer 5, Ultra 6).
// Color is RGB, or -1 when the faction has no colour of its own (the team then keeps its livery colour).
public sealed record FactionInfo(string Key,string Def,string Name,int Tech,bool ThirdParty,int Settlements,
    bool PermanentEnemy,bool Hidden,bool Rough,bool Humanlike,int Color);

public static class FactionTeams
{
    public const string Fra="fra";
    public const string Empire="Empire",TradersGuild="TradersGuild",Ancients="Ancients";
    public const int Seats=10;
    // Seat 0/1 belong to the Empire and the Traders Guild, 2/3 complete the big four, 6 and 9 always stay with the FRA.
    static readonly int[] Open={4,5,7,8};
    public const int FraMidfield=6,FraBottom=9;

    public static bool Eligible(FactionInfo f)=>f!=null && !string.IsNullOrWhiteSpace(f.Key) && f.Key!=Fra && !string.IsNullOrWhiteSpace(f.Def) && !string.IsNullOrWhiteSpace(f.Name) && f.Humanlike && !f.PermanentEnemy && (!f.Hidden || f.Def==Ancients);

    public static ulong Hash(string key,int seed){
        ulong h=1469598103934665603UL^(uint)seed;
        foreach(char c in key??""){h^=c;h*=1099511628211UL;}
        h^=h>>29;h*=0xBF58476D1CE4E5B9UL;h^=h>>32;
        return h;
    }
    static IOrderedEnumerable<FactionInfo> Rank(IEnumerable<FactionInfo> list,int seed)=>
        list.OrderByDescending(f=>f.Tech).ThenByDescending(f=>f.ThirdParty).ThenByDescending(f=>f.Settlements).ThenBy(f=>Hash(f.Key,seed)).ThenBy(f=>f.Key,StringComparer.Ordinal);

    // Returns one entry per team rank (0 strongest); null means the seat stays an FRA team.
    public static FactionInfo[] Assign(IEnumerable<FactionInfo> world,int seed){
        var pool=world.Where(Eligible).GroupBy(f=>f.Key).Select(g=>g.First()).ToList();
        var seats=new FactionInfo[Seats];
        // Within one FactionDef the strongest settlement holder counts as that def's first faction.
        var tier=new Dictionary<string,int>();
        foreach(var g in pool.GroupBy(f=>f.Def))
            foreach(var (f,i) in Rank(g,seed).Select((f,i)=>(f,i)))tier[f.Key]=i;
        FactionInfo Take(Func<FactionInfo,bool> filter,bool firstOnly){
            var pick=Rank(pool.Where(f=>filter(f) && (!firstOnly || tier[f.Key]==0)),seed).FirstOrDefault();
            if(pick!=null)pool.Remove(pick);
            return pick;
        }
        seats[0]=Take(f=>f.Def==Empire,true);
        seats[1]=Take(f=>f.Def==TradersGuild,true);
        for(int s=2;s<4;s++)seats[s]=Take(f=>f.Def is not (Empire or TradersGuild) && !f.Rough,true);
        // Q20 A: every def's first faction before any def's second one; rough factions allowed here.
        foreach(int s in Open){
            if(pool.Count==0)break;
            int lowest=pool.Min(o=>tier[o.Key]);
            seats[s]=Take(f=>tier[f.Key]==lowest,false);
        }
        return seats;
    }

    public static string Code(string name,IEnumerable<string> taken=null){
        var used=new HashSet<string>(taken??Array.Empty<string>(),StringComparer.Ordinal);
        string Fit(string c){
            if(!used.Contains(c))return c;
            for(int n=2;;n++){
                string number=n.ToString(System.Globalization.CultureInfo.InvariantCulture);
                var alt=c.Substring(0,Math.Min(c.Length,Math.Max(0,3-number.Length)))+number;
                if(!used.Contains(alt))return alt;
            }
        }
        name=(name??"").Trim();
        if(!name.Any(char.IsLetterOrDigit))return Fit("FAC");
        if(name.Any(c=>c>0x2E7F)){
            var glyphs=name.Where(char.IsLetterOrDigit).ToArray();
            return Fit(new string(glyphs.Take(glyphs.Length>=3?3:glyphs.Length).ToArray()));
        }
        var skip=new HashSet<string>(StringComparer.OrdinalIgnoreCase){"of","the","and","de","la","le","der","von"};
        var words=name.Split(new[]{' ','-','\'','.',',','_'},StringSplitOptions.RemoveEmptyEntries).Where(w=>w.Any(char.IsLetterOrDigit)).ToArray();
        var main=words.Where(w=>!skip.Contains(w)).ToArray();
        if(main.Length==0)main=words;
        string code;
        if(main.Length>=3)code=string.Concat(main.Take(3).Select(w=>char.ToUpperInvariant(w.First(char.IsLetterOrDigit))));
        else{
            var letters=main.Select(w=>new string(w.Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant()).ToArray();
            code=main.Length==2?letters[0].Substring(0,Math.Min(2,letters[0].Length))+letters[1][0]:letters[0].Substring(0,Math.Min(3,letters[0].Length));
        }
        return Fit(code);
    }

    // Original fictional identity of an rr-team-1X seat, used whenever the FRA holds it.
    public static RivalTeam Independent(RivalTeam team,RivalTeam[] fictional){
        var origin=fictional.FirstOrDefault(t=>t.Id==team.Id);
        if(origin==null)return team with {Owner=Fra,OwnerDef=null,Investor=null,BrandId=team.Origin().Brand};
        return team with {Name=origin.Name,Code=origin.Code,Color=origin.Color,Owner=Fra,OwnerDef=null,BrandId=null,Investor=null,PaintKey=null};
    }
    // rank[i] is the team-strength rank of teams[i]; arrays keep their order and IDs.
    public static RivalTeam[] Brand(RivalTeam[] teams,int[] rank,FactionInfo[] seats,RivalTeam[] fictional){
        if(teams.Length!=rank.Length)throw new ArgumentException("rank");
        var result=new RivalTeam[teams.Length];var codes=new List<string>();
        for(int i=0;i<teams.Length;i++){
            var f=rank[i]>=0 && rank[i]<seats.Length?seats[rank[i]]:null;
            if(teams[i].Tier==null)teams=teams.Select((t,k)=>k==i?t with {Tier=CompetitionTeams.TierOf(rank[i])}:t).ToArray();
            if(f==null){result[i]=Independent(teams[i],fictional);codes.Add(result[i].Code);}
        }
        for(int i=0;i<teams.Length;i++){
            if(result[i]!=null)continue;
            var f=seats[rank[i]];
            var code=Code(f.Name,codes);codes.Add(code);
            result[i]=teams[i] with {Name=f.Name,Code=code,Color=f.Color<0?teams[i].Color:f.Color,Owner=f.Key,OwnerDef=f.Def,BrandId=null,Investor=null,PaintKey=null};
        }
        return result;
    }
    // Strongest first: final standings order, then teams without a standing in ID order.
    public static int[] RankBy(RivalTeam[] teams,IEnumerable<string> standings){
        var order=(standings??Array.Empty<string>()).ToList();
        var sorted=teams.Select((t,i)=>(t,i)).OrderBy(p=>order.IndexOf(p.t.Id) is var n && n>=0?n:int.MaxValue).ThenBy(p=>p.t.Id,StringComparer.Ordinal).ToArray();
        var rank=new int[teams.Length];
        for(int r=0;r<sorted.Length;r++)rank[sorted[r].i]=r;
        return rank;
    }
    // Teams whose owner faction no longer exists become FRA teams again.
    public static RivalTeam[] Orphans(RivalTeam[] teams,Func<string,bool> alive,RivalTeam[] fictional,out string[] lost){
        var gone=new List<string>();
        var result=teams.Select(t=>{
            if(t.Owner==null || t.Owner==Fra || alive(t.Owner))return t;
            gone.Add(t.Id);
            return Independent(t,fictional) with {Board=new TeamBoard(0,0,0,ControlKind.Trust)};
        }).ToArray();
        for(int i=0;i<result.Length;i++)if(gone.Contains(result[i].Id)){
            var others=result.Where(t=>t.Id!=result[i].Id).Select(t=>t.Code);
            if(others.Contains(result[i].Code))result[i]=result[i] with {Code=Code(result[i].Name,others)};
        }
        lost=gone.ToArray();
        return result;
    }
}

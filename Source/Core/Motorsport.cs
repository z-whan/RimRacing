using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

public sealed record MarketDriver(RivalDriver Pilot,string Team,int Slot,int Wealth,int Points){
    // A bought-out team's drivers are available from the FRA pool.
    // Keep the slot for restoration if the team re-enters next season.
    public bool Pool {get;init;}
    public int Id=>Pilot.Talent.Id;
    public string Key=>"rr-driver-"+Id;
    // -1 means empty. Negative tokens can never resolve to a colony pawn.
    public int Token=>-2-Id;
}
public sealed record ContractQuote(int Base,int Premium,int Compensation){
    public int Total=>Base+Premium+Compensation;
    public int Refund(int remaining,int rounds,bool involuntary=false)=>rounds<=0?0:(int)((long)Base*(involuntary?10:3)*Math.Clamp(remaining,0,rounds)/(10*rounds));
}
public sealed record DriverContract(MarketDriver Driver,int Year,ContractQuote Bill){
    public bool Released {get;set;}
    public bool Ending {get;set;}
    public bool Activated {get;set;}
    public int Refunded {get;set;}
    public int ReserveId=>DriverMarket.Reserve(Driver.Id);
}
public sealed class DriverMarket {
    public const int Legend=19810729;
    public const int LegendFee=2800;
    public const string LegendName="Fernando Alonso Díaz";
    public const int Freelance=18000000;
    static readonly string[] Founders=["Noé Silva","Sen Matsuda","Kian Alder","Vera Fox","Rami Cruz","Naia Tor"];
    internal static int AgencySize=>Founders.Length;
    internal static RivalDriver Original(int index,int seed)=>new(Founders[index],DriverTalent.Professional(Freelance+index,seed));
    public const int ReserveStart=40000000;
    public static int Reserve(int id)=>ReserveStart+id;
    public List<DriverContract> Contracts {get;set;}=new();
    public bool Beacon {get;set;}
    public bool Unlocked {get;set;}
    // Use 60 equal in-game days per year, with July 29 at the corresponding
    // fractional position in a common year. Age changes on day 35.
    public static int CalendarAge(int year,int day)=>year-1981-(day<35?1:0);
    public static int BiologicalAge(int elapsedDays)=>45+Math.Max(0,elapsedDays)/60;
    public static bool Eligible(int ticks)=>ticks>=120*60000;
    public IEnumerable<DriverContract> For(int year)=>Contracts.Where(c=>c.Year==year && !c.Released);
    public MarketDriver Resolve(int token,int year)=>token>=-1?null:For(year).FirstOrDefault(c=>c.Driver.Token==token)?.Driver;
    public bool Protected(int id,int year)=>For(year).Any(c=>c.Driver.Id==id);
    public IEnumerable<MarketDriver> List(ChampionshipSeason season,int seed,IReadOnlyDictionary<string,int> points,int year){
        if(season==null)yield break;
        foreach(var t in season.Teams){
            for(int i=0;i<t.Drivers.Length;i++){
                var d=t.Drivers[i];
                if(d.Talent.Id>=ReserveStart){
                    var original=For(year).FirstOrDefault(c=>c.ReserveId==d.Talent.Id);
                    if(original==null)continue;
                    d=original.Driver.Pilot;
                }
                yield return new MarketDriver(d,t.Id,i,t.Department?.Funds??1800,points.GetValueOrDefault("rr-driver-"+d.Talent.Id)){Pool=t.Id==season.Admission?.Replaced};
            }
        }
        foreach(var a in season.Applicants??[]){
            int id=a.Pilot.Talent.Id;
            yield return new(a.Pilot,null,-1,0,points.GetValueOrDefault("rr-driver-"+id));
        }
        for(int i=Math.Clamp(season.AgencyJoined,0,AgencySize);i<AgencySize;i++)
            yield return new(Original(i,seed),null,-1,0,points.GetValueOrDefault("rr-driver-"+(Freelance+i)));
        if(Unlocked)yield return new(new(LegendName,new(Legend,1,1,1,1){TrainedTyreManagement=1}),null,-1,0,points.GetValueOrDefault("rr-driver-"+Legend));
    }
    public ContractQuote Quote(MarketDriver candidate,int year,bool immediate){
        var d=candidate.Pilot.Talent;
        double quality=Math.Clamp((.55*d.Pace+.17*d.Racecraft+.15*d.Consistency+.13*d.TyreManagement-.84)/.14,0,1);
        int fee=d.Id==Legend?LegendFee:400+(int)Math.Round(1150*quality*quality)+Math.Min(240,candidate.Points*2);
        // Returning to the same employer next year extends the release.
        bool option=!immediate && Protected(d.Id,year);
        int release=candidate.Team==null || candidate.Pool?0:(int)Math.Round(fee*(option?.22:.45+quality*.65+
            Math.Min(.65,candidate.Wealth/9000d)+Math.Min(.55,candidate.Points/200d)));
        return new(fee,immediate?fee:0,release);
    }
    public bool Available(int id,int year)=>For(year).Count()<2 && !Protected(id,year) && id<ReserveStart && (id!=Legend || Unlocked);
    static RivalDriver Deputy(MarketDriver d){
        var p=d.Pilot.Talent;
        var profile=p with {Id=Reserve(d.Id),Pace=Math.Max(.74,p.Pace-.043),Consistency=p.Consistency-.032,
            Racecraft=p.Racecraft-.035,TrainedTyreManagement=p.TyreManagement-.025};
        string[] names=["Nico Vale","Kara Venn","Ezra Park","Sol Lind","Noa Gale","Jae Penn","Lina Moss","Dara Grey"];
        return new(names[d.Id%names.Length]+" · "+d.Id,profile);
    }
    static bool HomeSlot(ChampionshipSeason season,MarketDriver d,out int index){
        index=Array.FindIndex(season.Teams,t=>t.Id==d.Team);
        if(d.Team==null)return d.Id==Legend ||
            d.Id>=Freelance+season.AgencyJoined && d.Id<Freelance+AgencySize ||
            season.Applicants?.Any(a=>a.Pilot.Talent.Id==d.Id)==true;
        return index>=0 && d.Slot is 0 or 1 && season.Teams[index].Drivers[d.Slot].Talent.Id==d.Id;
    }
    static RivalTeam Replace(RivalTeam team,int slot,RivalDriver pilot){
        var pair=team.Drivers.ToArray();pair[slot]=pilot;return team with {Drivers=pair};
    }
    static void Activate(DriverContract c,ChampionshipSeason season,int index){
        if(c.Activated)return;
        if(index>=0){
            var t=Replace(season.Teams[index],c.Driver.Slot,Deputy(c.Driver));
            if(t.Department is {} d)t=t with {Department=d with {Funds=Math.Min(12000,d.Funds+c.Bill.Compensation)}};
            season.Teams[index]=t;
        }
        c.Activated=true;
    }
    public DriverContract Sign(MarketDriver driver,int year,bool immediate,ChampionshipSeason season,ContractQuote accepted,Func<int,bool> pay){
        int start=immediate?year:year+1;
        if(season==null || season.Final!=null || !Available(driver.Id,start) || accepted!=Quote(driver,year,immediate))return null;
        bool renewal=!immediate && Protected(driver.Id,year);
        if(!HomeSlot(season,driver,out int index) && !renewal)return null;
        if(!pay(accepted.Total))return null;
        var deal=new DriverContract(driver,start,accepted);
        if(renewal)For(year).Single(c=>c.Driver.Id==driver.Id).Ending=false;
        Contracts.Add(deal);
        if(immediate)Activate(deal,season,index);
        return deal;
    }
    public RivalTeam Returned(RivalTeam team,int year){
        foreach(var c in For(year).Where(c=>c.Activated && c.Driver.Team==team.Id)){
            if(team.Drivers[c.Driver.Slot].Talent.Id==c.ReserveId)team=Replace(team,c.Driver.Slot,c.Driver.Pilot);
        }
        return team;
    }
    // Process only after the successor has been generated. A death or a
    // departed driver voids a pending contract with full reimbursement.
    public int Open(int year,ChampionshipSeason season){
        int refund=0;
        foreach(var c in For(year).Where(c=>!c.Activated).ToArray()){
            if(HomeSlot(season,c.Driver,out int index))Activate(c,season,index);
            else{c.Released=true;c.Refunded=c.Bill.Total;refund+=c.Refunded;}
        }
        return refund;
    }
    public int Credit(DriverContract c,int year,bool now,int left,int total,bool involuntary=false){
        if(c.Year>year)return c.Bill.Total;
        var extension=For(year+1).SingleOrDefault(x=>x.Driver.Id==c.Driver.Id);
        return (extension?.Bill.Total??0)+(now?c.Bill.Refund(left,total,involuntary):0);
    }
    public bool Release(DriverContract c,int year,bool immediate,int remaining,int total,ChampionshipSeason season,out int credit,bool involuntary=false){
        credit=0;
        if(!Contracts.Any(x=>ReferenceEquals(x,c)) || c.Released || c.Year<year || season==null || season.Final!=null)return false;
        if(c.Year>year){
            if(c.Activated)return false;
            c.Released=true;credit=c.Refunded=c.Bill.Total;
            var current=For(year).FirstOrDefault(d=>d.Driver.Id==c.Driver.Id);
            if(current!=null)current.Ending=true;
            return true;
        }
        var extension=For(year+1).SingleOrDefault(x=>x.Driver.Id==c.Driver.Id);
        if(!c.Activated || extension?.Activated==true || !immediate && c.Ending)return false;
        // Check the home seat before committing either half of a cancellation.
        if(immediate && c.Driver.Team!=null){
            int i=Array.FindIndex(season.Teams,t=>t.Id==c.Driver.Team);
            if(i<0 || season.Teams[i].Drivers[c.Driver.Slot].Talent.Id!=c.ReserveId)return false;
            season.Teams[i]=Replace(season.Teams[i],c.Driver.Slot,c.Driver.Pilot);
        }
        if(extension!=null){
            extension.Released=true;
            credit=extension.Refunded=extension.Bill.Total;
        }
        if(!immediate){c.Ending=true;return true;}
        c.Released=true;
        credit+=c.Refunded=c.Bill.Refund(remaining,total,involuntary);
        return true;
    }
}

public sealed record SeasonPayment(int Year,int Place,int Base,int Wins,int Seconds,int Thirds){
    public int Bonus=>Wins*120+Seconds*75+Thirds*45;
    public int Total=>Base+Bonus;
}
public sealed class CircuitReputation {
    public bool Certified {get;set;}
    public HashSet<string> GrandsPrix {get;set;}=new();
    public int Score=>Math.Min(100,(Certified?20:0)+GrandsPrix.Count*20);
}

public sealed class Motorsport {
    public DriverMarket Market {get;set;}=new();
    public ResearchProgramme Research {get;set;}=new();
    public Dictionary<string,CircuitReputation> Reputation {get;set;}=new();
    public Dictionary<int,SeasonPayment> Paid {get;set;}=new();
    public int PendingSilver {get;set;}
    public CircuitReputation Track(string id){
        if(!Reputation.TryGetValue(id,out var r))Reputation[id]=r=new();
        return r;
    }
    public int Prestige(string id)=>id!=null && Reputation.TryGetValue(id,out var r)?r.Score:0;
    static readonly int[] Purse=[2800,2275,1850,1520,1280,1080,910,760,600,450];
    public static SeasonPayment Prize(int year,AnnualResult final,string team){
        int at=Array.FindIndex(final.Teams,t=>t.Id==team);
        if(at<0 || !final.Teams[at].Places.Any(x=>x>0))return null;
        var p=final.Teams[at].Places;
        return new(year,at+1,Purse[Math.Min(at,Purse.Length-1)],p[0],p[1],p[2]);
    }
    public SeasonPayment Close(int year,ChampionshipSeason season){
        if(season.Final==null || season.Admission==null || Paid.ContainsKey(year))return null;
        var pay=Prize(year,season.Final,season.Admission.Application.Team);
        if(pay!=null){Paid.Add(year,pay);PendingSilver+=pay.Total;}
        return pay;
    }
}

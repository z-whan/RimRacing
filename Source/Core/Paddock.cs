using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using RimRacing.Integration;

namespace RimRacing.Core;

// All amounts use the same silver scale as Motorsport.Prize. Expenses are positive.
public sealed record TeamAccounts(int Year,int Opening,int Entry,int Prize,int Sponsors,int Support,
    int Operations,int Drivers,int Engineer,int Upkeep,int Research,int Relief,int Distribution){
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Recruitment {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int Capital {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int TransferIncome {get;init;}
    [JsonIgnore] public int Income=>Entry+Prize+Sponsors+Support;
    [JsonIgnore] public int Expenses=>Operations+Drivers+Engineer+Upkeep;
    [JsonIgnore] public int Closing=>Opening+Income-Expenses-Research+Relief-Distribution-Recruitment+Capital+TransferIncome;
}
public sealed record TeamPolicy(int PowerShare,int Reserve,int Academy,int Horizon,int Chassis,int Wing);
public sealed record DevelopmentPlan(TeamPolicy Policy,int Heritage,int Form,int Stress,int EngineWork,
    int AeroWork,int Advanced,TeamAccounts Accounts){
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string ReferenceTeam {get;init;}
}

internal static class Paddock {
    // No global draws, GetHashCode, wall clock or dictionary order in the decision stream.
    internal static Random Draw(int seed,int year,string id,string purpose)=>
        new(unchecked((int)FactionTeams.Hash(id+"/"+purpose,seed^(year*7919))));
    internal static TeamPolicy Policy(RivalTeam team,int seed){
        var r=Draw(seed,0,team.Id+"/"+team.Owner,"board");
        return new(r.Next(38,76),r.Next(950,1851),r.Next(101),r.Next(10,36),r.Next(3),r.Next(3));
    }
    internal static int Salary(DriverProfile d)=>175+(int)Math.Round(2200*Math.Clamp(CompetitionTeams.Score(d)-.83,0,.17));
    internal static int InitialPrestige(RivalTeam t)=>t.Tier switch {2=>76,0=>8,_=>27};

    // A new chief can change priorities. During an ordinary review, look for evidence from a
    // similarly powered car on the same weekends. A programme change never changes this year's race.
    internal static TeamPolicy Review(RivalTeam team,TeamPolicy policy,ChampionshipSeason old,FinishRow[] rows,
        int seed,int year,out string reference){
        reference=null;
        var d=team.Department;
        bool newChief=d.Changes>0 && d.Since==year;
        var r=Draw(seed,year,team.Id,"brief");
        if(newChief){
            var incoming=Policy(team,unchecked(seed+year*331));
            policy=policy with {PowerShare=(policy.PowerShare+incoming.PowerShare)/2,
                Horizon=(policy.Horizon+incoming.Horizon)/2,
                Wing=r.Next(3)==0?incoming.Wing:policy.Wing,
                Chassis=r.Next(3)==0?incoming.Chassis:policy.Chassis};
        }
        if(d.Development==null || old==null || rows==null || !newChief && r.Next(100)>=30)return policy;
        var events=rows.Where(x=>x.TeamId==team.Id && x.Grid>0 && x.QualifyingBest>0)
            .GroupBy(x=>x.EventId).ToDictionary(g=>g.Key,g=>g.Min(x=>x.QualifyingBest.Value));
        if(events.Count<4)return policy;
        var options=new List<(string Id,TeamPackage Car,int Wins)>();
        for(int i=0;i<old.Teams.Length;i++){
            var rival=old.Teams[i];
            if(rival.Id==team.Id || rival.Id==old.Admission?.Replaced || rival.Department==null ||
                rival.Department.Unit>d.Unit+1)continue;
            var matches=rows.Where(x=>x.TeamId==rival.Id && x.Grid>0 && x.QualifyingBest>0 && events.ContainsKey(x.EventId))
                .GroupBy(x=>x.EventId).ToArray();
            int better=matches.Count(g=>g.Min(x=>x.QualifyingBest.Value)<events[g.Key]);
            if(matches.Length>=4 && better>matches.Length/2)
                options.Add((rival.Id,old.Packages[i],better));
        }
        if(options.Count==0)return policy;
        var shortlist=options.OrderByDescending(x=>x.Wins).ThenBy(x=>x.Id,StringComparer.Ordinal).Take(3).ToArray();
        var example=shortlist[r.Next(shortlist.Length)];
        // Investigate one component only. Never copy another team's unit, resources, personnel or research.
        bool wing=example.Car.Aero && example.Car.Wing!=policy.Wing &&
            (example.Car.Model==policy.Chassis || r.Next(100)<policy.PowerShare);
        var choice=wing?policy with {Wing=example.Car.Wing}:policy with {Chassis=example.Car.Model};
        if(choice!=policy)reference=example.Id;
        return choice;
    }

    internal static (RaceDepartment Department,TeamPackage Package) Invest(RivalTeam team,TeamPackage previous,
        int seed,int year,AnnualResult final,Dictionary<string,int> brands,ChampionshipSeason old,FinishRow[] rows){
        var d=team.Department;var prior=d.Development;
        var standing=final.Teams.FirstOrDefault(t=>t.Id==team.Id);
        var prize=Motorsport.Prize(year,final,team.Id);
        if(prize==null)return (d with {SeasonMetres=0,ServiceMetres=0},previous);
        string key=team.Origin().Brand;
        int heritage=brands.GetValueOrDefault(key,prior==null?InitialPrestige(team):27);
        bool credit=!standing.Mixed && (standing.Brand!=null?standing.Brand==key:standing.Name==team.Name);
        bool champion=AnnualResult.Champions(final.Teams).Contains(standing);
        if(credit){
            heritage=Math.Clamp(heritage+1-heritage/28+Math.Min(3,prize.Wins)+(champion?5:0),0,100);
            brands[key]=heritage;
        }
        int result=Math.Clamp(100-(prize.Place-1)*11+Math.Min(8,prize.Wins*3),0,100);
        int form=(2*(prior?.Form??result)+result+1)/3;
        var policy=Review(team,prior?.Policy??Policy(team,seed),old,rows,seed,year,out string benchmark);
        // Multi-year outside funding cycles. A strong brand brings sponsors even after a poor season.
        var market=Draw(seed,year/3,team.Id,"sponsors");
        int sponsors=260+heritage*4+form*3+market.Next(-150,151);
        int support=Draw(seed,year/3,team.Owner is null or FactionTeams.Fra?team.Id:team.Owner,"capital").Next(100,771);
        if(team.Board?.Control==ControlKind.Management)support/=2;
        int operations=630+Math.Clamp(d.SeasonMetres/320,0,240);
        int wages=team.Drivers.Sum(p=>p.Deal?.Salary??Salary(p.Talent));
        int engineer=90+95*d.Grade;
        int upkeep=(d.Unit switch {6=>1280,5=>655,4=>260,_=>0})+(previous.Aero?175:0);
        var accounts=new TeamAccounts(year,d.Funds,1190,prize.Total,sponsors,support,operations,wages,engineer,upkeep,0,0,0);
        int cash=accounts.Closing;
        int stress=cash<policy.Reserve || accounts.Income<accounts.Expenses-350?
            Math.Min(10,(prior?.Stress??0)+1):Math.Max(0,(prior?.Stress??0)-1);
        // A shortfall is visible as bridge funding, not an unexplained balance reset.
        int relief=Math.Max(0,400-cash);cash+=relief;
        int spend=Math.Min(2600,Math.Max(0,cash-policy.Reserve)*(policy.Reserve<1400?55:42)/100);
        int surplus=Math.Max(0,cash-spend-7000);
        accounts=accounts with {Research=spend,Relief=relief,Distribution=Math.Max(surplus/3,cash-spend-12000)};
        // Commit a portion beyond the upcoming car. Paid work belongs to the department even after a sale.
        int advanced=spend*Math.Min(60,policy.Horizon+(form<42?18:0))/100;
        int available=spend-advanced+(prior?.Advanced??0);
        int unit=d.Unit;
        var research=Draw(seed,year,team.Id,"development");
        int power=Math.Clamp(policy.PowerShare+(d.Chief?.PowerBias??0),30,80);
        if(unit==6)power=Math.Min(42,power);
        int engine=(prior?.EngineWork??0)*9/10+available*power/100;
        int aero=(prior?.AeroWork??(previous.Aero?400:0))*3/4+available*(100-power)/100;
        // A team can surrender an expensive specification to rebuild reserves. One level at most per winter.
        int cost=unit switch {3=>480,4=>980,_=>1650};
        if(unit>3 && (cash<policy.Reserve || stress>=2 && accounts.Income<accounts.Expenses)){
            unit--;engine/=2;
        }else if(unit<6 && engine>=cost && cash-spend>=policy.Reserve &&
            d.Grade>=ResearchProgramme.Required(DevelopmentArea.Power,unit-2)){
            // The same qualification as the player's next PU project. An existing unit survives a staff change.
            int chance=85+(d.Grade-3)*4-(unit-3)*9;
            if(research.Next(100)<chance){unit++;engine-=cost;}
            else engine=engine*2/3;
        }
        int wing=previous.Wing,model=previous.Model;
        bool kit=previous.Aero && aero>=180;
        if(aero>=550){
            kit=true;
            wing=research.Next(4)==0?research.Next(3):policy.Wing;
            aero-=210;
        }
        if(aero>=800 && research.Next(3)==0){
            int proposal=research.Next(3)==0?research.Next(3):policy.Chassis;
            if(proposal!=model){model=proposal;aero-=580;}
        }
        var plan=new DevelopmentPlan(policy,heritage,form,stress,Math.Min(engine,2100),Math.Min(aero,1350),advanced,accounts){ReferenceTeam=benchmark};
        var next=d with {Unit=unit,Funds=accounts.Closing,Development=plan,SeasonMetres=0,ServiceMetres=0};
        return (next,new TeamPackage(model,unit>=5,kit,wing));
    }
}

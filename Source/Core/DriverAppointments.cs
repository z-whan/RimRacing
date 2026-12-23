using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using RimRacing.Integration;

namespace RimRacing.Core;

// Annual matching. An incumbent can accept one offer, and a poached driver opens exactly one vacancy.
internal static class DriverAppointments {
    readonly record struct Seat(int Team,int Slot);
    sealed record Candidate(RivalDriver Pilot,Seat? Home,FreeAgent Agent,int Age,double Potential,double Form){
        internal int Id=>Pilot.Talent.Id;
    }
    sealed record Bid(Candidate Person,DriverDeal Deal,int Fee,double Score);

    // Use only direct comparisons on a shared weekend and entry. Missing and unclassified races are neutral.
    internal static Dictionary<int,double> Teammates(FinishRow[] rows){
        var scores=new Dictionary<int,double>();
        foreach(var group in rows.Where(x=>x.Grid>0 && x.TeamId!=null && x.CompetitorKey=="rr-driver-"+x.DriverId)
            .GroupBy(x=>(x.TeamId,x.EventId))){
            var pair=group.OrderBy(x=>x.DriverId).ToArray();
            if(pair.Length!=2 || pair[0].DriverId==pair[1].DriverId)continue;
            var a=pair[0];var b=pair[1];
            static bool Classified(FinishRow r)=>r.Rank.HasValue && r.Status is EntryStatus.Finished or EntryStatus.Lapped;
            double result=Classified(a) && Classified(b)?Math.Sign(b.Rank.Value-a.Rank.Value)*.12:0;
            if(a.QualifyingBest is >0 && b.QualifyingBest is >0)
                result+=Math.Sign(b.QualifyingBest.Value-a.QualifyingBest.Value)*.075;
            scores[a.DriverId]=scores.GetValueOrDefault(a.DriverId)+result;
            scores[b.DriverId]=scores.GetValueOrDefault(b.DriverId)-result;
        }
        return scores;
    }
    static double Appeal(RivalTeam team){
        var d=team.Department;var p=d.Development;
        return p.Form*.14+p.Heritage*.09+d.Unit*1.7+d.Grade*.65+Math.Min(3,p.Advanced/230d);
    }
    static int Wage(RivalTeam team,DriverProfile profile,int years){
        var d=team.Department;var p=d.Development;
        int requested=Paddock.Salary(profile)+Math.Min(80,d.Funds/60)+p.Form/4-15*(years-1);
        return Math.Clamp(requested,160,Math.Min(640,224+d.Funds/12+p.Form));
    }

    internal static void Recruit(WorldEvolution world,ChampionshipSeason next,int year,int seed,string special,
        DriverMarket market,FinishRow[] rows){
        var teams=next.Teams;
        var group=Enumerable.Range(0,teams.Length).Where(i=>teams[i].Id!=special &&
            teams[i].Department?.Development?.Accounts.Year==year-1).OrderBy(i=>teams[i].Id,StringComparer.Ordinal).ToArray();
        if(group.Length==0)return;
        var grid=group.SelectMany(i=>new[]{new Seat(i,0),new Seat(i,1)}).ToArray();
        var previous=grid.ToDictionary(s=>s,s=>teams[s.Team].Drivers[s.Slot]);
        var form=Teammates(rows);
        bool Reserved(int id)=>market?.Protected(id,year)==true;
        bool Returning(int id)=>market?.For(year-1).Any(c=>c.Activated && c.Driver.Id==id)==true;
        void Record(int id,string from,string to,MoveKind kind,int amount=0)=>
            (next.Moves??=new()).Add(new(id,from,to,kind,amount));
        var people=new List<Candidate>();
        var vacancies=new HashSet<Seat>();
        var assigned=new HashSet<int>();
        var locks=new HashSet<Seat>();
        var finished=new HashSet<int>();
        var free=new List<FreeAgent>();
        void Consider(RivalDriver pilot,Seat? home,FreeAgent agent,bool entering=false){
            int id=pilot.Talent.Id;
            var person=world.Drivers[id];
            bool missing=person.Died!=null || person.Departed!=null || person.Retired!=null || person.Inactive!=null;
            bool hold=Reserved(id);
            int age=year-person.Born;
            if(missing || !hold && age>=person.RetirementAge){
                if(home is Seat seat)vacancies.Add(seat);
                if(!missing){
                    person.Retired=year;
                    Record(id,home.HasValue?teams[home.Value.Team].Id:null,null,MoveKind.Retired);
                }
                return;
            }
            var curve=CareerCurve.Of(person,seed);
            if(!hold && !entering)pilot=pilot with {Talent=curve.Advance(person,year)};
            if(home is Seat place){
                var team=teams[place.Team];
                // Old rosters get staggered terms at their first real winter. Preserve a paid player's exact pilot.
                if(pilot.Deal==null && !hold){
                    int remaining=Paddock.Draw(seed,year,id.ToString(CultureInfo.InvariantCulture),"opening term").Next(3);
                    pilot=pilot with {Deal=new(year-1,year-1+remaining,Paddock.Salary(pilot.Talent))};
                }
                bool returned=Returning(id);
                if(returned && !hold && pilot.Deal.Through<year)
                    pilot=pilot with {Deal=new(year,year,Paddock.Salary(pilot.Talent))};
                team.Drivers[place.Slot]=pilot;
                if(hold || returned){assigned.Add(id);locks.Add(place);return;}
                if(pilot.Deal.Through<year)vacancies.Add(place);
            }else{
                agent=agent with {Pilot=pilot};
                if(hold){free.Add(agent);return;}
            }
            people.Add(new(pilot,home,agent,age,curve.Potential(age),form.GetValueOrDefault(id)));
        }
        foreach(var seat in grid)Consider(previous[seat],seat,null);
        foreach(var a in (next.Applicants??[]).OrderBy(a=>a.Pilot.Talent.Id))Consider(a.Pilot,null,a);
        // Move two familiar names per completed winter into the same pool as former starters.
        // If a player has hired them before, keep the stored biography, ability, odometer and contracts.
        int through=Math.Min(next.AgencyJoined+2,DriverMarket.AgencySize);
        for(int index=next.AgencyJoined;index<through;index++){
            var agency=DriverMarket.Original(index,seed);
            int id=agency.Talent.Id;
            if(!world.Drivers.TryGetValue(id,out var person)){
                var r=Paddock.Draw(seed,year,id.ToString(CultureInfo.InvariantCulture),"agency");
                person=new(agency.Name,agency.Talent,year-r.Next(22,32),r.Next(37,44)){Fixed=agency.Talent};
                world.Drivers.Add(id,person);
            }
            var paid=market?.For(year).FirstOrDefault(c=>c.Driver.Id==id)?.Driver.Pilot;
            var pilot=paid??new RivalDriver(person.Name,person.Fixed??person.Innate);
            Consider(pilot,null,new(pilot,year,null),true);
        }
        next.AgencyJoined=through;
        void AddProspect(){
            var pilot=world.Prospect(year,seed);
            var p=world.Drivers[pilot.Talent.Id];
            int age=year-p.Born;
            people.Add(new(pilot,null,new(pilot,year,null),age,CareerCurve.Of(p,seed).Potential(age),0));
        }
        // One new class every year. Supply a second prospect when the pool is thin.
        AddProspect();
        if(people.Count(c=>c.Home==null)<4)AddProspect();

        Bid Offer(Seat place,Candidate c){
            if(assigned.Contains(c.Id))return null;
            var t=teams[place.Team];var d=t.Department;var plan=d.Development;
            bool incumbent=c.Home==place;
            if(!incumbent && c.Home?.Team==place.Team)return null;
            var profile=c.Pilot.Talent;
            var r=Paddock.Draw(seed,year,t.Id+"/"+c.Id.ToString(CultureInfo.InvariantCulture),"offer");
            int years=c.Age>=34?1:r.Next(1,4);
            years=Math.Min(years,world.Drivers[c.Id].RetirementAge-c.Age);
            int salary=Wage(t,profile,years);
            int fee=0;
            if(!incumbent && c.Home is Seat origin && !finished.Contains(c.Id)){
                var employer=teams[origin.Team];var contract=c.Pilot.Deal;
                int remaining=contract.Through-year+1;
                if(remaining>1 || locks.Contains(origin))return null;
                if(remaining==1)fee=contract.Salary+210;
                int alternative=remaining>0?contract.Salary:Wage(employer,profile,2);
                double preference=Appeal(t)-Appeal(employer)+(salary-alternative)*.025+(years-2)*1.25+r.Next(-4,5);
                if(preference<3+remaining*3 || fee>0 && (d.Funds<fee+plan.Policy.Reserve ||
                    employer.Department.Funds+fee>12000))return null;
            }
            if(!incumbent && salary<Paddock.Salary(profile)*.56 && c.Home!=null)return null;
            int mate=teams[place.Team].Drivers[1-place.Slot].Talent.Id;
            int teammateAge=year-world.Drivers[mate].Born;
            double academy=plan.Policy.Academy/100d;
            double level=profile.Pace*52+profile.Consistency*19+profile.Racecraft*17+profile.TyreManagement*12;
            double potential=c.Potential*(30+55*academy);
            double experience=c.Age>=26 && c.Age<=34?(1-academy)*.9+(teammateAge<24?.9:0):0;
            double retention=incumbent?1.75+Math.Min(1.25,(year-c.Pilot.Deal.Start)*.24):0;
            double cost=(salary-250)*(d.Funds<plan.Policy.Reserve?.012:.0025)+fee/520d;
            double score=level+potential+experience+c.Form+retention-cost-Math.Max(0,c.Age-32)*.23+r.NextDouble()*.85;
            return new(c,new(year,year+years-1,salary),fee,score);
        }

        while(vacancies.Count>0){
            var place=vacancies.OrderByDescending(s=>Appeal(teams[s.Team])).ThenBy(s=>teams[s.Team].Id,StringComparer.Ordinal)
                .ThenBy(s=>s.Slot).First();
            vacancies.Remove(place);
            var pick=people.Select(c=>Offer(place,c)).Where(b=>b!=null).OrderByDescending(b=>b.Score).ThenBy(b=>b.Person.Id).FirstOrDefault();
            if(pick==null){AddProspect();pick=Offer(place,people.Last());}
            var c=pick.Person;
            var old=previous[place];
            if(old.Talent.Id!=c.Id)finished.Add(old.Talent.Id);
            locks.Add(place);assigned.Add(c.Id);
            var t=teams[place.Team];
            if(c.Home!=place){
                if(c.Home is Seat origin){
                    var seller=teams[origin.Team];
                    if(!locks.Contains(origin))vacancies.Add(origin);
                    if(pick.Fee>0){
                        var dept=seller.Department;var plan=dept.Development;var bill=plan.Accounts;
                        bill=bill with {TransferIncome=bill.TransferIncome+pick.Fee};
                        teams[origin.Team]=seller with {Department=dept with {Funds=bill.Closing,Development=plan with {Accounts=bill}}};
                        t=t with {Department=TechnicalMarket.Pay(t.Department,pick.Fee)};
                    }
                    Record(c.Id,seller.Id,t.Id,MoveKind.Transfer,pick.Fee);
                }else{
                    var kind=c.Agent.FormerTeam!=null?MoveKind.Return:
                        c.Id>=DriverMarket.Freelance || market?.Contracts.Any(x=>x.Driver.Id==c.Id && x.Activated)==true?
                            MoveKind.FreeSigning:MoveKind.Debut;
                    Record(c.Id,c.Agent.FormerTeam,t.Id,kind);
                }
            }
            t.Drivers[place.Slot]=c.Pilot with {Deal=pick.Deal};
            teams[place.Team]=t;
        }
        foreach(var t in teams)foreach(var driver in t.Drivers)assigned.Add(driver.Talent.Id);
        foreach(var c in people.Where(c=>!assigned.Contains(c.Id))){
            if(c.Home is Seat home){
                Record(c.Id,teams[home.Team].Id,null,MoveKind.Released);
                free.Add(new(c.Pilot with {Deal=null},year,teams[home.Team].Id));
            }else free.Add(c.Agent);
        }
        var pool=new List<FreeAgent>();bool compact=false;
        foreach(var a in free.OrderByDescending(a=>Reserved(a.Pilot.Talent.Id)).ThenByDescending(a=>a.Since)
            .ThenByDescending(a=>CompetitionTeams.Score(a.Pilot.Talent)).ThenBy(a=>a.Pilot.Talent.Id)){
            int id=a.Pilot.Talent.Id;
            if(Reserved(id) || year-a.Since<=2 && pool.Count<6){pool.Add(a);continue;}
            var person=world.Drivers[id];
            // Discard only never-seated prospects with no claims or racing history. Never reuse IDs.
            if(id<DriverMarket.Freelance && a.FormerTeam==null && person.Pawn==null && person.Experience.RaceMetres==0 &&
                market?.Contracts.Any(x=>x.Driver.Id==id)!=true)compact|=world.Drivers.Remove(id);
            else person.Inactive=year;
        }
        // Remove leaves holes reused by the next Add. A deserialized dictionary has no holes.
        // Compact at the same point on both paths so the next career JSON is byte-identical too.
        if(compact)world.Drivers=new Dictionary<int,Professional>(world.Drivers);
        // Keep the six original market places supplied, counting the remaining static names.
        // New applicants wait at least until the following winter before the AI can sign them.
        while(pool.Count<next.AgencyJoined)pool.Add(new(world.Prospect(year,seed),year,null));
        next.Applicants=pool.ToArray();
    }
}

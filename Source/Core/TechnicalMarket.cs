using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// Identity travels with the person. Since and Previous belong to the employer.
public sealed record TechnicalChief(string Id,int Born,int Retirement,int Potential,int PowerBias,string Origin,string From=null);
internal static class TechnicalMarket {
    static TechnicalChief Create(RivalTeam team,int seed,int year,int grade,bool junior){
        var id=team.Id+"/"+year+"/"+team.Department.Changes;
        var r=Paddock.Draw(seed,year,id,"engineer");
        int age=junior?r.Next(26,39):r.Next(31,55);
        int potential=Math.Max(grade,r.Next(100) switch {<13=>5,<55=>4,_=>3});
        return new(id,year-age,year-age+r.Next(57,66),potential,r.Next(-12,13),team.Owner);
    }
    internal static RaceDepartment Pay(RaceDepartment d,int fee){
        if(fee==0)return d;
        if(d.Funds-fee<400 || d.Funds-fee>12000)throw new InvalidOperationException("Invalid recruitment expense");
        var plan=d.Development;var bill=plan.Accounts;
        return d with {Funds=d.Funds-fee,Development=plan with {Accounts=bill with {Recruitment=bill.Recruitment+fee}}};
    }
    internal static void Recruit(RivalTeam[] teams,int year,int seed,string offer){
        var group=Enumerable.Range(0,teams.Length).Where(i=>teams[i].Id!=offer &&
            teams[i].Department?.Development?.Accounts.Year==year-1).OrderBy(i=>teams[i].Id,StringComparer.Ordinal).ToArray();
        var vacant=new List<int>();var free=new List<int>();
        foreach(int i in group){
            var t=teams[i];var d=t.Department;
            var chief=d.Chief??Create(t,seed,d.Since,d.Grade,false);
            var r=Paddock.Draw(seed,year,chief.Id,"contract");
            int grade=d.Grade;
            if(year<chief.Retirement && year-d.Since>=2 && grade<chief.Potential &&
                r.Next(100)<(grade<3?28:12)+(d.Development.Accounts.Research>=750?6:0))grade++;
            d=d with {Chief=chief,Grade=grade};teams[i]=t with {Department=d};
            if(year>=chief.Retirement)vacant.Add(i);
            else if(year-d.Since>=3 && r.Next(100)<Math.Min(50,12+2*(year-d.Since)+5*d.Development.Stress)){
                vacant.Add(i);free.Add(i);
            }
        }
        var used=teams.SelectMany(t=>t.Drivers.Select(d=>d.Name).Append(t.Department?.Engineer)).Where(n=>n!=null).ToList();
        var original=teams.ToArray();
        // Experienced applicants choose among actual vacancies, highest competitive offer first.
        var assigned=new Dictionary<int,int>();
        foreach(int from in free.OrderByDescending(i=>original[i].Department.Grade)){
            var person=original[from].Department;
            int fee=person.Grade*100;
            int to=vacant.Where(i=>i!=from && !assigned.ContainsKey(i) &&
                    original[i].Department.Funds>=fee+700 && original[i].Department.Grade<=person.Grade+1)
                .OrderByDescending(i=>{
                    var d=original[i].Department;var p=d.Development;
                    return p.Form+p.Heritage/2+Math.Min(40,d.Funds/100)-Math.Abs(p.Policy.PowerShare-55-person.Chief.PowerBias);
                }).FirstOrDefault(-1);
            if(to>=0)assigned[to]=from;
        }
        foreach(int i in vacant){
            var t=original[i];var d=t.Department;
            var next=d with {Previous=d.Engineer,PreviousChinese=d.ChineseEngineer,Since=year,Changes=d.Changes+1,
                Reason=year>=d.Chief.Retirement?"Retired":"Left"};
            if(assigned.TryGetValue(i,out int source)){
                var hired=original[source].Department;
                next=Pay(next,hired.Grade*100) with {Engineer=hired.Engineer,ChineseEngineer=hired.ChineseEngineer,
                    Grade=hired.Grade,Chief=hired.Chief with {From=original[source].Id}};
            }else{
                var rng=Paddock.Draw(seed,year,t.Id,"graduate");
                var n=DriverNames.Pick(seed,rng.Next(),used);used.Add(n.Name);
                int grade=rng.Next(2,4);
                if(d.Funds>=1800 && d.Development.Policy.Academy<50 && rng.Next(4)==0){
                    grade=4;next=Pay(next,500);
                }
                next=next with {Engineer=n.Name,ChineseEngineer=n.Chinese,Grade=grade,
                    Chief=Create(t with {Department=next},seed,year,grade,true)};
            }
            teams[i]=t with {Department=next};
        }
    }
}

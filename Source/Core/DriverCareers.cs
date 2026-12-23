using System;
using System.Globalization;

namespace RimRacing.Core;

// Contract years are inclusive. A new deal pays its first salary in the next sporting season.
public sealed record DriverDeal(int Start,int Through,int Salary);
public sealed record FreeAgent(RivalDriver Pilot,int Since,string FormerTeam);
public enum MoveKind { Debut, Return, Transfer, Released, Retired, FreeSigning }
public sealed record DriverMove(int Driver,string From,string To,MoveKind Kind,int Compensation=0);

// The profile remains fixed during a season. Each winter applies only that year's change on a personal curve.
internal readonly record struct CareerCurve(int Peak,int Plateau,int Growth,int Loss){
    internal static CareerCurve Of(Professional p,int seed){
        var r=Paddock.Draw(seed,p.Born,p.Innate.Id.ToString(CultureInfo.InvariantCulture),"career");
        int peak=r.Next(22,31);
        return new(peak,Math.Min(37,peak+r.Next(2,11)),r.Next(10,58),r.Next(4,13));
    }
    internal double Potential(int age)=>Math.Clamp((Peak-age)/(double)(Peak-18),0,1)*Growth/1000.0;

    internal DriverProfile Advance(Professional person,int year){
        var old=person.Fixed??person.Effective(year-1);
        int age=year-person.Born;
        double rise=Potential(age-1)-Potential(age);
        double loss=age<=Plateau?0:(Loss+Math.Min(5,age-Plateau-1))/1000.0;
        double experience=age<=30?.0015:age<=35?.0007:0;
        double Rating(double value)=>Math.Round(Math.Clamp(value,.68,.995),5);
        return person.Fixed=old with {
            Pace=Rating(old.Pace+rise-loss),
            Consistency=Rating(old.Consistency+rise*.65-loss*.52),
            Racecraft=Rating(old.Racecraft+rise*.38+experience-loss*.4),
            TrainedTyreManagement=Rating(old.TyreManagement+rise*.3+experience-loss*.25)
        };
    }
}

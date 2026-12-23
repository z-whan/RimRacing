using System;
using System.Linq;

namespace RimRacing.Core;

public static class SeasonUpgrade {
    internal static void AlignCars(RivalTeam[] teams,CarSpec[] chassis){
        if(teams==null)return;
        for(int i=0;i<teams.Length;i++){
            var team=teams[i];
            if(team?.Specification is not {GrandPrix:true} frozen)continue;
            var basis=chassis.FirstOrDefault(c=>c.Id==frozen.Id);
            if(basis==null)continue;
            var spec=CarDevelopment.AlignGrip(CarDevelopment.AlignWings(frozen,basis),basis);
            if(spec!=frozen)teams[i]=team with {Specification=spec};
        }
    }

    // Old Grand Prix rosters may have developed beyond the acquisition tier.
    // Only rebase the future AI entry. Saved weekends own separate frozen cars.
    internal static void LockAcquisition(RivalTeam[] teams){
        var t=EntryOffice.AcquisitionSeat(teams);
        if(t is not {Specification.GrandPrix:true,Department:{} d} || d is {Grade:1,Unit:3})return;
        var spec=t.Specification;
        if(d.Unit!=3){
            var car=spec.Thaw();
            double ratio=Engineering.Power(3)/Engineering.Power(d.Unit);
            spec=FrozenCar.From(car with {DriveForce=car.DriveForce*ratio,WheelPower=car.WheelPower*ratio});
        }
        teams[Array.IndexOf(teams,t)]=t with {Specification=spec,Department=d with {Grade=1,Unit=3}};
    }

    public static CalendarRound Pending(CalendarRound r,int index,double length,ChampionshipSeason season,bool occupied){
        if(occupied || length<=0 || r.Rules>=SimulationVersion.GrandPrix || season?.Final!=null ||
            season?.Decisions.ContainsKey(r.Id)==true || season?.OnSite.ContainsKey(r.Id)==true)return r;
        if(r.Home)return r with {Rules=SimulationVersion.GrandPrix,Laps=FormulaStandard.Laps(length)};
        if(index<0 || index>=CircuitTemplates.Calendar.Length ||
           !(CircuitTemplates.LegacyCalendar.Contains(CircuitTemplates.Find(r.Track)) || r.Track is "fr-stadium" or "fr-test-circuit"))return r;
        var t=CircuitTemplates.Calendar[index];
        return r with {Name=CircuitTemplates.VenueNames[index],Track=t.SafetyId,Rules=SimulationVersion.GrandPrix,Laps=FormulaStandard.Laps(length)};
    }
    // Updating the season's next-entry roster does not touch the independent
    // RaceWeekend payload, including a weekend at the qualifying results screen.
    public static void Teams(ChampionshipSeason season,WorldEvolution evolution,CarSpec[] models,int year,int seed){
        if(season?.Teams==null || season.Final!=null)return;
        evolution.Prepare(season,year,seed);
        var seat=EntryOffice.AcquisitionSeat(season.Teams);
        for(int i=0;i<season.Teams.Length;i++){
            var t=season.Teams[i];
            if(t.Specification.GrandPrix && t.Department!=null)continue;
            var department=t.Department??RaceDepartment.Create(i,t.Tier??CompetitionTeams.TierOf(i),seed,year,t.Id==seat?.Id);
            var plan=season.Packages[i];
            int model=Array.FindIndex(models,c=>c.Id==t.Specification.Id);
            if(model<0)continue;
            var drivers=t.Drivers.Select(d=>{
                // Preserve the ordering and style of the existing professional pool.
                static double Band(double v)=>Math.Round(Math.Clamp(.85+(v-.40)*.25,.85,.99),3);
                var profile=d.Talent with {Pace=Band(d.Talent.Pace),Consistency=Band(d.Talent.Consistency),Racecraft=Band(d.Talent.Racecraft),
                    TrainedTyreManagement=Math.Clamp(.62+.36*d.Talent.TyreManagement,.76,.97)};
                if(evolution.Drivers.TryGetValue(d.Talent.Id,out var pro))profile=pro.Fixed??=profile;
                return d with {Talent=profile};
            }).ToArray();
            season.Packages[i]=plan=plan with {Model=model};
            season.Teams[i]=t with {Department=department,Drivers=drivers,Specification=CompetitionTeams.Package(models[model],plan,department.Unit)};
        }
    }
}

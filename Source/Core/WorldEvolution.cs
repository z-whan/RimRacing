using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Integration;

namespace RimRacing.Core;

public sealed record Professional(string Name,DriverProfile Innate,int Born,int RetirementAge) {
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string ChineseName {get;init;}
    public DriverExperience Experience {get;set;}=new();
    public int? Retired {get;set;}
    // F2: the bound world pawn (unique load ID), the year the pawn died, why the driver left mid-season,
    // consecutive days the pawn was unfit to race, and whether the retired pawn was handed back to vanilla clean-up.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string Pawn {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? Died {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string Left {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int UnfitDays {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool Released {get;set;}
    // F2.1: the year the driver left FR without retiring (joined the colony). The career, abilities and history stay.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? Departed {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public DriverProfile Fixed {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? Inactive {get;set;}
    public DriverProfile Effective(int year){
        if(Fixed!=null)return Fixed;
        var profile=Experience.Apply(Innate,null);
        int age=year-Born;
        double ageLoss=Math.Clamp((age-32)*.008,0,.10);
        double earlyGain=Math.Clamp((age-22)*.002,0,.016);
        return profile with {Pace=Math.Clamp(profile.Pace+earlyGain-ageLoss,0,1),
            Consistency=Math.Clamp(profile.Consistency+earlyGain-ageLoss*.45,0,1)};
    }
}
public sealed record AnnualResult(ChampionshipSeason.Standing[] Drivers,ChampionshipSeason.Standing[] Teams,bool Partial){
    public static IEnumerable<ChampionshipSeason.Standing> Champions(ChampionshipSeason.Standing[] table)=>
        table.Where(s=>s.Places.Any(n=>n>0) && s.Points==table[0].Points && s.Places.SequenceEqual(table[0].Places));
}
public sealed record TeamPackage(int Model,bool Power,bool Aero,int Wing){
    internal static TeamPackage Initial(int index)=>new(index%3,index%2==1,index%4>=2,index/3%3);
    // K1 opening packages by rank: big four carry both kits on varied chassis, the FRA bottom team none on RR_A.
    static readonly TeamPackage[] tiered={new(1,true,true,0),new(1,true,true,1),new(1,true,true,1),new(1,true,false,0),
        new(1,true,false,1),new(1,false,false,0),new(0,true,true,0),new(1,true,true,2),new(1,false,true,0),new(0,false,false,0)};
    static readonly TeamPackage[] endurance={
        new(1,true,true,0),new(0,true,true,1),new(2,true,true,0),new(1,true,true,2),
        new(2,true,false,1),new(1,false,false,0),new(0,true,true,0),new(2,false,true,2),
        new(1,false,true,0),new(0,false,false,0)};
    internal static TeamPackage Tiered(int index,bool modern=false){
        var pool=modern?endurance:tiered;
        return pool[index%pool.Length];
    }
    // Fixed development resources (Q26 A): kits are gained and lost at tier rates, independent of results.
    internal TeamPackage Grow(Random random,int tier){
        double gain=tier switch{2=>.60,1=>.20,_=>.10},loss=tier switch{2=>.03,1=>.20,_=>.30};
        var p=this;
        if(random.Next(tier switch{2=>16,1=>8,_=>6})==0)p=p with {Model=(Model+random.Next(1,3))%3};
        if(random.Next(6)==0)p=p with {Wing=(Wing+random.Next(1,3))%3};
        bool Step(bool has)=>has?random.NextDouble()>=loss:random.NextDouble()<gain;
        return p with {Power=Step(p.Power),Aero=Step(p.Aero)};
    }
    internal TeamPackage Develop(Random random)=>random.Next(6) switch{
        0=>new((Model+random.Next(1,3))%3,false,false,0),
        1=>this with {Power=true},2=>this with {Aero=true},
        3=>this with {Wing=(Wing+random.Next(1,3))%3},_=>this};
}
public sealed class WorldEvolution {
    public Dictionary<int,Professional> Drivers {get;set;}=new();
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string,int> Brands {get;set;}
    public int NextDriver {get;set;}=1000000;
    public void Prepare(ChampionshipSeason season,int year,int seed){
        season.Packages??=Enumerable.Range(0,season.Teams.Length).Select(i=>season.Teams[i].Tier!=null?
            TeamPackage.Tiered(i,season.Teams[i].Specification.Endurance):TeamPackage.Initial(i)).ToArray();
        for(int i=0;i<season.Teams.Length;i++){
            var t=season.Teams[i];
            if(t.Department is {Since:0} d)season.Teams[i]=t with {Department=d with {Since=year}};
        }
        foreach(var pilot in season.Teams.SelectMany(t=>t.Drivers)){
            if(pilot.Talent.Id>=DriverMarket.ReserveStart || Drivers.ContainsKey(pilot.Talent.Id))continue;
            var rng=new Random(unchecked(seed*397+pilot.Talent.Id));
            int end=rng.Next(37,44);
            Drivers.Add(pilot.Talent.Id,new(pilot.Name,pilot.Talent,year-rng.Next(20,end),end){Fixed=season.Teams[0].Specification.GrandPrix?pilot.Talent:null});
        }
    }
    Professional Rookie(int id,int seed,Random career,DriverProfile talent,int year,int minAge,int maxAge){
        // Keep the original two name draws in the career stream for old saves and paired simulations.
        career.Next(16);career.Next(16);
        var name=DriverNames.Pick(seed,id,Drivers.Values);
        return new Professional(name.Name,talent,year-career.Next(minAge,maxAge),career.Next(37,44)){ChineseName=name.Chinese};
    }
    internal RivalDriver Prospect(int year,int seed){
        int id=NextDriver++;
        var r=Paddock.Draw(seed,year,id.ToString(System.Globalization.CultureInfo.InvariantCulture),"academy");
        var raw=DriverTalent.Professional(id,seed);
        var first=raw with {Pace=raw.Pace-.018,Consistency=raw.Consistency-.012,Racecraft=raw.Racecraft-.02,
            TrainedTyreManagement=raw.TyreManagement-.012};
        var pro=Rookie(id,seed,r,first,year,18,23);
        pro.Fixed=first;Drivers.Add(id,pro);
        return new(pro.Name,first);
    }
    // F2 (Q24 A): a driver who died or stayed unfit leaves the open season; a new professional takes the seat from the next round.
    // Results already raced stay with the departed driver. Returns the new driver, or null when the seat is not on this roster.
    public const string Joined="Joined";
    public RivalDriver Substitute(ChampionshipSeason season,string teamId,int talentId,int year,int seed,string reason){
        int i=Array.FindIndex(season.Teams,t=>t.Id==teamId);
        if(i<0 || season.Final!=null)return null;
        var team=season.Teams[i];int slot=Array.FindIndex(team.Drivers,d=>d.Talent.Id==talentId);
        if(slot<0)return null;
        // F2.1: a driver who joins the colony leaves the team but does not retire.
        if(Drivers.TryGetValue(talentId,out var gone)){if(reason==Joined)gone.Departed??=year;else gone.Retired??=year;gone.Left=reason;}
        var rng=new Random(unchecked(seed*991+year*31+talentId));
        int id=NextDriver++;
        var pro=Rookie(id,seed,rng,DriverTalent.Generate(id,seed),year,20,26);
        if(team.Specification.GrandPrix)pro.Fixed=DriverTalent.Professional(id,seed);
        Drivers.Add(id,pro);
        var pair=team.Drivers.ToArray();pair[slot]=new(pro.Name,pro.Effective(year));
        season.Teams=season.Teams.Select((t,k)=>k==i?t with {Drivers=pair}:t).ToArray();
        return pair[slot];
    }
    public ChampionshipSeason Close(int year,int seed,ChampionshipSeason old,CalendarRound[] rounds,FinishRow[] archive,CarSpec[] chassis,bool successorExists=false,DriverMarket market=null,FactionInfo[] investors=null){
        if(old.Final!=null || old.Due(rounds,60)!=null)return null;
        Prepare(old,year,seed);
        foreach(var r in rounds)if(!old.Decisions.ContainsKey(r.Id))old.Decisions[r.Id]=r.Home?"NotHeld":"Skipped";
        var rows=archive.Where(r=>r.Meeting==MeetingType.FraGrandPrix && old.Decisions.GetValueOrDefault(r.EventId)=="Complete").ToArray();
        var final=new AnnualResult(old.Table(rows,false),TeamLineage.Attribute(old.Table(rows,true),rows),rounds.Any(r=>old.Decisions[r.Id]!="Complete"));
        var lengths=new Dictionary<string,double>();
        foreach(var row in rows){
            if(!Drivers.TryGetValue(row.DriverId,out var driver))continue;
            // Colony pawns get mileage from ColonyDrivers at the flag. A paid
            // professional has no colony pawn, so keep their official odometer here.
            if(row.TeamId==old.Admission?.Application.Team &&
               market?.Contracts.Any(c=>c.Year==year && c.Activated && c.Driver.Id==row.DriverId &&
                   c.Driver.Key==row.CompetitorKey)!=true)continue;
            double length=0;
            if(!row.PracticeMetres.HasValue || !row.RaceMetres.HasValue){
                var track=rounds.First(r=>r.Id==row.EventId).Track;
                if(!lengths.TryGetValue(track,out length))lengths[track]=length=ChampionshipTracks.Build(track).Track.Length;
            }
            // Old rows prove at least one valid qualifying lap when a best exists.
            // Keep an odometer for profiles. Fixed professionals never apply it to ability.
            driver.Experience.LogProfessional(row.Circuit??row.EventId,
                row.PracticeMetres??(row.QualifyingBest.HasValue?(long)Math.Round(length):0),
                row.RaceMetres??(long)Math.Round(length*(row.CompletedLaps??0)));
        }
        if(successorExists){old.Final=final;return null;} // Keep an existing 8B.1 roster frozen.
        var seat=EntryOffice.AcquisitionSeat(old.Teams);
        var next=new ChampionshipSeason{FirstDay=1,Teams=new RivalTeam[old.Teams.Length],Packages=new TeamPackage[old.Teams.Length],Applicants=old.Applicants?.ToArray(),AgencyJoined=old.AgencyJoined};
        for(int i=0;i<old.Teams.Length;i++){
            var team=market?.Returned(old.Teams[i],year)??old.Teams[i];var previous=old.Packages[i];
            var rng=new Random(unchecked(seed*397+year*997+i*53));
            var department=team.Department;
            bool modern=chassis[0].Version>=SimulationVersion.GrandPrix;
            bool acquisition=team.Id==seat?.Id;
            TeamPackage package;
            if(modern && !acquisition){
                department??=RaceDepartment.Create(i,team.Tier??1,seed,year,false);
                (department,package)=Paddock.Invest(team with {Department=department},previous,seed,year,final,Brands??=new(),old,rows);
            }else{
                package=team.Tier is int tier?previous.Grow(rng,tier):previous.Develop(rng);
                if(modern){
                    department??=RaceDepartment.Create(i,team.Tier??1,seed,year,true);
                    int income=final.Teams.Any(s=>s.Id==team.Id)?Motorsport.Prize(year,final,team.Id)?.Total??500:900;
                    department=department.Renew(year+1,seed,i,income,true);
                }
            }
            next.Packages[i]=package;
            var cars=package.Model==previous.Model?team.Cars:Enumerable.Range(0,2).Select(j=>new RivalCar($"{team.Id}-{year+1}-{j+1}")).ToArray();
            // Keep all incumbents in their original slots until the entire active field is ready to negotiate.
            bool review=modern && !acquisition && department?.Development?.Accounts.Year==year;
            var pair=team.Drivers.ToArray();
            for(int j=0;!review && j<2;j++){
                var driver=Drivers[team.Drivers[j].Talent.Id];
                if(year+1-driver.Born>=driver.RetirementAge && market?.Protected(driver.Innate.Id,year+1)!=true){
                    driver.Retired=year+1;
                    DriverProfile Scout(int value)=>chassis[0].Version>=SimulationVersion.GrandPrix?DriverTalent.Professional(value,seed):DriverTalent.Generate(value,seed);
                    int id=NextDriver++;var talent=Scout(id);
                    // Tiered teams scout: big four take the best of three prospects, back-of-grid teams the weaker of two.
                    if(team.Tier is int scout && scout!=1){
                        var prospects=Enumerable.Range(0,scout==2?3:2).Select(k=>k==0?talent:Scout(NextDriver++)).ToArray();
                        var pick=scout==2?prospects.OrderByDescending(CompetitionTeams.Score).First():prospects.OrderBy(CompetitionTeams.Score).First();
                        talent=pick;id=pick.Id;
                    }
                    driver=Rookie(id,seed,rng,talent,year+1,18,23);
                    if(chassis[0].Version>=SimulationVersion.GrandPrix)driver.Fixed=talent;
                    Drivers.Add(id,driver);
                }
                pair[j]=new(driver.Name,driver.Effective(year+1)){Deal=pair[j].Talent.Id==driver.Innate.Id?pair[j].Deal:null};
            }
            var spec=CarDevelopment.Compose(chassis[package.Model],package.Power,package.Aero,(WingSetup)package.Wing,1);
            next.Teams[i]=team with {Drivers=pair,Cars=cars,Department=department,Specification=department==null?
                FrozenCar.From(spec):CompetitionTeams.Package(chassis[package.Model],package,department.Unit)};
        }
        if(chassis[0].Version>=SimulationVersion.GrandPrix){
            if(investors!=null && next.Teams.All(t=>t.Owner!=null))
                OwnershipMarket.Review(next,year+1,seed,seat?.Id,investors,chassis,Brands);
            TechnicalMarket.Recruit(next.Teams,year+1,seed,seat?.Id);
            DriverAppointments.Recruit(this,next,year+1,seed,seat?.Id,market,rows);
        }
        old.Final=final;return next;
    }
}

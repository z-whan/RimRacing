using System;
using System.Linq;

namespace RimRacing.Core;

public sealed record RivalDriver(string Name,DriverProfile Talent){
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DriverDeal Deal {get;init;}
}
public sealed record RivalCar(string Id);
public sealed record RivalTeam(string Id,string Name,string Code,int Color,FrozenCar Specification,RivalDriver[] Drivers,RivalCar[] Cars){
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public RaceDepartment Department {get;init;}
    // Null on teams saved before faction ownership existed; "fra" or a faction load ID afterwards.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string Owner {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string OwnerDef {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string BrandId {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string Investor {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string PaintKey {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public TeamBoard Board {get;init;}
    // K1 development resources: 2 high (big four), 1 midfield, 0 back of the grid. Null keeps the uniform pre-K1 evolution.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? Tier {get;init;}
}

public static class CompetitionTeams
{
    public static RivalTeam[] Create(CarSpec[] chassis,int worldSeed){
        var names=new[]{"Copper Kite","Sundial Works","Brine Harbor","Cinder Vale","Tern River","Prism Orchard","Moon Fern","North Spindle","Frost Quay","Ochre Mill"};
        var codes=new[]{"CPK","SUN","BRH","CIV","TER","PRO","MFR","NSP","FRQ","OCM"};
        var colors=new[]{0xcb8244,0xf1c332,0x2176ac,0xc6484e,0x398a71,0xb86baa,0x899b47,0x786ab0,0x78bbcd,0x996640};
        var drivers=new[]{"Edda Marr","Orin Pell","Ines Tor","Ari Kest","Luma Reeve","Nilo Serr","Esme Bell","Teo Venn","Uma Keel","Remi Hall","Iris Dane","Kato Vale","Mira Holt","Sela Foss","Lio Bram","Ada Wren","Eno Moss","Rhea Tess","Juno Lark","Oli Beck"};
        var teams=new RivalTeam[names.Length];
        for(int i=0;i<teams.Length;i++){
            var setup=(WingSetup)(i/3%3);
            var spec=FrozenCar.From(CarDevelopment.Compose(chassis[i%chassis.Length],i%2==1,i%4>=2,setup,1));
            var pair=new RivalDriver[2];var cars=new RivalCar[2];
            for(int j=0;j<2;j++){
                int index=i*2+j;
                pair[j]=new(drivers[index],chassis[0].Version>=SimulationVersion.GrandPrix?DriverTalent.Professional(100+index,worldSeed):DriverTalent.Generate(100+index,worldSeed));
                cars[j]=new("rr-chassis-"+(300+index));
            }
            teams[i]=new("rr-team-"+(10+i),names[i],codes[i],colors[i],spec,pair,cars);
        }
        return teams;
    }
    public static int TierOf(int rank)=>rank<=3?2:rank>=9?0:1;
    internal static double Score(DriverProfile d)=>.6*d.Pace+.2*d.Consistency+.2*d.Racecraft;
    // K1 opening grid for new worlds: index = strength rank. Same IDs, names, colours and driver identities as Create;
    // talents are dealt by rank (two of the five best drivers start in midfield teams) and packages follow TeamPackage.Tiered.
    public static RivalTeam[] Tiered(CarSpec[] chassis,int worldSeed){
        var teams=Create(chassis,worldSeed);
        for(int i=0;i<teams.Length;i++)teams[i]=teams[i] with {Tier=TierOf(i)};
        var seat=EntryOffice.AcquisitionSeat(teams);
        var pool=teams.SelectMany(t=>t.Drivers).OrderByDescending(d=>Score(d.Talent)).ThenBy(d=>d.Talent.Id).ToList();
        var rng=new Random(unchecked(worldSeed*7919+17));
        var stars=pool.Take(5).OrderBy(_=>rng.Next()).Take(2).ToList();
        var rest=pool.Except(stars).ToList();
        var big=rest.Take(8).OrderBy(_=>rng.Next()).ToList();
        var bottom=rest.Skip(rest.Count-2).ToList();
        var mid=stars.Concat(rest.Skip(8).Take(rest.Count-10)).OrderBy(_=>rng.Next()).ToList();
        var result=new RivalTeam[teams.Length];
        for(int i=0;i<teams.Length;i++){
            var source=i<=3?big:i>=9?bottom:mid;
            var pair=new[]{source[0],source[1]};source.RemoveRange(0,2);
            var package=TeamPackage.Tiered(i,chassis[0].Version>=SimulationVersion.Endurance);
            var spec=FrozenCar.From(CarDevelopment.Compose(chassis[package.Model],package.Power,package.Aero,(WingSetup)package.Wing,1));
            var dept=chassis[0].Version>=SimulationVersion.GrandPrix?RaceDepartment.Create(i,TierOf(i),worldSeed,0,teams[i].Id==seat?.Id):null;
            if(dept!=null)spec=Package(chassis[package.Model],package,dept.Unit);
            result[i]=teams[i] with {Drivers=pair,Specification=spec,Department=dept};
        }
        return result;
    }
    internal static FrozenCar Package(CarSpec chassis,TeamPackage package,int unit){
        var setup=(WingSetup)package.Wing;
        if(CarDevelopment.PhysicalPackage(chassis.Version)){
            var parts=CarDevelopment.RivalParts(chassis.Id,package.Aero,setup);
            return FrozenCar.From(CarDevelopment.Compose(chassis,unit,parts.Front,parts.Rear,false,WingSetup.Balanced,1));
        }
        var car=CarDevelopment.Compose(chassis,true,package.Aero,setup,1);
        double ratio=Engineering.Power(unit)/Engineering.Power(3);
        return FrozenCar.From(car with {WheelPower=car.WheelPower*ratio,DriveForce=car.DriveForce*ratio});
    }
    internal static CarSpec RaceCar(RivalTeam t,SimulationVersion version,CircuitTraits traits){
        var car=t.Specification.Thaw(version);
        return version>=SimulationVersion.GrandPrix && t.Department!=null?t.Department.Prepare(car,traits):car;
    }
    public static RivalTeam[] Select(RivalTeam[] registry,int field,int seed){
        if(field<2 || field%2!=0 || field/2>registry.Length+1)throw new ArgumentOutOfRangeException(nameof(field));
        var teams=registry.ToArray();new Random(seed).Shuffle(teams);
        return teams.Take(field/2-1).ToArray();
    }
    public static RaceWeekend Weekend(TrafficCourse track,RivalTeam[] registry,CarSpec sprint,CarSpec[] player,int count,int laps,int seed,string eventId){
        var teams=Select(registry,count,seed);
        var traits=CircuitTraits.Measure(track.Track);
        var bases=new[]{sprint}.Concat(teams.Select(t=>RaceCar(t,sprint.Version,traits))).ToArray();
        var w=new RaceWeekend(track,bases,count,laps,seed,eventId,assetSpecs:player);
        foreach(var car in w.Run.Cars){
            var seat=w.Data.Seats[car.Id];
            if(seat.TeamOrder==0)continue;
            int slot=seat.Driver.Id%2;
            var team=teams[seat.TeamOrder-1];
            var pilot=team.Drivers[slot];
            seat.TeamId=team.Id;seat.TeamName=team.Name;seat.TeamCode=team.Code;seat.TeamColor=team.Color;seat.Origin=team.Origin();
            seat.VehicleId=team.Cars[slot].Id;seat.Driver=pilot.Talent;seat.DriverLabel=pilot.Name;
            seat.CompetitorKey="rr-driver-"+pilot.Talent.Id;
            car.Driver=DriverState.Start(pilot.Talent,w.Run.Seed);
        }
        return w;
    }
}

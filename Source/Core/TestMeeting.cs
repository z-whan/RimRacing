using System;
using System.Linq;

namespace RimRacing.Core;

// Only a deliberately created standalone quick pack carries these switches.
public sealed record TestRaceRules(bool SessionNoise=false,bool ShortNoise=false,bool UniformStart=true,
    bool FreezeWear=true,bool AutoPit=false,Compound Tyre=Compound.Medium,bool Slipstream=false,
    bool DirtyAir=false,bool BlueFlags=false);

public sealed record TestGridSeat(int Driver,int Model,double Pace,double Consistency,double Racecraft,
    double Aggression,double TyreManagement){
    public DriverProfile Profile(){
        var profile=new DriverProfile(Driver,Pace/100,Consistency/100,Racecraft/100,Aggression/100){
            TrainedTyreManagement=TyreManagement/100};
        if(!profile.Valid())throw new ArgumentException("Driver values must be 0–100");
        return profile;
    }
    public static TestGridSeat From(DriverProfile p,int model)=>new(p.Id,model,100*p.Pace,100*p.Consistency,
        100*p.Racecraft,100*p.Aggression,100*p.TyreManagement);
}
public sealed record TestMeeting(int Seed,int Laps,CarSpec[] Models,TestGridSeat[] Grid,TestRaceRules Rules){
    public PackRace Start(TrafficCourse course){
        if(Rules==null || !Enum.IsDefined(Rules.Tyre) || Models==null || Models.Length is <1 or >20 ||
            Models.Any(m=>m==null || m.Version<SimulationVersion.PitMerge) ||
            Grid==null || Grid.Length<2 || Grid.Length>Math.Min(20,course.Slots.Count) || Laps is <1 or >100 ||
            Grid.Any(s=>s==null || s.Model<0 || s.Model>=Models.Length) ||
            Grid.Select(s=>s.Driver).Distinct().Count()!=Grid.Length)throw new ArgumentException("Invalid test grid or distance");
        var race=new PackRace(course,(CarSpec[])Models.Clone(),Grid.Length,Laps,Seed);
        race.ConfigureTest(this);
        return race;
    }
}
public sealed partial class PackRace {
    public TestRaceRules TestRules {get;private set;}
    private WeekendSeat[] testSeats;
    internal void ConfigureTest(TestMeeting meeting){
        TestRules=meeting.Rules;
        if(TestRules.AutoPit)testSeats=new WeekendSeat[Cars.Length];
        foreach(var c in Cars){
            var seat=meeting.Grid[c.Id];
            c.Model=seat.Model;c.Driver=DriverState.Start(seat.Profile(),Seed);
            c.Launch=TestRules.UniformStart?12:c.Driver.ReactionTicks(c.Launch);
            c.Tyre=TyreSet.Fresh(Version,TestRules.Tyre);c.Stints=new(){TestRules.Tyre};
            c.GateTimes=new double[3*Laps+1];
            if(testSeats!=null)testSeats[c.Id]=new(){Model=c.Model,Driver=c.Driver.Profile,LapSeconds=StrategyLap(c.Model)};
        }
    }
}

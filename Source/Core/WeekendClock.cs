namespace RimRacing.Core;

// The round keeps its original schedule even when it hasn't opened yet.
internal readonly record struct RaceDay(int BoardingHour,int FlightHours){
    internal const int HourTicks=2500;
    internal int PreparationHour=>BoardingHour+FlightHours+1;
    internal int OutboundTicks=>FlightHours*HourTicks;
    internal static RaceDay For(SimulationVersion? version)=>
        version>=SimulationVersion.Endurance?new(6,1):new(7,2);
}

// Odometers, service notifications and powertrain filters consume each
// physical sample. This observer is optional and has no say over the clock.
internal interface IWeekendObserver {
    void BeforeStep(RaceWeekend weekend);
    void AfterStep(RaceWeekend weekend,int before);
}

public sealed partial class RaceWeekend {
    internal bool Accelerated=>Data.Simulation>=SimulationVersion.Endurance &&
        Data.Meeting==MeetingType.FraGrandPrix && Data.Phase==WeekendPhase.Race && !Holding && !Data.Control.Red;

    // Run.Ticks is authoritative across save/load. Expose the ceiling of
    // 5*n/4 steps after n colony ticks, so the renderer can interpolate
    // between two committed poses without predicting any future movement.
    internal static double RenderFraction(int steps)=>(steps%5) switch {2=>.25,3=>.50,4=>.75,_=>1};
    internal int AdvanceTick(IWeekendObserver observer=null){
        int budget=Accelerated && Run.Ticks%5==0?2:1;
        int start=Run.Ticks;
        for(int i=0;i<budget && Active;i++){
            int before=Run.Ticks;
            observer?.BeforeStep(this);
            Step();
            observer?.AfterStep(this,before);
            if(Run.Ticks==before || Data.Control.Red)break;
        }
        return Run.Ticks-start;
    }
}

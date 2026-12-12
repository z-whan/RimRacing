using RimRacing.Core;
using Verse;
namespace RimRacing.Integration;
public sealed partial class RaceManager {
    PackRace sampledRace;
    CarTelemetry[] samples;
    // Position is in map cells, speed in m/s. Reads never advance the presentation clock.
    public bool TryTelemetry(int slot,out CarTelemetry value){
        value=default;
        if(sampledRace!=Pack || samples==null || (uint)slot>=samples.Length)return false;
        value=samples[slot];return true;
    }
    internal void SampleTelemetry(){
        var race=Pack;
        if(race!=sampledRace){
            sampledRace=race;samples=race==null?null:new CarTelemetry[race.Cars.Length];
            if(race!=null)race.LiveInputs=new DriverInputs[samples.Length];
        }
        if(race==null)return;
        var w=Weekend;var origin=RaceOrigin;
        foreach(var c in race.Cars){
            var seat=w?.Data.Seats[c.Id];
            var state=w?.Data.Phase==WeekendPhase.Grid?MotorState.Launch:
                w?.Data.Control.Red==true?MotorState.Red:w?.Holding==true?MotorState.Launch:
                seat?.Status is EntryStatus.Retired or EntryStatus.Aborted or EntryStatus.DNS or EntryStatus.Timeout?MotorState.Retired:
                c.Inactive?MotorState.Finished:w?.Data.Phase==WeekendPhase.Preparation || race.Ticks<c.Launch?MotorState.Idle:
                c.Reversing?MotorState.Reverse:c.Pit>=PitPhase.Inbound?MotorState.Pit:MotorState.Racing;
            var input=state is MotorState.Racing or MotorState.Pit?race.LiveInputs[c.Id]:default;
            double speed=state is MotorState.Racing or MotorState.Reverse or MotorState.Pit?c.Speed:0;
            samples[c.Id]=VirtualPowertrain.Step(samples[c.Id],c.Pose.P+new V(origin.x,origin.z),speed,race.Models[c.Model],input,state);
        }
    }
}

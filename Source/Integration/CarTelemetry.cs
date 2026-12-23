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
            if(renderRace!=race)renderRace=null;
            sampledRace=race;samples=race==null?null:new CarTelemetry[race.Cars.Length];
            if(race!=null)race.LiveInputs=new DriverInputs[samples.Length];
        }
        if(race==null)return;
        var w=Weekend;var origin=RaceOrigin;
        foreach(var c in race.Cars)
            samples[c.Id]=Cooling && cooldown.Out(c.Id)?VirtualPowertrain.Step(samples[c.Id],cooldown.Car(c.Id).Pose.P+new V(origin.x,origin.z),
                cooldown.Car(c.Id).Speed,race.Models[c.Model],cooldown.Inputs(c.Id),MotorState.Racing):VirtualPowertrain.Sample(samples[c.Id],race,c,w,new V(origin.x,origin.z));
    }
}

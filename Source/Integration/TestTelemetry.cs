using System;
using System.IO;
using RimRacing.Core;
using Verse;

namespace RimRacing.Integration;

internal sealed class TestTelemetry : IDisposable {
    readonly StreamWriter cars,laps,events;
    readonly int[] lastLap;
    readonly PackRace race;
    internal static TestTelemetry Open(PackRace race,string config){
        var dir=Path.Combine(GenFilePaths.SaveDataFolderPath,"RimRacingTests",Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir,"meeting.json"),config);
        return new TestTelemetry(race,dir);
    }
    TestTelemetry(PackRace r,string dir){
        race=r;lastLap=new int[r.Cars.Length];
        cars=File.CreateText(Path.Combine(dir,"cars.csv"));laps=File.CreateText(Path.Combine(dir,"laps.csv"));
        events=File.CreateText(Path.Combine(dir,"events.csv"));
        cars.WriteLine("tick,seat,driver,rank,station_m,speed_mps,gap_m,drag_reduction,downforce_reduction,blue_for");
        laps.WriteLine("tick,seat,driver,lap,rank,gate_s");
        events.WriteLine("tick,seat,rival,event,candidate,reason");
        r.Diagnostics=new(){Decision=d=>events.WriteLine(FormattableString.Invariant($"{d.Tick},{d.Car},{d.Rival},{d.Planner},{d.Candidate},{d.Reason}")),
            PassPair=(tick,a,b,lap)=>events.WriteLine($"{tick},{a},{b},{(lap?(r.Cars[a].S>r.Cars[b].S?"lap-pass":"unlap"):"rank-pass")},,"),
            PitEvent=(t,c,e,o)=>events.WriteLine($"{t},{c},{o},{e},,")};
        foreach(var c in r.Cars)lastLap[c.Id]=c.Laps;
    }
    internal void Sample(PackRace r){
        bool sample=r.Ticks%60==0;
        if(!sample && !Array.Exists(r.Cars,c=>c.Laps!=lastLap[c.Id]))return;
        int rank=0;double previous=0;
        foreach(var c in r.Order()){
            rank++;
            if(sample)cars.WriteLine(FormattableString.Invariant($"{r.Ticks},{c.Id},{c.Driver.Profile.Id},{rank},{c.S:F5},{c.Speed:F5},{(rank==1?0:previous-c.S):F5},{c.Air.DragLoss:F6},{c.Air.DownforceLoss:F6},{c.BlueFor}"));
            if(c.Laps>lastLap[c.Id]){
                laps.WriteLine(FormattableString.Invariant($"{r.Ticks},{c.Id},{c.Driver.Profile.Id},{c.Laps},{rank},{c.GateTimes[c.Laps*3]:F7}"));
                lastLap[c.Id]=c.Laps;
            }
            previous=c.S;
        }
        if(r.Ticks%600==0){cars.Flush();laps.Flush();events.Flush();}
    }
    public void Dispose(){race.Diagnostics=null;cars.Dispose();laps.Dispose();events.Dispose();}
}


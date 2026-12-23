using System;
using System.Linq;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

public enum MarshalFlag { Green, Yellow, Red, Finished }

public sealed class RaceControl {
    public bool Occupied {get;set;}
    public int ClearanceCar {get;set;}=-1;
    public int ClearanceTicks {get;set;}
    public int RedClear {get;set;}
    public int Restart {get;set;}
    public int[] SectorHold {get;set;}=new int[3];
    // Policy 10. Clearances closer together than this belong to one incident.
    internal const int CooldownTicks=3600;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int IncidentCooldown {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public int IncidentReturns {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)] public bool IncidentRetired {get;set;}
    public bool Red=>Occupied || ClearanceCar>=0 || RedClear>0;
    internal bool Caution=>Restart>0 || SectorHold[0]>0 || SectorHold[1]>0 || SectorHold[2]>0;
    public MarshalFlag Flag=>Red?MarshalFlag.Red:Caution?MarshalFlag.Yellow:MarshalFlag.Green;

    internal bool Hold(RaceWeekend w){
        if(!Red)return false;
        if(ClearanceCar>=0 && ++ClearanceTicks>=180){
            if(w.Run.WeekendPolicy>=10)w.Run.ClearIncident(w,ClearanceCar);
            else{
                w.Run.Diagnostics?.PitEvent?.Invoke(w.Run.Ticks,ClearanceCar,"controlled retirement",-1);
                w.Retire(ClearanceCar);
            }
            ClearanceCar=-1;ClearanceTicks=0;
        }
        if(Occupied || ClearanceCar>=0)RedClear=60;
        else if(--RedClear==0)Restart=120;
        return true;
    }
    internal void Observe(RaceWeekend w){
        var run=w.Run;
        for(int i=0;i<3;i++)if(SectorHold[i]>0)SectorHold[i]--;
        if(Restart>0)Restart--;
        if(IncidentCooldown>0 && --IncidentCooldown==0){IncidentReturns=0;IncidentRetired=false;}
        if(run.Version>=SimulationVersion.PitLane2){run.ObserveIncidents(w);return;}
        foreach(var c in run.Cars){
            if(c.Inactive || c.Pit>=PitPhase.Inbound || run.Ticks<c.Launch+120){c.IncidentTicks=0;continue;}
            bool abnormal=c.Realigning || c.Reversing ||
                (c.Wait>=90 || c.Recovering && c.Speed<2) && !run.WaitingForTraffic(c);
            if(!abnormal){
                if(++c.MarshalClean>=48)c.IncidentTicks=0;
                c.MarshalClean=Math.Min(48,c.MarshalClean);continue;
            }
            c.MarshalClean=0;
            if(c.IncidentTicks==0 || c.S>c.IncidentOrigin+6){c.IncidentOrigin=c.S;c.IncidentTicks=0;}
            if(++c.IncidentTicks<90)continue;
            SectorHold[Sector(c.S,run.Course.Track.Length)]=120;
            if(c.IncidentTicks>=720 && c.Speed<1 && run.QueuedBehind(c)>=2){
                ClearanceCar=c.Id;RedClear=60;return;
            }
            if(c.IncidentTicks>=1800)w.Retire(c.Id);
        }
    }
    internal static int Sector(double s,double length)=>Math.Min(2,(int)(((s%length+length)%length)*3/length));
    internal double Distance(double s,double length){
        if(Restart>0)return 0;
        int i=Sector(s,length);
        if(SectorHold[i]>0)return 0;
        double station=(s%length+length)%length;
        for(int d=1;d<3;d++)if(SectorHold[(i+d)%3]>0)return (i+d)*length/3-station;
        return double.PositiveInfinity;
    }
}

public sealed partial class PackRace {
    internal RaceControl Marshal;
    internal bool WaitingForTraffic(RaceEntry c)=>!Qualifying && Space(c,c.Lane(c.S),0).Ahead<Course.Track.BodyLength+6;
    internal int QueuedBehind(RaceEntry c)=>Qualifying?0:Cars.Count(o=>o!=c && !o.Inactive && o.Pit<PitPhase.Inbound && o.Speed<1 &&
        TrafficGap(o,c)>0 && TrafficGap(o,c)<14 && (o.Pose.P-c.Pose.P).Norm<14);
    private double YellowDistance(RaceEntry c)=>Marshal?.Distance(c.S,Course.Track.Length)??double.PositiveInfinity;
}

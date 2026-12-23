using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace RimRacing.Core;

public enum WeekendPhase { Preparation, Qualifying, QualifyingResults, Grid, Race, Complete, Aborted }
public enum EntryStatus { Running, Finished, Lapped, Retired, Timeout, Aborted, DNS }
public sealed record TimedLap(int Number,double Start,double End,bool Valid){
    public double Seconds=>End-Start;
}
public sealed class WeekendSeat
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public DriverProfile Permanent {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public int? GridDraw {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public double? QualifyingLearning {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public double? RaceLearning {get;set;}
    // R2: the seat lost its car or driver; it takes no part in sessions that have not started.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool Withdrawn {get;set;}
    public DriverProfile Driver {get;set;}
    public int Model {get;set;}
    public int? TeamModel {get;set;}
    [System.Text.Json.Serialization.JsonIgnore] public int TeamOrder=>TeamModel??Model;
    public string VehicleId {get;set;}
    public string TeamId {get;set;}
    public string TeamName {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public TeamOrigin Origin {get;set;}
    public string TeamCode {get;set;}
    public int? TeamColor {get;set;}
    public string DriverLabel {get;set;}
    public string CompetitorKey {get;set;}
    public bool Automatic {get;set;}
    public double LapSeconds {get;set;}
    public double WearLoad {get;set;}
    public Compound StartingTyre {get;set;}
    // A pre-existing manual entry starts on its nominated set. Choosing
    // a different opening tyre never takes pit calls away from the team.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? FixedStart {get;set;}
    internal bool Prescribed=>FixedStart??!Automatic;
    public int PaintIndex {get;set;}
    public int Grid {get;set;}
    public List<TimedLap> Qualifying {get;set;}=new();
    public List<TimedLap> Race {get;set;}=new();
    public EntryStatus QualifyingStatus {get;set;}
    public EntryStatus Status {get;set;}
    public bool Dirty {get;set;}
    public int Contacts {get;set;}
    public double Flag {get;set;}=-1;
    public TimedLap Best(bool qualifying)=>(qualifying?Qualifying:Race)
        .Where(l=>l.Valid).OrderBy(l=>l.Seconds).ThenBy(l=>l.End).FirstOrDefault();
}

public sealed record FrozenCar(string Id,long[] Bits)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool LoadedBraking {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int GearTrim {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool HalfBrake {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int Crew {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int StrategyBias {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int ScrubPercent {get;init;}
    // This identifies the chassis generation for a future entry only.
    // Resuming a weekend always reads the exact bits with its frozen rules.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Endurance {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool GrandPrix {get;init;}
    [System.Text.Json.Serialization.JsonIgnore] public SimulationVersion Generation=>GrandPrix?SimulationVersion.GrandPrix:Endurance?SimulationVersion.Endurance:SimulationVersion.RaceDynamics;
    public static FrozenCar From(CarSpec car){
        var values=new[]{car.Mass,car.MaximumSpeed,car.DriveForce,car.BrakeForce,
        car.LateralGrip,car.Drag,car.Downforce,car.MaxYawRate};
        return new(car.Id,(car.Legacy ? values.AsEnumerable() : values.Append(car.WheelPower)).Select(BitConverter.DoubleToInt64Bits).ToArray()){
            Crew=car.Crew,StrategyBias=car.StrategyBias,ScrubPercent=car.ScrubPercent,LoadedBraking=car.LoadedBraking,
            GearTrim=car.GearTrim,HalfBrake=car.HalfBrake,
            Endurance=car.Version>=SimulationVersion.Endurance,GrandPrix=car.Version>=SimulationVersion.GrandPrix};
    }
    public CarSpec Thaw()=>Thaw(Generation);
    public CarSpec Thaw(SimulationVersion version){
        if((LoadedBraking || GearTrim!=0 || HalfBrake) && version<SimulationVersion.GrandPrix ||
            GearTrim is <-2 or >2 || HalfBrake && !LoadedBraking)throw new InvalidDataException("Invalid trim for frozen chassis");
        if(Bits==null || Bits.Length!=8 && (version==SimulationVersion.Legacy || Bits.Length!=9))throw new InvalidDataException("Invalid frozen chassis");
        var v=Bits.Select(BitConverter.Int64BitsToDouble).ToArray();
        var car=new CarSpec(Id,v[0],v[1],v[2],v[3],v[4],v[5],v[6],v[7]){Version=version,Crew=Crew,StrategyBias=StrategyBias,ScrubPercent=ScrubPercent,LoadedBraking=LoadedBraking,
            GearTrim=GearTrim,HalfBrake=HalfBrake};
        if(v.Length==9)car=car with {WheelPower=v[8]};
        else if(version!=SimulationVersion.Legacy){
            // S0 persisted the configured (possibly upgraded) force and drag.
            // Migrate their ratios independently using the homologation at the S1 boundary.
            (double Force,double Power,double DragRatio) stock=Id switch {
                "RR_A"=>(5900,90000,2.6), "RR_B"=>(5250,63000,3.8/1.8), "RR_C"=>(8500,76000,3.25/1.55),
                _=>default
            };
            if(stock.Force>0)car=car with {WheelPower=stock.Power*(car.DriveForce/stock.Force),Drag=car.Drag*stock.DragRatio};
        }
        car.Validate(1);return car;
    }
}

public enum MeetingType { Legacy, Club, Open, FraGrandPrix, TimeTrial }
public sealed class WeekendData
{
    public int Version {get;set;}=1;
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public SimulationVersion Simulation {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string Checksum {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int PolicyVersion {get;set;}
    public long TrackVersion {get;set;}
    public string EventId {get;set;}
    public int Seed {get;set;}
    public int RaceLaps {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int Rain {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int Water {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int WaterClock {get;set;}
    public int SignalElapsed {get;set;}
    public int FirstLightAt {get;set;}
    public int ReleaseAt {get;set;}
    public double GridOrigin {get;set;}
    public RaceControl Control {get;set;}=new();
    // Policy 11. The referee's log of the race. For reading only.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public Stewards Stewards {get;set;}
    public MeetingType Meeting {get;set;}
    public int QualifyingTicks {get;set;}
    public int QualifyingLimit {get;set;}
    public bool UseTyres {get;set;}
    public bool RaceSession {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public int Promotion {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] public bool Advertised {get;set;}
    public WeekendPhase Phase {get;set;}
    public FrozenCar[] Chassis {get;set;}
    [System.Text.Json.Serialization.JsonIgnore] public CarSpec[] Models {get;set;}
    public WeekendSeat[] Seats {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string,string> BayOwners {get;set;}
    public string Motion {get;set;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] public string Film {get;set;}
}

// One weekend owns one fixed entry list and at most one fixed-step session.
public sealed partial class RaceWeekend
{
    private const int QualifyingReleaseTicks=90;
    // The sporting policy is frozen separately from the layout and car physics.
    // Policy 1 covers the previous S9 planner. Policy 2 protects signalled pit
    // entries and preserves braking authority when correcting an outside line.
    // Policy 3 reserves braking on a loaded flank and reviews no-stop pace.
    // Policy 4 accounts for pit approach line lengths and paired switchbacks.
    // Policy 5 separates pace from reliability, with two correlated flying laps.
    // Policy 6 reviews opening stints and checks fast cars approaching a lane change.
    // Policy 7 lets a pit exit join beside main traffic at side-by-side clearance.
    // Policy 8 races on lines beside the rival, covers the inside and may brake late.
    // Policy 9 trusts a leader with an open road to keep rolling through its corners,
    // and does not move across a car arriving fast on the wanted line.
    // Policy 10 slows a car to the pace of the one it runs into, and puts a stranded car
    // back on the line instead of retiring it. One incident retires one car at most.
    // Policy 11 has drivers keep the sporting rules: no change of line under braking, one
    // defensive move per attack, and room for a rival who is entitled to it.
    internal const int CurrentPolicy=11;
    public WeekendData Data {get;}
    public PackRace Run {get;private set;}
    // The replay of an official Grand Prix in the making. The race never reads it.
    public RaceFilm Film {get;internal set;}
    public bool Active=>Data.Phase is WeekendPhase.Qualifying or WeekendPhase.Race;
    public bool IsQualifying=>!Data.RaceSession;
    public int TotalTicks=>Data.RaceSession?Data.QualifyingTicks+Data.SignalElapsed+Run.Ticks:Run.Ticks;
    public int Grace=>Math.Max(3600,(int)(Run.Course.Track.Length*18));
    public int Remaining=>Math.Max(0,Data.QualifyingLimit-Run.Ticks);
    private static int SessionSeed(int seed,bool race)=>seed^(race?0x5317ab:0x271ac5);

    public RaceWeekend(TrafficCourse course,CarSpec[] models,int count,int laps,int seed,string eventId=null,CarSpec entrantChassis=null,bool useTyres=true,CarSpec[] assetSpecs=null,bool individualField=false){
        if(count<2 || (!individualField && count%2!=0) || (!individualField && count>models.Length*2) || laps<1 || laps>50)throw new ArgumentOutOfRangeException();
        Run=new PackRace(course,models,count,3,SessionSeed(seed,false),!individualField,entrantChassis:entrantChassis,assetSpecs:assetSpecs){Qualifying=true};
        if(individualField)foreach(var c in Run.Cars){c.Driver=DriverState.Start(DriverProfile.ForSeat(c.Id),Run.Seed);c.GateTimes=new double[10];}
        Run.WeekendPolicy=Run.Version>=SimulationVersion.GrandPrix?CurrentPolicy:0;
#if S8_LAB
        if(Run.Revised && LabSettings.Current.UseOriginalEntry)Run.WeekendPolicy=1;
        else if(Run.Revised && LabSettings.Current.UsePolicyTwo)Run.WeekendPolicy=2;
        else if(Run.Revised && LabSettings.Current.UsePolicyThree)Run.WeekendPolicy=3;
        else if(Run.Revised && LabSettings.Current.UsePolicyFour)Run.WeekendPolicy=4;
        else if(Run.Revised && LabSettings.Current.PolicyFive)Run.WeekendPolicy=5;
        else if(Run.Revised && LabSettings.Current.PolicySix)Run.WeekendPolicy=6;
        else if(Run.Revised && LabSettings.Current.PolicySeven)Run.WeekendPolicy=7;
        else if(Run.Revised && LabSettings.Current.PolicyEight)Run.WeekendPolicy=8;
        else if(Run.Revised && LabSettings.Current.FrozenPolicy>=9)Run.WeekendPolicy=LabSettings.Current.FrozenPolicy;
#endif
        Data=new(){Version=2,PolicyVersion=Run.WeekendPolicy,Simulation=Run.Version,GridOrigin=course.GridOrigin,UseTyres=useTyres,EventId=eventId??$"{Run.PortableSignature:X}-{seed:X}",Seed=seed,RaceLaps=laps,Models=Run.Models,Chassis=Run.Models.Select(FrozenCar.From).ToArray(),TrackVersion=Run.PortableSignature,
            QualifyingLimit=Math.Max(7200,(int)(course.Track.Length*18)+QualifyingReleaseTicks*count),
            Seats=Run.Cars.Select(c=>new WeekendSeat{Automatic=useTyres,Driver=c.Driver.Profile,Model=c.Model,TeamModel=c.Driver.Profile.Id/2}).ToArray()};
        foreach(var c in Run.Cars){
            c.Launch=QualifyingReleaseTicks*c.Id;
            if(useTyres){c.Tyre=TyreSet.Fresh(Run.Version);c.Tyre.UseQualifyingRule();}
        }
    }
    private static long VersionOf(PackRace race){
        long h=race.Signature;
        // Order-independent membership fingerprint of the certified boundary segments.
        foreach(var loop in race.Course.Track.Boundaries)
            for(int i=0;i<loop.Count;i++){
                var a=loop[i];var b=loop[(i+1)%loop.Count];
                long x=unchecked((long)a.X*73856093L+(long)a.Z*19349663L+(long)b.X*83492791L+(long)b.Z*2654435761L);
                h=unchecked(h+x*x*31+x);
            }
        return h;
    }
    public IEnumerable<RaceEntry> Order(){
        var seats=Data.Seats;
        if(IsQualifying)return Run.Cars.OrderBy(c=>seats[c.Id].Best(true)?.Seconds??double.MaxValue)
            .ThenBy(c=>seats[c.Id].Best(true)?.End??double.MaxValue).ThenBy(c=>seats[c.Id].Driver.Id);
        if(Data.Phase==WeekendPhase.Grid)return Run.Cars;
        return Run.Cars.OrderBy(c=>seats[c.Id].Status is EntryStatus.Retired or EntryStatus.Timeout or EntryStatus.Aborted?1:seats[c.Id].Status==EntryStatus.DNS?2:0)
            // At equal laps a running car crossed this line before the chequered flag.
            // Its -1 sorts before lapped finishers, whose exact crossing times decide ties.
            .ThenByDescending(c=>c.Laps).ThenBy(c=>seats[c.Id].Flag)
            .ThenByDescending(c=>c.NextGate).ThenByDescending(c=>c.S).ThenBy(c=>c.Id);
    }
    public IEnumerable<string> PitTeams=>Data.Seats.Select(s=>s.TeamId).Where(t=>t!=null).Distinct().OrderBy(t=>t,StringComparer.Ordinal);
    public void PrepareBays(){
        if(!Run.ModularPits || Data.BayOwners!=null || Data.Phase!=WeekendPhase.Preparation)return;
        Data.BayOwners=new();
        var teams=PitTeams.ToArray();var bays=Run.Course.Pit.Bays;
        if(Data.Meeting==MeetingType.FraGrandPrix && bays.Count>=teams.Length)
            for(int i=0;i<teams.Length;i++)Data.BayOwners.Add(bays[i].Id,teams[i]);
    }
    public bool AssignBay(string bay,string team){
        PrepareBays();
        if(Data.Phase!=WeekendPhase.Preparation || Data.BayOwners==null ||
            !Run.Course.Pit.Bays.Any(b=>b.Id==bay) || team!=null && !PitTeams.Contains(team))return false;
        if(team==null)Data.BayOwners.Remove(bay);else Data.BayOwners[bay]=team;
        return true;
    }
    public IEnumerable<string> UnservedTeams()=>PitTeams.Where(team=>!Run.Course.Pit.Bays.Any(b=>
        Data.BayOwners?.GetValueOrDefault(b.Id) is not string owner || owner==team));
    void BindBays(PackRace race,WeekendSeat[] seats){
        if(!race.ModularPits)return;
        if(Data.BayOwners?.Any(p=>!race.Course.Pit.Bays.Any(b=>b.Id==p.Key) || !seats.Any(s=>s.TeamId!=null && s.TeamId==p.Value))==true)
            throw new InvalidDataException("Unknown frozen service bay or team");
        race.PitTeams=seats.Select(s=>s.TeamId).ToArray();
        race.BayOwners=Data.BayOwners;
    }
    public void Advance(){
        switch(Data.Phase){
            case WeekendPhase.Preparation:PrepareBays();Data.Phase=WeekendPhase.Qualifying;
                for(int i=0;i<Data.Seats.Length;i++)if(Data.Seats[i].Withdrawn){Run.Cars[i].SessionStopped=true;Data.Seats[i].Status=EntryStatus.DNS;}
                break;
            case WeekendPhase.QualifyingResults:
                var sorted=Order().Select(c=>Data.Seats[c.Id]).ToArray();
#if RRLAB_SEASONS
                if(SeasonGrid!=null)sorted=SeasonGrid;
#endif
                var race=new PackRace(Run.Course,Data.Models,sorted.Length,Data.RaceLaps,SessionSeed(Data.Seed,true));
                race.WeekendPolicy=Run.WeekendPolicy;race.Rain=Data.Rain;race.Water=Data.Water;
                BindBays(race,sorted);
                StintChoice[] planned=null;
                if(Data.UseTyres && race.Version>=SimulationVersion.Endurance){
                    foreach(var seat in sorted)race.LearnQualifying(seat,Run.Cars[Array.IndexOf(Data.Seats,seat)]);
                    planned=race.Openings(sorted,sorted.Length);
                }
                for(int i=0;i<sorted.Length;i++){
                    var seat=sorted[i];var c=race.Cars[i];
                    if(Data.UseTyres){
                        if(planned!=null){
                            seat.StartingTyre=planned[i].Tyre;c.PaceMode=planned[i].Mode;
                        }else{
                            var q=Run.Cars[Array.IndexOf(Data.Seats,seat)];
                            double length=Run.Course.Track.Length;
                            seat.LapSeconds=(seat.Best(true)?.Seconds??race.StrategyLap(seat.Model))*1.02;
                            seat.WearLoad=q.Tyre!=null && q.S>length && q.Tyre.QualifyingWear>0
                                ?Math.Clamp(q.Tyre.QualifyingWear/1e9*TyreSet.Life(Compound.Soft)/q.S,.45,race.Version>=SimulationVersion.DriverBalance?2.4:1.35):.82;
                            if(seat.Automatic)seat.StartingTyre=race.StartCompound(seat);
                        }
                        c.Tyre=TyreSet.Fresh(race.Version,seat.StartingTyre);c.Stints=new(){seat.StartingTyre};
                    }
                    seat.Grid=i+1;seat.QualifyingStatus=seat.Status;seat.Status=EntryStatus.Running;seat.Dirty=false;seat.Contacts=0;seat.Flag=-1;
                    if(seat.Permanent!=null)seat.GridDraw=c.Launch;
                    c.Driver=DriverState.Start(seat.Driver,race.Seed);if(race.Version>=SimulationVersion.DriverBalance)c.Launch=c.Driver.ReactionTicks(c.Launch);
                    c.Model=seat.Model;c.GateTimes=new double[3*race.Laps+1];
                }
                Data.Control=new();Data.Seats=sorted;Data.RaceSession=true;Run=race;Data.Phase=WeekendPhase.Grid;
                for(int i=0;i<sorted.Length;i++)if(sorted[i].Withdrawn){race.Cars[i].SessionStopped=true;sorted[i].Status=EntryStatus.DNS;}
                break;
            case WeekendPhase.Grid:
                Data.SignalElapsed=0;
                Data.FirstLightAt=60;
                Data.ReleaseAt=Data.FirstLightAt+300+new Random(SessionSeed(Data.Seed,true)^0x638b).Next(30,121);
                Data.Phase=WeekendPhase.Race;break;
        }
    }
    public bool OverridePit(int id,Compound? compound){
        if(Data.Phase!=WeekendPhase.Race || !Run.RequestPit(id,compound))return false;
        Data.Seats[id].Automatic=false;return true;
    }
    public void Retire(int slot){
        if(Active && !Run.Cars[slot].Inactive)Stop(Run.Cars[slot],EntryStatus.Retired);
    }
    // R2: the car was destroyed or the driver could not take the seat. A running car retires (DNF); a seat
    // between sessions does not start the next one (DNS), including the window between qualifying and the race.
    public void Withdraw(int slot){
        var seat=Data.Seats[slot];
        if(seat.Withdrawn || Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted)return;
        seat.Withdrawn=true;
        if(Active){Retire(slot);return;}
        if(Data.Phase==WeekendPhase.Grid){Run.Cars[slot].SessionStopped=true;seat.Status=EntryStatus.DNS;}
    }
    private void Stop(RaceEntry c,EntryStatus status){
        if(Run.Version>=SimulationVersion.PitMerge)Run.EndVisit(c);
        else{Run.ReleaseBay(c);if(Run.ModernPits)c.Visit=null;}
        c.SessionStopped=true;Data.Seats[c.Id].Status=status;
    }
    public void Abort(){
        if(Data.Phase is WeekendPhase.Complete or WeekendPhase.Aborted)return;
        foreach(var c in Run.Cars)if(!c.Inactive)Stop(c,EntryStatus.Aborted);
        Data.Phase=WeekendPhase.Aborted;
    }
    public MarshalFlag Flag=>Data.Phase is WeekendPhase.Complete or WeekendPhase.QualifyingResults ? MarshalFlag.Finished:Data.Control.Flag;
    public void SetOccupied(bool occupied){
        if(!Active)return;
        Data.Control.Occupied=occupied;if(occupied)Data.Control.RedClear=60;
    }
    public bool Holding=>Data.Phase==WeekendPhase.Race && Data.SignalElapsed<Data.ReleaseAt;
    public int RedLights=>Holding && Data.SignalElapsed>=Data.FirstLightAt?Math.Min(5,1+(Data.SignalElapsed-Data.FirstLightAt)/60):0;
    // Only a live map or a recorded input supplies rain. A background
    // weekend stays dry. Never sample the game or a wall clock in Core.
    internal void SetRain(double rate){
        if(Data.Simulation>=SimulationVersion.GrandPrix && Data.UseTyres)
            Data.Rain=double.IsFinite(rate)?(int)Math.Round(600*Math.Clamp(rate,0,1)):0;
    }
    public void Step(){
        if(!Active)return;
        if(Film!=null)Run.LiveInputs??=new DriverInputs[Run.Cars.Length]; // display only; a background race has no viewer to ask for it
        Integrate();Film?.Look(this);
    }
    void Integrate(){
        var control=Data.Control;
        var previousFlag=control.Flag;
        if(!Holding && !control.Red)control.Observe(this);
        if(control.Red && IsQualifying)foreach(var seat in Data.Seats)seat.Dirty=true;
        bool held=control.Hold(this);
        if(previousFlag!=control.Flag)Run.Diagnostics?.PitEvent?.Invoke(Run.Ticks,-1,control.Flag.ToString(),control.ClearanceCar);
        if(held)return;
        if(Holding){Data.SignalElapsed++;return;}
        // 50 s to saturate and 120 s to drain on a green track. Preserve
        // the fractional clock across session transitions and reloads.
        Run.Rain=Data.Rain;
        if(Data.Water==Data.Rain)Data.WaterClock=0;
        else if(!Run.Revised || ++Data.WaterClock>=(Data.Rain>Data.Water?5:12)){
            Data.Water+=Math.Clamp(Data.Rain-Data.Water,-1,Run.Revised?1:2);
            Data.WaterClock=0;
            Run.Water=Data.Water;
        }
        Run.Marshal=control.Caution?control:null;
        if(IsQualifying && control.Caution)foreach(var c in Run.Cars)
            if(!c.Inactive && control.Distance(c.S,Run.Course.Track.Length)<=c.Speed)Data.Seats[c.Id].Dirty=true;
        if(Data.Phase==WeekendPhase.Race && (Run.Course.Pit!=null || Run.Version>=SimulationVersion.Endurance))
            Run.ReviewStrategy(Data.Seats,false);
        Run.Step();
        bool q=IsQualifying;
        if(!q && Run.WeekendPolicy>=11 && Run.Version>=SimulationVersion.GrandPrix
#if S8_LAB || RULES_LAB
            && !Stewards.Off
#endif
            )(Data.Stewards??=Stewards.For(Run.Cars.Length)).Observe(Run,control.Caution);
        double flag=double.MaxValue;
        if(!q)foreach(var c in Run.Cars)if(c.Finish>=0)flag=Math.Min(flag,c.Finish);
        foreach(var c in Run.Cars){
            var s=Data.Seats[c.Id];if(s.Status!=EntryStatus.Running)continue;
            s.Dirty|=c.OnGravel || c.Recovering || c.Reversing || c.Contacts>s.Contacts || c.RoadBlocks>0;s.Contacts=c.Contacts;
            var laps=q?s.Qualifying:s.Race;
            if(c.Laps>laps.Count){
                int n=c.Laps;double end=c.GateTimes[n*3],start=c.GateTimes[(n-1)*3];
                laps.Add(new(n,start,end,!s.Dirty && !(n==1 && start==0 && Run.Course.Slots[0].S>=0) && (!q || n>1 && start<Data.QualifyingLimit/60d)));
                if(!q && Run.Version>=SimulationVersion.Endurance)Run.LearnLap(s,c);
                if(q && n<3 && Run.TestRules?.SessionNoise!=false){
                    if(Run.WeekendPolicy>=5)c.Driver?.BeginFlyingLap(Run.Seed,n);
#if S8_LAB
                    else if(Run.WeekendPolicy==4 && LabSettings.Current.FormModel!=0)
                        c.Driver?.TrialLap(LabSettings.Current.FormModel,Run.Seed,n);
#endif
                }
                s.Dirty=false;
                if(c.Finish>=0 || (q?end>=Data.QualifyingLimit/60d:end>=flag)){
                    s.Flag=end;Stop(c,!q && n<Data.RaceLaps?EntryStatus.Lapped:EntryStatus.Finished);
                }
            }
            if(s.Status!=EntryStatus.Running)continue;
            if(q && Run.Ticks>=Data.QualifyingLimit && c.Laps==0)Stop(c,EntryStatus.Timeout);
            else if(q?Run.Ticks>=Data.QualifyingLimit+Grace:
                Run.Ticks>=Math.Max(7200,Grace*(Data.RaceLaps+1)) || Run.Ticks>=flag*60+Grace)
                Stop(c,EntryStatus.Timeout);
        }
        if(Run.Finished){
            if(q)Data.QualifyingTicks=Run.Ticks;
            Data.Phase=q?WeekendPhase.QualifyingResults:WeekendPhase.Complete;
        }
    }
    static string Digest(WeekendData data)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        JsonSerializer.SerializeToUtf8Bytes(data,RacePersistence.Weekend)));
    public string Save(){
        Data.Motion=Run.Save();Data.Film=Film?.Pack();
        try{
            if(Data.Version==2)Data.Checksum=Digest(Data);
            return JsonSerializer.Serialize(Data,Data.Version==2 || Data.Simulation>=SimulationVersion.PitLane2?RacePersistence.Weekend:null);
        }finally{Data.Motion=Data.Checksum=Data.Film=null;}
    }
    private RaceWeekend(WeekendData data,TrafficCourse course,long? legacyWitness,bool migrate){
        if(data?.Version is not (1 or 2) || data.PolicyVersion<0 || data.PolicyVersion>CurrentPolicy ||
            data.PolicyVersion!=0 && (data.Version<2 || data.Simulation<SimulationVersion.GrandPrix))
            throw new InvalidDataException("Unsupported weekend save version");
        if(data.Version==2){
            var checksum=data.Checksum;
            data.Checksum=null;
            if(checksum!=Digest(data))throw new InvalidDataException("Weekend checksum mismatch");
        }else if(data.Checksum!=null)throw new InvalidDataException("Invalid legacy checksum");
        if(data.Seats==null || data.Chassis==null || data.Seats.Any(s=>s==null || s.Qualifying==null || s.Race==null ||
            s.Qualifying.Any(l=>l==null) || s.Race.Any(l=>l==null) || !Enum.IsDefined(s.StartingTyre) ||
            !Enum.IsDefined(s.Status) || !Enum.IsDefined(s.QualifyingStatus)))
            throw new InvalidDataException("Invalid saved weekend seat or lap");
        if(course.GridOrigin!=data.GridOrigin)course=new TrafficCourse(course.Track,gridOrigin:data.GridOrigin){Pit=course.Pit,Gravel=course.Gravel};
        if(!Enum.IsDefined(data.Simulation) || data.Motion==null || !PackRace.TryReadVersion(data.Motion,out var motionVersion) || motionVersion!=data.Simulation)
            throw new InvalidDataException("Unsupported or inconsistent weekend simulation");
        if(data.WaterClock is <0 or >11 || data.Rain is <0 or >600 || data.Water is <0 or >600 ||
           (data.Simulation<SimulationVersion.GrandPrix || !data.UseTyres) && (data.Rain!=0 || data.Water!=0))
            throw new InvalidDataException("Invalid surface condition");
        if(data.Simulation!=SimulationVersion.Legacy && data.Chassis.Any(c=>c?.Bits?.Length!=9))
            throw new InvalidDataException("Missing frozen wheel power");
        Data=data;data.Models=data.Chassis.Select(c=>c.Thaw(data.Simulation)).ToArray();
        if(data.Control==null || data.Control.SectorHold?.Length!=3 || data.Control.SectorHold.Any(t=>t<0 || t>120) ||
           data.Control.ClearanceCar< -1 || data.Control.ClearanceCar>=data.Seats.Length || data.Control.RedClear is <0 or >60 ||
           data.Control.ClearanceTicks is <0 or >180 || data.Control.Restart is <0 or >120 || data.Control.IncidentCooldown is <0 or >RaceControl.CooldownTicks || data.Control.IncidentReturns<0 || data.Stewards?.Valid(data.Seats.Length)==false || !Enum.IsDefined(data.Phase) || data.QualifyingLimit<1 || data.QualifyingTicks<0 ||
           string.IsNullOrEmpty(data.EventId) || data.Seats.Length<2 || data.Seats.Length>course.Slots.Count ||
           data.RaceLaps is <1 or >50 || data.Seats.Any(s=>s.Driver?.Valid()!=true || s.Model<0 || s.Model>=data.Models.Length) ||
           data.Seats.Select(s=>s.Driver.Id).Distinct().Count()!=data.Seats.Length)throw new InvalidDataException("Invalid weekend roster");
        Run=new PackRace(course,data.Models,data.Seats.Length,data.RaceSession?data.RaceLaps:3,SessionSeed(data.Seed,data.RaceSession)){Qualifying=!data.RaceSession};
        Run.WeekendPolicy=data.PolicyVersion;
        if(data.Version==1 && data.Simulation<SimulationVersion.ModularPits && VersionOf(Run)!=data.TrackVersion && course.Pit!=null){
            // A newly certifiable branch cannot be added mid-session. Match
            // the exact saved main-road signature before resuming without it.
            Run=new PackRace(new TrafficCourse(course.Track,gridOrigin:data.GridOrigin),data.Models,data.Seats.Length,data.RaceSession?data.RaceLaps:3,
                SessionSeed(data.Seed,data.RaceSession)){Qualifying=!data.RaceSession};
        }
        if(data.Version==2?Run.PortableSignature!=data.TrackVersion:
            VersionOf(Run)!=data.TrackVersion && legacyWitness!=Run.PortableSignature)
            throw new InvalidDataException("Weekend course changed");
        if(migrate && data.Version==1){data.Version=2;data.TrackVersion=Run.PortableSignature;}
        Run.Rain=data.Rain;Run.Water=data.Water;
        BindBays(Run,data.Seats);Run.Restore(data.Motion);data.Motion=null;
        Film=RaceFilm.Unpack(data.Film);data.Film=null;
        if(!data.RaceSession && data.UseTyres)
            foreach(var c in Run.Cars)c.Tyre?.UseQualifyingRule();
        if(Run.Cars.Any(c=>c.GateTimes==null || c.Driver?.Profile!=data.Seats[c.Id].Driver || c.Model!=data.Seats[c.Id].Model))throw new InvalidDataException("Weekend identity mismatch");
    }
    public static RaceWeekend Load(TrafficCourse course,string json)=>Read(course,json,null,false);
    internal static RaceWeekend Read(TrafficCourse course,string json,long? legacyWitness,bool migrate){
        try{return new(JsonSerializer.Deserialize<WeekendData>(json,RacePersistence.Weekend),course,legacyWitness,migrate);}
        catch(Exception e) when(e is JsonException or ArgumentException or NullReferenceException or IndexOutOfRangeException){
            throw new InvalidDataException("Invalid weekend save",e);
        }
    }
}

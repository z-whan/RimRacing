using System;

namespace RimRacing.Core;

public sealed partial class RaceWeekend {
    internal bool StrategyAvailable=>Data.UseTyres && Data.Simulation>=SimulationVersion.Endurance &&
        Data.Phase is not (WeekendPhase.Aborted or WeekendPhase.Complete);
    internal bool BeforeStart=>!Data.RaceSession || Data.Phase==WeekendPhase.Grid || Holding;

    bool Eligible(int id)=>StrategyAvailable && (uint)id<Data.Seats.Length && !Data.Seats[id].Withdrawn &&
        (!Data.RaceSession || !Run.Cars[id].Inactive);

    internal bool SelectStart(int id,Compound? tyre){
        if(!Eligible(id) || !BeforeStart || tyre.HasValue && !Enum.IsDefined(tyre.Value))return false;
        var seat=Data.Seats[id];
        seat.FixedStart=tyre.HasValue;
        if(tyre.HasValue)seat.StartingTyre=tyre.Value;
        // A qualifying set is always fresh soft. Once the grid exists,
        // update the actual race car and its history atomically.
        if(Data.RaceSession){
            var c=Run.Cars[id];
            var opening=Run.Planner(seat,c).Compare(0,Data.RaceLaps,tyre,0).Best;
            seat.StartingTyre=opening.Tyre;
            c.Tyre=TyreSet.Fresh(Data.Simulation,opening.Tyre);
            c.Stints=new(){opening.Tyre};
            c.PaceMode=opening.Mode;
        }
        return true;
    }

    internal bool SelectPace(int id,StintPace? mode){
        if(!Eligible(id) || BeforeStart || mode.HasValue && !Enum.IsDefined(mode.Value))return false;
        var c=Run.Cars[id];
        if(c.Tyre==null)return false;
        if(mode.HasValue && c.PaceMode!=mode){
            c.PaceMode=mode.Value;
            c.Tyre.AtLine=0; // discard the mixed sample, even if the player switches back
        }
        c.HoldPace=mode.HasValue;
        return true;
    }

    // Forecast from observations at the current tick. No simulation steps,
    // service draws, instructions or changes to the seat's learned values.
    internal StrategyGuide Preview(int id){
        if(!Eligible(id))return null;
        var seat=Data.Seats[id];var car=Run.Cars[id];
        if(BeforeStart){
            var sample=seat;
            if(!Data.RaceSession){
                sample=new WeekendSeat{Driver=seat.Driver,Model=seat.Model,TeamId=seat.TeamId,Qualifying=seat.Qualifying};
                Run.LearnQualifying(sample,car);
            }
            var plan=new StintPlanner(Data.RaceLaps);
            plan.Prepare(Run.Policy(sample,owners:Data.BayOwners));
            return plan.Guide(0,Data.RaceLaps,seat.Prescribed?seat.StartingTyre:null);
        }
        if(car.Tyre==null)return null;
        var planner=Run.Planner(seat,car);
        var input=planner.Input;
        var pit=Run.Course.Pit;
        int finish=Run.ExpectedFinish(car);
        if(car.Pit is PitPhase.Requested or PitPhase.Inbound or PitPhase.Service && pit!=null){
            // Compare only what the player can still choose after this
            // call. The booked stop and its queue cost are common to all.
            double next=Math.Max(0,(car.PitOrigin+pit.Entry)/input.Length);
            return next>=finish?null:planner.Guide(next,finish,car.TargetTyre);
        }
        double from=Math.Max(0,car.S/input.Length);
        if(from>=finish)return null;
        bool passed=false;
        double delay=0;
        if(input.HasPit && car.Pit==PitPhase.Track){
            double ahead=pit.Entry-car.S;
            ahead-=input.Length*Math.Floor(ahead/input.Length);
            double toStart=ahead-(pit.Entry-Run.VisitRoute(car).Start);
            // The same approach window as the strategist. At the entry
            // plane Available already excludes the current stop.
            passed=toStart<Math.Max(1,car.Speed*.25) && ahead>1e-8;
            if(!passed && toStart<=Math.Max(28,car.Speed*2) && ahead>1e-8)
                delay=Run.EntryDelaySeconds(car,ahead,input);
        }
        return planner.Guide(from,finish,car.Tyre.Compound,car.Tyre.Used/1e9,delay,passed);
    }
}

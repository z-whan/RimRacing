using System;

namespace RimRacing.Core;

internal enum EntryForecast { Distant, Traffic, Passed }

[Flags]
internal enum PitRisk { None=0, Bay=1, Rejoin=2 }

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
            var opening=Run.WeekendPolicy>=6 && !tyre.HasValue && Run.Course.Pit!=null
                ?Run.Openings(Data.Seats,id+1)[id]
                :Run.Planner(seat,c).Compare(0,Data.RaceLaps,tyre,0).Best;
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

    // Start pricing traffic when the strategist can first act. Keep the
    // manual command's later cut-off (RequestVisit), not the AI's 0.3 s.
    internal EntryForecast ForecastWindow(RaceEntry car,out double ahead){
        ahead=0;
        if(BeforeStart || car.Inactive || car.Pit!=PitPhase.Track || !Run.ModernPits ||
           Run.VisitRoute(car).Fault!=null)return EntryForecast.Distant;
        double remaining=Run.DistanceToCommitment(car,out ahead);
        if(ahead<=1e-8)return EntryForecast.Distant;
        if(remaining<Math.Max(1,car.Speed*.25))return EntryForecast.Passed;
        return remaining<=Run.EntryReviewRange(car)?EntryForecast.Traffic:EntryForecast.Distant;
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
            return plan.Guide(0,Data.RaceLaps,seat.Prescribed?seat.StartingTyre:null,
                opening:Data.RaceSession && Run.WeekendPolicy>=6 && !seat.Prescribed?seat.StartingTyre:null);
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
        var window=ForecastWindow(car,out double ahead);
        var risk=PitRisk.None;
        double delay=window==EntryForecast.Traffic && planner.Available(from,finish)>0
            ?Run.EntryDelaySeconds(car,ahead,input,out risk):0;
        return planner.Guide(from,finish,car.Tyre.Compound,car.Tyre.Used/1e9,delay,
            input.HasPit && window==EntryForecast.Passed,risk:risk);
    }
}

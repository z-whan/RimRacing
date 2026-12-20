using System;
using System.Collections.Generic;

namespace RimRacing.Core;

public sealed partial class PackRace {
    Dictionary<WeekendSeat,StintPlanner> stintPlans;

    internal int Rain;
    // Project only the current trend over the next fifteen seconds.
    internal int SurfaceBand=>((Water+(Revised?Math.Clamp(Rain-Water,-75,180):0)+75)/150)*150;
    double Sensitivity(int model)=>.14+.66*Forecast(model).Sensitive;

    internal void LearnQualifying(WeekendSeat seat,RaceEntry qualifying){
        double soft=1+Sensitivity(seat.Model)*(1/Math.Sqrt(TyreSet.GripAt(Compound.Soft,0,true,Water))-1);
        seat.LapSeconds=seat.Best(true)?.Seconds/soft??0;
        seat.WearLoad=qualifying.Tyre!=null && qualifying.S>Course.Track.Length && qualifying.Tyre.QualifyingWear>0
            ?Math.Clamp(qualifying.Tyre.QualifyingWear/1e9*TyreSet.Life(Compound.Soft,true,Version>=SimulationVersion.GrandPrix)/qualifying.S,.4,1.6):0;
    }
    // Learn from complete laps on a single set with stable instructions.
    // No service, capped or incident samples. Save both the prior and the
    // line reading so a mid-lap reload never changes the next prediction.
    internal void LearnLap(WeekendSeat seat,RaceEntry c){
        var set=c.Tyre;
        if(set==null)return;
        if(set.AtLine>0 && set.Used is >0 and <1000000000 && set.Used>set.AtLine &&
           c.Pit==PitPhase.Track && !seat.Dirty && set.LineMode==c.PaceMode){
            double observed=(set.Used-set.AtLine)*1e-9*TyreSet.Life(set.Compound,true,Version>=SimulationVersion.GrandPrix)/Course.Track.Length;
            double normal=StintInputs.RollingLoad+(observed-StintInputs.RollingLoad)/StintInputs.WearFactor(c.PaceMode);
            if(normal is >=.36 and <=1.6)
                seat.WearLoad=seat.WearLoad>0?seat.WearLoad+.22*(normal-seat.WearLoad):normal;
        }
        set.AtLine=c.Pit==PitPhase.Track?set.Used:0;
        set.LineMode=c.PaceMode;
    }
    internal StintInputs Policy(WeekendSeat seat,RaceEntry c=null,Dictionary<string,string> owners=null){
        var f=Forecast(seat.Model);
        bool open=Course.Pit!=null && pitRoutes[seat.Model].Fault==null;
        if(open && ModularPits){
            open=false;
            foreach(var bay in Course.Pit.Bays){
                var owner=(owners??BayOwners)?.GetValueOrDefault(bay.Id);
                if(owner==null || owner==seat.TeamId){open=true;break;}
            }
        }
        double length=Course.Track.Length;
        double lap=seat.LapSeconds>0?seat.LapSeconds:f.Lap*(1+.057*(.75-seat.Driver.Pace));
#if S8_LAB
        if(open)f.Loss+=TrialPitAllowance(seat,lap);
#endif
        double wear=seat.WearLoad;
        if(wear<=0){
            double load=Math.Clamp(.43*f.Sensitive-.05,.12,.55);
            wear=StintInputs.RollingLoad+1.11*load*TyreSet.ScrubFactor(seat.Driver.TyreManagement,Version>=SimulationVersion.GrandPrix)*(1+Models[seat.Model].ScrubPercent*.01);
        }
        // Forecast in coarse bands to avoid rebuilding the planner every
        // step during a shower. Handling still follows the continuous ramp.
        return new StintInputs(length,open?Course.Pit.Entry/length:0,open?f.Loss:double.PositiveInfinity,
            lap,Sensitivity(seat.Model),Math.Round(wear,2),c?.HoldPace==true?c.PaceMode:null,Version>=SimulationVersion.GrandPrix,SurfaceBand,Revised,Revised && open && ModularPits && Course.Pit.Bays.Count==1){
            ReviewPace=WeekendPolicy>=3 && !open && c?.Tyre?.Used>0 && !c.HoldPace
        };
    }
    internal StintPlanner Planner(WeekendSeat seat,RaceEntry c=null,int previewLaps=0){
        var input=Policy(seat,c);
        stintPlans??=new();
        int capacity=Math.Max(Laps,previewLaps);
        if(!stintPlans.TryGetValue(seat,out var plan) || plan.Capacity<capacity)
            stintPlans[seat]=plan=new(capacity);
        plan.Prepare(input);
        return plan;
    }
    // A tyre choice costing more than 0.8 s in clean air is never justified
    // by team style or traffic alone. The second car can trade a little time
    // for a different pit window. Both cars re-evaluate actual queues live.
    StintChoice Opening(WeekendSeat[] grid,int index,StintChoice[] planned,bool project=false){
        var seat=grid[index];
        var planner=Planner(seat);
        bool fixedTyre=seat.Prescribed && !project;
        var best=planner.Compare(0,Laps,fixedTyre?seat.StartingTyre:null,0).Best;
        if(Version<SimulationVersion.GrandPrix || fixedTyre || !planner.Input.HasPit || seat.Withdrawn)return best;
        int mate=-1;
        if(seat.TeamId!=null)
            for(int i=0;i<index;i++)if(!grid[i].Withdrawn && grid[i].TeamId==seat.TeamId){mate=i;break;}
        // Positive style values favour early track position. Traffic in the
        // rear rows makes a longer opening stint more attractive.
        double style=.31*Models[seat.Model].StrategyBias+.16*(1-2d*index/Math.Max(1,grid.Length-1));
        double Score(StintChoice plan){
            double risk=mate>=0 && plan.Next>0 && planned[mate].Next==plan.Next
                ?.63*Math.Max(0,1-(index-mate-1)/9d):0;
            return plan.Seconds+risk+style*(plan.Tyre==Compound.Hard?1:plan.Tyre==Compound.Soft?-1:0);
        }
        var chosen=best;
        foreach(var tyre in dry)if(tyre!=best.Tyre){
            var alternate=planner.Compare(0,Laps,tyre,0).Best;
            if(alternate.Seconds-best.Seconds<=.8 && Score(alternate)<Score(chosen))chosen=alternate;
        }
        return chosen;
    }
    internal int ExpectedFinish(RaceEntry car){
        double length=Course.Track.Length;
        double leader=car.S;
        foreach(var other in Cars)leader=Math.Max(leader,other.S);
        return Math.Min(Laps,(int)Math.Ceiling(car.S/length+Math.Max(0,Laps-leader/length)-1e-8));
    }
    // Account for actual reservations, nearby arrivals and the projected
    // rejoin. Timing uses typical service, never a future random draw.
    internal double EntryDelaySeconds(RaceEntry car,double ahead,StintInputs input,out PitRisk risk){
        risk=PitRisk.None;
        if(!input.HasPit)return 0;
        var pit=Course.Pit;
        double queue=double.PositiveInfinity;
        int available=0;
        double approach=ahead/Math.Max(4,car.Speed);
        void CheckWindow(ServiceBay bay){
            string id=bay?.Id;
            if(id!=null && BayOwners?.GetValueOrDefault(id) is string owner && owner!=PitTeams?[car.Id])return;
            int eta=Ticks+(int)(60*(approach+((bay?.Station??pit.Box)-pit.Entry)/PitRoute.Limit));
            queue=Math.Min(queue,(NextWindow(car,id,eta)-eta)/60d);
            available++;
        }
        if(ModularPits){foreach(var bay in pit.Bays)CheckWindow(bay);}
        else CheckWindow(null);
        if(available==0)return double.PositiveInfinity;

        int due=0;
        double clear=0,traffic=0;
        double average=input.Length/input.Lap;
        foreach(var o in Cars){
            if(o==car || o.Inactive)continue;
            double gap=Delta(o.S-car.S);
            if(o.Pit==PitPhase.Requested && o.Visit?.Until==0){
                // An order can precede its reservation by a few seconds.
                // The teammate's call is known to this pit wall.
                if(PitTeams?[o.Id]!=null && PitTeams[o.Id]==PitTeams[car.Id]){
                    double eta=(o.PitOrigin+pit.Entry-o.S)/Math.Max(4,o.Speed);
                    if(Math.Abs(eta-approach)<(TypicalService+BayClearance)/60d)due++;
                }
                continue;
            }
            if(o.Pit!=PitPhase.Track || o.Tyre==null)continue;
            double rejoin=Delta(gap+input.Loss*average);
            if(rejoin is >-5 and <20)
                traffic=Math.Max(traffic,Math.Max(0,1-Math.Abs(rejoin-4)/16)*.8);
            if(gap>0 && gap<Math.Max(5,car.Speed) && o.Speed<average && car.Speed>=o.Speed-.5)
                clear=Math.Max(clear,.7*Math.Clamp(1-gap/Math.Max(5,car.Speed),0,1));
        }
        double nextQueue=0;
        if(input.SingleBay && car.Tyre.Used>=720000000 && queue<2){
            // In a shared lane the next lap is not necessarily free either.
            // Count visible rivals nearing the same window, never their future orders.
            int rivals=0;
            foreach(var other in Cars)
                if(other!=car && !other.Inactive && other.Pit==PitPhase.Track && other.Tyre?.Used>=700000000)rivals++;
            double capacity=input.Lap*60/(TypicalService+BayClearance);
            nextQueue=Math.Min(3.5,Math.Max(0,rivals+1-capacity)*.65)*(1-queue/2);
        }
#if S8_LAB
        traffic=TrialApproach(car,input,queue,due*(TypicalService/60d)/available,traffic,clear,nextQueue);
#endif
        // Report observed sources separately. The net cost can be negative
        // when a stop clears traffic or avoids a busier following lap.
        if(queue>0 || due>0)risk|=PitRisk.Bay;
        if(traffic>0)risk|=PitRisk.Rejoin;
        return queue+due*(TypicalService/60d)/available+traffic-clear-nextQueue;
    }
    internal double EntryReviewRange(RaceEntry car)=>Revised?Math.Max(34,car.Speed*2.65):Math.Max(28,car.Speed*2);
    internal double DistanceToCommitment(RaceEntry car,out double ahead){
        double length=Course.Track.Length;
        var pit=Course.Pit;
        ahead=pit.Entry-car.S;ahead-=length*Math.Floor(ahead/length);
        return ahead-(pit.Entry-VisitRoute(car).Start);
    }
    internal void ConsiderEndurance(RaceEntry car,WeekendSeat seat,bool autoPit=true){
        if(car.Inactive || car.Pit!=PitPhase.Track || car.Tyre==null || car.S<0)return;
        double length=Course.Track.Length;
        double from=car.S/length;
        var pit=Course.Pit;
        double ahead=0;
        bool approaching=false;
        if(pit!=null && VisitRoute(car).Fault==null){
            double toStart=DistanceToCommitment(car,out ahead);
            approaching=toStart>=Math.Max(1,car.Speed*.3) && toStart<=EntryReviewRange(car);
        }
        // Refresh pace near the line, on release and on the approach only.
        if(!approaching && car.S%length>Math.Max(4,car.Speed) && (car.PitStops==0 || Ticks-car.PitExited>=60))return;
        int finish=ExpectedFinish(car);
        if(from>=finish)return;
        var planner=Planner(seat,car);
        var input=planner.Input;
        double delay=approaching?EntryDelaySeconds(car,ahead,input,out _):0;
        var result=planner.Compare(from,finish,car.Tyre.Compound,car.Tyre.Used/1e9,delay);
        bool call=autoPit && approaching && result.Box.Seconds<result.Stay.Seconds;
#if S8_LAB
        if(approaching && input.HasPit && result.Box.Next>0)
            LabPitReview?.Invoke(car,planner,result,from,finish,delay);
        // Fork only the decision. The estimate, next compound, pace,
        // occupancy, request and all subsequent reviews stay live.
        if(LabBoxSeat==car.Id && autoPit && approaching && result.Box.Next>0)call=true;
#endif
        var replacement=result.Box.Next>0?planner.After(result.Box.Next):result.Stay;
#if S8_LAB
        if(call && Outlook!=null)replacement=Outlook.Replacement(car,planner,result.Box.Next,replacement);
#endif
        bool accepted=call && RequestPit(car.Id,replacement.Tyre);
#if S8_LAB
        if(accepted)LogAccepted(car,ahead,input);
#endif
        if(!car.HoldPace){
            var pick=accepted?replacement:result.Best;
#if S8_LAB
            if(accepted && LabSettings.Current.InLap!=0 && car.Visit!=null)
                pick=TrialInLap(car,input,ahead,result.Box,replacement,LabSettings.Current.InLap);
            if(LocalPace!=null)pick=LocalPace.Select(this,car,seat,planner,from,finish,pick);
#endif
            car.PaceMode=pick.Mode;
        }
        if(approaching && input.HasPit && result.Box.Next>0)
            PitEstimates[car.Id]=new(Ticks,ahead,finish-from,result.Direct.Seconds,result.Stay.Seconds,result.Box.Seconds,
                input.Loss,delay,replacement.Tyre,accepted);
    }
}

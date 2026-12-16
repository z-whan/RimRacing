using System;
namespace RimRacing.Core;

public readonly record struct DriverInputs(double Throttle,double Brake,double Curvature);
public enum MotorState { Idle, Launch, Racing, Pit, Reverse, Red, Finished, Retired }
public readonly record struct CarTelemetry(V Position,double Speed,DriverInputs Inputs,int Gear,double Rpm,double Redline,double Load,MotorState State);
internal static class VirtualPowertrain {
    internal static CarTelemetry Sample(CarTelemetry previous,PackRace race,RaceEntry c,RaceWeekend w,V origin){
        var seat=w?.Data.Seats[c.Id];
        var state=w?.Data.Phase==WeekendPhase.Grid?MotorState.Launch:
            w?.Data.Control.Red==true?MotorState.Red:w?.Holding==true?MotorState.Launch:
            seat?.Status is EntryStatus.Retired or EntryStatus.Aborted or EntryStatus.DNS or EntryStatus.Timeout?MotorState.Retired:
            c.Inactive?MotorState.Finished:w?.Data.Phase==WeekendPhase.Preparation || race.Ticks<c.Launch?MotorState.Idle:
            c.Reversing?MotorState.Reverse:c.Pit>=PitPhase.Inbound?MotorState.Pit:MotorState.Racing;
        var input=state is MotorState.Racing or MotorState.Pit?race.LiveInputs[c.Id]:default;
        double speed=state is MotorState.Racing or MotorState.Reverse or MotorState.Pit?c.Speed:0;
        return Step(previous,c.Pose.P+origin,speed,race.Models[c.Model],input,state);
    }
    internal static CarTelemetry Step(CarTelemetry previous,V position,double speed,CarSpec car,DriverInputs input,MotorState state){
        double redline=9500+Math.Clamp(car.DriveForce/car.Mass,3,12)*260;
        double ratio=Math.Clamp(Math.Abs(speed)/car.PredictedTopSpeed,0,1);
        int gear=previous.Gear>0?previous.Gear:1;
        // Six overlapping speed bands. Wider lower threshold prevents hunting.
        double Top(int g)=>.18*Math.Pow(1.42,g-1);
        while(gear<6 && ratio>Top(gear)*.94)gear++;
        while(gear>1 && ratio<Top(gear-1)*.78)gear--;
        double load=input.Throttle, target=Math.Max(1500,redline*(.14+.84*ratio/Top(gear)));
        if(gear<previous.Gear && input.Brake>0)target+=redline*.08;
        if(state==MotorState.Reverse){gear=-1;target=2300;load=.23;}
        else if(state==MotorState.Launch){gear=1;target=.76*redline;load=.58;}
        else if(state is MotorState.Idle or MotorState.Red or MotorState.Finished or MotorState.Retired){
            gear=0;target=state==MotorState.Retired?0:1500;load=0;
        }
        double rpm=previous.Redline==0?target:previous.Rpm+.16*(target-previous.Rpm);
        return new(position,speed,input,gear,Math.Clamp(rpm,0,redline),redline,previous.Load+.12*(load-previous.Load),state);
    }
}

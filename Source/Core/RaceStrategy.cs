using System;
using System.Collections.Generic;

namespace RimRacing.Core;

public sealed partial class PackRace {
    internal readonly record struct PitEstimate(int Tick,double Ahead,double Laps,double NoStop,double Stay,double Box,double Loss,double Queue,Compound Tyre,bool Accepted);
    internal readonly Dictionary<int,PitEstimate> PitEstimates=new();
    private readonly Dictionary<int,(double Lap,double Sensitive,double Loss)> forecasts=new();
    internal (double Lap,double Sensitive,double Loss) Forecast(int model){
        if(forecasts.TryGetValue(model,out var stored))return stored;
        var reference=references[model];double length=Course.Track.Length;
        int n=(int)Math.Ceiling(length/2);double dtSum=0,sensitive=0;
        for(int i=0;i<n;i++){
            double v=ExpectedSpeed(length*i/n);
            double dt=(reference.Final?.DistanceBetween(length*i/n,length*(i+1)/n)??length/n)/v;dtSum+=dt;
            sensitive+=dt*Math.Clamp((.9-v/Models[model].PredictedTopSpeed)/.4,0,1);
        }
        double ExpectedSpeed(double s)=>Math.Max(1,Models[model].Legacy ? .88*reference.Speed(s) :
            Math.Min(reference.Speed(s),.88*reference.BrakingSpeed(s)));
        double loss=double.PositiveInfinity;
        if(Course.Pit is PitLane pit){
            double bypassed=0;
            for(int i=0;i<16;i++){
                double ds=(pit.Exit-pit.Entry)/16, s=pit.Entry+i*ds;
                bypassed+=(reference.Final?.DistanceBetween(s,s+ds)??ds)/ExpectedSpeed(pit.Entry+(i+.5)*(pit.Exit-pit.Entry)/16);
            }
            // Three seconds stationary, plus braking down to the limiter,
            // docking, accelerating back onto the track and a clear merge.
            loss=ModernPits?Math.Max(0,pitRoutes[model].PassSeconds+(TypicalService+ServiceOffset(Models[model].Crew))/60d+DockCost(model)-MainPassTime(model)):Math.Max(3,pit.Length/4+3+3.5-bypassed);
        }
        return forecasts[model]=(dtSum,Math.Clamp(sensitive/dtSum,.28,.96),loss);
    }
    double DockCost(int model){
        double brake=Models[model].BrakeForce/Models[model].Mass;
        double accel=Models[model].EngineForce(4)/Models[model].Mass;
        double stop=.5*PitRoute.Limit*(1/brake+1/accel);
        if(Version<SimulationVersion.Endurance)return stop;
        // PassSeconds follows the centre of the pit lane. Charge the
        // reduced speed along the curved docking paths separately.
        var route=pitRoutes[model];
        stop+=1.2; // observed approach and release outside the timing planes
        if(route.Fault==null && ModularPits && Course.Pit.Bays.Count>0){
            double dock=0;
            foreach(var bay in Course.Pit.Bays)
                dock+=2*PitLane.Maneuver*(1/route.DockSpeed(bay)-1/PitRoute.Limit);
            stop+=.25+dock/Course.Pit.Bays.Count;
        }
        return stop;
    }
    internal double StrategyLap(int model)=>Forecast(model).Lap;
    private double Stint(WeekendSeat seat,Compound tyre,double used,double laps){
        var f=Forecast(seat.Model);
        double wear=Course.Track.Length*Load(seat)/TyreSet.Life(tyre);
        double time=0;
        double stride=ModernPits?Math.Max(1,Math.Ceiling(laps/32)):1;
        for(double at=0;at<laps;at+=stride){
            double fraction=Math.Min(stride,laps-at);
            double grip=TyreSet.ForecastGrip(tyre,used,wear*(at+.5*fraction));
            time+=(seat.LapSeconds>0?seat.LapSeconds:f.Lap)*fraction*(1+f.Sensitive*(1/Math.Sqrt(grip)-1));
        }
        return time;
    }
    // Older active saves have no qualifying-derived estimate.
    private static double Load(WeekendSeat seat)=>seat.WearLoad>0?seat.WearLoad:.82;
    private static readonly Compound[] dry={Compound.Soft,Compound.Medium,Compound.Hard};
    private double FreshStint(WeekendSeat seat,double laps,out Compound choice){
        double best=double.MaxValue;choice=Compound.Medium;
        foreach(var tyre in dry){
            double time=Stint(seat,tyre,0,laps);
            if(time<best){best=time;choice=tyre;}
        }
        return best;
    }
    internal Compound StartCompound(WeekendSeat seat){
        if(Version>=SimulationVersion.Endurance)return Planner(seat).Compare(0,Laps,null,0).Best.Tyre;
        double best=FreshStint(seat,Laps,out var start);
        if(Course.Pit==null || ModernPits && pitRoutes[seat.Model].Fault!=null)return start;
        double first=Course.Pit.Entry/Course.Track.Length;
        double stride=ModernPits?Math.Max(1,Math.Ceiling(Laps/32d)):1;
        for(double split=first;split<Laps-1;split+=stride){
            if(split<1)continue;
            double total=FreshStint(seat,split,out var opening)+Forecast(seat.Model).Loss+FreshStint(seat,Laps-split,out _);
            if(total+1<best){best=total+1;start=opening;}
        }
        return start;
    }
    internal void ReviewStrategy(WeekendSeat[] seats,bool test){
        if(Version<SimulationVersion.Endurance){
            if(Ticks%60==0)foreach(var car in Cars)
                if(test || seats[car.Id].Automatic)ConsiderStop(car,seats[car.Id]);
            return;
        }
        // Spread the twenty one-second reviews over the physical second.
        foreach(var car in Cars)
            if((Ticks+17*car.Id)%60==0 && (test || seats[car.Id].Automatic || !car.HoldPace))
                ConsiderEndurance(car,seats[car.Id],test || seats[car.Id].Automatic);
    }
    internal void ConsiderStop(RaceEntry car,WeekendSeat seat){
        if(Version>=SimulationVersion.Endurance){ConsiderEndurance(car,seat);return;}
        var pit=Course.Pit;
        if(pit==null || ModernPits && VisitRoute(car).Fault!=null || car.Tyre==null || car.Pit!=PitPhase.Track || car.Inactive || car.PitStops>0 && Ticks-car.PitExited<600)return;
        double length=Course.Track.Length;
        double ahead=pit.Entry-car.S;ahead-=length*Math.Floor(ahead/length);
        var spec=Models[car.Model];double brake=Math.Min(spec.BrakeForce/spec.Mass,spec.Grip(car.Speed,car.Tyre.Grip));
        double commit=ModernPits?pit.Entry-VisitRoute(car).Start+Math.Max(4,car.Speed*.4):Math.Max(5,car.Speed*car.Speed/(1.3*brake)+1);
        double sinceExit=car.S-pit.Exit;sinceExit-=length*Math.Floor(sinceExit/length);
        bool passedExit=ModularPits && sinceExit<=Math.Max(1,car.Speed);
        if(!passedExit && (ahead<commit || ahead>commit+Math.Max(25,car.Speed*2)))return;
        // A lapped car takes the chequered flag at its next line crossing.
        double leader=car.S;
        foreach(var other in Cars)leader=Math.Max(leader,other.S);
        double end=length*Math.Min(Laps,Math.Ceiling(car.S/length+Math.Max(0,Laps-leader/length)-1e-8));
        double remaining=(end-car.S-ahead)/length;
        if(remaining<=.25)return;
        var old=car.Tyre.Compound;
        double rate=length*Load(seat)/TyreSet.Life(old);
        double used=Math.Min(1,car.Tyre.Used/1e9+ahead/length*rate);
        double stay=Stint(seat,old,used,remaining);
        double noStop=stay;
        double loss=Forecast(seat.Model).Loss;
        double delay=0;
        if(!ModernPits)foreach(var other in Cars){
            if(other==car || other.Inactive)continue;
            if(other.Pit is PitPhase.Service or PitPhase.Inbound or PitPhase.Requested)delay+=3;
            else if(other.Pit==PitPhase.Outbound || Math.Abs(Delta(other.S-pit.Exit))<Math.Max(5,other.Speed))delay+=1;
        }
        if(ModernPits){
            double wait=double.PositiveInfinity;
            if(ModularPits){
                foreach(var bay in pit.Bays){
                    string owner=BayOwners?.GetValueOrDefault(bay.Id);
                    if(owner!=null && owner!=PitTeams?[car.Id])continue;
                    int eta=Ticks+(int)(60*(ahead/Math.Max(4,car.Speed)+(bay.Station-pit.Entry)/PitRoute.Limit));
                    wait=Math.Min(wait,(NextWindow(car,bay.Id,eta)-eta)/60d);
                }
            }else{
                int eta=Ticks+(int)(60*(ahead/Math.Max(4,car.Speed)+(pit.Box-pit.Entry)/PitRoute.Limit));
                wait=(NextWindow(car,null,eta)-eta)/60d;
            }
            delay=wait;
            foreach(var o in Cars){
                if(o==car || o.Inactive || o.Pit!=PitPhase.Track || o.Tyre==null)continue;
                double gap=Delta(o.S-car.S);
                double releaseGap=gap+loss*Math.Max(1,o.Speed);
                if(Math.Abs(releaseGap)<10)delay+=Math.Clamp((10-Math.Abs(releaseGap))*.12,0,1.2)*Math.Clamp(car.Tyre.Grip/o.Tyre.Grip,.8,1.2);
            }
        }
        double box=loss+delay+FreshStint(seat,remaining,out var tyre);
        // Compare taking this entry against keeping the tyres at least one
        // more lap. A queued box today need not still be occupied next lap.
        for(int later=1;later<remaining-.25 && (!ModernPits || later<=4);later++)
            stay=Math.Min(stay,Stint(seat,old,used,later)+loss+FreshStint(seat,remaining-later,out _));
        bool accepted=box+.4<stay && RequestPit(car.Id,tyre);
        PitEstimates[car.Id]=new(Ticks,ahead,remaining,noStop,stay,box,loss,delay,tyre,accepted);
    }
}

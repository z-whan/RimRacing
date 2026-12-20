using System;

namespace RimRacing.Core;

// Laps are expressed in the timing coordinate. A stop on lap i occurs
// at i-1+Entry. A negative or wrapped pit exit doesn't change the lap label.
internal readonly record struct StintInputs(double Length,double Entry,double Loss,double Lap,double Sensitive,
    double Load,StintPace? FixedMode,bool GrandPrix=false,int Water=0,bool Revised=false,bool SingleBay=false) {
    internal bool HasPit=>double.IsFinite(Loss);
    internal bool ReviewPace {get;init;}
    internal static double PaceEffect(StintPace mode)=>mode switch {
        StintPace.Push=>-.0105,StintPace.Conserve=>.013,_=>0
    };
    internal static double WearFactor(StintPace mode)=>mode switch {
        // Lap data includes the change in realised load as well as scrub.
        StintPace.Push=>1.415,StintPace.Conserve=>.69,_=>1
    };
    internal const double RollingLoad=.35; // .36 on the driven path, median path/station 0.978
    internal double Rate(Compound tyre,StintPace mode)=>
        Length*(RollingLoad+(Load-RollingLoad)*WearFactor(mode))/TyreSet.Life(tyre,true,GrandPrix);
}

// Next counts whole lap numbers including the one on which we will pit.
// Zero means run to the flag. Tail[Next] starts with the replacement set.
internal readonly record struct StintChoice(double Seconds,Compound Tyre,StintPace Mode,int Next=0);
internal readonly record struct PitComparison(StintChoice Direct,StintChoice Stay,StintChoice Box){
    internal StintChoice Best=>Stay.Seconds<=Box.Seconds?Stay:Box;
}

internal sealed partial class StintPlanner {
    internal StintInputs Input {get;private set;}
    readonly StintChoice[] fresh,tail;
    internal StintPlanner(int laps){
        // Weekends allow up to 50 laps, standalone meetings up to 100.
        fresh=new StintChoice[laps+1];tail=new StintChoice[laps+1];
    }

    // Rebuild when the observed wear band or explicit pace instruction
    // changes. No per-car search in the integration or trajectory loop.
    internal void Prepare(StintInputs input){
        if(input==Input)return;
        Input=input;
        if(!input.HasPit)return;
        for(int n=1;n<tail.Length;n++){
            fresh[n]=Fastest(n,0,null);
            var best=Fastest(n-input.Entry,0,null);
            for(int i=1;i<n;i++){
                double time=fresh[i].Seconds+input.Loss+tail[n-i].Seconds;
                if(time<best.Seconds)best=fresh[i] with {Seconds=time,Next=n-i};
            }
            tail[n]=best;
        }
    }

    internal StintChoice After(int next)=>tail[next];
    internal double Time(Compound tyre,StintPace mode,double used,double laps){
        if(laps<=0)return 0;
        double rate=Input.Rate(tyre,mode);
        double running=Math.Clamp((1-used)/rate,0,laps);
        // Split the integral at nominal life so both slopes are sampled
        // even when almost all of a long run is on worn rubber.
        double time=0;
        if(running>0){
            double span=running*rate;
            int steps=1+(int)(span*7);
            double width=span/steps,total=0;
            for(int i=0;i<steps;i++)
                total+=1/Math.Sqrt(TyreSet.GripAt(tyre,used+width*(i+.5),true,Input.Water));
            time=running/steps*total;
        }
        if(running<laps){
            double limit=TyreSet.EnduranceLimit/1e9;
            double from=Math.Max(1,used);
            double extra=Math.Clamp((limit-from)/rate,0,laps-running);
            if(extra>0){
                int steps=2+(int)(5*extra*rate);
                double width=extra*rate/steps,total=0;
                for(int i=0;i<steps;i++)
                    total+=1/Math.Sqrt(TyreSet.GripAt(tyre,from+width*(i+.5),true,Input.Water));
                time+=extra/steps*total;
            }
            if(laps-running>extra)
                time+=(laps-running-extra)/Math.Sqrt(TyreSet.GripAt(tyre,limit,true,Input.Water));
        }
        return Input.Lap*(laps+Input.Sensitive*(time-laps+laps*StintInputs.PaceEffect(mode)));
    }
    // Risk is a planning cost. Never apply it to the integrator or timing.
    static double EndRisk(double end){
        double risk=Math.Max(0,end-.965);
        return Math.Min(8,12*risk+90*risk*risk);
    }
    double Cost(Compound tyre,StintPace mode,double used,double laps){
        double time=Time(tyre,mode,used,laps);
        if(!Input.Revised || !Input.HasPit)return time;
        double end=used+laps*Input.Rate(tyre,mode);
        // At a shared box, waiting one more lap rarely makes the whole
        // queue disappear. Charge only newly incurred exposure beyond
        // nominal life, so an already worn set never hits a flat cost cap.
        if(Input.SingleBay){
            double extra=Math.Max(0,end-1)-Math.Max(0,used-1);
            time+=42*extra;
        }
        return time+EndRisk(end);
    }
    // The compound is already on the car and there is no usable pit. Compare
    // the next timing line and the remaining run separately. Only the first
    // pace is issued. The next review uses observed wear, not this projection.
    bool Review(double from,int finish,Compound? current,double used,out StintChoice choice,out StintPace? after){
        choice=default;after=null;
        if(!Input.ReviewPace || Input.HasPit || Input.FixedMode.HasValue || current is not Compound tyre ||
           used>=1 || from<0 || from>=finish)return false;
        double first=Math.Min(finish-from,Math.Floor(from)+1-from);
        double rest=finish-from-first;
        choice=new(double.PositiveInfinity,tyre,default);
        for(int i=0;i<3;i++){
            var mode=(StintPace)i;
            double end=used+Input.Rate(tyre,mode)*first;
            double initial=Time(tyre,mode,used,first);
            for(int j=0;j<(rest>0?3:1);j++){
                var later=(StintPace)j;
                double time=initial+Time(tyre,later,end,rest)+EndRisk(end+rest*Input.Rate(tyre,later));
                if(time>=choice.Seconds)continue;
                choice=new(time,tyre,mode);
                after=rest>0 && later!=mode?later:null;
            }
        }
        return true;
    }
    StintChoice Fastest(double laps,double used,Compound? current){
        StintChoice best=new(double.PositiveInfinity,default,default);
        for(int i=0;i<3;i++){
            var tyre=(Compound)i;
            if(current.HasValue && current.Value!=tyre)continue;
            for(int j=0;j<3;j++){
                var mode=(StintPace)j;
                if(Input.FixedMode.HasValue && mode!=Input.FixedMode.Value)continue;
                double time=Cost(tyre,mode,used,laps);
                if(time<best.Seconds)best=new(time,tyre,mode);
            }
        }
        return best;
    }
    internal int Available(double from,int finish)=>!Input.HasPit?0:
        Math.Clamp(finish-(int)Math.Floor(from-Input.Entry)-1,0,tail.Length-1);
    StintChoice Via(double from,int finish,Compound? current,double used,int next,double delay){
        var segment=Fastest(finish-next+Input.Entry-from,used,current);
        return segment with {Seconds=segment.Seconds+Input.Loss+delay+tail[next].Seconds,Next=next};
    }
    internal PitComparison Compare(double from,int finish,Compound? current,double used,double delay=0){
        if(Review(from,finish,current,used,out var pace,out _))
            return new(pace,pace,new(double.PositiveInfinity,default,default));
        var direct=Fastest(finish-from,used,current);
        var stay=direct;
        int count=Available(from,finish);
        for(int next=1;next<count;next++){
            var route=Via(from,finish,current,used,next,0);
            if(route.Seconds<stay.Seconds)stay=route;
        }
        var box=count>0?Via(from,finish,current,used,count,delay):
            new StintChoice(double.PositiveInfinity,default,default);
        return new(direct,stay,box);
    }
}

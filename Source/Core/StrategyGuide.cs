using System;
using System.Collections.Generic;

namespace RimRacing.Core;

internal readonly record struct TyreStint(Compound Tyre,StintPace Mode,double Start,double End,int Stop,int Open,int Close,
    StintPace? AfterLine=null);
internal sealed record StintRoute(double Seconds,TyreStint[] Stints);
internal sealed record StrategyGuide(double From,int Finish,double Loss,StintRoute[] Routes){
    // At the grid the team's opening tyre may differ from the clean-air optimum.
    internal StintRoute TeamStart {get;init;}
    internal PitRisk Risk {get;init;}
}

internal sealed partial class StintPlanner {
    internal int Capacity=>tail.Length-1;

    // Only used on demand. The real-time AI needs only the cheapest tail.
    // Here compare the best strategies for each starting tyre and stop count.
    // Every count has to fit in the remaining physical entries.
    internal StrategyGuide Guide(double from,int finish,Compound? current=null,double used=0,
        double delay=0,bool passedCommitment=false,bool includeSlow=false,Compound? opening=null,PitRisk risk=PitRisk.None){
        if(finish>Capacity || finish<=from || from<0 || used<0 || used>TyreSet.EnduranceLimit/1e9)
            throw new ArgumentOutOfRangeException();
        if(Review(from,finish,current,used,out var pace,out var after))
            return new(from,finish,Input.Loss,[new(pace.Seconds,[new(pace.Tyre,pace.Mode,from,finish,0,0,0,after)])]);
        int count=Math.Max(0,Available(from,finish)-(passedCommitment?1:0));
        // Suffix [n,k] runs from a box with n lap numbers left, with
        // exactly k more visits after this one.
        var suffix=new StintChoice[count+1,count+1];
        for(int n=1;n<=count;n++){
            suffix[n,0]=Fastest(n-Input.Entry,0,null);
            for(int k=1;k<n;k++){
                StintChoice best=new(double.PositiveInfinity,default,default);
                for(int next=k;next<n;next++){
                    var start=fresh[n-next];
                    double time=start.Seconds+Input.Loss+suffix[next,k-1].Seconds;
                    if(time<best.Seconds)best=start with {Seconds=time,Next=next};
                }
                suffix[n,k]=best;
            }
        }

        var choices=new List<(StintChoice First,int Stops)>();
        for(int i=0;i<3;i++){
            var tyre=(Compound)i;
            if(current!=null && current!=tyre)continue;
            choices.Add((Fastest(finish-from,used,tyre),0));
            var head=new StintChoice[count+1];
            for(int n=1;n<=count;n++)
                head[n]=Fastest(finish-n+Input.Entry-from,used,tyre);
            for(int k=1;k<=count;k++){
                StintChoice best=new(double.PositiveInfinity,default,default);
                for(int n=k;n<=count;n++){
                    double time=head[n].Seconds+Input.Loss+(n==count?delay:0)+suffix[n,k-1].Seconds;
                    if(time<best.Seconds)best=head[n] with {Seconds=time,Next=n};
                }
                choices.Add((best,k));
            }
        }
        choices.Sort((a,b)=>{
            int cmp=a.First.Seconds.CompareTo(b.First.Seconds);
            if(cmp==0)cmp=a.Stops.CompareTo(b.Stops);
            return cmp!=0?cmp:a.First.Tyre.CompareTo(b.First.Tyre);
        });

        var routes=new List<StintRoute>();
        double fastest=choices[0].First.Seconds;
        // The presentation filter never feeds back into the strategist.
        double within=Math.Max(.75,.015*fastest);
        StintRoute team=null;
        foreach(var (first,stops) in choices){
            bool planned=team==null && opening==first.Tyre;
            if(!includeSlow && first.Seconds>fastest+within){
                if(opening==null || team!=null)break;
                if(!planned)continue;
            }
            var stints=new TyreStint[stops+1];
            double start=from;
            var leg=first;
            for(int i=0;i<=stops;i++){
                int stop=leg.Next==0?0:finish-leg.Next+1;
                double end=stop==0?finish:stop-1+Input.Entry;
                stints[i]=new(leg.Tyre,leg.Mode,start,end,stop,stop,stop);
                start=end;
                if(leg.Next>0)leg=suffix[leg.Next,stops-i-1];
            }
            // Give a range only when moving this boundary alone, on the
            // same tyres and pace, costs less than 2.5% of one lap.
            for(int i=0;i<stops;i++){
                var a=stints[i];var b=stints[i+1];
                double Pair(double split)=>Cost(a.Tyre,a.Mode,i==0?used:0,split-a.Start)+
                    Cost(b.Tyre,b.Mode,0,b.End-split)+(i==0 && split==finish-count+Input.Entry?delay:0);
                double ceiling=Pair(a.End)+.025*Input.Lap;
                int lo=0,hi=0;
                int earliest=i==0?finish-count+1:stints[i-1].Stop+1;
                while(a.Stop+lo>earliest && Pair(a.End+lo-1)<=ceiling)lo--;
                while(a.End+hi+1<b.End-1e-8 && Pair(a.End+hi+1)<=ceiling)hi++;
                stints[i]=a with {Open=a.Stop+lo,Close=a.Stop+hi};
            }
            var route=new StintRoute(first.Seconds,stints);
            routes.Add(route);
            if(planned)team=route;
        }
        return new(from,finish,Input.Loss,routes.ToArray()){TeamStart=team,Risk=risk};
    }
}

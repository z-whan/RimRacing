using System;

namespace RimRacing.Core;

internal sealed partial class StintPlanner {
    internal double InitialPace(StintChoice first,int laps){
        double span=first.Next==0?laps:laps-first.Next+Input.Entry;
        double sample=Math.Min(3,span);
        return Time(first.Tyre,first.Mode,0,sample)/sample;
    }

    // Follow the optimal suffix already computed for this load and surface.
    // Distances are between actual pit entries and the start/finish lines.
    internal (int Stops,double Peak) StintLoad(StintChoice leg,int laps){
        int stops=0;
        double start=0,peak=0;
        for(;;){
            double end=leg.Next==0?laps:laps-leg.Next+Input.Entry;
            peak=Math.Max(peak,(end-start)*Input.Rate(leg.Tyre,leg.Mode));
            if(leg.Next==0)return (stops,peak);
            start=end;leg=After(leg.Next);stops++;
        }
    }
}

public sealed partial class PackRace {
    // Only the opening choice is issued. Future calls still use live traffic,
    // pace and wear. When restoring AUTO, compute up to the requested slot
    // without issuing instructions to any other car.
    internal StintChoice[] Openings(WeekendSeat[] grid,int count){
        var plans=new StintChoice[count];
        for(int i=0;i<count;i++)plans[i]=Opening(grid,i,plans);
        if(WeekendPolicy<6 || Course.Pit==null)return plans;

        // A team's own nominated set can affect the teammate's window. Give
        // rivals a projection made without any manual starting instructions.
        var projected=plans;
        for(int i=0;i<count;i++){
            if(!grid[i].Prescribed)continue;
            projected=(StintChoice[])plans.Clone();
            for(int j=i;j<count;j++)projected[j]=Opening(grid,j,projected,project:true);
            break;
        }
        // Traverse from back to front so the cars ahead always supply their
        // original pace. Do not feed changes back through the entire grid.
        for(int i=count-1;i>=0;i--){
            var seat=grid[i];var first=plans[i];
            if(first.Next==0 || seat.Prescribed || seat.Withdrawn)continue;
            var planner=Planner(seat);
            int stops=planner.StintLoad(first,Laps).Stops;
            double pace=planner.InitialPace(first,Laps);
            for(int j=Math.Max(0,i-2);j<i;j++){
                if(grid[j].Withdrawn)continue;
                pace=Math.Max(pace,Planner(grid[j]).InitialPace(projected[j],Laps));
            }
            // Allow a small clean-air cost for removing a whole service,
            // charging one lap of usable early pace. Keep a wear reserve on
            // every set, including the one which must reach the flag.
            double best=double.PositiveInfinity;
            for(int code=0;code<3;code++){
                var tyre=(Compound)code;
                if(tyre==first.Tyre)continue;
                var option=planner.Compare(0,Laps,tyre,0).Best;
                double delta=option.Seconds-first.Seconds;
                if(delta>1 || delta>=best)continue;
                var load=planner.StintLoad(option,Laps);
                if(load.Stops>=stops || load.Peak>.95)continue;
                double score=delta+Math.Max(0,planner.InitialPace(option,Laps)-pace);
                if(score>1 || score>=best)continue;
                plans[i]=option;
                best=score;
            }
        }
        return plans;
    }
}

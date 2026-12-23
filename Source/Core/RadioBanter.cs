using System;
using System.Collections.Generic;

namespace RimRacing.Core;

// What is left to say on the way home. Remembers what happened to one car during the race and, some seconds after its
// flag, picks one thing worth a word of praise or an argument. Like RadioWatch it only reads the race and is never saved.
internal sealed class RadioBanter {
    const int Second=60,Wait=9*Second,Silence=5*Second,Between=8*Second,Beaten=3,Duel=5,Climb=5;
    readonly PackRace run;readonly int me;readonly RadioSubject who;
    readonly bool whole;   // heard from the start, so that "nobody touched anybody" can be said
    readonly int[] duel;bool done,seen;int beaten,flagAt=-1,saidAt;double behind=double.NaN;

    internal RadioBanter(RaceWeekend w,int car,RadioSubject who){
        run=w.Run;me=car;this.who=who;duel=new int[run.Cars.Length];whole=run.Ticks<=Math.Max(1,run.Cars[me].Launch);
    }
    // Fights on the road, which the race does not keep. The rest is read from the race at the end.
    internal void Note(RadioCall call){
        if(call.Other<0 || call.Other==who.Mate)return;
        if(call.Event is RadioEvent.Overtook or RadioEvent.Passed or RadioEvent.PassedStraight or RadioEvent.Attack or RadioEvent.Defend)duel[call.Other]++;
        if(call.Event==RadioEvent.PassedStraight)beaten++;
    }
    // Once for every step of the lap after the flag.
    // listening: somebody has this car on the dashboard. What is not heard waits until then.
    internal RadioCall? Look(RaceWeekend w,CooldownLap lap,bool listening=true){
        var seat=w.Data.Seats[me];
        if(!run.Cars[me].Inactive || seat.Status is not (EntryStatus.Finished or EntryStatus.Lapped))return null;
        int now=lap.Clock;
        if(flagAt<0){flagAt=now;saidAt=now;}
        RadioCall Say(RadioEvent e,int other=-1){saidAt=now;return new(e,other,now);}
        if(lap.Pusher==me){
            // Not a word from the one who drives home.
            if(done || !listening || now-flagAt<Silence)return null;
            done=true;return Say(RadioEvent.HomeSilent);
        }
        if(lap.Pusher>=0 && !seen && lap.Out(me) && lap.Out(lap.Pusher)){
            double length=run.Course.Track.Length,d=lap.Car(lap.Pusher).S-lap.Car(me).S;d-=length*Math.Floor(d/length+.5);
            bool passed=behind<0 && d>=0 && d<10;behind=d;
            if(listening && passed && now-saidAt>=Silence){seen=true;return Say(RadioEvent.HomeSeen,lap.Pusher);}
        }
        if(done || !listening || now-flagAt<Wait || now-saidAt<Between)return null;
        done=true;return Say(Topic(w));
    }
    internal RadioEvent Topic(RaceWeekend w){
        int place=0,mate=0,p=0,grid=w.Data.Seats[me].Grid;
        foreach(var c in w.Order()){p++;if(c.Id==me)place=p;if(c.Id==who.Mate)mate=p;}
        who.Climbed=grid-place;
        // Who touched whom comes from the race itself. A knot of several cars has no name on it.
        bool touched=false,mateHit=false,rival=false,queue=false,slow=false,quick=false;
        foreach(var t in run.Touches){
            if(t.Car!=me && t.Other!=me)continue;
            int other=t.Car==me?t.Other:t.Car;touched=true;
            if(other>=0){if(other==who.Mate)mateHit=true;else rival=true;}
        }
        foreach(var k in w.Data.Stewards?.Cases??[])
            if(k.Rival==me && k.Car!=who.Mate && k.Excuse==0 && (k.Rule is ConductRule.CarWidth or ConductRule.SecondDefence))rival=true;
        foreach(var t in run.Cars[me].PitHistory??[])switch(RadioWatch.Stop(t)){
            case RadioEvent.PitQueue:queue=true;break;case RadioEvent.PitSlow:slow=true;break;case RadioEvent.PitGood:quick=true;break;
        }
        if(mateHit)return RadioEvent.AfterMateHit;
        if(place==1)return RadioEvent.AfterWon;
        if(mate==1)return RadioEvent.AfterMateWon;
        // Praise and complaints that fit this race, and any one of them, the same after loading.
        var fit=new List<RadioEvent>();
        void If(bool so,RadioEvent e){if(so)fit.Add(e);}
        If(grid-place>=Climb,RadioEvent.AfterClimb);
        If(quick && !slow && !queue,RadioEvent.AfterFastStop);
        If(whole && !rival && !touched && Array.Exists(duel,n=>n>=Duel),RadioEvent.AfterFairFight);
        If(place<=10 && mate is >0 and <=10 && (w.Data.Seats[who.Mate].Status is EntryStatus.Finished or EntryStatus.Lapped),RadioEvent.AfterBothPoints);
        If(queue,RadioEvent.AfterQueue);
        If(slow,RadioEvent.AfterSlowStop);
        If(rival,RadioEvent.AfterRival);
        If(beaten>=Beaten,RadioEvent.AfterSlowCar);
        If(place>10 && place>grid && run.Cars[me].PitStops>0,RadioEvent.AfterStrategy);
        if(fit.Count>0)return fit[(int)(CooldownLap.Roll(run.Seed,1000+me)*fit.Count)];
        return place<=10?RadioEvent.AfterGood:RadioEvent.AfterBad;
    }
}

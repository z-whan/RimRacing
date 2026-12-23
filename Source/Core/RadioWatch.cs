using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// What the team radio may talk about. The names are part of the line keys (RR_Radio_<event>_<nn>),
// which a voice pack matches by name. Add at the end, never rename.
internal enum RadioEvent {
    // Orders of the player. The answer comes from the driver.
    BoxSoft,BoxMedium,BoxHard,BoxLate,BoxCancel,BoxMissed,Push,Normal,Save,Auto,
    // The race around the car on screen.
    StartGood,StartBad,Passed,PassedStraight,Overtook,Attack,Defend,BlueFlag,Lapping,
    TyresWorn,TyresGone,RainStart,TrackWet,TrackDrying,
    PitGood,PitFine,PitSlow,PitQueue,Contact,Excursion,Crowded,Weaving,
    Yellow,Red,Restart,Animal,LapsLeft,LastLap,Quiet,
    Win,Podium,Points,NoPoints,BadDay,Retired,
    // On the way home after the flag (RadioBanter).
    AfterWon,AfterMateWon,AfterMateHit,AfterRival,AfterQueue,AfterSlowStop,AfterStrategy,AfterSlowCar,AfterGood,AfterBad,
    AfterClimb,AfterFastStop,AfterFairFight,AfterBothPoints,
    HomeSilent,HomeSeen,
    // Another team talks strategy. Heard, not understood.
    Code
}
internal readonly record struct RadioCall(RadioEvent Event,int Other,int Tick);

// Reads the race for one car after every step and says what happened to it. Never writes to the
// race, uses no random numbers and is never saved: a new one after loading simply starts listening.
internal sealed class RadioWatch {
    internal const int Every=3;
    const int Second=60;
    // A straight is at least this many metres on which the centre line does not bend, and the
    // braking zone behind it. Most passes made on a straight are finished under braking.
    internal const int StraightMetres=40,BrakingMetres=35;
    readonly PackRace run;readonly int me;readonly RaceControl control;readonly bool rival;
    readonly bool[] straight;readonly int[] order,before,levelAt,pitAt;readonly bool[] level,beside,heard;
    int troubleAt=-9999,contactAt=-9999,attackSince,defendSince,lappingSince,eventAt,stops,contacts,excursions,missed,cases=-1,lap,lastTrouble=-9999;
    double lastS;PitPhase pit;StintPace pace;bool worn,gone,rained,wet,blue,ended;MarshalFlag flag;
    internal int StraightPasses;

    // rival: also notices when the other team calls its car in or changes its pace.
    internal RadioWatch(RaceWeekend w,int car,bool rival=false){
        run=w.Run;me=car;this.rival=rival;control=w.Data.Control;int n=run.Cars.Length;
        order=new int[n];before=new int[n];levelAt=new int[n];pitAt=Enumerable.Repeat(-9999,n).ToArray();level=new bool[n];beside=new bool[n];heard=new bool[Enum.GetValues<RadioEvent>().Length];
        straight=Straights(run.Course.Track,StraightMetres,BrakingMetres);
        var c=run.Cars[me];
        lastS=c.S;pit=c.Pit;pace=c.PaceMode;stops=c.PitStops;contacts=c.Contacts;excursions=c.Excursions;missed=c.MissedPitEntries;lap=c.Laps;flag=w.Flag;
        if(run.Ticks>0){worn=c.Tyre?.Remaining<.30;gone=c.Tyre?.Remaining<.08;}
        rained=w.Data.Rain>0;wet=w.Data.Water>=150;ended=c.Inactive;eventAt=run.Ticks;
        for(int i=0;i<n;i++)order[i]=before[i]=Math.Sign(run.Cars[i].S-c.S);
    }
    internal static bool[] Straights(Circuit track,int least,int tail=0){
        int n=(int)track.Length;var flat=new bool[n];
        for(int i=0;i<n;i++)flat[i]=Math.Abs(track.Sample(i).Curvature)<.004; // the limit CircuitTraits uses
        if(Array.IndexOf(flat,false) is var first && first<0)return flat;
        for(int i=0;i<n;){
            int a=(first+i)%n,len=0;while(len<n && flat[(a+len)%n])len++;
            if(len<least)for(int k=0;k<len;k++)flat[(a+k)%n]=false;
            i+=Math.Max(1,len);
        }
        var zone=(bool[])flat.Clone();
        for(int i=0;i<n;i++)if(flat[i] && !flat[(i+1)%n])for(int k=1;k<=tail;k++)zone[(i+k)%n]=true;
        return zone;
    }
    bool Flat(double s){int n=straight.Length;double l=run.Course.Track.Length;return straight[Math.Min(n-1,(int)(s-l*Math.Floor(s/l)))];}
    static bool Racing(RaceEntry c)=>!c.Inactive && c.Pit is PitPhase.Track or PitPhase.Requested;

    internal void Look(RaceWeekend w,List<RadioCall> calls){
        if(w.Data.Phase is not (WeekendPhase.Race or WeekendPhase.Complete) || w.Run!=run || ended)return;
        var c=run.Cars[me];int now=run.Ticks;
        void Say(RadioEvent e,int other=-1){calls.Add(new(e,other,now));eventAt=now;}
        void Once(RadioEvent e,int other=-1){if(!heard[(int)e]){heard[(int)e]=true;Say(e,other);}}
        if(c.Inactive){ended=true;Finish(w,c,Say);return;}
        if(w.Flag!=flag){
            if(w.Flag==MarshalFlag.Red)Say(RadioEvent.Red);
            else if(flag==MarshalFlag.Red)Say(RadioEvent.Restart);
            else if(w.Flag==MarshalFlag.Yellow && now-lastTrouble>30*Second)Say(RadioEvent.Yellow);
            if(w.Flag is MarshalFlag.Yellow or MarshalFlag.Red)lastTrouble=now;
            flag=w.Flag;
        }
        if(w.Holding || now<=c.Launch || now%Every!=0)return;
        if(c.Disturbed || c.S<lastS-.3)troubleAt=now;
        if(c.Contacts>contacts){contactAt=now;Say(RadioEvent.Contact);}
        if(c.Excursions>excursions)Say(RadioEvent.Excursion);
        contacts=c.Contacts;excursions=c.Excursions;lastS=c.S;
        if(rival && (c.Pit==PitPhase.Requested && pit==PitPhase.Track || c.PaceMode!=pace))Say(RadioEvent.Code);
        pit=c.Pit;pace=c.PaceMode;
        bool caution=w.Flag!=MarshalFlag.Green;
        for(int i=0;i<run.Cars.Length;i++)if(run.Cars[i].Pit>=PitPhase.Inbound)pitAt[i]=now;

        double clear=run.Course.Track.BodyLength+.1;int ahead=-1,behind=-1;double gapAhead=1e9,gapBehind=1e9;
        for(int i=0;i<run.Cars.Length;i++){
            var o=run.Cars[i];if(i==me || o.Inactive)continue;
            // Whole race distance, so a lapped car never counts as a pass for position.
            double d=o.S-c.S;int side=Math.Sign(d);
            // Reached from behind: its nose has just passed this car's tail.
            if(d<0 && d>-clear){if(!beside[i]){beside[i]=true;level[i]=Flat(c.S);levelAt[i]=now;}}
            else if(d<-clear*1.5)beside[i]=false;
            if(side!=before[i]){before[i]=side;if(side>0 && Flat(c.S)){level[i]=true;levelAt[i]=now;}}
            if(Math.Abs(d)>=clear && side!=order[i]){
                bool own=now-pitAt[me]>8*Second && now-pitAt[i]>8*Second && Racing(o) && Racing(c);
                order[i]=side;
                if(!own || c.Laps<1 || caution)continue;
                if(side>0){
                    // Beaten for speed: the other car came alongside or drew level there, and nothing was
                    // wrong with this one.
                    bool line=level[i] && now-levelAt[i]<8*Second && now-troubleAt>5*Second && now-contactAt>5*Second && c.BlueFor==0;
                    if(line)StraightPasses++;
                    Say(line?RadioEvent.PassedStraight:RadioEvent.Passed,i);
                }else if(!o.Disturbed)Say(RadioEvent.Overtook,i);
            }
            if(!Racing(o) || Math.Abs(d)>.5*run.Course.Track.Length)continue;
            if(d>0 && d<gapAhead){gapAhead=d;ahead=i;}
            if(d<0 && -d<gapBehind){gapBehind=-d;behind=i;}
        }
        double v=Math.Max(8,c.Speed);bool race=c.Laps>=1 && !caution && Racing(c);
        Held(race && gapAhead/v<.8,ref attackSince,8*Second,RadioEvent.Attack,ahead);
        Held(race && gapBehind/v<.6,ref defendSince,8*Second,RadioEvent.Defend,behind);
        void Held(bool on,ref int since,int least,RadioEvent e,int other){
            if(!on){since=0;return;}
            if(since==0)since=now;
            else if(since>0 && now-since>=least){since=-1;Say(e,other);}
        }
        if(c.BlueFor!=0 && !blue)Say(RadioEvent.BlueFlag,c.BlueFor-1);
        blue=c.BlueFor!=0;
        int slow=Array.FindIndex(run.Cars,o=>o.BlueFor==me+1 && !o.Inactive);
        Held(slow>=0,ref lappingSince,2*Second,RadioEvent.Lapping,slow);

        if(c.Tyre!=null){
            if(c.PitStops>stops){worn=gone=false;Service(c,Say);}
            stops=c.PitStops;
            double left=c.Tyre.Remaining;
            if(!worn && left<.30 && c.Pit==PitPhase.Track){worn=true;Say(RadioEvent.TyresWorn);}
            if(!gone && left<.08 && c.Pit==PitPhase.Track){gone=true;Say(RadioEvent.TyresGone);}
        }
        if(c.MissedPitEntries>missed && c.Visit?.Deferred!=true)Say(RadioEvent.BoxMissed);
        missed=c.MissedPitEntries;

        if(w.Data.Rain>30 && !rained){rained=true;Say(RadioEvent.RainStart);}
        if(w.Data.Rain==0)rained=false;
        if(!wet && w.Data.Water>=200){wet=true;Say(RadioEvent.TrackWet);}
        if(wet && w.Data.Water<120 && w.Data.Rain==0){wet=false;Say(RadioEvent.TrackDrying);}

        // The referee's log, where the rules in force keep one.
        var log=w.Data.Stewards?.Cases;
        if(cases<0)cases=log?.Count??0;
        for(;log!=null && cases<log.Count;cases++){
            var k=log[cases];if(k.Rival!=me || k.Excuse!=0)continue;
            if(k.Rule==ConductRule.CarWidth)Say(RadioEvent.Crowded,k.Car);
            else if(k.Rule==ConductRule.SecondDefence)Say(RadioEvent.Weaving,k.Car);
        }
        if(c.Laps>lap){
            lap=c.Laps;int place=Place(w),left=run.Laps-lap;
            if(lap==1){
                int gain=w.Data.Seats[me].Grid-place;
                if(gain>=3)Say(RadioEvent.StartGood);else if(gain<=-3)Say(RadioEvent.StartBad);
            }
            if(left==1)Once(RadioEvent.LastLap);
            else if(left==5)Once(RadioEvent.LapsLeft);
        }
        if(race && gapAhead/v>3 && gapBehind/v>3 && now-eventAt>75*Second)Say(RadioEvent.Quiet);
    }
    int Place(RaceWeekend w){int p=1;foreach(var c in w.Order()){if(c.Id==me)return p;p++;}return p;}
    void Service(RaceEntry c,Action<RadioEvent,int> say){
        // The service itself takes 144 to 204 ticks. A queue is the wait for the team-mate.
        if(c.PitHistory is not {Count:>0} list)return;
        say(Stop(list[^1]),-1);
    }
    internal static RadioEvent Stop(PitStopTime t)=>t.Queue>=90?RadioEvent.PitQueue:t.Service<=160?RadioEvent.PitGood:t.Service>=190?RadioEvent.PitSlow:RadioEvent.PitFine;
    void Finish(RaceWeekend w,RaceEntry c,Action<RadioEvent,int> say){
        var s=w.Data.Seats[me];
        if(s.Status is not (EntryStatus.Finished or EntryStatus.Lapped)){if(s.Status is EntryStatus.Retired or EntryStatus.Timeout)say(RadioEvent.Retired,-1);return;}
        int p=Place(w);
        say(p==1?RadioEvent.Win:p<=3?RadioEvent.Podium:p-s.Grid>=6?RadioEvent.BadDay:p<=10?RadioEvent.Points:RadioEvent.NoPoints,-1);
    }
}

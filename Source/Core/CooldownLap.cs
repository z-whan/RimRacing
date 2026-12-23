using System;

namespace RimRacing.Core;

// The lap after the flag, for the eye only. Every car that takes the flag is copied into a second run in the qualifying
// state (no contact, no wear, no gates that count) and slows down there. The race never hears of it and it is not saved.
internal sealed class CooldownLap {
    internal const int Second=60,After=25*Second,AfterPush=90*Second;
    const double Coast=2.5,Pace=.5,Bend=.8,Brake=9,Gap=3,Side=.25;   // m/s², shares of the top speed and of the limit in a bend, metres
    internal readonly PackRace Race;
    readonly PackRace run;
    readonly bool[] shown;readonly double[] home,from,start;readonly bool[] held;readonly BodyPose[] prior;
    readonly double width,length,lap;
    internal readonly bool Fast;   // the race ran five steps in four ticks
    internal int Clock {get;private set;}
    internal int Steps {get;private set;}
    internal int Pusher {get;private set;}=-1;   // the one who does not lift
    internal static bool AlwaysPush;             // for the tests: the first one who may
    readonly bool finale;
    int overAt=-1,aside;

    internal CooldownLap(PackRace race,bool fast,bool finale=false){
        Race=race;Fast=fast;this.finale=finale;run=PackRace.Cruise(race);int n=race.Cars.Length;
        shown=new bool[n];home=new double[n];from=new double[n];start=new double[n];held=new bool[n];prior=new BodyPose[n];
        width=race.Course.Track.BodyWidth;length=race.Course.Track.BodyLength;lap=race.Course.Track.Length;Clock=race.Ticks;
    }
    internal int AfterRace=>overAt<0?0:Steps-overAt;
    internal static bool Possible(PackRace race)=>race.Version>=SimulationVersion.Racecraft;
    internal bool Out(int id)=>shown[id];
    internal bool Any=>Array.IndexOf(shown,true)>=0;
    internal RaceEntry Car(int id)=>run.Cars[id];
    internal double Cap(int id)=>run.SpeedCaps[id];
    internal DriverInputs Inputs(int id)=>run.LiveInputs[id];
    internal BodyPose Pose(int id){
        double t=Fast?RaceWeekend.RenderFraction(Clock):1;var a=prior[id];var b=run.Cars[id].Pose;
        return t>=1?b:new(a.P+(b.P-a.P)*t,(a.F+(b.F-a.F)*t).Unit);
    }
    internal bool Over=>!Any || overAt>=0 && Steps-overAt>=(Pusher>=0 && shown[Pusher]?AfterPush:After);

    // From the step in which the car took the flag. One that stands, or finished in the pit lane, is simply gone.
    internal bool Admit(RaceWeekend w,int id,BodyPose before){
        var from=Race.Cars[id];
        if(from.Speed<3 || from.Reversing || from.OnGravel || !Race.Course.Track.Fits(from.Pose.P,from.Pose.F))return false;
        var c=run.Cars[id];
        c.Model=from.Model;c.S=from.S;c.Speed=from.Speed;c.Pose=from.Pose;c.Tyre=from.Tyre;c.NextGate=from.NextGate;
        c.GripBand=0;c.Join=null;c.SessionStopped=false;prior[id]=before;
        shown[id]=true;home[id]=Home(c.S);
        if(Pusher<0 && Pushes(w,id))Pusher=id;
        run.SpeedCaps[id]=id==Pusher?double.PositiveInfinity:c.Speed;
        // Cars that cross the line side by side each keep their own side until one is clear.
        int side=0;
        if(Beside(c) is {} o){
            side=(c.Pose.P-o.Pose.P).Dot(o.Pose.F.Left)>=0?1:-1;
            if(o.Join.Side==0 && o.Id!=Pusher)run.Take(o,-side);
        }
        run.Take(c,side);
        return true;
    }
    // Home is the pit entry, or the line where there is no pit lane.
    double Home(double s){
        double line=s+lap-length;
        if(Race.Course.Pit is not {} pit)return line;
        double least=s+.35*lap,at=pit.Entry+lap*Math.Ceiling((least-pit.Entry)/lap);
        return at<line+.35*lap?at:line;
    }
    // Alongside, or about to be.
    RaceEntry Beside(RaceEntry c){
        foreach(var o in run.Cars){
            if(o==c || !shown[o.Id])continue;
            double d=Delta(o.S-c.S),closing=Math.Max(0,d>0?c.Speed-o.Speed:o.Speed-c.Speed);
            if(Math.Abs(d)<length+1.5+1.2*closing)return o;
        }
        return null;
    }
    double Delta(double d)=>d-lap*Math.Floor(d/lap+.5);

    // Now and then somebody has seen enough and drives home as fast as the race. Never one of the first ten or of the
    // better half, and at most one a race. Rare as a rule; likelier for a good driver far below his worth, a hot head,
    // a bad day and in the last race of the season.
    bool Pushes(RaceWeekend w,int id){
        var seats=w.Data.Seats;var seat=seats[id];int place=1,better=0;
        foreach(var c in w.Order()){if(c.Id==id)break;place++;}
        double worth=Worth(seat);
        foreach(var o in seats)if(o!=seat && Worth(o)>worth)better++;
        double chance=Chance(place,seats.Length,better+1,place-seat.Grid,seat.Status==EntryStatus.Lapped,seat.Driver.Aggression,
            seat.CompetitorKey==RadioSubject.LegendKey,finale);
        return AlwaysPush?chance>0:Roll(w.Run.Seed,seat.Driver.Id)<chance;
        static double Worth(WeekendSeat s){var d=s.Permanent??s.Driver;return .6*d.Pace+.2*d.Consistency+.2*d.Racecraft;}
    }
    internal static double Roll(int seed,int driver){
        ulong z=unchecked(((ulong)(uint)seed<<32|(uint)driver)*0x9e3779b97f4a7c15UL+0x1d0);
        z=unchecked((z^z>>30)*0xbf58476d1ce4e5b9UL);z=unchecked((z^z>>27)*0x94d049bb133111ebUL);
        return ((z^z>>31)>>11)*(1d/(1UL<<53));
    }
    // rank: the driver's place among the field by ability alone.
    internal static double Chance(int place,int field,int rank,int lost,bool lapped,double aggression,bool legend,bool finale){
        if(place<=10 || place<=field/2)return 0;
        double p=.003;
        if(rank<=field/2 && place-rank>=5)p*=4;
        if(aggression>=.70)p*=3;
        if(lapped || lost>=5)p*=1.5;
        if(finale)p*=3;
        if(legend)p*=6;
        return Math.Min(.5,p);
    }

    internal void Step(){
        Clock++;Steps++;
        if(overAt<0 && Race.Finished)overAt=Steps;
        if(Race.Water!=run.Water)run.Water=Race.Water;
        foreach(var c in run.Cars){
            if(!shown[c.Id])continue;
            prior[c.Id]=c.Pose;
            if(c.S>=home[c.Id]){shown[c.Id]=false;c.SessionStopped=true;continue;}
            if((Clock+c.Id)%6==0)Lane(c);
        }
        foreach(var c in run.Cars)if(shown[c.Id])run.SpeedCaps[c.Id]=Limit(c);
        if(!Any)return;
        foreach(var c in run.Cars){from[c.Id]=start[c.Id]=c.S;held[c.Id]=false;}
        run.Step();
        for(int again=0;again<40 && Separate();again++){}
        while(Hold()){}
    }
    // Still in a knot: whoever touches somebody stays where it was a step ago, where nobody touched anybody.
    bool Hold(){
        bool any=false;
        for(int i=0;i<run.Cars.Length;i++)for(int j=i+1;j<run.Cars.Length;j++){
            if(held[i] && held[j] || !Touch(i,j))continue;
            Stay(i);Stay(j);any=true;
        }
        return any;
        void Stay(int id){
            if(held[id])return;
            var c=run.Cars[id];held[id]=true;c.S=start[id];c.Pose=prior[id];c.Speed=Math.Min(c.Speed,1);
        }
    }
    bool Touch(int i,int j){
        var a=run.Cars[i].Pose;var b=run.Cars[j].Pose;
        return shown[i] && shown[j] && (a.P-b.P).Norm<=length+1 && BodyContact.Conflicts(a,a,b,b,width,length);
    }
    // Last resort: a car that would run into another one waits for a moment.
    bool Separate(){
        bool any=false;
        for(int i=0;i<run.Cars.Length;i++)for(int j=i+1;j<run.Cars.Length;j++){
            if(!Touch(i,j))continue;
            var a=run.Cars[i];var b=run.Cars[j];
            var (rear,front)=Delta(a.S-b.S)<0?(a,b):(b,a);
            if(rear.S==from[rear.Id]){
                // It waits already and the other still swings into its nose: roll back a hand's breadth.
                rear.S=from[rear.Id]-=.04;rear.Pose=new(rear.Pose.P-rear.Pose.F*.04,rear.Pose.F);any=true;continue;
            }
            rear.S=from[rear.Id];rear.Pose=prior[rear.Id];rear.Speed=Math.Min(rear.Speed,Math.Max(0,front.Speed-.5));any=true;
        }
        return any;
    }
    // Which rail a car takes: the racing line, or a side while the one who pushes comes by.
    void Lane(RaceEntry c){
        if(c.S<c.Join.Start+c.Join.Length*.6)return;
        bool wide=c.Join.Side!=0;
        if(c.Id==Pusher){
            // Past the next one on the other side of the road, then back to the racing line.
            RaceEntry next=null;
            foreach(var o in run.Cars)if(o!=c && shown[o.Id] && Delta(o.S-c.S) is var a && a>-(length+1) && a<length+18 && (next==null || a<Delta(next.S-c.S)))next=o;
            int side=next==null?0:-aside;
            if(side!=c.Join.Side)run.Take(c,side);
            return;
        }
        if(Pusher>=0 && shown[Pusher]){
            var p=run.Cars[Pusher];double d=Delta(c.S-p.S),closing=Math.Max(0,p.Speed-c.Speed);
            bool near=d>-(length+4) && d<length+8+3*closing;
            if(near){
                if((!wide || c.Join.Side==-aside) && d>length && Beside(c)==null){
                    // All of them to the same side, so that the other one stays free.
                    if(aside==0)aside=Room(c.S,1)>=Room(c.S,-1)?1:-1;
                    run.Take(c,aside,2);
                }
                return;
            }
        }
        if(wide && Beside(c)==null)run.Take(c,0);
        // How far this side stays from the racing line for the next metres, at the middling place.
        double Room(double s,int side){
            double sum=0;for(int i=1;i<=5;i++)sum+=Math.Min(2*width,(run.Rail(c,s+i*7,side,2).P-run.Rail(c,s+i*7,0).P).Norm);
            return sum/5;
        }
    }
    double Limit(RaceEntry c){
        bool push=c.Id==Pusher;
        double top=run.Models[c.Model].PredictedTopSpeed,cap=double.PositiveInfinity;
        if(!push){
            cap=top*(Pace+.02*(c.Id%3-1))*(c.Join.Reach>1?.65:1);   // moving over, it lifts too
            for(int x=0;x<=24;x+=4)cap=Math.Min(cap,Math.Sqrt(Math.Pow(Bend*run.Bend(c,c.S+x),2)+2*Coast*x));
            // Nobody lifts in front of a car that is still racing for the line.
            foreach(var o in Race.Cars)if(!o.Inactive && o.Pit<PitPhase.Inbound && Delta(c.S-o.S) is >0 and <45)cap=Math.Max(cap,o.Speed-1);
            cap=Math.Max(cap,c.Speed-Coast/Second);
        }
        for(int i=0;i<run.Cars.Length;i++){
            if(i==c.Id)continue;
            bool cooling=shown[i];var o=cooling?run.Cars[i]:Race.Cars[i];
            if(!cooling && (o.Inactive || o.Pit>=PitPhase.Inbound))continue;
            double d=Delta(o.S-c.S);
            if(d<0 || d==0 && o.Id>c.Id || d>70)continue;
            // Side by side, the one behind drops back.
            if(!push && cooling && i!=Pusher && d<length+1.5)cap=Math.Min(cap,Math.Max(Math.Max(4,o.Speed-2),c.Speed-2*Coast/Second));
            if(Clear(c,o,cooling))continue;
            // Never into the other car; and without haste to a comfortable distance.
            // Close by, measure between the cars: in a bend their places on the road say little.
            if(d<length+6)d=(o.Pose.P-c.Pose.P).Norm;
            double gap=d-length-.9,lead=Math.Max(0,o.Speed),room=gap-(push?0:Gap);
            cap=Math.Min(cap,gap<=0?Math.Max(gap>-.7?3:0,lead-1.5):Math.Sqrt(lead*lead+2*Brake*gap));
            cap=Math.Min(cap,Math.Max(room<=0?lead-1:Math.Sqrt(lead*lead+2*Coast*room),c.Speed-2*Coast/Second));
        }
        return cap;
    }
    // Room beside the other car now and for as long as passing it takes.
    bool Clear(RaceEntry c,RaceEntry o,bool cooling){
        double need=width+Side;
        double now=Math.Abs((o.Pose.P-run.Path(c,o.S+Turns(c,o)).P).Dot(run.Path(c,o.S+Turns(c,o)).F.Left));
        if(now<need)return false;
        if(!cooling)return true;
        double closing=Math.Max(c.Id==Pusher?5:1,c.Speed-o.Speed),reach=Math.Min(45,(Delta(o.S-c.S)+2*length)/closing*Math.Max(1,o.Speed)+length);
        for(double x=0;x<=reach;x+=3){
            var a=run.Path(c,o.S+x+Turns(c,o));var b=run.Path(o,o.S+x);
            if(Math.Abs((b.P-a.P).Dot(a.F.Left))<need)return false;
        }
        return true;
    }
    // Whole laps between the two, so that a place of one is a place of the other.
    double Turns(RaceEntry c,RaceEntry o)=>lap*Math.Round((c.S-o.S)/lap);
}

public sealed partial class PackRace {
    // Only the lap after the flag sets a limit for single cars.
    internal double[] SpeedCaps;
    internal static PackRace Cruise(PackRace race){
        var run=new PackRace(race.Course,race.Models,race.Cars.Length,100000,race.Seed){
            Qualifying=true,WeekendPolicy=race.WeekendPolicy,Water=race.Water,TestRules=new(),
            SpeedCaps=new double[race.Cars.Length],LiveInputs=new DriverInputs[race.Cars.Length]};
        foreach(var c in run.Cars){c.SessionStopped=true;c.Launch=0;}
        return run;
    }
    internal BodyPose Rail(RaceEntry c,double s,int side,double reach=0)=>roads[c.Model].Sample(s,new TrafficJoin(side,s,3,0,0){Reach=side==0?0:reach}).Pose;
    internal double Bend(RaceEntry c,double s)=>roads[c.Model].Sample(s,c.Join.Side).Limit;
    internal BodyPose Path(RaceEntry c,double s)=>roads[c.Model].At(s,c.Join).Pose;
    internal void Take(RaceEntry c,int side,double reach=0){
        PrepareGrip();   // a car new here has no handling yet
        c.Join=roads[c.Model].Join(c.S,c.Pose,c.Speed,side,0,reach);roads[c.Model].PrepareJoin(c.Join);
        c.FollowingReference=side==0;
    }
}

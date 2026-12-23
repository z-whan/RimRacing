using System;
using System.Collections.Generic;

namespace RimRacing.Core;

// What the desk has to know about the car on screen. Filled in once by the game side.
internal sealed class RadioSubject {
    public string Competitor;               // WeekendSeat.CompetitorKey
    public int Engine=-1;                   // GarageCar.PowerLevel, -1 when unknown
    public double Aggression;               // WeekendSeat.Driver.Aggression
    public bool SecondSeat;                 // second car of the team
    public int Mate=-1;                     // car of the team-mate in this race, -1 for none
    public bool MateIsLegend;
    public bool Rival;                      // a car of another team: strategy in code, no special lines
    public bool Finale;                     // last round of an FRA season
    public Func<bool> LongWait;             // has won before, but not for a long time; read from the archive, so asked last
    public int Climbed;                     // places won since the grid, set after the flag by RadioBanter
    internal bool Legend=>Competitor==LegendKey;
    internal const string LegendKey="rr-driver-19810729"; // "rr-driver-" + DriverMarket.Legend
    internal string Tone=>Aggression>=.70?"Hot":Aggression<=.42?"Cool":null;
}

// At most one special line a race for the whole team, whoever says it. Not counted: GP2 and the answers to orders.
internal sealed class RadioEggs { public bool Used; }

// One exchange: the lines of <Key>_1D, <Key>_2E and so on, D for the driver and E for the pit wall.
internal readonly record struct RadioTalk(string Key,int Priority);

// Decides what is said and when. No random numbers of the game or the race: the choice follows from
// the seed of the race, so loading a save does not roll again.
internal sealed class RadioDesk {
    const int Second=60;
    internal const int Pause=25*Second,ShortPause=8*Second,Cooldown=150*Second,Most=3,LowEngine=3,Far=9,MostCodes=5,CodePause=60*Second;
    readonly int seed;readonly Func<string,bool> has;readonly RadioSubject who;
    readonly Dictionary<string,int> used=new(),lastAt=new();readonly HashSet<string> eggs=new();
    readonly Dictionary<string,HashSet<int>> spoken=new();
    int saidAt=-9999,orders,beaten;readonly RadioEggs team;
    // `has` tells whether the language files hold a key. It is asked once per key.
    internal RadioDesk(int seed,RadioSubject who,Func<string,bool> has,RadioEggs team=null){this.team=team??new();this.seed=seed;this.who=who;var known=new Dictionary<string,bool>();this.has=k=>known.TryGetValue(k,out bool v)?v:known[k]=has(k);}

    internal static bool Order(RadioEvent e)=>e<=RadioEvent.Auto && e!=RadioEvent.BoxMissed;
    static bool Important(RadioEvent e)=>e is RadioEvent.BoxMissed or RadioEvent.Red or RadioEvent.Restart or RadioEvent.Animal or RadioEvent.RainStart or
        RadioEvent.LastLap or >=RadioEvent.PitGood and <=RadioEvent.PitQueue or >=RadioEvent.Win and not RadioEvent.Code;
    // What a team would not say in plain words on an open channel.
    static bool Strategy(RadioEvent e)=>e is RadioEvent.TyresWorn or RadioEvent.TyresGone or RadioEvent.BoxMissed;

    // An order of the player that the game has accepted. Always answered, at once.
    internal RadioTalk Answer(RadioEvent order,int tick,bool again=false){
        orders++;
        string e=order switch {
            RadioEvent.Save when who.Legend=>Egg("DontWant",.5,false),
            RadioEvent.Save when again=>Egg("AllTheTime",.5,false),
            RadioEvent.Push=>Egg("Hammer",.2,false),
            RadioEvent.Auto=>Egg("Checking",.25,false),
            _=>null};
        if(e==null && who.Legend && orders>=5)e=Egg("Disconnect",1,false);
        saidAt=tick;
        return new(e??Line(order.ToString(),tick),3);
    }
    // Something seen by RadioWatch. Null when nothing is said. What is not said is forgotten, not queued.
    // The car that is not on screen is only heard with the famous line.
    internal RadioTalk? Hear(RadioCall call,int place,bool onScreen=true){
        if(who.Rival && Strategy(call.Event))call=call with {Event=RadioEvent.Code};
        int tick=call.Tick;
        string name=call.Event.ToString();
        string special=who.Rival?null:Special(call,place);
        bool rare=special!=null,main=special=="Egg_Gp2_01";
        if(!onScreen && !main){if(rare)eggs.Remove(special);return null;}
        // Another line has only just been said. The famous one and the end of the race do not wait.
        int since=tick-saidAt,need=main || call.Event is >=RadioEvent.Win and not RadioEvent.Code?0:rare || Important(call.Event)?ShortPause:Pause;
        if(since<need){if(rare)eggs.Remove(special);return null;}
        if(!rare){
            if(!Important(call.Event) && (used.GetValueOrDefault(name)>=(call.Event==RadioEvent.Code?MostCodes:Most) || tick-lastAt.GetValueOrDefault(name,-9999)<(call.Event==RadioEvent.Code?CodePause:Cooldown)))return null;
            special=Line(name,tick);
            if(special==null)return null;
        }else if(!main)team.Used=true;
        used[name]=used.GetValueOrDefault(name)+1;lastAt[name]=saidAt=tick;
        return new(special,main?2:Important(call.Event)?2:1);
    }
    string Special(RadioCall call,int place){
        bool legend=who.Legend,mate=call.Other>=0 && call.Other==who.Mate;
        switch(call.Event){
            // Step 1. No dice: the moment itself is rare enough.
            case RadioEvent.PassedStraight when legend && who.Engine is >=0 and <=LowEngine && !mate:
                beaten++;
                return beaten==1?Egg("Gp2",1,false):beaten==2?Egg(Roll("Beaten")<.5?"Embarrassing":"LessPower",1):null;
            // Step 3.
            case RadioEvent.Attack when legend && mate:
            case RadioEvent.Defend when who.MateIsLegend && mate:return Egg("Faster",.35);
            case RadioEvent.Attack or RadioEvent.Defend when mate && place<=2:return Egg("Multi21",.5);
            case RadioEvent.LapsLeft when legend && place==11:return Egg("Points1800",.6);
            case RadioEvent.LapsLeft when legend && who.Engine is >=0 and <=LowEngine:return Egg("SlowEngine",.12);
            case RadioEvent.LapsLeft when place==1 && who.Tone=="Cool":return Egg("LeaveMeAlone",.5);
            case RadioEvent.Crowded or RadioEvent.Contact when legend && call.Other>=0:return Egg("LeaveSpace",1);
            case RadioEvent.Weaving:return Egg("PingPong",.5);
            case RadioEvent.Contact or RadioEvent.Excursion when Roll("Mishap")<.3:return Egg(call.Event==RadioEvent.Contact?"HitUs":"Stupid",1);
            case RadioEvent.Lapping:return Egg("Paradise",.15);
            case RadioEvent.RainStart when who.Tone=="Hot":return Egg("StayCool",.25);
            case RadioEvent.Red:return Egg("Gloves",.3);
            case RadioEvent.Animal:return Egg("Lizard",.35);
            case RadioEvent.Quiet:return Egg(Roll("Bored")<.5?"Pillow":"Drink",.08);
            case RadioEvent.Win when who.SecondSeat && who.Mate>=0:return Egg("NumberTwo",.7);
            case RadioEvent.Win:return Egg("Lovely",.3);
        }
        // On the way home. Who has just run into the team-mate has other things to say.
        if(call.Event is not (>=RadioEvent.AfterWon and <=RadioEvent.AfterBothPoints) || call.Event==RadioEvent.AfterMateHit)return null;
        string e=legend && who.Finale?Egg("Pleasure",.5):null;
        if(e!=null)return e;
        switch(call.Event){
            case RadioEvent.AfterWon:
                return (legend?Egg("MostBeautiful",.5):null)??(!team.Used && Roll("NeverLeft")<.6 && who.LongWait?.Invoke()==true?Egg("NeverLeft",.6):null)??(who.Climbed>=Far?Egg("Dreaming",.5):null)??
                    (who.Tone=="Hot"?Egg("Concerned",.15):null)??Egg("Braking",.1);
            case RadioEvent.AfterGood or RadioEvent.AfterClimb or RadioEvent.AfterFastStop or RadioEvent.AfterFairFight or RadioEvent.AfterBothPoints:
                return place is 2 or 3?(who.Climbed>=Far?Egg("Comprehend",.5):null)??Egg("MacCheese",.12):place is >=4 and <=6?Egg("Smooth",.12):null;
            case RadioEvent.AfterBad when who.Tone=="Cool":return Egg("Upset",.15);
        }
        return null;
    }
    // Each one at most once a race, and only one a race for the team apart from GP2 and the answers to orders.
    string Egg(string name,double chance,bool counted=true){
        string key="Egg_"+name;
        if(eggs.Contains(key) || !has(key+"_01_1D") && !has(key+"_01_1E") || counted && team.Used || Roll(name)>=chance)return null;
        eggs.Add(key);return key+"_01";
    }
    // The pool of an event: exchanges for anybody and those that suit the driver's temper.
    string Line(string name,int tick){
        var pool=new List<string>();
        foreach(string tone in new[]{"Any",who.Tone})if(tone!=null)
            for(int n=1;n<=20;n++){string key=$"{name}_{tone}{n:00}";if(has(key+"_1D") || has(key+"_1E"))pool.Add(key);}
        if(pool.Count==0)return null;
        // After the race a temper shows more often than not.
        if(who.Tone!=null && Enum.Parse<RadioEvent>(name)>=RadioEvent.AfterWon && pool.FindAll(k=>k.StartsWith(name+"_"+who.Tone)) is {Count:>0} own && Roll(name+"/tone")<.6)pool=own;
        if(!spoken.TryGetValue(name,out var done))spoken[name]=done=new();
        if(done.Count>=pool.Count)done.Clear();
        int at=(int)(Roll(name+used.GetValueOrDefault(name)+"/"+done.Count)*pool.Count);
        while(done.Contains(at))at=(at+1)%pool.Count;
        done.Add(at);if(Order(Enum.Parse<RadioEvent>(name)))used[name]=used.GetValueOrDefault(name)+1;
        return pool[at];
    }
    double Roll(string what){
        uint h=2166136261;
        unchecked{
            h=(h^(uint)seed)*16777619;
            foreach(char c in who.Competitor??"")h=(h^c)*16777619;
            foreach(char c in what)h=(h^c)*16777619;
            h^=h>>16;h*=0x7feb352du;h^=h>>15;h*=0x846ca68bu;h^=h>>16;
        }
        return h/4294967296d;
    }
}

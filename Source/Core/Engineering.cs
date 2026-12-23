using System;
using System.Linq;

namespace RimRacing.Core;

// All modifiers are applied once, before the car and the crew are frozen.
public enum DevelopmentArea { Front, Rear, Power, Suspension, Brakes, Transmission }
public sealed class ResearchProgramme {
    public int[] Levels {get;set;}=new int[6];
    public DevelopmentArea Focus {get;set;}=DevelopmentArea.Power;
    public bool Automatic {get;set;}
    public int Engineer {get;set;}=-1;
    public int Ready {get;set;}
    public const int Work=1250;
    public const int Interval=270000;
    public static int Limit(DevelopmentArea area)=>area switch {
        DevelopmentArea.Power=>3,DevelopmentArea.Brakes=>1,_=>2
    };
    public static int Required(DevelopmentArea area,int step)=>area switch {
        DevelopmentArea.Power=>step+1,DevelopmentArea.Brakes=>2,_=>step*2-1
    };
    public int Done=>Levels.Sum();
    public int UnitLimit=>3+Levels[(int)DevelopmentArea.Power];
    public DevelopmentArea? Next(int grade){
        // Preferred first. Switch to the next feasible project when blocked.
        for(int n=0;n<6;n++){
            var area=(DevelopmentArea)(((int)Focus+n)%6);
            int step=Levels[(int)area]+1;
            if(step<=Limit(area) && Required(area,step)<=grade)return area;
        }
        return null;
    }
    public bool Finish(int pawn,int grade,int tick,DevelopmentArea area){
        if(!Automatic || pawn!=Engineer || pawn<0 || tick<Ready || Next(grade)!=area)return false;
        Advance(area,tick);
        return true;
    }
    void Advance(DevelopmentArea area,int tick){
        Levels[(int)area]++;Ready=tick+Interval;
        if(Done==12)Automatic=false;
    }
    internal void DebugAdvance(int grade,int tick,bool all){
        if(all){
            foreach(var area in Enum.GetValues<DevelopmentArea>())Levels[(int)area]=Limit(area);
            Automatic=false;Ready=0;
        }else if((Next(grade)??Next(5)) is {} next)Advance(next,tick);
    }
}

public readonly record struct CircuitTraits(double Straight,double Fast,double Tight,double Longest) {
    public static CircuitTraits Measure(Circuit track){
        int n=(int)Math.Ceiling(track.Length),straight=0,fast=0,tight=0,span=0,best=0,prefix=0;
        for(int i=0;i<n;i++){
            double k=Math.Abs(track.Sample(i).Curvature);
            if(k<.004){straight++;span++;if(i==prefix)prefix++;best=Math.Max(best,span);}
            else{span=0;if(k<.115)fast++;else tight++;}
        }
        return new((double)straight/n,(double)fast/n,(double)tight/n,Math.Min(n,Math.Max(best,prefix+span)));
    }
}

public readonly record struct SetupSheet(int Front,int Rear,int Suspension,int Brakes,int Transmission) {
    // A single installed brake kit spans both sides. Keep the original
    // signed endpoints in saves and season plans, then mark half steps.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool HalfBrake {get;init;}
    internal static int Range(DevelopmentArea area,int level)=>area==DevelopmentArea.Brakes?2*level:level;
    public int Get(int i)=>i switch {0=>Front,1=>Rear,3=>Suspension,4=>Math.Sign(Brakes)*(HalfBrake?1:2),5=>Transmission,_=>0};
    public SetupSheet Set(int i,int v)=>i switch {
        0=>this with {Front=v},1=>this with {Rear=v},3=>this with {Suspension=v},
        4=>this with {Brakes=Math.Sign(v),HalfBrake=v is -1 or 1},5=>this with {Transmission=v},_=>this
    };
    internal static SetupSheet Preset(WingSetup preset,int[] hardware){
        int direction=preset==WingSetup.LowDrag?-1:preset==WingSetup.HighLoad?1:0;
        return new(direction*hardware[0],direction*hardware[1],0,0,0);
    }
    public SetupSheet Clamp(int[] levels){
        var value=this;
        for(int i=0;i<6;i++){
            int range=Range((DevelopmentArea)i,levels[i]);
            value=value.Set(i,Math.Clamp(Get(i),-range,range));
        }
        return value;
    }
}

public static class Engineering {
    public static int Grade(double intellect,double crafting,double health)=>
        Math.Clamp(1+(int)((.52*intellect+.48*crafting)*Math.Clamp(health,0,1.1)/4),1,5);
    // A vacancy costs more than a junior appointment and cannot perform R&D.
    static readonly (double Power,double Wear,int Service)[] Grades=[
        (.998,1.25,6),(.9985,1.15,4),(.999,1.08,2),(1,1,0),(1.001,.90,-3),(1.002,.80,-6)
    ];
    static int Index(int grade)=>grade is >=1 and <=5?grade:0;
    public static double PowerFactor(int grade)=>Grades[Index(grade)].Power;
    public static double WearFactor(int grade)=>Grades[Index(grade)].Wear;
    public static int ServiceShift(int grade)=>Grades[Index(grade)].Service;
    public static double Power(int level)=>level switch {
        <=0=>1,1=>1.03,2=>1.06,3=>1.09,4=>1.117,5=>1.141,_=>1.162
    };
    public static SetupSheet Recommend(CircuitTraits t,CarSpec car,int[] levels,int grade,double condition){
#if S8_LAB
        if(LabSettings.Current.BalanceBaseline || LabSettings.Current.OriginalAdvice || LabSettings.Current.PreviousCrew)
            return PreviousAdvice(t,car,levels,grade,condition);
#endif
        if(grade<1)return default;
        // A long straight and a high fraction of full throttle are different.
        // A high power/force crossover favours shorter ratios on corner exits.
        double knee=car.WheelPower/car.DriveForce;
        bool flat=t.Straight>.82 || t.Tight<.10 && t.Longest>=120;
        bool open=t.Tight<.10;
        bool loaded=t.Fast>.09 || t.Tight>.16;
        int wing=flat?-1:loaded?1:t.Straight>.78?-1:0;
        int ratio=open?1:knee>=16?-1:1;
        int front=wing,rear=grade>=2?wing:0;
        int spring=grade<2?0:condition<.78?-1:loaded?1:0;
        int braking=0;
        bool slowExits=knee<16 && t.Fast<.09 && t.Tight>.16;
        if(grade>=3){
            if(condition<.70)braking=-1;
            else if(t.Longest>110)braking=1;
            if(slowExits)ratio=0;
        }
        if(grade>=4){
            front=rear=wing*2;
            ratio*=2;
            if(condition>=.78){
                spring=flat?0:1;
                if(wing==0 && t.Straight<.78)front=rear=1;
                braking=t.Longest<85?-1:1;
            }
        }
        if(grade>=5 && condition>=.78){
            if(!flat && (t.Fast>.07 || knee>=16 && t.Tight>.12))front=rear=2;
            if(slowExits && knee>12.7)ratio=-1;
            if(knee>=16 && !open){
                spring=condition>=.90?2:1;
            }else if(t.Longest>100){
                spring=0;
                braking=2;
            }
        }
        // Only an installed, firm spring consumes the extra tread budget.
        var s=new SetupSheet(front,rear,spring,0,ratio).Set(4,braking).Clamp(levels);
        return s.Suspension>0 && s.Brakes>0?s.Set(4,0):s;
    }
#if S8_LAB
    internal static SetupSheet PreviousAdvice(CircuitTraits track,CarSpec car,int[] unlocked,int grade,double condition){
        // A junior crew leaves extremes neutral. Experienced engineers distinguish
        // a long flat-out sector from many short acceleration zones.
        if(grade<=0)return default;
        int depth=grade>=4?2:1;
        double crossover=car.WheelPower/car.DriveForce;
        bool straight=track.Longest>130 || track.Straight>.76;
        bool traction=track.Tight>.18 || condition<.78;
        int aero=straight?-1:track.Fast>.09?1:0;
        int gears=crossover<15?1:traction || !straight || grade>=4?-1:0;
        int brakes=condition<.70?-1:track.Longest>115 && traction?1:0;
        int spring=condition<.78?-1:track.Fast>.09?1:0;
        var sheet=new SetupSheet(aero*depth,grade>=2?aero:0,grade>=2?spring*depth:0,
            grade>=3?brakes:0,gears*depth).Clamp(unlocked);
        if(LabSettings.Current.BalanceBaseline || LabSettings.Current.OriginalAdvice)return sheet;
        // Both recommendations consume tread. On fast tracks keep the
        // suspension choice and leave the extra late braking to the driver.
        // Evaluate the installed range so a locked spring cannot veto brakes.
        return sheet.Suspension>0 && sheet.Brakes>0?sheet with {Brakes=0}:sheet;
    }
#endif
    public static CarSpec Apply(CarSpec car,int grade,int[] hardware,SetupSheet requested,int strategy=0){
        if(car.Version<SimulationVersion.GrandPrix)return car;
        var s=requested.Clamp(hardware);
        int spring=hardware[3],brakes=hardware[4],gears=hardware[5];
        double power=PowerFactor(grade);
        double compliance=.010,cornering=.003;
        bool loaded=s.Brakes>0;
        double brakeSetting=s.Brakes*(s.HalfBrake?.5:1);
        int scrub=(s.HalfBrake?2:5)*s.Brakes;
        double high=.020;
        int gearTrim=s.Transmission;
#if S8_LAB
        var lab=LabSettings.Current;
        if(lab.BalanceBaseline || lab.OriginalSuspension){compliance=.004;cornering=.004;}
        if(lab.BalanceBaseline || lab.OriginalBraking)loaded=false;
        if(lab.BalanceBaseline || lab.OriginalTrim){
            high=.012;gearTrim=0;scrub-=2*s.Transmission;
        }
#endif
        // Short ratios trade terminal power for launch force. Firmer springs
        // favour quick direction changes but cost compliance and tread life.
        return car with {
            Crew=grade,StrategyBias=strategy,
            WheelPower=car.WheelPower*power*(1+.005*gears+high*s.Transmission),
            GearTrim=gearTrim,
            DriveForce=car.DriveForce*power*(1+.006*gears-.017*s.Transmission-compliance*s.Suspension),
            BrakeForce=car.BrakeForce*(1+.025*brakes+.095*brakeSetting),
            LoadedBraking=loaded,HalfBrake=loaded && s.HalfBrake,
            MaxYawRate=car.MaxYawRate*(1+.012*spring+.018*s.Suspension+.011*s.Front),
            LateralGrip=car.LateralGrip*(1+.007*spring+cornering*s.Suspension-.0007*brakeSetting),
            Drag=car.Drag*(1+.033*s.Front+.063*s.Rear),
            Downforce=car.Downforce*(1+.042*s.Front+.075*s.Rear),
            ScrubPercent=3*s.Suspension+scrub+Math.Abs(s.Front-s.Rear)
        };
    }
}

// A small persistent team budget. No pawns or per-tick worker simulation for rivals.
public sealed record RaceDepartment(string Engineer,int Grade,int Since,int Funds,int Unit,int Strategy,
    int SeasonMetres=0,int Changes=0,string Previous=null,string Reason=null) {
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DevelopmentPlan Development {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TechnicalChief Chief {get;init;}
    // Keep the full season distance for accounting. Servicing only moves the
    // wear baseline. Legacy departments may already be below the threshold.
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int ServiceMetres {get;init;}
    double ConditionAt(int distance)=>VehicleCare.Condition((distance-ServiceMetres)*Engineering.WearFactor(Grade),0);
    bool Due=>ConditionAt(SeasonMetres)<=VehicleCare.ServiceThreshold;
    internal double EntryCondition=>Due?1:ConditionAt(SeasonMetres);
    internal RaceDepartment FinishRound(int distance){
        var next=this with {SeasonMetres=SeasonMetres+distance,ServiceMetres=Due?SeasonMetres:ServiceMetres};
        return next.Due?next with {ServiceMetres=next.SeasonMetres}:next;
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string ChineseEngineer {get;init;}
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string PreviousChinese {get;init;}
    public static RaceDepartment Create(int team,int tier,int seed,int year,bool acquisition){
        var r=new Random(unchecked(seed*571+team*997));
        // Consume the original draw even for the fixed FRA seat, preserving strategy.
        int draw=r.Next(3);
        int grade=acquisition?1:tier switch {0=>1+draw,2=>Math.Max(4,3+draw),_=>2+draw};
        var n=DriverNames.Pick(seed,~team,Array.Empty<string>());
        return new(n.Name,grade,year,1800+tier*1250,acquisition?3:3+tier,r.Next(-1,2)){ChineseEngineer=n.Chinese};
    }
    public RaceDepartment Renew(int year,int seed,int team,int income,bool acquisition){
        var r=new Random(unchecked(year*7919+team*127+seed*997));
        int money=Math.Clamp(Funds+income-650-Grade*120,400,12000);
        var next=this with {Funds=money,SeasonMetres=0,ServiceMetres=0};
        if(r.Next(100)<Math.Min(55,8+Math.Max(0,year-Since)*4)){
            var n=DriverNames.Pick(seed,unchecked(~team-year*37),new[]{Engineer,Previous});
            next=next with {Previous=Engineer,PreviousChinese=ChineseEngineer,Engineer=n.Name,ChineseEngineer=n.Chinese,Since=year,Changes=Changes+1,Reason=r.Next(12)==0?"Death":"Left",
                Grade=Math.Clamp(1+r.Next(3)+money/2100,1,5)};
        }
        // The acquisition team can change personnel, but never buys a power upgrade.
        if(acquisition)return next with {Grade=1,Unit=3};
        int cap=Math.Clamp(next.Grade+2,3,6);
        int level=Math.Clamp(Unit+(money>=2400 && r.Next(100)<15*next.Grade?1:money<1200?-1:0),3,cap);
        return next with {Unit=level,Funds=money-(level>Unit?900:0)};
    }
    public CarSpec Prepare(CarSpec spec,CircuitTraits track){
        int tech=Math.Clamp(Grade-1,0,2);
        int[] levels=[tech,tech,0,tech,Math.Min(1,tech),tech];
        double condition=EntryCondition;
        var sheet=Engineering.Recommend(track,spec,levels,Grade,condition);
        return Engineering.Apply(VehicleCare.EntrySpec(spec,condition),Grade,levels,sheet,Strategy);
    }
}

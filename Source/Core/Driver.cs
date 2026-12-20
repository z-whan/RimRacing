using System;
using System.Linq;
using System.Text.Json.Serialization;

namespace RimRacing.Core;

public sealed record DriverProfile(int Id,double Pace,double Consistency,double Racecraft,double Aggression)
{
    // Null in historical frozen profiles. Derive the fifth talent from identity alone.
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)]
    public double? TrainedTyreManagement {get;init;}
    [JsonIgnore] public double TyreManagement=>TrainedTyreManagement??
        (.40+((unchecked((uint)Id*2654435761u)>>16)%561)/1000d);
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double ReactionAdjustment {get;init;}
    public bool Valid()=>TyreManagement is >=0 and <=1 && ReactionAdjustment is >=-.5 and <=.3 && Id>=0 && Pace is >=0 and <=1 && Consistency is >=0 and <=1 && Racecraft is >=0 and <=1 && Aggression is >=0 and <=1;
    public static DriverProfile ForSeat(int seat)=>new(seat,0.55+0.04*(seat*7%11),
        0.42+0.05*(seat*3%11),0.45+0.05*(seat*9%11),0.15+0.07*(seat*5%11));
}

// All state advances on simulation ticks, never on sampling a target or drawing the HUD.
public sealed partial class DriverState
{
    public DriverProfile Profile {get;set;}
    public uint RandomState {get;set;}
    public int Remaining {get;set;}
    public double Form {get;set;}
    public double Target {get;set;}
    public double Reserve {get;set;}
    public int Hesitations {get;set;}
    public bool Hesitating {get;set;}
    public static DriverState Start(DriverProfile profile,int seed){
        uint bits=unchecked(((uint)seed^0x9e3779b9u)*(uint)2654435761+((uint)profile.Id+1)*2246822519u);
        return new(){Profile=profile,RandomState=bits==0?1:bits};
    }
    public bool Valid()=>Profile?.Valid()==true && SessionForm is >=-.16 and <=.16 && RandomState!=0 && Remaining is >=0 and <360 && Form is >=-1 and <=1 && double.IsFinite(Target) && Reserve is >=0 and <=0.25 && Hesitations>=0;
    private double Draw(){
        uint x=RandomState;x^=x<<13;x^=x>>17;x^=x<<5;RandomState=x;
        return x/4294967296d;
    }
    public void Step(){
        if(Remaining==0){
            double spread=1-Profile.Consistency;
            Remaining=150+(int)(Draw()*210);
            Form=Form*0.82+(Draw()-0.5)*0.36;
            Hesitating=Draw()<0.014*spread;
            if(Hesitating)Hesitations++;
            Target=0.012+0.09*(1-Profile.Pace)+spread*(0.14*(Draw()-0.5)+0.13*Form)+(Hesitating?0.11:0);
        }
        Remaining--;
        Reserve+=(Math.Clamp(Target,0,0.25)-Reserve)*0.025;
    }
    public double Demand(double planned,double maximum,double curvature){
        double load=Math.Clamp(Math.Max(Math.Abs(curvature)*12,1-planned/maximum),0,1);
        return planned*(1-Reserve*load);
    }

    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public double SessionForm {get;set;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public bool MutedSessionSample {get;set;}
    internal int ReactionTicks(int gridDraw){
        double u=(gridDraw-3)/21d;
        double ability=Math.Clamp(Profile.Consistency+Profile.ReactionAdjustment,0,1);
        return (int)Math.Round(5+5*(1-ability)+(5+12*(1-ability))*u+9*Math.Pow(u,8));
    }
    internal void StepStyle(bool balanced=false,bool session=true,bool shortTerm=true,bool endurance=false){
        if(balanced){
            double scatter=.28+.72*(1-Profile.Consistency);
            if(Remaining==0){
                // Over a full race one session draw must not overwhelm
                // the repeated laps on which consistency is observable.
                if(session && SessionForm==0)SessionForm=(Draw()-.5)*(endurance?.18:.32);
                else if(!session && shortTerm && !MutedSessionSample){
                    // Keep the paired short-term noise stream aligned with the unmuted run.
                    Draw();MutedSessionSample=true;
                }
                Remaining=shortTerm?150+(int)(Draw()*210):150;
                Hesitating=shortTerm && Draw()<.045*(1-Profile.Consistency);
                if(Hesitating)Hesitations++;
                Target=scatter*(SessionForm+(shortTerm?(Draw()-.5)*.26:0)+(Hesitating?.14:0));
            }
            Remaining--;
            Form+=(Target-Form)*.018;
            Reserve+=((endurance?.075:.065)*(1-Profile.Consistency)-Reserve)*.026;
            return;
        }
        double spread=1-Profile.Consistency;
        if(Remaining==0){
            Remaining=150+(int)(Draw()*210);
            Hesitating=Draw()<.05*spread;
            if(Hesitating)Hesitations++;
            Target=spread*(.025+.14*Draw()+(Hesitating?.14:0));
        }
        Remaining--;
        // The target changes every few seconds. Pedals and steering only see
        // the filtered values, including during an isolated forecast.
        Reserve+=(Math.Min(.25,Target)-Reserve)*.026;
        Form+=(Reserve-.095*spread-Form)*.014;
    }

    internal (double Limit,double Feed,double Steering,double Throttle) Style(double limit,double feed,
        double curvature,double steering,double speed,double contest=0,StintPace pace=StintPace.Normal,bool grandPrix=false){
        double corner=Math.Clamp((Math.Abs(curvature)-.0025)*20,0,1);
        double braking=Math.Clamp(-feed*.14,0,1);
        double load=Math.Max(corner,braking);
        double caution=1-Profile.Pace;
        double reserve=1-(.016+.067*caution+.22*Reserve+.42*Form)*load;
        // Judge the braking point and recover steering on corner exit. A
        // deliberate margin, never a change to the physical grip ceiling.
        if(grandPrix)reserve-=(1-Profile.Racecraft)*(.021*braking+.008*corner);
        // A smaller operating envelope asks for earlier braking. Apply its
        // gradient as a pedal request, with variation in brake application.
        reserve+=contest*.035*braking;
        if(pace!=StintPace.Normal)reserve+=(pace==StintPace.Push?.011:-.012)*load;
        double brake=feed*reserve*reserve*(1+.08*caution+Form);
        double turn=steering+(curvature*((.80+contest)*Form)+.07*caution*(curvature-steering))*corner;
        double power=1-Math.Max(0,.15*caution+Reserve+1.05*Form)*corner*Math.Min(1,speed*.25);
        if(pace==StintPace.Conserve)power*=1-.038*corner;
        if(pace==StintPace.Push)power=Math.Min(1,power+.03*corner);
        return (limit*reserve,brake,turn,power);
    }
}

public static class TeamGrid
{
    public static readonly string[] Codes={"MCL","FER","MER","RBR","WIL","AST","ALP","HAS","RB","AUD","CAD"};
    public static readonly string[] Drivers={"ASH","LIN","FOX","REN","KIM","VALE","SOL","FIN","RAY","KAI","ELM","NOVA","RIO","IVO","ZEN","LOU","LEE","MAX","THEO","JIN","ADA","NOA"};
    public static string DriverCode(int id)=>id>=0 && id<Drivers.Length?Drivers[id]:$"D{id}";
    // Fixed team chassis interpolate two homologated test cars. Both seats get exactly the same specification.
    public static CarSpec[] Models(CarSpec[] bases)=>Codes.Select((code,i)=>{
        var a=bases[i%bases.Length];var b=bases[(i+1)%bases.Length];
        double mix=(i+1)/15d;
        double Blend(double x,double y)=>x+(y-x)*mix;
        return new CarSpec(code,Blend(a.Mass,b.Mass),Blend(a.MaximumSpeed,b.MaximumSpeed),Blend(a.DriveForce,b.DriveForce),
            Blend(a.BrakeForce,b.BrakeForce),Blend(a.LateralGrip,b.LateralGrip),Blend(a.Drag,b.Drag),Blend(a.Downforce,b.Downforce),Blend(a.MaxYawRate,b.MaxYawRate)){Version=a.Version,WheelPower=Blend(a.WheelPower,b.WheelPower)};
    }).ToArray();
}

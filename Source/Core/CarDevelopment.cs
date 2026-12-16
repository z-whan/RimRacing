using System;

namespace RimRacing.Core;

internal enum WingSetup { Balanced, LowDrag, HighLoad }

internal static class CarDevelopment
{
    internal static (int Front,int Rear) Standard(string chassis)=>chassis switch {
        "RR_B" or "Apex"=>(1,2), "RR_C" or "Launch"=>(3,1), _=>(2,1)
    };
    internal static int MigratePower(int level,bool oldPower)=>Math.Clamp(level<0?(oldPower?3:0):level,0,6);

    // A registry may be shared by local meetings and a championship
    // frozen under different rules. Rebuild only the new meeting's copy.
    internal static FrozenCar Rebase(FrozenCar saved,CarSpec source,CarSpec target){
        if(saved.Generation==target.Version || !saved.Endurance && target.Version<SimulationVersion.Endurance)return saved;
        var old=saved.Thaw(source.Version);
        foreach(var setup in Enum.GetValues<WingSetup>())
        for(int bits=0;bits<4;bits++){
            bool power=(bits&1)!=0,aero=(bits&2)!=0;
            if(Compose(source,power,aero,setup,1)==old)
                return FrozenCar.From(Compose(target,power,aero,setup,1));
        }
        // Preserve relative development on custom or pre-package cars.
        static double Scale(double a,double b,double c)=>b>0?c*(a/b):a;
        return FrozenCar.From(target with {
            WheelPower=Scale(old.WheelPower,source.WheelPower,target.WheelPower),
            DriveForce=Scale(old.DriveForce,source.DriveForce,target.DriveForce),
            BrakeForce=Scale(old.BrakeForce,source.BrakeForce,target.BrakeForce),
            LateralGrip=Scale(old.LateralGrip,source.LateralGrip,target.LateralGrip),
            Drag=Scale(old.Drag,source.Drag,target.Drag),
            Downforce=Scale(old.Downforce,source.Downforce,target.Downforce)
        });
    }

    // Existing team packages and historical generators retain their original inputs.
    internal static CarSpec Compose(CarSpec chassis,bool power,bool aero,WingSetup setup,double condition){
        var (front,rear)=Standard(chassis.Id);
        // New AI packages use physical parts also available to the player.
        // Existing cars with the original aero upgrade still use the overload below.
        if(aero && chassis.Version>=SimulationVersion.Endurance){
            (front,rear)=setup switch {WingSetup.LowDrag=>(2,2),WingSetup.HighLoad=>(1,1),_=>(1,2)};
            aero=false;
        }
        return Compose(chassis,power?3:0,front,rear,aero,setup,condition);
    }

    internal static CarSpec Compose(CarSpec chassis,int level,int front,int rear,bool legacyAero,WingSetup setup,double condition){
        var standard=Standard(chassis.Id);
        // Cascade's layered planes carry the most load. Blade is the straight-line choice.
        bool gp=chassis.Version>=SimulationVersion.GrandPrix;
        double FrontDrag(int f)=>f switch {1=>gp?.148:.065,2=>gp?-.082:-.055,_=>0};
        static double FrontLoad(int f)=>f switch {1=>.16,2=>-.12,_=>0};
        double wing=setup==WingSetup.LowDrag?.70:setup==WingSetup.HighLoad?1.40:1;
        double drag=setup==WingSetup.LowDrag?.78:setup==WingSetup.HighLoad?1.30:1;
        if(chassis.Version>=SimulationVersion.Endurance)
            drag=setup==WingSetup.LowDrag?.66:setup==WingSetup.HighLoad?1.46:1;
        double rearChange=(rear==1?1:0)-(standard.Rear==1?1:0);
        double power=chassis.Version>=SimulationVersion.GrandPrix?Engineering.Power(level):1+.03*Math.Clamp(level,0,3);
        var configured=chassis with {
            WheelPower=chassis.WheelPower*power, DriveForce=chassis.DriveForce*power,
            Drag=chassis.Drag*drag*(legacyAero?.92:1)*(1+(FrontDrag(front)-FrontDrag(standard.Front))+(gp?.146:.06)*rearChange),
            Downforce=chassis.Downforce*wing*(legacyAero?1.20:1)*(1+(FrontLoad(front)-FrontLoad(standard.Front))+.17*rearChange)
        };
        return VehicleCare.EntrySpec(configured,condition);
    }
}

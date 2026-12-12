using System;

namespace RimRacing.Core;

internal enum WingSetup { Balanced, LowDrag, HighLoad }

internal static class CarDevelopment
{
    internal static (int Front,int Rear) Standard(string chassis)=>chassis switch {
        "RR_B" or "Apex"=>(1,2), "RR_C" or "Launch"=>(3,1), _=>(2,1)
    };
    internal static int MigratePower(int level,bool oldPower)=>Math.Clamp(level<0?(oldPower?3:0):level,0,3);

    // Existing team packages and historical generators retain their original inputs.
    internal static CarSpec Compose(CarSpec chassis,bool power,bool aero,WingSetup setup,double condition){
        var (front,rear)=Standard(chassis.Id);
        return Compose(chassis,power?3:0,front,rear,aero,setup,condition);
    }

    internal static CarSpec Compose(CarSpec chassis,int level,int front,int rear,bool legacyAero,WingSetup setup,double condition){
        var standard=Standard(chassis.Id);
        // Cascade's layered planes carry the most load. Blade is the straight-line choice.
        static double FrontDrag(int f)=>f switch {1=>.065,2=>-.055,_=>0};
        static double FrontLoad(int f)=>f switch {1=>.16,2=>-.12,_=>0};
        double wing=setup==WingSetup.LowDrag?.70:setup==WingSetup.HighLoad?1.40:1;
        double drag=setup==WingSetup.LowDrag?.78:setup==WingSetup.HighLoad?1.30:1;
        double rearChange=(rear==1?1:0)-(standard.Rear==1?1:0);
        double power=1+.03*Math.Clamp(level,0,3);
        var configured=chassis with {
            WheelPower=chassis.WheelPower*power, DriveForce=chassis.DriveForce*power,
            Drag=chassis.Drag*drag*(legacyAero?.92:1)*(1+(FrontDrag(front)-FrontDrag(standard.Front))+.06*rearChange),
            Downforce=chassis.Downforce*wing*(legacyAero?1.20:1)*(1+(FrontLoad(front)-FrontLoad(standard.Front))+.17*rearChange)
        };
        return VehicleCare.EntrySpec(configured,condition);
    }
}

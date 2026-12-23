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

    // A modern package is a parts list. The engineer (or the player's
    // single setup sheet) is the only source of adjustable incidence.
    internal static bool PhysicalPackage(SimulationVersion version){
#if S8_LAB
        if(LabSettings.Current.OriginalPackages || LabSettings.Current.BalanceBaseline)return false;
#endif
        return version>=SimulationVersion.GrandPrix;
    }
    internal static (int Front,int Rear) RivalParts(string id,bool kit,WingSetup type)=>
        !kit?Standard(id):type switch {WingSetup.LowDrag=>(2,2),WingSetup.HighLoad=>(1,1),_=>(1,2)};

    internal static CarSpec Privateer(CarSpec chassis,int level,WingSetup type,double condition){
        bool physical=PhysicalPackage(chassis.Version);
        var parts=RivalParts(chassis.Id,physical && type!=WingSetup.Balanced,type);
        var car=Compose(chassis,level,parts.Front,parts.Rear,false,physical?WingSetup.Balanced:type,condition);
        return physical?Engineering.Apply(car,0,new int[6],default):car;
    }

    // Only unstarted roster entries with the old factory combination
    // qualify. Preserve power, condition, every other field and custom cars.
    internal static FrozenCar AlignWings(FrozenCar saved,CarSpec chassis){
        if(!saved.GrandPrix || saved.Id!=chassis.Id || chassis.Version!=SimulationVersion.GrandPrix)return saved;
        var car=saved.Thaw();
        foreach(var type in new[]{WingSetup.LowDrag,WingSetup.HighLoad})
        foreach(bool kit in new[]{false,true}){
            var (front,rear)=RivalParts(car.Id,kit,type);
            var before=Compose(chassis,0,front,rear,false,type,1);
            if(before.Drag!=car.Drag || before.Downforce!=car.Downforce)continue;
            var after=Compose(chassis,0,front,rear,false,WingSetup.Balanced,1);
            return FrozenCar.From(car with {Drag=after.Drag,Downforce=after.Downforce});
        }
        return saved;
    }

    // BAL3 raised two chassis. The garage reads the new figure at once, so the running AI season gets it too.
    // Only the former factory grip qualifies. Custom cars and frozen weekends keep theirs.
    internal static FrozenCar AlignGrip(FrozenCar saved,CarSpec chassis){
        if(!saved.GrandPrix || saved.Id!=chassis.Id || chassis.Version!=SimulationVersion.GrandPrix)return saved;
        double former=saved.Id switch {"RR_B"=>1.724,"RR_C"=>1.64,_=>0};
        var car=saved.Thaw();
        return former>0 && car.LateralGrip==former && chassis.LateralGrip!=former?FrozenCar.From(car with {LateralGrip=chassis.LateralGrip}):saved;
    }

    // Historical generators retain their original inputs.
    internal static CarSpec Compose(CarSpec chassis,bool power,bool aero,WingSetup setup,double condition){
        var (front,rear)=Standard(chassis.Id);
        // New AI packages use physical parts also available to the player.
        // Existing cars with the original aero upgrade still use the overload below.
        if(aero && chassis.Version>=SimulationVersion.Endurance){
            (front,rear)=RivalParts(chassis.Id,true,setup);
            aero=false;
        }
        return Compose(chassis,power?3:0,front,rear,aero,PhysicalPackage(chassis.Version)?WingSetup.Balanced:setup,condition);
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

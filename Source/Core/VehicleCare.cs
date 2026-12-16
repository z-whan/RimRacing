using System;

namespace RimRacing.Core;

internal static class VehicleCare
{
    internal static double Condition(double metres,double servicedAt)=>Math.Clamp(1-(metres-servicedAt)/180000,0,1);
    internal const double Caution=.80, ServiceThreshold=.70, Critical=.60;
    // Continuous output curve. Odometer wear is unchanged, including engineer
    // modifiers. The marginal penalty doubles below 80%, then rises at 60%.
    internal static double Output(double condition){
        double c=Math.Clamp(condition,0,1);
        return c>=Caution?1-.05*(1-c):
            c>=Critical?.99-.10*(Caution-c):.97-.40*(Critical-c);
    }
    internal static CarSpec EntrySpec(CarSpec chassis,double condition){
        double output=Output(condition);
        return chassis with {WheelPower=chassis.WheelPower*output,DriveForce=chassis.DriveForce*output};
    }
}

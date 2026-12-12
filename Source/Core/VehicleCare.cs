using System;

namespace RimRacing.Core;

internal static class VehicleCare
{
    internal static double Condition(double metres,double servicedAt)=>Math.Clamp(1-(metres-servicedAt)/180000,0,1);
    internal static CarSpec EntrySpec(CarSpec chassis,double condition)=>
        chassis with {WheelPower=chassis.WheelPower*(.80+.20*condition),DriveForce=chassis.DriveForce*(.80+.20*condition)};
}

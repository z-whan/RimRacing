using System;

namespace RimRacing.Core;

public readonly record struct Pose(double X, double Z, double HeadingDegrees);

// One step per map tick. Only the integer elapsed tick count needs serializing.
public static class Oval
{
    public const int LapTicks = 720;
    public const double RadiusX = 10;
    public const double RadiusZ = 6;

    public static Pose Sample(long elapsed)
    {
        double angle = (elapsed % LapTicks) * (2 * Math.PI / LapTicks);
        double sin = Math.Sin(angle);
        double cos = Math.Cos(angle);
        // The nose points north (+Z) at zero yaw; positive yaw turns east.
        return new Pose(RadiusX * cos, RadiusZ * sin,
            Math.Atan2(-RadiusX * sin, RadiusZ * cos) * 180 / Math.PI);
    }
}

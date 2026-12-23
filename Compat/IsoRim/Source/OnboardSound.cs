using System;
using System.Linq.Expressions;
using HarmonyLib;
using RimRacing.Core;
using RimRacing.Integration;
using RimRacing.Presentation;
using UnityEngine;
using Verse;

namespace RimRacing.IsoRimCompat;

// What the onboard camera hears. RimRacing's own engine synthesis does all of it (distance, left and right, Doppler, the
// nearest cars on their own and the rest as a field); it only hears from the middle of the map view, north up. While a
// camera rides a car, the cars are handed to it as they lie around that camera. Off the car nothing is touched.
internal static class OnboardSound
{
    // Distances count for more aboard: in the cockpit the car's own engine covers the others sooner. Much above 2.2 the
    // cars around it all fall into the distant field and lose their own places left and right.
    const double Cockpit=2.2, Chase=1.3;
    static readonly AccessTools.FieldRef<object> field=AccessTools.StaticFieldRefAccess<object>(AccessTools.Field("RimRacing.Integration.RaceAudio:cars"));
    static Action<object,int,CarTelemetry,V> put;
    static bool failed;
    public static int Heard;   // read by the test probe

    internal static void Install(Harmony harmony)
    {
        // SoundCar is internal to RimRacing: array[i]=new SoundCar(telemetry,forward), compiled once.
        var car=AccessTools.TypeByName("RimRacing.Presentation.SoundCar");
        var to=Expression.Parameter(typeof(object));var i=Expression.Parameter(typeof(int));
        var t=Expression.Parameter(typeof(CarTelemetry));var f=Expression.Parameter(typeof(V));
        put=Expression.Lambda<Action<object,int,CarTelemetry,V>>(Expression.Assign(
            Expression.ArrayAccess(Expression.Convert(to,car.MakeArrayType()),i),
            Expression.New(AccessTools.Constructor(car,new[]{typeof(CarTelemetry),typeof(V)}),t,f)),to,i,t,f).Compile();
        harmony.Patch(AccessTools.Method("RimRacing.Presentation.EngineScene:Plan"),prefix:new HarmonyMethod(typeof(OnboardSound),nameof(Engines)));
        harmony.Patch(AccessTools.Method("RimRacing.Presentation.PitMixer:Enqueue"),prefix:new HarmonyMethod(typeof(OnboardSound),nameof(Pit)));
    }

    // RaceAudio has just filled the array from telemetry and does so anew every time, so it may be changed here.
    static void Engines(ref V camera,ref double viewWidth,ref EnginePerspective perspective)
    {
        if(failed || !Onboard.Ears(out var manager,out var ear,out double yaw,out var motion,out var current))return;
        try
        {
            var cars=field();var race=manager.Pack;
            if(cars is not Array a || a.Length!=race.Cars.Length)return;
            double near=current.Mic==EngineMic.Cockpit?Cockpit:Chase;
            foreach(var c in race.Cars)
            {
                if(!manager.TryTelemetry(c.Id,out var t))continue;
                var at=Turn(t.Position-ear,yaw);
                // Doppler from how the two move against each other, not from the other car's speed alone.
                double speed=t.State==MotorState.Reverse?-t.Speed:t.Speed;
                var f=manager.Heading(c);var going=Turn(new V(f.X*speed-motion.X,f.Z*speed-motion.Z),yaw);
                double pace=Math.Sqrt(going.X*going.X+going.Z*going.Z);
                double sign=t.State==MotorState.Reverse?-1:1;
                var ahead=pace<1e-6?new V(0,1):new V(sign*going.X/pace,sign*going.Z/pace);
                put(cars,c.Id,t with{Position=new V(ear.X+at.X*near,ear.Z+at.Z*near),Speed=pace},ahead);
            }
            camera=ear;viewWidth=0;perspective=current;
            Heard++;
        }
        catch(Exception e){Fail(e);}
    }
    static void Pit(ref V position,ref V listener,ref double height)
    {
        if(failed || !Onboard.Ears(out _,out var ear,out double yaw,out _,out _))return;
        var at=Turn(position-ear,yaw);
        position=new V(ear.X+at.X,ear.Z+at.Z);listener=ear;height=3;
    }
    // x to the right of the camera, z ahead of it.
    static V Turn(V d,double yaw)
    {
        double s=Math.Sin(yaw),c=Math.Cos(yaw);
        return new V(d.X*c-d.Z*s,d.X*s+d.Z*c);
    }
    static void Fail(Exception e){failed=true;Log.Warning("[RimRacing 3D] The onboard camera hears from the map view: "+e);}
}

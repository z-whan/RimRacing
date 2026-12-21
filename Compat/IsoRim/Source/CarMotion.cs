using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimRacing.Core;
using RimRacing.Integration;
using UnityEngine;

namespace RimRacing.IsoRimCompat;

// Rolling and steered wheels, worked out from where a car is drawn from one frame to the next. Nothing is read from the
// physics and nothing is written back. StudioSprites.Draw is not told which car it draws, so the two callers that draw
// moving cars are bracketed and the car is found again by its position.
public static class CarMotion
{
    // The tyre is a 16-sided drum: a step of half a side (11.25 degrees) or more would look like rolling backwards.
    public const float MaxStep=.19f;
    public const float MaxSteer=24;       // degrees
    const float SteerTime=.09f;           // seconds
    const float Jump=6;                   // cells in one frame: moved to another place, not driven there

    public sealed class Pose
    {
        public float Spin;                // radians, forward positive
        public float Curve;               // 1/cells, right positive
        internal Vector2 At;internal float Yaw,Since;internal int Frame=-2;
    }

    // Set from the mesh (Cars3D): wheel radius and the distance between the axles.
    internal static float Radius=.2f,Wheelbase=2.05f;
    static readonly ConditionalWeakTable<object,Pose> poses=new();
    static Func<RaceManager,RaceEntry,BodyPose> renderPose;
    static Func<RaceManager,Verse.IntVec3> raceOrigin;
    static RaceManager racing;
    static object trial;
    static int next;
    // The car last recognised by Current, and its race (null on a timed lap).
    internal static object Car;
    internal static RaceManager Racing=>racing;
    // Read by the test probe.
    public static int Unknown;
    public static Pose Drawn(object car)=>poses.TryGetValue(car,out var p)?p:new();

    internal static void Install(Harmony harmony)
    {
        renderPose=AccessTools.MethodDelegate<Func<RaceManager,RaceEntry,BodyPose>>(AccessTools.Method(typeof(RaceManager),"RenderPose"));
        raceOrigin=AccessTools.MethodDelegate<Func<RaceManager,Verse.IntVec3>>(AccessTools.PropertyGetter(typeof(RaceManager),"RaceOrigin"));
        harmony.Patch(AccessTools.Method(typeof(RaceManager),"DrawPack"),prefix:new HarmonyMethod(typeof(CarMotion),nameof(PackStart)),finalizer:new HarmonyMethod(typeof(CarMotion),nameof(PackEnd)));
        harmony.Patch(AccessTools.Method(typeof(RaceManager),"DrawTrial"),prefix:new HarmonyMethod(typeof(CarMotion),nameof(TrialStart)),finalizer:new HarmonyMethod(typeof(CarMotion),nameof(End)));
    }
    static void PackStart(RaceManager __instance){racing=__instance;next=0;}
    static void TrialStart(RaceManager __instance)=>trial=__instance.Trial;
    static void End(){racing=null;trial=null;}
    // The last of the two: DrawTrial comes before it, and it is called with or without a race.
    static void PackEnd(RaceManager __instance){End();if(__instance.map==Verse.Find.CurrentMap){Sparks.Draw(__instance.map);TailLights.Draw();}}

    // Null for a car that is not being driven: parked ones keep their wheels straight.
    internal static Pose Current(Vector3 pos,Quaternion rotation)
    {
        object car=trial;
        if(racing!=null)
        {
            // DrawPack goes through the cars in order, leaving some out.
            var cars=racing.Pack.Cars;var origin=raceOrigin(racing);
            for(int i=next;i<cars.Length && car==null;i++)
            {
                var p=renderPose(racing,cars[i]).P;
                if(Mathf.Abs((float)p.X+origin.x-pos.x)<1e-3f && Mathf.Abs((float)p.Z+origin.z-pos.z)<1e-3f){car=cars[i];next=i+1;}
            }
            if(car==null)Unknown++;
        }
        Car=car;
        if(car==null)return null;
        try{Sparks.Step(car,pos,rotation);}catch(Exception e){Sparks.Fail(e);}
        return Step(car,pos,rotation.eulerAngles.y,Time.frameCount,Time.unscaledDeltaTime);
    }

    public static Pose Step(object car,Vector3 pos,float yaw,int frame,float seconds)
    {
        var s=poses.GetValue(car,_=>new Pose());
        if(s.Frame==frame)return s;
        var at=new Vector2(pos.x,pos.z);
        var moved=at-s.At;
        // Not drawn last frame (2D view, another map) or moved elsewhere: start again from here.
        if(s.Frame!=frame-1 || moved.magnitude>Jump){if(moved.magnitude>Jump)s.Curve=0;s.At=at;s.Yaw=yaw;s.Since=0;s.Frame=frame;return s;}
        s.Frame=frame;
        s.Since=Mathf.Min(s.Since+seconds,.1f);
        float a=yaw*Mathf.Deg2Rad,forward=moved.x*Mathf.Sin(a)+moved.y*Mathf.Cos(a);
        // Races move in ticks, so several frames can show the same place. A stopped car keeps its wheels as they are.
        if(Mathf.Abs(forward)<1e-3f)return s;
        s.Spin=Mathf.Repeat(s.Spin+Mathf.Clamp(forward/Radius,-MaxStep,MaxStep),2*Mathf.PI);
        float limit=Mathf.Tan(MaxSteer*Mathf.Deg2Rad)/Wheelbase;
        float curve=Mathf.Clamp(Mathf.DeltaAngle(s.Yaw,yaw)*Mathf.Deg2Rad/forward,-limit,limit);
        // A crawling car's heading says little about its path: below .03 cells a step it counts for less.
        s.Curve+=(curve-s.Curve)*(1-Mathf.Exp(-s.Since/SteerTime))*Mathf.Min(1,Mathf.Abs(forward)/.03f);
        s.At=at;s.Yaw=yaw;s.Since=0;
        return s;
    }

    // Degrees for the front wheel standing x cells right of the middle: the inner one turns further.
    public static float Steer(Pose p,float x)=>
        Mathf.Clamp(Mathf.Atan(Wheelbase*p.Curve/Mathf.Max(.2f,1-p.Curve*x))*Mathf.Rad2Deg,-MaxSteer,MaxSteer);
    public static Quaternion Turn(Pose p,float steer)=>Quaternion.AngleAxis(steer,Vector3.up)*Quaternion.AngleAxis(p.Spin*Mathf.Rad2Deg,Vector3.right);
}

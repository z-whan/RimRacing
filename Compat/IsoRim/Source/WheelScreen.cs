using System;
using System.Linq;
using RimRacing.Core;
using RimRacing.Integration;
using UnityEngine;

namespace RimRacing.IsoRimCompat;

// The display on the steering wheel, drawn only while the onboard camera sits in that car's cockpit. It shows what the
// driver dashboard shows, from the same public telemetry. Unlit, so it stays readable at night.
[Verse.StaticConstructorOnStartup]
internal static class WheelScreen
{
    static readonly Vector3 Centre=new(0,.382f,.167f);
    const float Unit=.001f;
    internal static bool Ready=>mesh!=null && material!=null && builtRace!=null;

    static readonly StrokeCanvas canvas=new(Unit);
    static readonly Color Back=StrokeCanvas.Back,Ink=StrokeCanvas.Ink,Dim=StrokeCanvas.Dim,Off=StrokeCanvas.Off,
        Yellow=StrokeCanvas.Yellow,Red=StrokeCanvas.Red,Blue=StrokeCanvas.Blue,Green=StrokeCanvas.Green;
    static Mesh mesh;
    static Material material;
    static int builtTick=-1,builtCar=-1,rank,rankTick;
    static PackRace builtRace;
    static bool scaled;

    public static int Shown;        // read by the test probe: times drawn
    public static string Says="";   // and what it said

    internal static void Draw(RaceManager manager,RaceEntry car,Vector3 at,float heading)
    {
        var race=manager.Pack;
        if(material==null){material=IsoRim.Api.MakeBlendMaterial("RimRacing 3D wheel screen",3151);if(material==null)return;}
        if(mesh==null){mesh=new Mesh{name="RimRacing 3D wheel screen"};mesh.MarkDynamic();builtTick=-1;}
        bool other=race!=builtRace || car.Id!=builtCar || manager.ShownTicks<builtTick;
        if(other || manager.ShownTicks>=builtTick+4 || builtTick<0 || scaled!=RimRacingMod.RealisticSpeed)
        {
            if(!manager.TryTelemetry(car.Id,out var t))return;
            if(other || race.Ticks>=rankTick+10){rankTick=race.Ticks;rank=Array.FindIndex((manager.Weekend?.Order()??race.Order()).ToArray(),c=>c.Id==car.Id)+1;}
            scaled=RimRacingMod.RealisticSpeed;
            builtRace=race;builtCar=car.Id;builtTick=manager.ShownTicks;
            Build(manager,race,car,t);
        }
        var place=Matrix4x4.TRS(new Vector3(at.x,0,at.z),Quaternion.identity,new Vector3(1,1/IsoRim.Api.HeightSquash,1))*Matrix4x4.Rotate(Quaternion.AngleAxis(heading,Vector3.up));
        // Use the rendered wheel angle, not an independent steering simulation.
        float turn=CarMotion.Steer(CarMotion.Drawn(car),0);
        var tilt=Quaternion.AngleAxis(18,Vector3.right)*Quaternion.AngleAxis(-turn*.84f,Vector3.forward);
        var pose=IsoRim.Api.DrawnMatrix(place*Matrix4x4.TRS(Centre,tilt,Vector3.one));
        CockpitWheel.Draw(pose,manager.map.skyManager.CurSkyGlow);
        Graphics.DrawMesh(mesh,pose,material,0);
        Shown++;
    }

    static void Build(RaceManager manager,PackRace race,RaceEntry car,CarTelemetry t)
    {
        canvas.Clear();canvas.Depth=-.0024f;
        var (gear,speed,lap)=canvas.Dials(race,car,t,rank);
        Write("RAD",-52,23,3.6f,Ink,.5f);Write("LIM",52,23,3.6f,Ink,.5f);
        Write("BAL",-52,-30,3.6f,Ink,.5f);Write("MAP",52,-30,3.6f,Ink,.5f);
        // Recessed button legends sit on the caps, above the carbon face.
        canvas.Depth=-.0042f;
        Write("N",-53,10,4,Back,.5f);Write("P",53,10,4,Back,.5f);
        Write("-", -53,-5,4,Ink,.5f);Write("+",53,-5,4,Ink,.5f);
        Write("L",-52,-20,3.8f,Back,.5f);Write("R",52,-20,3.8f,Back,.5f);
        Write("C",-66,21,4,Back,.5f);Write("X",66,21,4,Ink,.5f);
        canvas.Depth=-.0024f;

        string tyre="",gap="";
        if(car.Tyre is {} set)
        {
            float left=Mathf.Clamp01((float)set.Remaining);
            var ring=StrokeCanvas.Rubber(set.Compound);
            tyre=$"{set.Compound.ToString()[..1].ToUpperInvariant()} {left*100:F0}%";
            Write(tyre,-37,-14.5f,5.25f,left<.35f?Red:ring,0);
            Box(-37,-18,-13,-16.5f,Off);Box(-37,-18,-37+24*left,-16.5f,ring);
        }
        else Write("BRK",-36,-15,4,Dim,0);
        // Last lap against the best one, where laps are timed.
        bool qualifying=manager.Weekend?.IsQualifying==true;
        var seat=manager.Weekend?.Data.Seats[car.Id];
        var last=(qualifying?seat?.Qualifying:seat?.Race)?.LastOrDefault();var best=seat?.Best(qualifying);
        if(last?.Valid==true && best!=null)
        {
            double d=last.Seconds-best.Seconds;
            gap=d.ToString("+0.00;-0.00;0.00",System.Globalization.CultureInfo.InvariantCulture);
            if(gap.Length<=7)Write(gap,37,-15,4.25f,d<=0?Green:Yellow,1);
        }
        else Write("THR",36,-15,4,Dim,1);
        string note=t.State==MotorState.Red?"RED":car.Pit!=PitPhase.Track?"PIT":car.BlueFor!=0?"BLUE":"";
        if(note!=""){
            Color flag=note=="PIT"?Yellow:note=="BLUE"?Blue:Red;
            Box(-11,-18,11,-8,flag);Write(note,0,-15.8f,5.1f,Back,.5f);
            for(int s=-1;s<=1;s+=2)Box(s*43-1,-18,s*43+1,21,flag);
        }
        else Write(t.Rpm.ToString("F0"),0,-15.4f,5.1f,Ink,.5f);

        canvas.Apply(mesh);
        mesh.bounds=new Bounds(Vector3.zero,Vector3.one);
        Says=$"{gear} | {speed} | P{rank} | {lap} | {t.Rpm:F0} rpm | {tyre} | {gap} | {note}";
    }

    static void Write(string text,float x,float y,float height,Color colour,float align)=>canvas.Write(text,x,y,height,colour,align);
    static void Box(float x0,float y0,float x1,float y1,Color colour)=>canvas.Box(x0,y0,x1,y1,colour);
    internal static void Release()
    {
        if(mesh!=null)UnityEngine.Object.Destroy(mesh);
        if(material!=null)UnityEngine.Object.Destroy(material);
        CockpitWheel.Release();
        mesh=null;material=null;builtRace=null;builtTick=builtCar=-1;
    }
}

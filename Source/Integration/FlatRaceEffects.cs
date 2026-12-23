using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using RimRacing.Core;
using UnityEngine;
using Verse;
using Object=UnityEngine.Object;

namespace RimRacing.Integration;

public sealed partial class RaceManager
{
    // One optional draw after both kinds of driven car. IsoRim skips it in the 3D view.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void DrawFlatRaceEffects()
    {
        if(FlatRaceEffects.Failed || Find.CameraDriver.RootSize>45)return;
        try{
            if(!FlatRaceEffects.Begin(map,(object)Pack??Trial,Pack!=null?ShownTicks:Trial.Steps))return;
            if(Trial is {Finished:false} t){
                var pose=t.Pose;
                FlatRaceEffects.Add(t,0,pose.Position,pose.Forward,t.Speed,(t as TrackedTrial)?.Brake??0,false);
            }
            if(Pack!=null && (Weekend==null || Weekend.Active || Weekend.Data.Phase==WeekendPhase.Grid || Lingering)){
                var origin=RaceOrigin;
                foreach(var c in Pack.Cars){
                    if(!Driven(c) || !TryTelemetry(c.Id,out var sample))continue;
                    var pose=RenderPose(c);
                    bool racing=sample.State==MotorState.Racing;
                    FlatRaceEffects.Add(c,c.Id,pose.P+new V(origin.x,origin.z),pose.F,sample.Speed,
                        racing?sample.Inputs.Brake:0,racing && sample.Inputs.Throttle<.08 && sample.Speed>8);
                }
            }
            FlatRaceEffects.Submit();
        }catch(Exception e){FlatRaceEffects.Disable(e);}
    }
}

// In plan view the vertical wing plates disappear. A slim centre bar and two points read at track scale.
// Short tapered streaks are phased by the game tick, not by renderer FPS or the simulation's random stream.
[StaticConstructorOnStartup]
internal static class FlatRaceEffects
{
    sealed class State
    {
        internal int Frame=-2,Tick,Lift=-100,Coast=-100,Burst=-100;
        internal bool Braking;
    }
    static readonly ConditionalWeakTable<object,State> states=new();
    static readonly List<Vector3> points=new(2048);
    static readonly List<Color> colors=new(2048);
    static readonly List<Vector2> uv=new(2048);
    static readonly List<int> triangles=new(3072);
    static Mesh mesh;
    static Material material;
    static int tick,last,step,revision;
    static readonly System.WeakReference<object> rendered=new(null);
    static float phase,pixel,height;
    static bool dull,showLights,showSparks;

    internal static bool Failed;
    internal static int Frame=-1,Lamps,Flashing,Streaks,Bursts;
    internal static Vector3 LastSpark;
    internal static int Vertices=>points.Count;

    internal static bool Begin(Map map,object race,int progress)
    {
        int now=Find.TickManager.TicksGame,frame=Time.frameCount;
        float scale=2*Find.CameraDriver.RootSize/Screen.height;
        bool adjacent=Frame==frame-1;
        Frame=frame;
        // The mesh is in world space. A pan, or another render frame during this tick, needs only a draw.
        bool lights=RimRacingMod.ShowTailLights,sparks=RimRacingMod.ShowSparks;
        if(adjacent && lights==showLights && sparks==showSparks && now==tick && scale==pixel &&
            progress==step && rendered.TryGetTarget(out var old) && old==race){
            if(points.Count>0)Graphics.DrawMesh(mesh,Matrix4x4.identity,material,0);
            return false;
        }
        showLights=lights;showSparks=sparks;
        revision+=adjacent?1:2;
        rendered.SetTarget(race);step=progress;
        points.Clear();colors.Clear();uv.Clear();triangles.Clear();
        Lamps=Flashing=Streaks=0;
        tick=now;
        if(tick>last && tick-last<=60)
            phase=Mathf.Repeat(phase+(tick-last)*.04f/Mathf.Max(1,Find.TickManager.TickRateMultiplier),1);
        last=tick;
        pixel=scale;
        height=AltitudeLayer.Pawn.AltitudeFor()+.012f;
        var weather=map.weatherManager;
        dull=weather.RainRate>.1f || weather.SnowRate>.1f || weather.CurWeatherAccuracyMultiplier<.85f || map.skyManager.CurSkyGlow<.35f;
        return true;
    }

    internal static void Add(object car,int id,V center,V forward,double speed,double brake,bool coast)
    {
        var s=states.GetValue(car,static _=>new State());
        if(s.Frame!=revision-1 || tick<s.Tick || tick-s.Tick>60){
            s.Lift=s.Coast=s.Burst=tick-100;
            s.Braking=false;
        }
        s.Tick=tick;s.Frame=revision;
        if(coast){
            if(tick-s.Coast>8)s.Lift=tick;
            s.Coast=tick;
        }
        bool flash=showLights && tick-s.Coast<=8 && s.Coast-s.Lift>=6;
        if(flash)Flashing++;
        bool lit=showLights && (flash?Mathf.Repeat(phase+id*.37f,1)<.52f:dull);
        if(brake<.25)s.Braking=false;
        if(!showSparks){
            s.Burst=tick-100;
            if(brake>.60)s.Braking=true;
        }else if(!s.Braking && brake>.60 && speed>17 && tick-s.Burst>24){
            s.Braking=true;s.Burst=tick;Bursts++;
        }
        int age=tick-s.Burst;
        if(!lit && age>=15)return;
        var f=new Vector3((float)forward.X,0,(float)forward.Z);
        var r=new Vector3(f.z,0,-f.x);
        var tail=new Vector3((float)center.X,height,(float)center.Z)-f*1.412f;
        if(lit){
            Lamps++;
            float h=Mathf.Max(.04f,.78f*pixel);
            var red=new Color(1,.045f,.012f,.96f);
            Quad(tail,r*.11f,f*h,red,red);
            var centre=new Color(1,.45f,.23f,.75f);
            Quad(tail,r*.059f,f*(.53f*h),centre,centre);
            if(pixel<.046f){
                Quad(tail-r*.204f,r*.021f,f*.043f,red,red);
                Quad(tail+r*.204f,r*.021f,f*.043f,red,red);
            }
        }
        if(age>=15 || pixel>.08f)return;
        for(int j=0;j<12;j++){
            int t=age-(j*5+id)%7;
            if(t<0 || t>=8)continue;
            float fade=1-t*.125f,side=((j*71+id*37)%127-63)/63f;
            float trail=.10f+(.10f+.011f*(j%5))*t;
            var at=tail-f*trail+r*(side*(.23f+trail*.23f));
            var across=r*Mathf.Max(.013f,pixel*.50f)*fade;
            var longSide=(f-r*(.28f*side))*(.095f+.04f*(j%4))*fade;
            Quad(at,across,longSide,new Color(1,.75f,.28f,fade),new Color(.95f,.18f,.015f,.15f*fade));
            Streaks++; LastSpark=tail;
        }
    }

    static void Quad(Vector3 p,Vector3 x,Vector3 z,Color head,Color end)
    {
        int v=points.Count;
        points.Add(p-x-z);points.Add(p-x+z);points.Add(p+x+z);points.Add(p+x-z);
        colors.Add(end);colors.Add(head);colors.Add(head);colors.Add(end);
        for(int i=0;i<4;i++)uv.Add(Vector2.zero);
        triangles.Add(v);triangles.Add(v+1);triangles.Add(v+2);
        triangles.Add(v);triangles.Add(v+2);triangles.Add(v+3);
    }

    internal static void Submit()
    {
        if(points.Count==0)return;
        if(mesh==null){
            mesh=new Mesh{name="RimRacing 2D lamps and skid sparks"};mesh.MarkDynamic();
            material=new Material(ShaderDatabase.MoteGlow){mainTexture=BaseContent.WhiteTex,color=Color.white};
        }
        bool resized=mesh.vertexCount!=points.Count;
        if(resized)mesh.Clear();
        mesh.SetVertices(points);mesh.SetColors(colors);
        if(resized){mesh.SetUVs(0,uv);mesh.SetTriangles(triangles,0);}
        else mesh.RecalculateBounds();
        Graphics.DrawMesh(mesh,Matrix4x4.identity,material,0);
    }
    internal static void Release()
    {
        states.Clear();last=0;Frame=-1;
        if(mesh!=null)Object.Destroy(mesh);
        if(material!=null)Object.Destroy(material);
        mesh=null;material=null;
    }
    internal static void Disable(Exception e)
    {
        Failed=true;
        Log.Warning("[RimRacing] 2D lights disabled: "+e);
    }
}

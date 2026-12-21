using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using RimRacing.Core;
using RimRacing.Integration;
using UnityEngine;
using Verse;

namespace RimRacing.IsoRimCompat;

// The red lights at the back of a driven car: the matrix on the crash structure and a strip on each rear wing endplate.
// Not brake lights, as on the real cars: lit in rain, snow, fog and darkness, flashing while the driver is off the throttle.
[Verse.StaticConstructorOnStartup]
internal static class TailLights
{
    const float Flashes=3;          // a second of the player's time at any game speed; faster ones are unpleasant in a full field
    const float Coasting=.08f, Moving=8;   // throttle; cells/s
    const int Lift=6, Hold=8;       // ticks off the throttle before it counts (drivers dab at it all the time), and after it

    // Where they sit in RuntimeArt/showroom.mesh: the back faces of the two rear wings' crash structures and endplates.
    readonly record struct Place(float Z,float PlateZ,float Left,float Right,float Low,float High);
    static readonly Place First=new(-1.438f,-1.45f,-.228f,.228f,.414f,.476f), Second=new(-1.466f,-1.493f,-.268f,.268f,.384f,.452f);

    static readonly Dictionary<int,(int since,int last)> lifted=new();
    static readonly List<Vector3> points=new(),halo=new();
    static readonly List<Color> colours=new(),glow=new();
    static readonly List<int> index=new(),rays=new();
    static Mesh lamps,light;
    static Material solid,additive;
    static bool failed,dull;
    static float phase,dark;
    static int frame=-1,lastTick;
    readonly record struct Car(Vector3 Ground,Quaternion Rotation,int Wing,bool On);
    static readonly List<Car> cars=new(),built=new();
    static EffectView camera,builtView;
    static float builtDark;
    static Vector3 right,ahead;

    public static bool Enabled=true;
    // Read by the test probe.
    public static int Lit,Flashing,Drawn;

    // With each driven car as it is drawn. manager is null for a timed lap: it has no telemetry by number.
    internal static void Add(RaceManager manager,object car,Vector3 pos,Quaternion rotation,int wing)
    {
        if(failed || !Enabled)return;
        try
        {
            if(frame!=Time.frameCount)Begin();
            int id=(car as RaceEntry)?.Id??0,now=Find.TickManager.TicksGame;
            if(manager!=null && manager.TryTelemetry(id,out var t) && t.Inputs.Throttle<Coasting && t.Speed>Moving && t.State==MotorState.Racing)
                lifted[id]=(lifted.TryGetValue(id,out var b) && now-b.last<=Hold?b.since:now,now);
            bool flashing=manager!=null && lifted.TryGetValue(id,out var l) && now-l.last<=Hold && l.last-l.since>=Lift;
            bool on=flashing?Mathf.Repeat(phase+id*.37f,1)<.5f:dull;
            if(on)Lit++;
            if(flashing)Flashing++;
            Drawn++;
            cars.Add(new(new Vector3(pos.x,0,pos.z),rotation,wing,on));
        }
        catch(Exception e){Fail(e);}
    }

    static void Build(Car car)
    {
        var (ground,rotation,wing,on)=car;
        var p=wing==2?Second:First;
        right=rotation*Vector3.right;ahead=rotation*Vector3.forward;
        var view=camera.Near?ground-camera.Eye:camera.Forward;
        float far=view.magnitude;
        if(far<.001f)return;
        float pixel=camera.Reach*(camera.Near?far:1);
        // Includes both endplates, the matrix at the rear and its widest possible glow.
        if(camera.Outside(view,far,1.65f+Mathf.Max(.2f,6*pixel)))return;
        view/=far;
        // Nothing of them shows from in front.
        float facing=Mathf.Clamp01((Vector3.Dot(view,ahead)+.05f)/.5f);
        if(facing<=0)return;
        // Four by five lamps in the frame the car already has for them; one patch where they would run together.
        if(pixel<.0065f)for(int x=0;x<4;x++)for(int y=0;y<5;y++)Lamp(ground,-.0195f+x*.0105f,.109f+y*.0142f,.0085f,.0115f,p.Z,on);
        else Lamp(ground,-.0195f,.109f,.04f,.0683f,p.Z,on);
        Lamp(ground,p.Left-.0035f,p.Low,.007f,p.High-p.Low,p.PlateZ,on);
        Lamp(ground,p.Right-.0035f,p.Low,.007f,p.High-p.Low,p.PlateZ,on);
        if(!on)return;
        float middle=(p.Low+p.High)/2;
        Halo(ground+right*.001f+Vector3.up*.143f+ahead*(p.Z-.01f),view,Mathf.Max(.2f,6*pixel),facing);
        // The two small ones are lost in the large one from afar.
        if(pixel>.03f)return;
        Halo(ground+right*p.Left+Vector3.up*middle+ahead*(p.PlateZ-.01f),view,Mathf.Max(.085f,3*pixel),facing*.5f);
        Halo(ground+right*p.Right+Vector3.up*middle+ahead*(p.PlateZ-.01f),view,Mathf.Max(.085f,3*pixel),facing*.5f);
    }

    static void Begin()
    {
        frame=Time.frameCount;Lit=Flashing=Drawn=0;
        cars.Clear();
        int now=Find.TickManager.TicksGame;
        if(now<lastTick || now-lastTick>60){lastTick=now;lifted.Clear();}
        phase=Mathf.Repeat(phase+(now-lastTick)/60f/Mathf.Max(1,Find.TickManager.TickRateMultiplier)*Flashes,1);lastTick=now;
        var map=Find.CurrentMap;var weather=map.weatherManager;
        camera=EffectView.Read();
        float sky=map.skyManager.CurSkyGlow;
        dark=1-Mathf.Clamp01(sky);
        dull=weather.RainRate>.1f || weather.SnowRate>.1f || weather.CurWeatherAccuracyMultiplier<.85f || sky<.35f;
    }

    static void Lamp(Vector3 ground,float x,float y,float w,float h,float z,bool on)
    {
        int n=points.Count;
        var c=on?new Color(1,.16f,.1f,1):new Color(.2f,.015f,.015f,1);
        var a=ground+right*x+Vector3.up*y+ahead*z;var across=right*w;var tall=Vector3.up*h;
        points.Add(a);points.Add(a+tall);points.Add(a+tall+across);points.Add(a+across);
        for(int k=0;k<4;k++)colours.Add(c);
        index.Add(n);index.Add(n+1);index.Add(n+2);index.Add(n);index.Add(n+2);index.Add(n+3);
    }
    static void Halo(Vector3 at,Vector3 view,float radius,float strength)
    {
        var x=Vector3.Cross(Vector3.up,view).normalized;var y=Vector3.Cross(view,x);
        Sparks.Disc(halo,glow,rays,at-view*.02f,x*radius,y*radius,new Color(1,.1f,.05f,Mathf.Lerp(.4f,.85f,dark)*strength));
    }

    // After the frame's cars.
    internal static void Draw()
    {
        if(failed || frame!=Time.frameCount || cars.Count==0)return;
        try
        {
            // Test the complete visual inputs, including whether each individual lamp is lit.
            // A moving car or view still updates immediately even within a single game tick.
            bool update=camera!=builtView || dark!=builtDark ||
                !CollectionsMarshal.AsSpan(cars).SequenceEqual(CollectionsMarshal.AsSpan(built));
            if(update){
                points.Clear();colours.Clear();index.Clear();halo.Clear();glow.Clear();rays.Clear();
                foreach(var car in cars)Build(car);
                built.Clear();built.AddRange(cars);builtView=camera;builtDark=dark;
            }
            if(points.Count==0)return;
            if(lamps==null)
            {
                solid=IsoRim.Api.MakeBlendMaterial("RimRacing 3D tail lamps",3150);
                var shader=DefDatabase<ShaderDef>.GetNamedSilentFail("IsoRimAdd")?.Shader;
                if(solid==null || shader==null)throw new InvalidOperationException("Light materials");
                additive=new Material(shader){name="RimRacing 3D tail light",color=Color.white};
                lamps=new Mesh{name="RimRacing 3D tail lamps"};lamps.MarkDynamic();
                light=new Mesh{name="RimRacing 3D tail light"};light.MarkDynamic();
            }
            Show(lamps,solid,points,colours,index,update);
            if(halo.Count>0)Show(light,additive,halo,glow,rays,update);
        }
        catch(Exception e){Fail(e);}
    }
    static void Show(Mesh mesh,Material material,List<Vector3> p,List<Color> c,List<int> i,bool update)
    {
        if(update){
            // The two meshes contain only quads or only discs. Connectivity depends on size alone.
            bool resized=mesh.vertexCount!=p.Count;
            if(resized)mesh.Clear();
            mesh.SetVertices(p);mesh.SetColors(c);
            if(resized)mesh.SetTriangles(i,0,false);
            mesh.bounds=new Bounds(p[0],Vector3.one*1000);
        }
        Graphics.DrawMesh(mesh,Matrix4x4.Scale(new Vector3(1,1/IsoRim.Api.HeightSquash,1)),material,0);
    }
    // Trouble with the lights costs the lights only.
    static void Fail(Exception e){failed=true;Log.Warning("[RimRacing 3D] No tail lights: "+e);}
    internal static void Release(){lifted.Clear();cars.Clear();built.Clear();points.Clear();halo.Clear();frame=-1;}
}

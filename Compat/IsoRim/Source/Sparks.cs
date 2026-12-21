using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using Verse;

namespace RimRacing.IsoRimCompat;

// Sparks from under the floor when a fast car brakes hard, its nose dips and the skid blocks touch the road. Told from where
// the car is drawn, like the wheels (CarMotion); nothing is read from the physics and nothing is written back. All sparks
// are one mesh of additive light, drawn once a frame. Time is the game's, so a pause freezes them.
[Verse.StaticConstructorOnStartup]
public static class Sparks
{
    const float Fast=17, Hard=6, Full=12;   // cells/s; cells/s2 to start, and at which the shower is thickest
    const float Impossible=25;              // cells/s2: a race being held or a car being moved, not brakes
    const int Window=6;                     // ticks over which a speed is taken
    const float Shower=.45f;                // seconds one braking point throws sparks, thinning out
    const float PerSecond=800;              // sparks from one car at its thickest
    const int Most=4000;                    // at once, over all cars
    const float Gravity=14;
    const float Shutter=.06f;               // seconds of its way a spark's line shows
    // The floor also touches over bumps at top speed. The road here has none, so short puffs come by chance.
    const float Flat=23.5f, PuffEvery=3.5f, Puff=.14f;   // cells/s, seconds between them, seconds each

    sealed class Track
    {
        internal Vector2 At;internal int Tick,Seen=-2,Since;internal float Way,Speed=-1,Left,Whole=Shower,Strength,Owed,Gust=1,GustLeft;internal bool Armed=true;
    }
    struct Spark { internal Vector3 P,V; internal float Age,Life,Size,Light; }
    struct Glow { internal Vector3 P,Back; internal float Strength; }

    static readonly ConditionalWeakTable<object,Track> tracks=new();
    // Not the game's generator: that one belongs to the simulation.
    static readonly System.Random random=new(20);
    static readonly Spark[] sparks=new Spark[Most];
    static readonly List<Glow> glows=new();
    static int count,lastTick=-1,glowTick=-1;
    static Map map;
    static Mesh mesh;
    static Material material;
    static bool failed;
    static EffectView builtView;
    static int kiteVertices=-1;
    static readonly List<Vector3> points=new();
    static readonly List<Color> colours=new();
    static readonly List<int> index=new();

    public static bool Enabled=true;
    // Read and set by the test probe.
    public static bool Always;
    public static int Bursts,Puffs,Emitted;
    public static Vector3 LastBurst;
    public static float LastSpeed,LastBraking;
    public static int Live=>count;

    static float Roll(float a,float b)=>a+(b-a)*(float)random.NextDouble();

    // Once a frame for each driven car.
    internal static void Step(object car,Vector3 pos,Quaternion rotation)
    {
        if(failed || !Enabled || !Integration.RimRacingMod.ShowSparks)return;
        int now=Find.TickManager.TicksGame,frame=Time.frameCount;
        var s=tracks.GetValue(car,_=>new Track());
        var at=new Vector2(pos.x,pos.z);
        var moved=at-s.At;
        // Not drawn last frame, moved elsewhere or the clock set anew: start again from here.
        if(s.Seen<frame-1 || now<s.Tick || now-s.Tick>60 || moved.magnitude>6)
        {
            s.At=at;s.Tick=s.Since=now;s.Seen=frame;s.Way=0;s.Speed=-1;s.Left=0;s.Armed=true;return;
        }
        int ticks=now-s.Tick;
        s.Seen=frame;
        if(ticks==0)return;
        var ahead=rotation*Vector3.forward;var right=rotation*Vector3.right;
        var from=s.At;
        s.Way+=moved.x*ahead.x+moved.y*ahead.z;s.At=at;s.Tick=now;
        if(now-s.Since>=Window)
        {
            float seconds=(now-s.Since)/60f,speed=s.Way/seconds;
            // Both speeds are means over their own window, so they lie about one window apart.
            float braking=s.Speed<0?0:(s.Speed-speed)/seconds;
            if(braking>Impossible){braking=0;s.Left=0;}
            if(braking<Hard*.4f)s.Armed=true;
            if(s.Armed && braking>Hard && s.Speed>Fast)
            {
                s.Armed=false;s.Left=s.Whole=Shower;s.Strength=Mathf.Lerp(.45f,1,(braking-Hard)/(Full-Hard));
                Bursts++;LastBurst=pos;LastSpeed=s.Speed;LastBraking=braking;
            }
            else if(s.Left<=0 && speed>Flat && braking<Hard*.4f && random.NextDouble()<seconds/PuffEvery)
            {s.Left=s.Whole=Puff;s.Strength=Roll(.3f,.65f);Puffs++;}
            s.Speed=speed;s.Way=0;s.Since=now;
        }
        if(Always){s.Left=s.Whole=Shower;s.Strength=1;}
        if(s.Left<=0)return;
        float time=ticks/60f;
        // It comes in gusts as the floor bounces, not in an even stream.
        if((s.GustLeft-=time)<=0){s.GustLeft=Roll(.025f,.07f);s.Gust=random.Next(4)==0?.15f:Roll(.6f,1.5f);}
        float power=s.Strength*s.Gust*Mathf.Clamp01(s.Left/s.Whole*1.8f);
        s.Left-=time;
        s.Owed+=PerSecond*power*time;
        var carSpeed=moved/time;
        for(;s.Owed>=1;s.Owed--)
        {
            if(count==Most){s.Owed=0;break;}
            float between=Roll(0,1);
            var place=Vector2.Lerp(from,at,between);
            // Two skid blocks under the rear of the floor.
            float side=(random.Next(2)*2-1)*Roll(.08f,.2f);
            var p=new Vector3(place.x,.04f,place.y)+ahead*Roll(-1.3f,-.6f)+right*side;
            // Torn off by the road: most lose nearly all of the car's speed and are left behind it, a few are carried along.
            // Most stay low, a few leap up to the wing.
            float share=Roll(0,1),leap=Roll(0,1);
            var v=new Vector3(carSpeed.x,0,carSpeed.y)*(.12f+.6f*share*share)+right*(side*5+Roll(-1.5f,1.5f))+Vector3.up*(.3f+4.2f*leap*leap*leap);
            float life=Roll(0,1);
            sparks[count++]=new Spark{P=p,V=v,Age=(1-between)*time*.5f,Life=.1f+.45f*life*life,Size=Roll(.7f,1.2f),Light=Roll(.55f,1)};
            Emitted++;
        }
        if(glowTick!=now){glowTick=now;glows.Clear();}   // kept while the clock stands
        glows.Add(new Glow{P=new Vector3(pos.x,.03f,pos.z)-ahead*1.05f,Back=-ahead,Strength=power});
    }

    // After the frame's cars.
    internal static void Draw(Map here)
    {
        if(failed)return;
        try
        {
            int now=Find.TickManager.TicksGame;
            if(here!=map || now<lastTick || now-lastTick>60 || !Enabled || !Integration.RimRacingMod.ShowSparks || !Cars3D.Active || !IsoRim.Api.ModelsOn){count=0;glows.Clear();map=here;lastTick=now;return;}
            float time=(now-lastTick)/60f;lastTick=now;
            if(time>0)Move(time);
            if(glowTick!=now)glows.Clear();
            if(count==0)return;
            if(mesh==null)Create();
            // Between two ticks of the clock nothing moves but the camera.
            var camera=EffectView.Read();
            if(time>0 || camera!=builtView){Build(camera);builtView=camera;}
            if(points.Count==0)return;
            Graphics.DrawMesh(mesh,Matrix4x4.Scale(new Vector3(1,1/IsoRim.Api.HeightSquash,1)),material,0);
        }
        catch(Exception e){Fail(e);}
    }
    // Trouble with the sparks costs the sparks only.
    internal static void Fail(Exception e){failed=true;count=0;Log.Warning("[RimRacing 3D] No sparks: "+e);}
    internal static void Release(){count=0;glows.Clear();map=null;lastTick=-1;}

    static void Move(float time)
    {
        for(int i=0;i<count;)
        {
            ref var s=ref sparks[i];
            s.Age+=time;
            if(s.Age>=s.Life){s=sparks[--count];continue;}
            s.V*=Mathf.Exp(-2.2f*time);
            s.V.y-=Gravity*time;
            s.P+=s.V*time;
            if(s.P.y<.03f)
            {
                // Off the road again, slower and dimmer, and about one in three breaks in two.
                bool struck=s.V.y<-.8f;
                s.P.y=.03f;s.V.y=Mathf.Abs(s.V.y)*.45f;
                if(struck){s.Light*=.8f;if(count<Most && random.Next(3)==0){var half=s;half.V+=new Vector3(Roll(-1.2f,1.2f),Roll(.2f,1),Roll(-1.2f,1.2f));half.Life=half.Age+(half.Life-half.Age)*.6f;half.Light*=.7f;s.Light*=.8f;sparks[count++]=half;}}
            }
            i++;
        }
    }

    static void Create()
    {
        // IsoRim's light parts: unlit, added to the picture after the night has darkened it, hidden by what stands in front.
        var shader=DefDatabase<ShaderDef>.GetNamedSilentFail("IsoRimAdd")?.Shader??throw new InvalidOperationException("IsoRimAdd");
        material=new Material(shader){name="RimRacing 3D sparks",color=Color.white};
        mesh=new Mesh{name="RimRacing 3D sparks"};mesh.MarkDynamic();
    }

    // Each spark is a thin line as a camera's shutter would draw it out, white-yellow at the head and red at the tail, in a
    // wider faint one. There is no bloom in the game's picture: the faint ones and a soft flare at the skid stand in for it.
    static void Build(EffectView camera)
    {
        points.Clear();colours.Clear();index.Clear();
        var view=camera.Forward;
        // Never thinner than a pixel and a half or so: there is no smoothing to catch less.
        float thin=Mathf.Clamp(1.25f*camera.Reach,.016f,.12f);
        for(int i=0;i<count;i++)
        {
            ref var s=ref sparks[i];
            if(camera.Near){
                view=s.P-camera.Eye;
                float far=view.magnitude;
                if(far<.05f || camera.Outside(view,far,1.31f))continue;
                view/=far;
                thin=Mathf.Clamp(1.25f*camera.Reach*far,.006f,.12f);
            }
            float age=s.Age/s.Life,light=(1-age*age*age)*s.Light;
            var along=s.V-view*Vector3.Dot(s.V,view);
            float speed=along.magnitude;
            if(speed<.01f)continue;
            along/=speed;
            var across=Vector3.Cross(along,view);
            // A young spark has not come as far as its line is long.
            float length=Mathf.Clamp(speed*Mathf.Min(Shutter,s.Age+.012f),thin*2,1.3f);
            var head=new Color(1,Mathf.Lerp(.85f,.4f,age),Mathf.Lerp(.45f,.06f,age),light);
            var tail=new Color(1,Mathf.Lerp(.35f,.12f,age),.03f,0);
            Kite(s.P,along,across,thin*3.2f,length,new Color(1,.45f,.1f,.22f*light),tail);
            Kite(s.P,along,across,thin*s.Size,length,head,tail);
            if(age<.6f)Kite(s.P,along,across,thin*s.Size,length*.45f,new Color(1,.95f,.75f,light*(1-age/.6f)),head with{a=0});
        }
        int kites=points.Count;
        view=camera.Forward;
        var right=Vector3.Cross(Vector3.up,view).normalized;var up=Vector3.Cross(view,right);
        foreach(var g in glows)
        {
            if(camera.Near){
                var ray=g.P-camera.Eye;
                if(camera.Outside(ray,ray.magnitude,1.51f))continue;
            }
            // Their light on the road, and the flare where they are struck.
            Disc(points,colours,index,g.P,Vector3.right*1.5f,Vector3.forward*1.5f,new Color(1,.45f,.12f,.4f*g.Strength));
            Disc(points,colours,index,g.P+g.Back*.75f+Vector3.up*.06f,right*.55f,up*.4f,new Color(1,.6f,.22f,.6f*g.Strength));
        }
        if(points.Count==0)return;
        // Every kite has the same topology, followed by zero or more identical discs.
        // Waylith copies each submitted list. Keep the triangles while both counts match.
        bool resized=mesh.vertexCount!=points.Count || kites!=kiteVertices;
        if(resized)mesh.Clear();
        mesh.SetVertices(points);mesh.SetColors(colours);
        if(resized){mesh.SetTriangles(index,0,false);kiteVertices=kites;}
        mesh.bounds=new Bounds(points[0],Vector3.one*1000);
    }

    // Bright in the middle, falling off quickly and then slowly to nothing.
    internal static void Disc(List<Vector3> points,List<Color> colours,List<int> index,Vector3 at,Vector3 x,Vector3 y,Color colour)
    {
        const int Sides=14;
        int n=points.Count;
        points.Add(at);colours.Add(colour);
        for(int ring=1;ring<=2;ring++)for(int k=0;k<Sides;k++)
        {
            float a=k*2*Mathf.PI/Sides,r=ring==1?.4f:1;
            points.Add(at+x*(Mathf.Cos(a)*r)+y*(Mathf.Sin(a)*r));
            var c=colour;c.a*=ring==1?.3f:0;colours.Add(c);
        }
        for(int k=0;k<Sides;k++)
        {
            int p=n+1+k,q=n+1+(k+1)%Sides;
            index.Add(n);index.Add(q);index.Add(p);
            index.Add(p);index.Add(q);index.Add(q+Sides);index.Add(p);index.Add(q+Sides);index.Add(p+Sides);
        }
    }

    static void Kite(Vector3 head,Vector3 along,Vector3 across,float width,float length,Color colour,Color tail)
    {
        int n=points.Count;
        var edge=colour;edge.a=0;
        points.Add(head);points.Add(head+along*width);points.Add(head+across*width);points.Add(head-along*length);points.Add(head-across*width);
        colours.Add(colour);colours.Add(edge);colours.Add(edge);colours.Add(tail);colours.Add(edge);
        for(int k=0;k<4;k++){index.Add(n);index.Add(n+1+k);index.Add(n+1+(k+1)%4);}
    }
}

using System;
using System.Collections.Generic;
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

    // Letters as pen strokes on a grid 4 wide and 6 high: "xy xy xy", "|" lifts the pen.
    static readonly Dictionary<char,string> Strokes=new()
    {
        ['0']="10 30 41 45 36 16 05 01 10",['1']="14 26 20|10 30",['2']="05 16 36 45 44 00 40",['3']="05 16 36 45 44 33 42 41 30 10 01|13 33",
        ['4']="30 36 02 42",['5']="46 06 03 33 42 41 30 10 01",['6']="36 16 05 01 10 30 41 42 33 03",['7']="06 46 10",
        ['8']="13 04 05 16 36 45 44 33 13 02 01 10 30 41 42 33",['9']="10 30 41 45 36 16 05 04 13 43",
        ['X']="00 46|06 40",['V']="06 03 20 43 46",['C']="45 36 16 05 01 10 30 41",
        ['D']="00 06 26 45 41 20 00",
        ['A']="00 04 26 44 40|02 42",['B']="00 06 36 45 44 33 03|33 42 41 30 00",['E']="46 06 00 40|03 33",['H']="00 06|40 46|03 43",
        ['I']="26 20",['K']="00 06|46 03 40",['L']="06 00 40",['M']="00 06 23 46 40",['N']="00 06 40 46",['P']="00 06 36 45 44 33 03",
        ['R']="00 06 36 45 44 33 03|23 40",['S']="45 36 16 05 04 13 33 42 41 30 10 01",['T']="06 46|26 20",['U']="06 01 10 30 41 46",
        ['/']="00 46",['+']="03 43|25 21",['-']="03 43",['.']="20 21",['%']="00 46|05 15|31 41",
    };
    static readonly Dictionary<char,Vector2[][]> Glyphs=Strokes.ToDictionary(k=>k.Key,k=>k.Value.Split('|')
        .Select(l=>l.Split(' ').Select(p=>new Vector2(p[0]-'0',p[1]-'0')).ToArray()).ToArray());
    static readonly Color Back=new(.02f,.025f,.03f,1),Ink=new(.93f,.96f,.97f,1),Dim=new(.5f,.56f,.6f,1),Off=new(.12f,.14f,.16f,1),
        Teal=new(.3f,.87f,.8f,1),Yellow=new(1,.8f,.2f,1),Red=new(1,.22f,.2f,1),Blue=new(.32f,.64f,1,1),Green=new(.35f,.85f,.5f,1);

    static readonly List<Vector3> points=new();
    static readonly List<Color> colours=new();
    static readonly List<int> index=new();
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
        bool other=race!=builtRace || car.Id!=builtCar || race.Ticks<builtTick;
        if(other || race.Ticks>=builtTick+4 || builtTick<0 || scaled!=RimRacingMod.RealisticSpeed)
        {
            if(!manager.TryTelemetry(car.Id,out var t))return;
            if(other || race.Ticks>=rankTick+10){rankTick=race.Ticks;rank=Array.FindIndex((manager.Weekend?.Order()??race.Order()).ToArray(),c=>c.Id==car.Id)+1;}
            scaled=RimRacingMod.RealisticSpeed;
            builtRace=race;builtCar=car.Id;builtTick=race.Ticks;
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
        points.Clear();colours.Clear();index.Clear();inkDepth=-.0024f;
        Box(-42,-20,42,22,Back);
        Box(-39,-6,39,-5.55f,Off);
        Box(-11,-4,11,21,new Color(.045f,.112f,.138f,1));
        // RPM lamps live above the display in a separate physical recess.
        for(int i=0;i<15;i++){
            float x=(i-7)*5.05f;
            bool on=t.Redline>0 && t.Rpm/t.Redline>=.46+i*.034;
            var col=on?i<5?Green:i<10?Red:Blue:Off;
            Lamp(x,31,1.92f,col);
            if(on)Lamp(x,31,.94f,Color.Lerp(col,Ink,.68f));
        }
        Box(-41,-18,-39,20,Off);Box(-41,-18,-39,-18+38*Mathf.Clamp01((float)t.Inputs.Brake),Red);
        Box(39,-18,41,20,Off);Box(39,-18,41,-18+38*Mathf.Clamp01((float)t.Inputs.Throttle),Teal);

        string gear=t.Gear<0?"R":t.Gear==0?"N":t.Gear.ToString(),speed=RimRacingMod.SpeedKmh(t.Speed).ToString("F0"),lap=$"L{Math.Min(car.Laps+1,race.Laps)}/{race.Laps}";
        Write(gear,0,-.6f,18.5f,t.Gear<0?Yellow:Teal,.5f);
        Write(speed,-25,7,speed.Length>=3?9.4f:10,Ink,.5f);Write("KM/H",-25,-1.6f,4.5f,Dim,.5f);
        Write("P"+rank,25,7,10,Ink,.5f);Write(lap,25,-1.6f,4.75f,Dim,.5f);
        Write("RAD",-52,23,3.6f,Ink,.5f);Write("LIM",52,23,3.6f,Ink,.5f);
        Write("BAL",-52,-30,3.6f,Ink,.5f);Write("MAP",52,-30,3.6f,Ink,.5f);
        // Recessed button legends sit on the caps, above the carbon face.
        inkDepth=-.0042f;
        Write("N",-53,10,4,Back,.5f);Write("P",53,10,4,Back,.5f);
        Write("-", -53,-5,4,Ink,.5f);Write("+",53,-5,4,Ink,.5f);
        Write("L",-52,-20,3.8f,Back,.5f);Write("R",52,-20,3.8f,Back,.5f);
        Write("C",-66,21,4,Back,.5f);Write("X",66,21,4,Ink,.5f);
        inkDepth=-.0024f;

        string tyre="",gap="";
        if(car.Tyre is {} set)
        {
            float left=Mathf.Clamp01((float)set.Remaining);
            var ring=set.Compound==Compound.Soft?Red:set.Compound==Compound.Hard?Ink:Yellow;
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

        mesh.Clear();mesh.SetVertices(points);mesh.SetColors(colours);mesh.SetTriangles(index,0);
        mesh.bounds=new Bounds(Vector3.zero,Vector3.one);
        Says=$"{gear} | {speed} | P{rank} | {lap} | {t.Rpm:F0} rpm | {tyre} | {gap} | {note}";
    }

    // align 0: x is the left end, .5 the middle, 1 the right end. y is the foot of the letters.
    static void Write(string text,float x,float y,float height,Color colour,float align)
    {
        const float Narrow=.82f;
        float u=height/6,step=(4*Narrow+1.7f)*u,half=height*.065f;
        x-=(text.Length*step-1.7f*u)*align;
        foreach(char c in text)
        {
            if(Glyphs.TryGetValue(c,out var glyph))foreach(var line in glyph){
                for(int i=1;i<line.Length;i++)
                    Stroke(new Vector2(x+line[i-1].x*Narrow*u,y+line[i-1].y*u),new Vector2(x+line[i].x*Narrow*u,y+line[i].y*u),half,colour);
            }
            x+=step;
        }
    }
    static void Lamp(float x,float y,float radius,Color color)
    {
        int at=points.Count;
        for(int i=0;i<10;i++){
            float a=i*Mathf.PI/5;
            points.Add(new Vector3((x+radius*Mathf.Sin(a))*Unit,(y+radius*Mathf.Cos(a))*Unit,-.0026f));
            colours.Add(color);
            if(i>=2){index.Add(at);index.Add(at+i-1);index.Add(at+i);}
        }
    }
    static void Stroke(Vector2 a,Vector2 b,float half,Color colour)
    {
        var along=(b-a).normalized*half;var side=new Vector2(-along.y,along.x);
        // Square ends close the corners; a little less than half, so slanting strokes do not stick out.
        a-=along*.6f;b+=along*.6f;
        Quad(a-side,a+side,b+side,b-side,colour);
    }
    static void Box(float x0,float y0,float x1,float y1,Color colour)=>Quad(new(x0,y0),new(x0,y1),new(x1,y1),new(x1,y0),colour);
    static float inkDepth=-.0024f;
    static void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color colour)
    {
        int at=points.Count;
        void Add(Vector2 p){points.Add(new Vector3(p.x*Unit,p.y*Unit,inkDepth));colours.Add(colour);}
        Add(a);Add(b);Add(c);Add(d);
        index.Add(at);index.Add(at+1);index.Add(at+2);index.Add(at);index.Add(at+2);index.Add(at+3);
    }
    internal static void Release()
    {
        if(mesh!=null)UnityEngine.Object.Destroy(mesh);
        if(material!=null)UnityEngine.Object.Destroy(material);
        CockpitWheel.Release();
        mesh=null;material=null;builtRace=null;builtTick=builtCar=-1;
    }
}

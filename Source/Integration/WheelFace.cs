using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using UnityEngine;
using Verse;
using Object=UnityEngine.Object;

namespace RimRacing.Integration;

// Letters and shapes for the display on the steering wheel, in the wheel's own modelling units: x to the right, y up.
// The 3D cockpit and the driver dashboard both draw with it.
public sealed class StrokeCanvas {
    // Letters as pen strokes on a grid 4 wide and 6 high: "xy xy xy", "|" lifts the pen.
    static readonly Dictionary<char,string> Strokes=new(){
        ['0']="10 30 41 45 36 16 05 01 10",['1']="14 26 20|10 30",['2']="05 16 36 45 44 00 40",['3']="05 16 36 45 44 33 42 41 30 10 01|13 33",
        ['4']="30 36 02 42",['5']="46 06 03 33 42 41 30 10 01",['6']="36 16 05 01 10 30 41 42 33 03",['7']="06 46 10",
        ['8']="13 04 05 16 36 45 44 33 13 02 01 10 30 41 42 33",['9']="10 30 41 45 36 16 05 04 13 43",
        ['X']="00 46|06 40",['V']="06 03 20 43 46",['C']="45 36 16 05 01 10 30 41",
        ['D']="00 06 26 45 41 20 00",
        ['A']="00 04 26 44 40|02 42",['B']="00 06 36 45 44 33 03|33 42 41 30 00",['E']="46 06 00 40|03 33",['H']="00 06|40 46|03 43",
        ['I']="26 20",['K']="00 06|46 03 40",['L']="06 00 40",['M']="00 06 23 46 40",['N']="00 06 40 46",['O']="10 30 41 45 36 16 05 01 10",['P']="00 06 36 45 44 33 03",
        ['R']="00 06 36 45 44 33 03|23 40",['S']="45 36 16 05 04 13 33 42 41 30 10 01",['T']="06 46|26 20",['U']="06 01 10 30 41 46",
        ['/']="00 46",['+']="03 43|25 21",['-']="03 43",['.']="20 21",['%']="00 46|05 15|31 41",
    };
    static readonly Dictionary<char,Vector2[][]> Glyphs=Strokes.ToDictionary(k=>k.Key,k=>k.Value.Split('|')
        .Select(l=>l.Split(' ').Select(p=>new Vector2(p[0]-'0',p[1]-'0')).ToArray()).ToArray());
    public static readonly Color Back=new(.02f,.025f,.03f,1),Ink=new(.93f,.96f,.97f,1),Dim=new(.5f,.56f,.6f,1),Off=new(.12f,.14f,.16f,1),
        Teal=new(.3f,.87f,.8f,1),Yellow=new(1,.8f,.2f,1),Red=new(1,.22f,.2f,1),Blue=new(.32f,.64f,1,1),Green=new(.35f,.85f,.5f,1);

    readonly List<Vector3> points=new();
    readonly List<Vector2> uv=new();
    readonly List<Color> colours=new();
    readonly List<int> index=new();
    readonly float unit;
    public float Depth=-.0024f;
    public StrokeCanvas(float unit)=>this.unit=unit;
    public void Clear(){points.Clear();colours.Clear();index.Clear();uv.Clear();}

    // align 0: x is the left end, .5 the middle, 1 the right end. y is the foot of the letters.
    public void Write(string text,float x,float y,float height,Color colour,float align){
        const float Narrow=.82f;
        float u=height/6,step=(4*Narrow+1.7f)*u,half=height*.065f;
        x-=(text.Length*step-1.7f*u)*align;
        foreach(char c in text){
            if(Glyphs.TryGetValue(c,out var glyph))foreach(var line in glyph){
                for(int i=1;i<line.Length;i++)
                    Stroke(new Vector2(x+line[i-1].x*Narrow*u,y+line[i-1].y*u),new Vector2(x+line[i].x*Narrow*u,y+line[i].y*u),half,colour);
            }
            x+=step;
        }
    }
    public void Lamp(float x,float y,float radius,Color color){
        int at=points.Count;
        for(int i=0;i<10;i++){
            float a=i*Mathf.PI/5;
            points.Add(new Vector3((x+radius*Mathf.Sin(a))*unit,(y+radius*Mathf.Cos(a))*unit,-.0026f));
            colours.Add(color);
            if(i>=2){index.Add(at);index.Add(at+i-1);index.Add(at+i);}
        }
    }
    void Stroke(Vector2 a,Vector2 b,float half,Color colour){
        var along=(b-a).normalized*half;var side=new Vector2(-along.y,along.x);
        // Square ends close the corners; a little less than half, so slanting strokes do not stick out.
        a-=along*.6f;b+=along*.6f;
        Quad(a-side,a+side,b+side,b-side,colour);
    }
    public void Box(float x0,float y0,float x1,float y1,Color colour)=>Quad(new(x0,y0),new(x0,y1),new(x1,y1),new(x1,y0),colour);
    void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color colour){
        int at=points.Count;
        points.Add(new(a.x*unit,a.y*unit,Depth));points.Add(new(b.x*unit,b.y*unit,Depth));points.Add(new(c.x*unit,c.y*unit,Depth));points.Add(new(d.x*unit,d.y*unit,Depth));
        for(int i=0;i<4;i++)colours.Add(colour);
        index.Add(at);index.Add(at+1);index.Add(at+2);index.Add(at);index.Add(at+2);index.Add(at+3);
    }
    readonly List<int> sent=new();
    public void Apply(Mesh mesh,bool textured=false){
        // Mostly the same strokes in other places: then only those change.
        if(textured && mesh.vertexCount==points.Count && sent.Count==index.Count && System.Runtime.InteropServices.CollectionsMarshal.AsSpan(sent).SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(index))){
            mesh.SetVertices(points);mesh.SetColors(colours);return;
        }
        sent.Clear();sent.AddRange(index);
        mesh.Clear();mesh.SetVertices(points);mesh.SetColors(colours);
        if(textured){while(uv.Count<points.Count)uv.Add(new(.5f,.5f));mesh.SetUVs(0,uv);}
        mesh.SetTriangles(index,0);
    }

    // The part that is the same in the cockpit and on the dashboard: shift lamps, pedals, gear, speed, position and lap.
    public (string gear,string speed,string lap) Dials(PackRace race,RaceEntry car,CarTelemetry t,int rank){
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
        return (gear,speed,lap);
    }
    public static Color Rubber(Compound c)=>c==Compound.Soft?Red:c==Compound.Hard?Ink:Yellow;
}

// The dashboard's copy of the display, drawn into a texture that turns with the wheel.
internal sealed class WheelFace:IDisposable {
    // The part of the wheel the texture covers, in modelling units.
    internal const float Left=-44.5f,Bottom=-20.5f,Width=89,Height=54;
    readonly StrokeCanvas canvas=new(1);
    Mesh mesh;Material material;GameObject rig;Camera camera;
    internal RenderTexture Target{get;private set;}
    internal string Says="";
    internal bool Failed{get;private set;}

    internal struct State {
        internal string Tag,Gap,To;
        internal Color TagBack,TagInk;
        internal Color? Flag;
        internal bool Simple;
    }
    internal void Draw(PackRace race,RaceEntry car,CarTelemetry t,int rank,State s,float pixels){
        if(Failed)return;
        try{
            Prepare(pixels);
            canvas.Clear();canvas.Depth=0;
            var (gear,speed,lap)=canvas.Dials(race,car,t,rank);
            string tyre="";
            if(car.Tyre is {} set){
                float left=Mathf.Clamp01((float)set.Remaining);var ink=StrokeCanvas.Rubber(set.Compound);
                tyre=set.Compound.ToString()[..1]+" "+(left*100).ToString("F0")+"%";
                canvas.Write(tyre,-37,-12.6f,4.7f,left<.35f?StrokeCanvas.Red:ink,0);
                canvas.Box(-37,-17.6f,-14,-15.9f,StrokeCanvas.Off);canvas.Box(-37,-17.6f,-37+23*left,-15.9f,ink);
            }else canvas.Write("BRK",-36,-15,4,StrokeCanvas.Dim,0);
            if(s.Gap!=null){
                canvas.Write(s.Gap,37,s.Simple?-14.6f:-12.6f,s.Simple?5.4f:4.7f,StrokeCanvas.Ink,1);
                if(!s.Simple && s.To!=null)canvas.Write(s.To,37,-18.2f,3.3f,StrokeCanvas.Dim,1);
            }else canvas.Write("THR",36,-15,4,StrokeCanvas.Dim,1);
            string rpm=t.Rpm.ToString("F0");
            if(s.Tag==null)canvas.Write(rpm,0,-15.4f,5.1f,StrokeCanvas.Ink,.5f);
            else if(s.Simple){canvas.Box(-12,-16.4f,12,-7.6f,s.TagBack);canvas.Write(s.Tag,0,-14.4f,s.Tag.Length>5?3.9f:4.6f,s.TagInk,.5f);}
            else{
                canvas.Box(-11,-13.3f,11,-6.9f,s.TagBack);canvas.Write(s.Tag,0,-12,3.7f,s.TagInk,.5f);
                canvas.Write(rpm,0,-18.4f,3.6f,StrokeCanvas.Ink,.5f);
            }
            if(s.Flag is {} flag)for(int side=-1;side<=1;side+=2)canvas.Box(side*43-1,-18,side*43+1,21,flag);
            canvas.Apply(mesh,true);
            Camera.onPostRender+=Paint;
            try{camera.Render();}finally{Camera.onPostRender-=Paint;}
            Says=$"{gear} | {speed} | P{rank} | {lap} | {rpm} | {tyre} | {s.Gap} | {s.To} | {s.Tag}";
        }catch(Exception e){
            Dispose();Failed=true;Log.Warning("[RimRacing] No display on the dashboard wheel: "+e);
        }
    }
    void Paint(Camera shown){
        if(shown!=camera)return;
        if(!material.SetPass(0))throw new InvalidOperationException("Unavailable wheel display material");
        Graphics.DrawMeshNow(mesh,Matrix4x4.identity);
    }
    // Twice the size on screen: the engine does not smooth edges here, and the thinnest strokes are one pixel wide.
    internal static int Texels(float pixels)=>Mathf.Clamp(2*Mathf.CeilToInt(pixels),64,2048);
    void Prepare(float pixels){
        if(mesh==null){
            mesh=new Mesh{name="RimRacing dashboard display"};mesh.MarkDynamic();
            material=new Material(ShaderDatabase.Transparent){name="RimRacing dashboard display",mainTexture=BaseContent.WhiteTex,color=Color.white};
            rig=new GameObject("RimRacing dashboard display");
            camera=rig.AddComponent<Camera>();camera.enabled=false;camera.cullingMask=0;camera.orthographic=true;
            camera.orthographicSize=Height/2;camera.nearClipPlane=.1f;camera.farClipPlane=20;
            camera.clearFlags=CameraClearFlags.SolidColor;camera.backgroundColor=Color.clear;
            camera.transform.position=new(Left+Width/2,Bottom+Height/2,-10);
        }
        int width=Texels(pixels),height=Mathf.RoundToInt(width*Height/Width);
        if(Target!=null && Target.IsCreated() && Target.width==width)return;
        var next=new RenderTexture(width,height,0){name="RimRacing dashboard display",filterMode=FilterMode.Bilinear};
        if(!next.Create()){next.Release();Object.Destroy(next);throw new InvalidOperationException("Unable to create the wheel display");}
        var old=Target;Target=next;camera.targetTexture=next;camera.aspect=width/(float)height;Free(old);
    }
    static void Free(RenderTexture t){if(t==null)return;t.Release();Object.Destroy(t);}
    public void Dispose(){
        if(camera!=null)camera.targetTexture=null;
        if(rig!=null)Object.Destroy(rig);
        Free(Target);Target=null;
        if(mesh!=null)Object.Destroy(mesh);
        if(material!=null)Object.Destroy(material);
        mesh=null;material=null;rig=null;camera=null;
    }
}

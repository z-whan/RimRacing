using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using RimRacing.Core;
using RimRacing.Integration;
using UnityEngine;
using Verse;
using Object = UnityEngine.Object;

namespace RimRacing.Showroom;

internal sealed partial class ShowroomRenderer : IDisposable
{
    internal const float Aspect = 1.6f;
    private const int BackdropWidth = 480, BackdropHeight = 300;
    private const float FloorRadius = 2.5f;
    internal sealed class Part
    {
        internal readonly MeshData Data;
        internal readonly Mesh Mesh;
        internal Color[] LegacyLit, FacetedLit, SmoothLit;
        internal Part(MeshData data,Mesh mesh){Data=data;Mesh=mesh;}
        internal void Deconstruct(out string module,out int region,out Mesh mesh){module=Data.Module;region=Data.Region;mesh=Mesh;}
    }
    private readonly List<Part> parts = new();
    private readonly Material[] materials = new Material[9];
    private Material coat;
    private bool coatFailed;
    internal PaintFinish Finish;
    private readonly string directory;
    private readonly JsonDocument config;
    private readonly Texture2D paint;
    private readonly Color32[] pixels;
    private readonly PaintLibrary library;
    private GameObject rig;
    private Camera camera;
    private Texture2D backdrop, floor, shadow;
    private Material backdropMaterial, floorMaterial, ringMaterial, shadowMaterial;
    private Mesh quad, ring;
    private (string Model,int Front,int Rear,int Intake) shadowAssembly;
    private Matrix4x4 shadowMatrix;
    private string backdropColor;
    private readonly Color32[] backdropPixels = new Color32[BackdropWidth * BackdropHeight];
    private readonly Vector4[] backdropMix = new Vector4[BackdropWidth * BackdropHeight];
    private static readonly Color BackdropEdge = Parse("#121518");
    public RenderTexture Target { get; private set; }
    public string[] Patterns { get; }
    internal readonly (string Name, string[] Colors)[] Palettes;
    internal readonly string[] patternIds;
    internal string Chassis="Apex";
    internal int Intake=1;
    public string[] Colors { get; }
    public string HelmetColor;
    public readonly string[] Tires;
    public int Pattern, Front=1, Rear=2, Compound=1;
    public bool Driver;
    public float Yaw=38, Elevation=27, Zoom=1;
    public int Frames { get; private set; }
    public int Triangles { get; private set; }
    public double LastMs { get; private set; }
    public bool Dirty=true, PaintDirty=true;
    public bool Disposed { get; private set; }

    public ShowroomRenderer(string path,bool smooth=true)
    {
        directory = Path.GetFullPath(path);
        try
        {
            config = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(directory,"showroom.json")));
            var root=config.RootElement;
            var patterns=root.GetProperty("patterns").EnumerateArray().ToArray();
            Patterns=patterns.Select(p=>p.GetProperty("name").GetString()).ToArray();
            patternIds=patterns.Select(p=>p.GetProperty("id").GetString()).ToArray();
            library=PaintLibrary.Open(directory);
            if(library.Count!=patterns.Length || patternIds.Distinct().Count()!=patterns.Length || !patternIds.All(library.Contains))
                throw new InvalidDataException("Studio patterns and paint.rrp differ");
            Pattern=Array.IndexOf(patternIds,"flow");
            Palettes=root.GetProperty("palettes").EnumerateObject()
                .Select(p=>(p.Name,p.Value.EnumerateArray().Select(e=>e.GetString()).ToArray())).ToArray();
            Colors=(string[])Palettes.First(p=>p.Name=="Atlantic").Colors.Clone();
            var independent=root.GetProperty("independent");
            HelmetColor=independent.GetProperty("helmet").GetString();
            Tires=new[]{"S","M","H"}.Select(k=>independent.GetProperty("tire").GetProperty(k).GetString()).ToArray();
            int w=root.GetProperty("width").GetInt32(), h=root.GetProperty("height").GetInt32();
            if(w!=PaintLibrary.Width || h!=PaintLibrary.Height)throw new InvalidDataException("Studio paint dimensions");
            paint=new Texture2D(w,h,TextureFormat.RGBA32,false);
            paint.wrapMode=TextureWrapMode.Clamp;
            pixels=new Color32[w*h];
            for(int i=1;i<materials.Length;i++)
            {
                var mat=materials[i]=new Material(ShaderDatabase.Cutout);
                mat.mainTexture=i==1 ? paint : BaseContent.WhiteTex;
                if(root.GetProperty("fixed").TryGetProperty(i.ToString(),out var fixedRegion))
                    mat.color=Parse(fixedRegion.GetProperty("color").GetString());
            }
            LoadMeshes(smooth);
            BuildSet();
            rig=new GameObject("RimRacing private showroom");
            camera=rig.AddComponent<Camera>();
            camera.enabled=false;
            camera.cullingMask=0;
            camera.orthographic=true;
            camera.aspect=Aspect;
            camera.nearClipPlane=.1f;
            camera.farClipPlane=12f;
            camera.clearFlags=CameraClearFlags.SolidColor;
            camera.backgroundColor=BackdropEdge;
        }
        catch { Dispose(); throw; }
    }

    public static Color Parse(string hex)
    {
        int value=Convert.ToInt32(hex.TrimStart('#'),16);
        return new Color32((byte)(value>>16),(byte)(value>>8),(byte)value,255);
    }

    internal void SizeTarget(float physicalWidth,float aspect=Aspect)
    {
        int width=Math.Clamp(Mathf.CeilToInt(physicalWidth),640,2048);
        int height=Math.Max(1,Mathf.RoundToInt(width/aspect));
        if(Target!=null && Target.IsCreated() && Target.width==width && Target.height==height)return;

        var next=new RenderTexture(width,height,24)
            {name="RimRacing showroom",filterMode=FilterMode.Bilinear};
        try
        {
            if(!next.Create()) throw new InvalidOperationException("Unable to create the showroom target");
            camera.targetTexture=next;
            camera.aspect=width/(float)height;
        }
        catch
        {
            next.Release();
            Object.Destroy(next);
            throw;
        }
        ReleaseTarget();
        Target=next;
        Dirty=true;
    }

    private void ReleaseTarget()
    {
        if(Target==null) return;
        Target.Release();
        Object.Destroy(Target);
        Target=null;
    }

    private static Texture2D Texture(string name,int width,int height)=>new(width,height,TextureFormat.RGBA32,false)
        {name=name,wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};

    private void BuildSet()
    {
        backdrop=Texture("Showroom backdrop",BackdropWidth,BackdropHeight);
        backdropMaterial=new Material(ShaderDatabase.Cutout){mainTexture=backdrop};
        BuildBackdropMix();
        floor=Texture("Showroom grid",1024,1024);
        shadow=Texture("Showroom contact shadow",256,256);

        var center=Parse("#2E363C");
        var middle=Parse("#252C31");
        var edge=Parse("#1D2226");
        var grid=Parse("#56636B");
        var axis=Parse("#6D7C85");
        var floorPixels=new Color32[floor.width*floor.height];
        for(int y=0;y<floor.height;y++)
        for(int x=0;x<floor.width;x++)
        {
            float u=((x+.5f)/floor.width*2-1)*FloorRadius;
            float v=((y+.5f)/floor.height*2-1)*FloorRadius;
            float d=MathF.Sqrt(u*u+v*v)/2.25f;
            float radial=d<.55f?Mathf.Lerp(.95f,.6f,d/.55f):Mathf.Lerp(.6f,0,(d-.55f)/.45f);
            var pool=d<.55f?Color.Lerp(center,middle,d/.55f):Color.Lerp(middle,edge,(d-.55f)/.45f);
            float nearestAxis=Math.Min(Math.Abs(u),Math.Abs(v));
            float nearestLine=Math.Min(Math.Abs(u-MathF.Round(u*4)*.25f),Math.Abs(v-MathF.Round(v*4)*.25f));
            float axisAlpha=.7f*(1-Mathf.SmoothStep(0,1,nearestAxis/.011f));
            float lineAlpha=.55f*(1-Mathf.SmoothStep(0,1,nearestLine/.008f));
            float gridAlpha=Math.Max(axisAlpha,lineAlpha);
            pool=Color.Lerp(pool,axisAlpha>lineAlpha?axis:grid,gridAlpha);
            pool.a=radial;
            floorPixels[y*floor.width+x]=pool;
        }
        floor.SetPixels32(floorPixels);
        floor.Apply(false,true);

        var shadowPixels=new Color32[shadow.width*shadow.height];
        for(int y=0;y<shadow.height;y++)
        for(int x=0;x<shadow.width;x++)
        {
            float u=(x+.5f)/shadow.width*2-1, v=(y+.5f)/shadow.height*2-1;
            float d=MathF.Sqrt(u*u+v*v);
            float alpha=.7f*(1-Mathf.SmoothStep(0,1,(d-.55f)/.45f))+
                .35f*(1-Mathf.SmoothStep(0,1,(d-.25f)/.75f));
            shadowPixels[y*shadow.width+x]=new Color(0,0,0,Mathf.Clamp01(alpha));
        }
        shadow.SetPixels32(shadowPixels);
        shadow.Apply(false,true);

        floorMaterial=new Material(ShaderDatabase.Transparent){mainTexture=floor};
        ringMaterial=new Material(ShaderDatabase.Transparent){mainTexture=BaseContent.WhiteTex};
        shadowMaterial=new Material(ShaderDatabase.Transparent){mainTexture=shadow};
        quad=new Mesh
        {
            name="Showroom ground quad",
            vertices=new Vector3[]{new(-.5f,0,-.5f),new(.5f,0,-.5f),new(.5f,0,.5f),new(-.5f,0,.5f)},
            uv=new Vector2[]{new(0,0),new(1,0),new(1,1),new(0,1)},
            normals=new[]{Vector3.up,Vector3.up,Vector3.up,Vector3.up},
            colors=new[]{Color.white,Color.white,Color.white,Color.white},
            triangles=new[]{0,2,1,0,3,2}
        };
        quad.RecalculateBounds();
        BuildRing();
    }

    private void BuildRing()
    {
        const float radius=1.72f;
        var vertices=new List<Vector3>();
        var colors=new List<Color>();
        var indices=new List<int>();
        Vector3 Point(int angle,float r)=>new(MathF.Sin(angle*Mathf.Deg2Rad)*r,.003f,MathF.Cos(angle*Mathf.Deg2Rad)*r);
        void Strip(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color color)
        {
            int i=vertices.Count;
            vertices.AddRange(new[]{a,b,c,d});
            colors.AddRange(new[]{color,color,color,color});
            indices.AddRange(new[]{i,i+2,i+1,i,i+3,i+2});
        }
        var rim=Parse("#4A555C");
        var tick=Parse("#5C6870");
        var nose=Parse("#4DDCC9");
        nose.a=.85f;
        for(int angle=-180;angle<180;angle+=2)
        {
            bool accent=angle>=-12 && angle<12;
            float half=accent?.008f:.005f;
            Strip(Point(angle,radius-half),Point(angle+2,radius-half),
                Point(angle+2,radius+half),Point(angle,radius+half),accent?nose:rim);
        }
        for(int angle=0;angle<360;angle+=10)
        {
            var start=Point(angle,radius);
            var end=Point(angle,angle%30==0?1.86f:1.79f);
            var half=new Vector3(MathF.Cos(angle*Mathf.Deg2Rad),0,-MathF.Sin(angle*Mathf.Deg2Rad))*.005f;
            Strip(start-half,start+half,end+half,end-half,tick);
        }
        ring=new Mesh{name="Showroom turntable marks",vertices=vertices.ToArray(),colors=colors.ToArray(),
            uv=new Vector2[vertices.Count],normals=Enumerable.Repeat(Vector3.up,vertices.Count).ToArray(),
            triangles=indices.ToArray()};
        ring.RecalculateBounds();
    }

    private void BuildBackdropMix()
    {
        var center=Parse("#2B3338");
        var middle=Parse("#1C2125");
        var dither=new System.Random(0);
        for(int y=0;y<BackdropHeight;y++)
        for(int x=0;x<BackdropWidth;x++)
        {
            float u=(x+.5f)/BackdropWidth-.5f, v=1-(y+.5f)/BackdropHeight;
            float t=Radius(u,v-.40f,.62f,.72f);
            var color=t<.55f?Color.Lerp(center,middle,t/.55f):Color.Lerp(middle,BackdropEdge,(t-.55f)/.45f);
            float glow=Radius(u,v-.36f,.46f,.50f);
            float opacity=glow<.55f?Mathf.Lerp(.26f,.08f,glow/.55f):Mathf.Lerp(.08f,0,(glow-.55f)/.25f);
            backdropMix[y*BackdropWidth+x]=new Vector4(
                color.r*(1-opacity)+(dither.NextSingle()-.5f)*1.5f/255,
                color.g*(1-opacity)+(dither.NextSingle()-.5f)*1.5f/255,
                color.b*(1-opacity)+(dither.NextSingle()-.5f)*1.5f/255,opacity);
        }
    }

    private void UpdateBackdrop()
    {
        var tint=Parse(Colors[0]);
        for(int i=0;i<backdropPixels.Length;i++)
        {
            var mix=backdropMix[i];
            backdropPixels[i]=new Color(mix.x+tint.r*mix.w,mix.y+tint.g*mix.w,mix.z+tint.b*mix.w,1);
        }
        backdrop.SetPixels32(backdropPixels);
        backdrop.Apply(false,false);
        backdropColor=Colors[0];
    }

    private static float Radius(float x,float y,float rx,float ry)=>MathF.Sqrt(x*x/(rx*rx)+y*y/(ry*ry));

    // V3.1: CPU data of one assembly part and surface region, parsed and smoothed once per process.
    internal sealed class MeshData
    {
        internal string Name, Module;
        internal int Region;
        internal Vector3[] Positions, Authored, Smooth;
        internal Vector2[] Uv;
    }
    static (string Path,DateTime Stamp,long Length,MeshData[] Data) meshCache;
    internal static double LastParseMs {get;private set;}
    internal static bool LastParseCached {get;private set;}

    internal static MeshData[] ReadMeshes(string path)
    {
        var info=new FileInfo(path);
        if(meshCache.Data!=null && meshCache.Path==info.FullName && meshCache.Stamp==info.LastWriteTimeUtc && meshCache.Length==info.Length)
        {
            LastParseCached=true;
            LastParseMs=0;
            return meshCache.Data;
        }
        var clock=Stopwatch.StartNew();
        var data=new List<MeshData>();
        using(var r=new BinaryReader(File.OpenRead(path)))
        {
            if(Encoding.ASCII.GetString(r.ReadBytes(4))!="RRS1") throw new InvalidDataException("Unknown showroom mesh");
            int count=r.ReadInt32();
            for(int part=0;part<count;part++)
            {
                string name=Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16()));
                string module=name.Split(" | ")[0];
                int tris=r.ReadInt32();
                var ids=new int[tris];
                var p=new float[tris*9];
                var n=new float[tris*9];
                var uv=new Vector2[tris*3];
                for(int t=0;t<tris;t++)
                {
                    int id=r.ReadByte();
                    if(id<1||id>8) throw new InvalidDataException("Unknown surface");
                    ids[t]=id;
                    for(int k=0;k<3;k++)
                    {
                        int o=(t*3+k)*3;
                        p[o]=r.ReadSingle();p[o+1]=r.ReadSingle();p[o+2]=r.ReadSingle();
                        n[o]=r.ReadSingle();n[o+1]=r.ReadSingle();n[o+2]=r.ReadSingle();
                        uv[t*3+k]=new Vector2(r.ReadSingle(),r.ReadSingle());
                    }
                }
                // Smooth inside this part only, across its surface regions, never across assembly parts.
                var smooth=ShowroomShading.Smooth(p,n,ShowroomShading.Crease(module));
                foreach(int id in ids.Distinct())
                {
                    var corners=Enumerable.Range(0,tris).Where(t=>ids[t]==id).SelectMany(t=>new[]{t*3,t*3+1,t*3+2}).ToArray();
                    Vector3 V(float[] a,int c)=>new(a[c*3],a[c*3+1],a[c*3+2]);
                    data.Add(new MeshData
                    {
                        Name=name,Module=module,Region=id,
                        Positions=corners.Select(c=>V(p,c)).ToArray(),
                        Authored=corners.Select(c=>V(n,c)).ToArray(),
                        Smooth=corners.Select(c=>V(smooth,c)).ToArray(),
                        Uv=corners.Select(c=>uv[c]).ToArray()
                    });
                }
            }
            if(r.BaseStream.Position!=r.BaseStream.Length) throw new InvalidDataException("Mesh length mismatch");
        }
        var result=data.ToArray();
        meshCache=(info.FullName,info.LastWriteTimeUtc,info.Length,result);
        LastParseCached=false;
        LastParseMs=clock.Elapsed.TotalMilliseconds;
        return result;
    }

    internal enum ShadingMode{Legacy,Faceted,Smooth}
    ShadingMode shading=ShadingMode.Smooth;
    internal ShadingMode Shading
    {
        get=>shading;
        set
        {
            if(value==shading) return;
            if((value==ShadingMode.Legacy)!=(shading==ShadingMode.Legacy)) PaintDirty=true;
            shading=value;
            ApplyShading();
        }
    }

    static Color[] Lit(Vector3[] normals,bool legacy)
    {
        var colors=new Color[normals.Length];
        for(int i=0;i<normals.Length;i++)
        {
            var n=normals[i];
            if(legacy)
            {
                float lit=ShowroomShading.Legacy(n.x,n.y,n.z);
                colors[i]=new Color(lit,lit,lit,1);
            }
            else
            {
                var (r,g,b)=ShowroomShading.Shade(n.x,n.y,n.z);
                colors[i]=new Color(r,g,b,1);
            }
        }
        return colors;
    }

    private void ApplyShading()
    {
        foreach(var part in parts)
        {
            var d=part.Data;
            switch(shading)
            {
            case ShadingMode.Legacy:
                part.Mesh.normals=d.Authored;
                part.Mesh.colors=part.LegacyLit??=Lit(d.Authored,true);
                break;
            case ShadingMode.Faceted:
                part.Mesh.normals=d.Authored;
                part.Mesh.colors=part.FacetedLit??=Lit(d.Authored,false);
                break;
            default:
                part.Mesh.normals=d.Smooth;
                part.Mesh.colors=part.SmoothLit??=Lit(d.Smooth,false);
                break;
            }
        }
        Dirty=true;
    }

    private void LoadMeshes(bool smooth)
    {
        shading=smooth?ShadingMode.Smooth:ShadingMode.Faceted;
        foreach(var d in ReadMeshes(Path.Combine(directory,"showroom.mesh")))
        {
            var mesh=new Mesh{name=d.Name+" / "+d.Region};
            parts.Add(new Part(d,mesh));
            mesh.vertices=d.Positions;
            mesh.uv=d.Uv;
            // Waylith's map pass treats the opposite winding as the visible side.
            var indices=Enumerable.Range(0,d.Positions.Length).ToArray();
            for(int i=0;i<indices.Length;i+=3) (indices[i+1],indices[i+2])=(indices[i+2],indices[i+1]);
            mesh.triangles=indices;
            mesh.RecalculateBounds();
        }
        ApplyShading();
    }

    private void UpdatePaint()
    {
        var mask=library[patternIds[Pattern]];
        var table=mask.Resolve(Colors,shading!=ShadingMode.Legacy);
        var indices=mask.Pixels;
        for(int p=0;p<pixels.Length;p++)pixels[p]=table[indices[p]];
        paint.SetPixels32(pixels);
        paint.Apply(false,false);
        PaintDirty=false;
    }

    // The orthographic eye is shared by every painted panel. Retain the original
    // cutout path for legacy liveries and for renderers without this program.
    private void PrepareCoat(Vector3 direction)
    {
        if(Finish==PaintFinish.Matte || coatFailed)return;
        try{
            if(coat==null){
                var shader=DefDatabase<ShaderDef>.GetNamedSilentFail("RR_StudioCoat")?.Shader
                    ??throw new InvalidOperationException("Missing studio paint program");
                coat=new Material(shader){mainTexture=paint};
            }
            coat.SetVector("_RREye",new Vector4(direction.x,direction.y,direction.z,Finish==PaintFinish.Gloss?1f:.5f));
        }catch(Exception e){DisableCoat(e);}
    }
    private void DisableCoat(Exception error)
    {
        coatFailed=true;
        Log.Warning("[Car Studio] Showing matte paint: "+error.Message);
    }

    private void DrawParts(Camera current)
    {
        if(current!=camera) return;
        // Keep color and depth in the same Waylith camera pass. A Blit followed by
        // a depth-only capture can preserve the GUI framebuffer instead of the backdrop.
        float height=2*camera.orthographicSize;
        Draw(backdropMaterial,quad,Matrix4x4.TRS(camera.transform.position+camera.transform.forward*10,
            camera.transform.rotation*Quaternion.Euler(-90,0,0),new Vector3(height*camera.aspect*1.01f,1,height*1.01f)));
        float fade=Mathf.Clamp01((Elevation-2)/10);
        if(fade>0)
        {
            var assembly=(Chassis,Front,Rear,Intake);
            if(assembly!=shadowAssembly)
            {
                var bounds=parts.First(p=>p.Data.Module==Chassis).Mesh.bounds;
                foreach(var (module,_,mesh) in parts)
                    if(module!="Helmet" && Visible(module)) bounds.Encapsulate(mesh.bounds);
                shadowMatrix=Matrix4x4.TRS(new Vector3(bounds.center.x,.004f,bounds.center.z+.05f),Quaternion.identity,
                    new Vector3(bounds.size.x*1.15f,1,bounds.size.z*1.15f));
                shadowAssembly=assembly;
            }
            var opacity=new Color(1,1,1,fade);
            floorMaterial.color=ringMaterial.color=shadowMaterial.color=opacity;
            Draw(floorMaterial,quad,Matrix4x4.TRS(new Vector3(0,.002f,0),Quaternion.identity,
                new Vector3(2*FloorRadius,1,2*FloorRadius)));
            Draw(ringMaterial,ring,Matrix4x4.identity);
            Draw(shadowMaterial,quad,shadowMatrix);
        }
        Triangles=0;
        foreach(var (module,region,mesh) in parts)
        {
            if(!Visible(module)) continue;
            Triangles+=mesh.vertexCount/3;
            if(region==1 && Finish!=PaintFinish.Matte && !coatFailed){
                try{Draw(coat,mesh,Matrix4x4.identity);continue;}
                catch(Exception e){DisableCoat(e);}
            }
            Draw(materials[region],mesh,Tunnel && axles.TryGetValue(module,out var pivot)
                ?Matrix4x4.TRS(pivot,Quaternion.AngleAxis(Spin,Vector3.right),Vector3.one)*Matrix4x4.Translate(-pivot)
                :Matrix4x4.identity);
        }
        if(Tunnel){
            DrawFlow(camera.transform.forward);
            Draw(smoke,flow,Matrix4x4.identity);
        }
    }

    private bool Visible(string module)=>module switch
    {
        "Sprint" or "Apex" or "Launch"=>module==Chassis,
        "Helmet"=>Driver,
        "I1" or "I2"=>module[1]-'0'==Intake,
        "F1" or "F2" or "F3"=>module[1]-'0'==Front,
        "R1" or "R2"=>module[1]-'0'==Rear,
        _=>true
    };

    private static void Draw(Material material,Mesh mesh,Matrix4x4 transform)
    {
        if(!material.SetPass(0)) throw new InvalidOperationException("Unavailable showroom material: "+material.shader.name);
        Graphics.DrawMeshNow(mesh,transform);
    }

    public void Refresh()
    {
        if(Target==null) SizeTarget(960);
        if(!Dirty) return;
        var clock=Stopwatch.StartNew();
        if(PaintDirty) UpdatePaint();
        if(backdropColor!=Colors[0]) UpdateBackdrop();
        materials[6].color=Parse(HelmetColor);
        materials[8].color=Parse(Tires[Compound]);
        float a=Yaw*Mathf.Deg2Rad, b=Elevation*Mathf.Deg2Rad;
        var direction=new Vector3(MathF.Sin(a)*MathF.Cos(b),MathF.Sin(b),MathF.Cos(a)*MathF.Cos(b));
        PrepareCoat(direction);
        var focus=new Vector3(0,.31f,0);
        camera.transform.position=focus+direction*5;
        camera.transform.rotation=Quaternion.LookRotation(-direction,Vector3.up);
        // Preserve the physical proportions and a full-width car at narrow aspect ratios.
        camera.orthographicSize=(Tunnel?1.39f:1.16f)*Math.Max(1f,Aspect/camera.aspect)/Zoom;
        Camera.onPostRender+=DrawParts;
        try { camera.Render(); }
        finally { Camera.onPostRender-=DrawParts; }
        if(Triangles==0) throw new InvalidOperationException("Private camera captured no mesh draws");
        Dirty=false;
        Frames++;
        LastMs=clock.Elapsed.TotalMilliseconds;
    }

    public void Dispose()
    {
        if(Disposed) return;
        Disposed=true;
        if(camera!=null) camera.targetTexture=null;
        if(rig!=null) Object.Destroy(rig);
        ReleaseTarget();
        foreach(var (_,_,mesh) in parts) Object.Destroy(mesh);
        parts.Clear();
        foreach(var m in materials) if(m!=null) Object.Destroy(m);
        if(coat!=null) Object.Destroy(coat);
        if(paint!=null) Object.Destroy(paint);
        foreach(var resource in new Object[]{backdropMaterial,floorMaterial,ringMaterial,shadowMaterial,floor,shadow,backdrop,quad,ring,flow,plume,smoke})
            if(resource!=null) Object.Destroy(resource);
        config?.Dispose();
    }
}

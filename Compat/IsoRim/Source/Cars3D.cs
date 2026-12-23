using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using RimRacing.Core;
using RimRacing.Integration;
using UnityEngine;
using Verse;
using Object=UnityEngine.Object;

namespace RimRacing.IsoRimCompat;

// Loaded only while IsoRim is active (LoadFolders.xml). Every race car on a map, whether racing, on a timed lap or
// parked, goes through StudioSprites.Draw. In the 3D view this draws the Car Studio mesh there instead of the sprite.
// Presentation only: it reads the pose it is given and writes nothing back.
[StaticConstructorOnStartup]
public static class Cars3D
{
    const int MinimumApi=20, PaintWidth=256, Height=768, Gutter=16, Swatch=32, Limit=64;
    // One livery's place on a page: paint, then a strip of plain colours, with the edges repeated so mip levels don't bleed.
    const int SlotWidth=Gutter+PaintWidth+Gutter+Swatch, SlotHeight=Gutter+Height+Gutter;
    // Sending a texture to the GPU costs about 3 ms however small it is, so a field of 20 goes up as three pages.
    const int PageSlots=8;
    const string ShaderName="IsoRimSolidTex";
    // Same fixed colours as RuntimeArt/showroom.json and the 2D sprites. Regions: 1 paint, 2 carbon, 3 links,
    // 4 tyre, 5 rim, 6 helmet, 7 visor, 8 compound ring.
    static readonly int[] Fixed={0,0,0x202930,0x5c6770,0x24282d,0x85919a,0,0x222732,0};

    // Texture coordinate 1 z: IsoRimTex.vert.glsl then lights the face by the mesh's own normals. Without it the shader takes
    // the normal from neighbouring pixels, which flickers over faces smaller than a pixel. An IsoRim without it ignores it.
    const float SmoothFace=131072;

    readonly record struct Build(string Chassis,int Front,int Rear,bool Driver,bool Wheels,bool Close=false);
    // The clear coat has no atlas pixels. Identical liveries with different
    // finishes still share a slot, including the helmet and compound swatch.
    readonly record struct Pigments(string Pattern,string Primary,string Secondary,string Accent,string Trim);
    readonly record struct Skin(Pigments Paint,int Ring,int Helmet);
    internal sealed class Face { internal string Module; internal int Region,Brow; internal Vector3[] P,N; internal Vector2[] Uv; }

    static readonly Dictionary<Build,Mesh> meshes=new();
    // The wheels of a driven car, each about its own axle: front left, front right, both rear ones. Null: they stay still.
    static (Mesh mesh,Vector3 axle)[] wheels;
    // A front deflector belongs to the upright, not the rotating wheel. Shared like the wheel meshes.
    static readonly Dictionary<string,Mesh[]> brows=new(StringComparer.Ordinal);
    static readonly Dictionary<Skin,(Material material,int used)> skins=new();
    // Finished pixels waiting for the main thread, every mip level. Workers do no engine calls.
    sealed class Bake { internal Skin[] Keys; internal int Epoch; internal Color32[][] Levels; internal Exception Error; }
    static readonly List<Skin> wanted=new();
    static readonly Dictionary<Texture,int> pages=new();             // liveries still using each page
    static readonly HashSet<(string,StudioPaint)> seenFlat=new();     // cars whose 2D surface has been drawn already
    static PaintLibrary library;
    static readonly System.Collections.Concurrent.ConcurrentQueue<Bake> baked=new();
    static readonly HashSet<Skin> pending=new();
    static readonly SemaphoreSlim workers=new(Math.Clamp(Environment.ProcessorCount/4,1,3));
    static int epoch;
    static List<Face> faces;
    static string art;
    static Shader shader;
    static Mesh cockpitHalo;
    static Material haloCarbon;
    static readonly Func<string,(int,int)> standard=AccessTools.MethodDelegate<Func<string,(int,int)>>(AccessTools.Method("RimRacing.Core.CarDevelopment:Standard"));
    static bool failed;
    static int uploadFrame=-1;

    public static bool Enabled=true, RollingWheels=true, Shadows=true;   // the probe's A/B switches
    // Read by the test probe.
    public static int Drawn, SkinBuilds;
    public static long DrawTicks;
    public static double SkinMs, MeshMs, BakeMs;
    public static bool Active=>Enabled && !failed && shader!=null;
    public static int MeshCount=>meshes.Count;
    public static int SkinCount=>skins.Count;
    public static bool WheelsTurn=>wheels!=null;

    static Cars3D()
    {
        try
        {
            if(IsoRim.Api.Version<MinimumApi){Log.Warning("[RimRacing 3D] IsoRim Api "+IsoRim.Api.Version+" is too old. Cars stay 2D.");return;}
            art=Path.Combine(LoadedModManager.GetMod<RimRacingMod>().Content.RootDir,"RuntimeArt");
            shader=DefDatabase<ShaderDef>.GetNamedSilentFail(ShaderName)?.Shader;
            if(shader==null){Log.Warning("[RimRacing 3D] IsoRim's textured model shader is missing. Cars stay 2D.");return;}
            var harmony=new Harmony("deltag.rimracing.isorim");
            harmony.Patch(AccessTools.Method(typeof(RaceManager),"DrawFlatRaceEffects"),prefix:new HarmonyMethod(typeof(Cars3D),nameof(FlatView)));
            harmony.Patch(AccessTools.Method(typeof(StudioSprites),"Draw"),prefix:new HarmonyMethod(typeof(Cars3D),nameof(Prefix)));
            Prepare();
            try{Wheels();CarMotion.Install(harmony);}catch(Exception e){StillWheels(e);}
            try{Onboard.Install(harmony);}catch(Exception e){Log.Warning("[RimRacing 3D] No onboard camera: "+e);}
            try{Shuttle3D.Fly(harmony);}catch(Exception e){Log.Warning("[RimRacing 3D] The shuttle flies as a picture: "+e.Message);}
            harmony.Patch(AccessTools.Method(typeof(Verse.Profile.MemoryUtility),"ClearAllMapsAndWorld"),prefix:new HarmonyMethod(typeof(Cars3D),nameof(Release)));
            Log.Message("[RimRacing 3D] Ready, IsoRim Api "+IsoRim.Api.Version);
        }
        catch(Exception e){failed=true;Log.Warning("[RimRacing 3D] Cars stay 2D: "+e);}
    }
    // Trouble with the wheels costs their motion only: they are then drawn as part of the car, as on a parked one.
    static void StillWheels(Exception e){wheels=null;Log.Warning("[RimRacing 3D] The wheels stay still: "+e);}
    static bool FlatView()=>IsoRim.Api.Version>=71?FlatCamera():!IsoRim.Api.ModelsOn;
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static bool FlatCamera()=>!IsoRim.Api.View3DActive;
    static bool Prefix(string model,StudioPaint paint,Compound compound,int? helmet,Vector3 pos,Quaternion rotation,string surface,ref bool __result)
    {
        if(!Active)return true;
        if(!IsoRim.Api.ModelsOn){seenFlat.Add((surface??model,paint));return true;}
        long start=Stopwatch.GetTimestamp();
        try
        {
            int ring=compound==Compound.Soft?0xed323e:compound==Compound.Hard?0xf6f6f3:0xf9cc32;
            var pigments=new Pigments(paint.Pattern,paint.Primary,paint.Secondary,paint.Accent,paint.Trim);
            var material=Material(new(pigments,ring,helmet??-1));
            // Still being painted: a few frames of the 2D car if it exists, else of the caller's plain graphic. Asking for
            // new 2D surfaces here would paint those one per frame as well, only to be thrown away.
            if(material==null){__result=false;return seenFlat.Contains((surface??model,paint));}
            CarMotion.Pose motion=null;
            if(RollingWheels && wheels!=null)try{motion=CarMotion.Current(pos,rotation);}catch(Exception e){StillWheels(e);}
            var spec=Parse(surface??model,helmet.HasValue);
            bool close=motion!=null && Onboard.Current==Onboard.View.Cockpit && ReferenceEquals(CarMotion.Car,Onboard.Car) && WheelScreen.Ready;
            var mesh=Assembly(spec with{Wheels=motion==null,Close=close});
            float tall=1/IsoRim.Api.HeightSquash;
            var place=Matrix4x4.TRS(new Vector3(pos.x,0,pos.z),Quaternion.identity,new Vector3(1,tall,1))*Matrix4x4.Rotate(rotation);
            var drawn=IsoRim.Api.DrawnMatrix(place);
            Graphics.DrawMesh(mesh,drawn,material,0);
            if(close && cockpitHalo!=null)Graphics.DrawMesh(cockpitHalo,drawn,haloCarbon,0);
            if(paint.Finish!=PaintFinish.Matte)TrackCoat.Draw(mesh,drawn,paint.Finish);
            if(motion!=null)
            {
                brows.TryGetValue(spec.Chassis,out var guards);
                for(int i=0;i<wheels.Length;i++){
                    var (wheel,axle)=wheels[i];
                    float steer=i<2?CarMotion.Steer(motion,axle.x):0;
                    var turn=CarMotion.Turn(motion,steer);
                    Graphics.DrawMesh(wheel,IsoRim.Api.DrawnMatrix(place*Matrix4x4.TRS(axle,turn,Vector3.one)),material,0);
                    if(i<2 && guards!=null){
                        var pivot=Matrix4x4.TRS(axle,Quaternion.AngleAxis(steer,Vector3.up),Vector3.one);
                        Graphics.DrawMesh(guards[i],IsoRim.Api.DrawnMatrix(place*pivot),material,0);
                    }
                }
            }
            if(motion!=null && RimRacingMod.ShowTailLights)TailLights.Add(CarMotion.Racing,CarMotion.Car,pos,rotation,spec.Rear);
            if(Shadows)CarShadow.Draw(pos,rotation);
            Drawn++;
            __result=true;
            return false;
        }
        catch(Exception e)
        {
            failed=true;
            Log.Warning("[RimRacing 3D] Falling back to 2D cars: "+e);
            return true;
        }
        finally{DrawTicks+=Stopwatch.GetTimestamp()-start;}
    }

    // "Apex" is the standard assembly, "Apex-F2R1" a car with other wings (GarageCar.SurfaceModel).
    static Build Parse(string key,bool driver)
    {
        int dash=key.IndexOf('-');
        if(dash>0)return new(key[..dash],key[dash+2]-'0',key[dash+4]-'0',driver,true);
        var (front,rear)=standard(key);
        return new(key,front,rear,driver,true);
    }
    static bool Uses(Build b,string module)=>module switch
    {
        "Sprint" or "Apex" or "Launch"=>module==b.Chassis,
        "F1" or "F2" or "F3"=>module[1]-'0'==b.Front,
        "R1" or "R2"=>module[1]-'0'==b.Rear,
        // The intake belongs to the chassis on the map, as in RuntimeArt/SpriteBases.
        "I1" or "I2"=>(module=="I2")==(b.Chassis=="Launch"),
        "Helmet"=>b.Driver && !b.Close,
        "Steering wheel"=>!b.Close,
        "Halo"=>!b.Close || cockpitHalo==null,
        "Wheel_FL" or "Wheel_FR" or "Wheel_RL" or "Wheel_RR"=>b.Wheels,
        _=>true
    };

    // Only the driver's own Halo. Bake a soft local gradient once, so heading, stepped
    // sunlight and rim lighting cannot flash across the post. Keep the map night overlay.
    static void PrepareHalo()
    {
        var solid=DefDatabase<ShaderDef>.GetNamedSilentFail("IsoRimSolid")?.Shader;
        if(solid==null || !faces.Any(f=>f.Module=="Halo"))return;
        haloCarbon=new Material(solid){name="RimRacing cockpit matte carbon",color=Color.white};
        haloCarbon.SetFloat("_LightMode",0);
        cockpitHalo=Combine("RimRacing cockpit Halo",faces.Where(f=>f.Module=="Halo"),Vector3.zero,true);
    }
    static Mesh Assembly(Build b)
    {
        if(meshes.TryGetValue(b,out var mesh))return mesh;
        long start=Stopwatch.GetTimestamp();
        faces??=Read(Path.Combine(art,"showroom.mesh"));
        if(b.Close && cockpitHalo==null)PrepareHalo();
        mesh=meshes[b]=Combine("RimRacing 3D "+b,faces.Where(f=>Uses(b,f.Module) && (b.Wheels || f.Brow==0)),Vector3.zero);
        MeshMs+=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return mesh;
    }
    static Mesh Combine(string name,IEnumerable<Face> parts,Vector3 centre,bool matteHalo=false)
    {
        // Weld only identical corners. Shared vertices must keep hard edges, paint seams and plate normals.
        var vertices=new Dictionary<(Vector3,Vector3,Vector2),int>();
        var points=new List<Vector3>();var uv=new List<Vector2>();var normals=new List<Vector3>();
        var index=new List<int>();
        foreach(var f in parts)
        {
            var plain=new Vector2((SlotWidth-Swatch*.5f)/SlotWidth,(Gutter+(f.Region-.5f)/9f*Height)/SlotHeight);
            // Reuse the empty ninth swatch as a blue-grey lens. Derive its bounds from the
            // authored mirror glass, so motion of the stays does not require another UV edit.
            bool glass=f.Module=="Mirrors" && f.Region==5;
            float x0=0,x1=0,y0=0,y1=0;
            if(glass){
                x0=f.P.Min(v=>Math.Abs(v.x));x1=f.P.Max(v=>Math.Abs(v.x));
                y0=f.P.Min(v=>v.y);y1=f.P.Max(v=>v.y);
            }
            for(int i=0;i<f.P.Length;i++)
            {
                var t=f.Uv[i];
                var coord=f.Region==1?new Vector2((Gutter+t.x*PaintWidth)/SlotWidth,(Gutter+t.y*Height)/SlotHeight):plain;
                if(glass){
                    float u=Mathf.InverseLerp(x0,x1,Math.Abs(f.P[i].x)),v0=Mathf.InverseLerp(y0,y1,f.P[i].y);
                    coord=new Vector2((SlotWidth-Swatch+3+(Swatch-6)*u)/SlotWidth,(Gutter+Height-77+69*v0)/SlotHeight);
                }
                var key=(f.P[i],f.N[i],coord);
                if(!vertices.TryGetValue(key,out int v)){
                    vertices.Add(key,v=points.Count);
                    points.Add(f.P[i]-centre);normals.Add(f.N[i]);uv.Add(coord);
                }
                index.Add(v);
            }
        }
        for(int i=0;i<index.Count;i+=3)(index[i+1],index[i+2])=(index[i+2],index[i+1]);
        var mesh=new Mesh{name=name,vertices=points.ToArray(),uv=uv.ToArray(),normals=normals.ToArray(),
            triangles=index.ToArray()};
        if(matteHalo){
            Color carbon=Plain(Fixed[2]);
            mesh.colors=normals.Select(n=>{
                float shade=.68f+.16f*n.y-.06f*n.z;
                return new Color(carbon.r*shade,carbon.g*shade,carbon.b*shade,1);
            }).ToArray();
        }else{
            mesh.colors=Enumerable.Repeat(Color.white,points.Count).ToArray();
            mesh.SetUVs(1,Enumerable.Repeat(new Vector4(0,0,SmoothFace,0),points.Count).ToList());
        }
        mesh.RecalculateBounds();
        return mesh;
    }
    static void Wheels()
    {
        (Mesh,Vector3 axle,float height) Axle(params string[] names)
        {
            foreach(var n in names)if(!faces.Any(f=>f.Module==n))throw new InvalidDataException("No part "+n);
            var parts=faces.Where(f=>names.Contains(f.Module)).ToArray();
            var all=parts.SelectMany(f=>f.P).ToArray();
            var low=all.Aggregate(Vector3.Min);var high=all.Aggregate(Vector3.Max);
            return (Combine("RimRacing 3D "+names[0],parts,(low+high)*.5f),(low+high)*.5f,high.y-low.y);
        }
        var made=new[]{Axle("Wheel_FL"),Axle("Wheel_FR"),Axle("Wheel_RL","Wheel_RR")};
        CarMotion.Radius=made[0].height*.5f;
        CarMotion.Wheelbase=made[0].axle.z-made[2].axle.z;
        wheels=made.Select(w=>(w.Item1,w.axle)).ToArray();
        foreach(var group in faces.Where(f=>f.Brow!=0).GroupBy(f=>f.Module)){
            var pair=new Mesh[2];
            for(int i=0;i<2;i++){
                var skin=group.Where(f=>f.Brow==i+1).ToArray();
                if(skin.Length==0)throw new InvalidDataException("Incomplete front deflectors for "+group.Key);
                pair[i]=Combine("RimRacing "+group.Key+" front deflector "+i,skin,wheels[i].axle);
            }
            brows.Add(group.Key,pair);
        }
    }

    // RRS1 (RuntimeArt/showroom.mesh), the layout ShowroomRenderer.ReadMeshes reads.
    static List<Face> Read(string path)
    {
        using var r=new BinaryReader(File.OpenRead(path));
        if(Encoding.ASCII.GetString(r.ReadBytes(4))!="RRS1")throw new InvalidDataException("Unknown showroom mesh");
        var result=new List<Face>();
        for(int part=r.ReadInt32();part>0;part--)
        {
            string[] names=Encoding.UTF8.GetString(r.ReadBytes(r.ReadUInt16())).Split(" | ");
            string module=names[0];
            int brow=names.Length==1?0:names[1] switch{"Brow_FL"=>1,"Brow_FR"=>2,_=>0};
            var byRegion=new Dictionary<int,(List<Vector3> p,List<Vector3> n,List<Vector2> uv)>();
            for(int t=r.ReadInt32();t>0;t--)
            {
                int region=r.ReadByte();
                if(region<1 || region>8)throw new InvalidDataException("Unknown surface");
                if(!byRegion.TryGetValue(region,out var set))byRegion[region]=set=(new(),new(),new());
                for(int k=0;k<3;k++)
                {
                    set.p.Add(new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()));
                    set.n.Add(new Vector3(r.ReadSingle(),r.ReadSingle(),r.ReadSingle()));
                    set.uv.Add(new Vector2(r.ReadSingle(),r.ReadSingle()));
                }
            }
            result.AddRange(byRegion.Select(e=>new Face{Module=module,Brow=brow,Region=e.Key,P=e.Value.p.ToArray(),N=e.Value.n.ToArray(),Uv=e.Value.uv.ToArray()}));
        }
        if(r.BaseStream.Position!=r.BaseStream.Length)throw new InvalidDataException("Mesh length mismatch");
        WingSlots.Repair(result);
        return result;
    }

    static Color32 Plain(int v)=>new((byte)(v>>16),(byte)(v>>8),(byte)v,255);

    // Part of the loading screen: the masks and the standard cars never change, so they are kept for the session.
    static void Prepare()
    {
        library=PaintLibrary.Open(art);
        foreach(var chassis in new[]{"Sprint","Apex","Launch"})foreach(bool driver in new[]{true,false})
        {
            Assembly(Parse(chassis,driver));
            Assembly(Parse(chassis,driver) with{Wheels=false});
        }
    }
    static Material Material(Skin key)
    {
        Upload();
        if(skins.TryGetValue(key,out var entry)){skins[key]=(entry.material,Time.frameCount);return entry.material;}
        if(pending.Add(key))wanted.Add(key);
        // A pit stop changes only the tyre ring: keep the car's last look until the new one is ready.
        foreach(var s in skins)if(s.Key.Paint==key.Paint)return s.Value.material;
        return null;
    }

    // Once per frame: hand out what the last frame asked for and send at most one finished page to the GPU.
    static void Upload()
    {
        if(uploadFrame==Time.frameCount)return;
        uploadFrame=Time.frameCount;
        foreach(var keys in wanted.Chunk(PageSlots))
        {
            int now=epoch;
            Task.Run(()=>
            {
                var result=new Bake{Keys=keys,Epoch=now};
                workers.Wait();
                try{result.Levels=Page(keys);}catch(Exception e){result.Error=e;}finally{workers.Release();}
                baked.Enqueue(result);
            });
        }
        wanted.Clear();
        Bake done;
        do{if(!baked.TryDequeue(out done))return;}while(done.Epoch!=epoch);
        if(done.Error!=null)throw new InvalidDataException("Livery",done.Error);
        long start=Stopwatch.GetTimestamp();
        int count=done.Keys.Length;
        var texture=new Texture2D(SlotWidth*count,SlotHeight,TextureFormat.RGBA32,true)
            {name="RimRacing 3D liveries",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=4};
        for(int level=0;level<done.Levels.Length;level++)texture.SetPixels32(done.Levels[level],level);
        texture.Apply(false,true);
        pages[texture]=count;
        for(int i=0;i<count;i++)
        {
            var material=new Material(shader){name="RimRacing 3D car",mainTexture=texture,
                mainTextureScale=new Vector2(1f/count,1),mainTextureOffset=new Vector2((float)i/count,0)};
            material.SetFloat("_LightMode",1);
            if(skins.Count>=Limit){var old=skins.MinBy(s=>s.Value.used);Destroy(old.Value.material);skins.Remove(old.Key);}
            skins[done.Keys[i]]=(material,Time.frameCount);
            pending.Remove(done.Keys[i]);
            SkinBuilds++;
        }
        SkinMs+=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    // The rest runs on worker threads.
    static Color32[][] Page(Skin[] keys)
    {
        long start=Stopwatch.GetTimestamp();
        int width=SlotWidth*keys.Length;
        var pixels=new Color32[width*SlotHeight];
        for(int i=0;i<keys.Length;i++)Paint(keys[i],pixels,i*SlotWidth,width);
        var levels=new List<Color32[]>{pixels};
        for(int w=width,h=SlotHeight;w>1 || h>1;)
        {
            int nw=Math.Max(1,w/2),nh=Math.Max(1,h/2);
            var from=levels[^1];var to=new Color32[nw*nh];
            for(int y=0;y<nh;y++)for(int x=0;x<nw;x++)
            {
                int x1=Math.Min(w-1,x*2+1),y0=y*2*w,y1=Math.Min(h-1,y*2+1)*w;
                var a=from[y0+x*2];var b=from[y0+x1];var c=from[y1+x*2];var d=from[y1+x1];
                to[y*nw+x]=new Color32((byte)((a.r+b.r+c.r+d.r+2)/4),(byte)((a.g+b.g+c.g+d.g+2)/4),(byte)((a.b+b.b+c.b+d.b+2)/4),255);
            }
            levels.Add(to);w=nw;h=nh;
        }
        lock(baked)BakeMs+=Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return levels.ToArray();
    }
    // Static specular bands only. No second camera, render texture or per-frame update.
    const int GlassStart=Height-Height/9;
    static readonly Color32[] glassPixels=Glass();
    static Color32[] Glass()
    {
        var a=new Color32[Swatch*(Height-GlassStart)];
        for(int i=0;i<a.Length;i++){
            float x=(i%Swatch-3f)/(Swatch-6),y=(i/Swatch-8f)/69;
            float t=Math.Clamp(y+.12f*x,0,1);
            float sky=t<.48f?.14f+.38f*t:.97f-.48f*(t-.48f);
            float light=MathF.Max(0,1-MathF.Abs(x-.21f*y-.51f)*6);
            float l=sky+light*.23f;
            a[i]=new Color32((byte)Math.Min(255,38+188*l),(byte)Math.Min(255,58+186*l),
                            (byte)Math.Min(255,77+186*l),255);
        }
        return a;
    }
    static void Paint(Skin key,Color32[] pixels,int left,int stride)
    {
        var mask=library[key.Paint.Pattern];
        var table=mask.Resolve(new[]{key.Paint.Primary,key.Paint.Secondary,key.Paint.Accent,key.Paint.Trim});
        var indices=mask.Pixels;
        for(int y=0;y<Height;y++)
        {
            int row=(Gutter+y)*stride+left;
            for(int x=0;x<PaintWidth;x++)pixels[row+Gutter+x]=table[indices[y*PaintWidth+x]];
            Array.Fill(pixels,pixels[row+Gutter],row,Gutter);
            Array.Fill(pixels,pixels[row+Gutter+PaintWidth-1],row+Gutter+PaintWidth,Gutter);
            int region=y*9/Height+1;
            if(region==9)Array.Copy(glassPixels,(y-GlassStart)*Swatch,pixels,row+SlotWidth-Swatch,Swatch);
            else Array.Fill(pixels,Plain(region==6?Math.Max(0,key.Helmet):region==8?key.Ring:Fixed[region]),row+SlotWidth-Swatch,Swatch);
        }
        for(int y=0;y<Gutter;y++)
        {
            Array.Copy(pixels,Gutter*stride+left,pixels,y*stride+left,SlotWidth);
            Array.Copy(pixels,(Gutter+Height-1)*stride+left,pixels,(Gutter+Height+y)*stride+left,SlotWidth);
        }
    }
    static void Destroy(Material m)
    {
        var page=m.mainTexture;
        Object.Destroy(m);
        if(--pages[page]==0){pages.Remove(page);Object.Destroy(page);}
    }

    static void Release()
    {
        Sparks.Release();TailLights.Release();Onboard.Release();TrackCoat.Release();
        epoch++;                      // whatever the workers still hold belongs to the old game
        pending.Clear();wanted.Clear();seenFlat.Clear();
        foreach(var s in skins.Values)Destroy(s.material);
        skins.Clear();
    }
}

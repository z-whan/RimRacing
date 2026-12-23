using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimRacing.Core;
using Object=UnityEngine.Object;
namespace RimRacing.Integration;

[StaticConstructorOnStartup]
internal static class StudioResourceLifetime
{
    static StudioResourceLifetime(){
        new HarmonyLib.Harmony("deltag.rimracing.studio").Patch(
            HarmonyLib.AccessTools.Method(typeof(Verse.Profile.MemoryUtility),"ClearAllMapsAndWorld"),
            prefix:new HarmonyLib.HarmonyMethod(typeof(StudioSprites),nameof(StudioSprites.ReleaseGame)));
    }
}
internal readonly record struct SurfaceKey(string Model,StudioPaint Paint,int Layer,int Color);

public sealed class StudioSprites : GameComponent
{
    const int Width=128,Height=384,Limit=96;
    readonly Dictionary<SurfaceKey,(Material material,int used)> cache=new();
    readonly Queue<SurfaceKey> queue=new();
    readonly HashSet<SurfaceKey> pending=new();
    readonly Dictionary<string,byte[]> files=new();
    readonly Dictionary<(int,string),StudioPaint> rivals=new();
    public StudioSprites(Game game){}
    bool failed;
    static StudioSprites owner;
    internal static void ReleaseGame(){owner?.Clear();owner=null;FlatRaceEffects.Release();ReplayWindow.Release();}
    internal static StudioSprites Current=>Verse.Current.Game.GetComponent<StudioSprites>();
    internal StudioPaint Rival(int color,string team){
        var key=(color,team);
        if(!rivals.TryGetValue(key,out var paint)){
            uint hash=2166136261;foreach(char c in team??"")hash=unchecked((hash^c)*16777619);
            string[] names={"arrow","flow","heritage","racing_stripe","diagonal","split","twin_stripe","monochrome",
                "orbit","voltage","mosaic","aurora"};
            rivals[key]=paint=StudioPaint.From(color,names[hash%names.Length]);
        }
        return paint;
    }
    internal int Count=>cache.Count;
    internal bool HasRing(string model,int rgb)=>cache.ContainsKey(new(model,null,1,rgb));
    internal int BodyBuilds;
    internal int Builds;internal double BuildMs,DrawMs;internal bool Measure;internal int Draws;
    internal bool TimedDraw(string model,StudioPaint paint,Compound compound,int? helmet,Vector3 pos,Quaternion rotation,string surface=null){
        if(!Measure)return Draw(model,paint,compound,helmet,pos,rotation,surface);
        long t=System.Diagnostics.Stopwatch.GetTimestamp();
        bool result=Draw(model,paint,compound,helmet,pos,rotation,surface);
        DrawMs+=System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;Draws++;
        return result;
    }
    byte[] Bytes(string file,int length){
        if(!files.TryGetValue(file,out var data)){
            data=File.ReadAllBytes(Path.Combine(StudioPaint.Assets,file));
            if(data.Length!=length)throw new InvalidDataException(file);
            files.Add(file,data);
        }
        return data;
    }
    public override void GameComponentUpdate(){
        if(owner!=this){owner?.Clear();owner=this;}
        if(failed||queue.Count==0)return;
        var key=queue.Dequeue();pending.Remove(key);
        try{
            long t=System.Diagnostics.Stopwatch.GetTimestamp();var mat=Build(key);Builds++;if(key.Layer==0)BodyBuilds++;BuildMs+=System.Diagnostics.Stopwatch.GetElapsedTime(t).TotalMilliseconds;
            if(cache.Count>=Limit){var old=cache.MinBy(k=>k.Value.used);Destroy(old.Value.material);cache.Remove(old.Key);}
            cache.Add(key,(mat,Time.frameCount));
        }catch(Exception e){failed=true;Clear();Log.Warning("[Car Studio] Using original map graphics: "+e.Message);}
    }
    static void Destroy(Material mat){Object.Destroy(mat.mainTexture);Object.Destroy(mat);}
    void Clear(){rivals.Clear();foreach(var v in cache.Values)Destroy(v.material);cache.Clear();queue.Clear();pending.Clear();files.Clear();}
    static float Linear(byte v){float c=v/255f;return c<=.04045f?c/12.92f:MathF.Pow((c+.055f)/1.055f,2.4f);}
    static readonly byte[] Gamma=Enumerable.Range(0,4097).Select(i=>{float l=i/4096f;return (byte)Math.Round(255*(l<=.0031308f?12.92f*l:1.055f*MathF.Pow(l,1/2.4f)-.055f));}).ToArray();
    static Vector3 RGB(int v)=>new(Linear((byte)(v>>16)),Linear((byte)(v>>8)),Linear((byte)v));
    static byte Channel(float linear)=>Gamma[Math.Clamp((int)(linear*4096+.5f),0,4096)];
    Material Build(SurfaceKey k){
        int n=Width*Height;
        var data=k.Layer==2?Bytes("helmet.surface",n*4):Bytes(k.Model+".surface",n*3);
        var mask=k.Layer==0?PaintLibrary.Open(StudioPaint.Assets)[k.Paint.Pattern]:null;
        var colors=mask?.Mix(k.Paint.Colors);
        Vector3[] fixedRgb={default,default,RGB(0x202930),RGB(0x5c6770),RGB(0x24282d),RGB(0x85919a)};
        var tint=RGB(k.Color);var visor=RGB(0x222732);
        var finish=k.Paint?.Finish??PaintFinish.Matte;
        var pixels=new Color32[n];
        for(int i=0;i<n;i++){
            int j=i*(k.Layer==2?4:3),id=data[j];float shade;Vector3 c;
            if(k.Layer==2){if(data[j+3]==0)continue;c=id==0?visor:tint;shade=data[j+2]/255f;}
            else{if(id==0||(k.Layer==1&&id!=8))continue;shade=data[j+1]/255f;
                if(k.Layer==1)c=tint;
                else if(id==1){
                    c=colors[mask.MapIndex(i)];
                    if(finish!=PaintFinish.Matte){
                        // Fixed overhead view. Follow the baked highlights in the
                        // existing surface, once when making the sprite.
                        float t=Mathf.Clamp01((data[j+1]-205f)/26f);
                        bool glossy=finish==PaintFinish.Gloss;
                        float shine=glossy?.070f*t*t*t*t:.019f*t*t;
                        c=c*(glossy?.88f:.95f)+new Vector3(.9f,.96f,1f)*shine;
                    }
                }
                else c=id==8?fixedRgb[4]:fixedRgb[id];
            }
            pixels[i]=new Color32(Channel(c.x*shade),Channel(c.y*shade),Channel(c.z*shade),255);
        }
        var tex=new Texture2D(Width,Height,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp};
        tex.SetPixels32(pixels);tex.Apply(false,true);
        return new Material(ShaderDatabase.Cutout){mainTexture=tex};
    }
    Material Request(SurfaceKey key){
        if(cache.TryGetValue(key,out var entry)){cache[key]=(entry.material,Time.frameCount);return entry.material;}
        if(queue.Count<Limit&&pending.Add(key))queue.Enqueue(key);
        return null;
    }
    internal bool Draw(string model,StudioPaint paint,Compound compound,int? helmet,Vector3 pos,Quaternion rotation,string surface=null){
        if(failed)return false;
        var body=Request(new(surface??model,paint,0,0));
        var ring=Request(new(model,null,1,compound==Compound.Soft?0xed323e:compound==Compound.Hard?0xf6f6f3:0xf9cc32));
        var head=helmet.HasValue?Request(new(null,null,2,helmet.Value)):null;
        if(body==null)return false;
        var mesh=MeshPool.GridPlane(new Vector2(1,3));
        Graphics.DrawMesh(mesh,pos,rotation,body,0);
        if(ring!=null)Graphics.DrawMesh(mesh,pos+Vector3.up*.003f,rotation,ring,0);
        if(head!=null)Graphics.DrawMesh(mesh,pos+Vector3.up*.006f,rotation,head,0);
        return true;
    }
}

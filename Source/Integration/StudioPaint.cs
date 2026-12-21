using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Verse;
namespace RimRacing.Integration;

// Saved as a number in existing livery JSON. Omission keeps the original matte finish.
public enum PaintFinish { Matte=0, Satin=1, Gloss=2 }

public sealed record StudioPaint(string Pattern,string Primary,string Secondary,string Accent,string Trim)
{
    readonly PaintFinish finish;
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingDefault)]
    public PaintFinish Finish
    {
        get=>finish;
        init=>finish=value is PaintFinish.Satin or PaintFinish.Gloss?value:PaintFinish.Matte;
    }
    internal string[] Colors=>new[]{Primary,Secondary,Accent,Trim};
    internal static string Assets=>Path.Combine(LoadedModManager.GetMod<RimRacingMod>().Content.RootDir,"RuntimeArt");
    static readonly string[] Models={"Sprint","Apex","Launch"};
    static readonly int[] DriverPalette={0xedf1f5,0xe3b031,0x4bd9c4,0xf88f53,0x6b94e0,0xdf7fb3};
    internal static int DriverColor(int id)=>DriverPalette[(uint)id%DriverPalette.Length];
    internal static string Model(string id,int fallback=0)=>id.StartsWith("RR_B",StringComparison.Ordinal)?"Apex":id.StartsWith("RR_C",StringComparison.Ordinal)?"Launch":id.StartsWith("RR_A",StringComparison.Ordinal)?"Sprint":Models[fallback%3];
    internal static StudioPaint From(int rgb,string pattern="flow")=>new(pattern,"#"+(rgb&0xffffff).ToString("X6"),"#F1F2E9","#FF693E","#39CABA");
    internal static void Expose(ref StudioPaint paint,string key){
        string json=Scribe.mode==LoadSaveMode.Saving&&paint!=null?JsonSerializer.Serialize(paint):null;
        Scribe_Values.Look(ref json,key);
        if(Scribe.mode==LoadSaveMode.LoadingVars)paint=json==null?null:JsonSerializer.Deserialize<StudioPaint>(json);
    }
}

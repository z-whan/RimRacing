using System;
using HarmonyLib;
using RimWorld;
using Verse;
namespace RimRacing.IsoRimCompat;

// The FRA shuttle wears the game's own imperial shuttle, which IsoRim has a model for. IsoRim binds models by building,
// so ours is named to it here. The model stays as large as the picture in the flat view, though our building is smaller.
public sealed class Shuttle3D : Mod
{
    const string Building="RR_FraShuttle",Known="R3D_Shuttle",Own="R3D_RimRacing_Shuttle";
    public Shuttle3D(ModContentPack content):base(content)
    {
        try{if(IsoRim.Api.Version>=42)Bind();}
        catch(Exception e){Log.Warning("[RimRacing 3D] The shuttle stays 2D: "+e.Message);}
    }
    static void Bind()=>IsoRim.Api.AddModelRule(thing=>thing.defName==Building?Model(thing):null);
    static string Model(ThingDef thing)
    {
        if(DefDatabase<IsoRim.ModelDef>.GetNamedSilentFail(Own)!=null)return Own;
        if(DefDatabase<IsoRim.ModelDef>.GetNamedSilentFail(Known) is not {} known)return null;
        var own=new IsoRim.ModelDef();
        foreach(var field in AccessTools.GetDeclaredFields(typeof(IsoRim.ModelDef)))if(!field.IsStatic)field.SetValue(own,field.GetValue(known));
        own.defName=Own;own.modContentPack=known.modContentPack;own.thingDef=null;
        own.builtFor=new(thing.size.x,thing.size.z);
        DefDatabase<IsoRim.ModelDef>.Add(own);
        return Own;
    }
    // In the air IsoRim shows what a falling thing carries. Ours comes and goes empty, so it is told what to show.
    static Thing shown;
    internal static void Fly(Harmony harmony)=>
        harmony.Patch(AccessTools.Method(typeof(IsoRim.Skyfallers),"Lands"),postfix:new HarmonyMethod(typeof(Shuttle3D),nameof(Carried)));
    static void Carried(Skyfaller __0,ref Thing __result)
    {
        if(__result==null && __0.def.defName is ("RR_ShuttleIncoming" or "RR_ShuttleLeaving"))__result=shown??=ThingMaker.MakeThing(ThingDef.Named(Building));
    }
}

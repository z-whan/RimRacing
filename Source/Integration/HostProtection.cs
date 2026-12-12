using HarmonyLib;
using RimWorld;
using Verse;

namespace RimRacing.Integration;
[StaticConstructorOnStartup]
internal static class HostProtection {
    static HostProtection(){
        var wildlife=new Harmony("deltag.rimracing.venue");
        wildlife.Patch(AccessTools.PropertyGetter(typeof(WildAnimalSpawner),"DesiredAnimalDensity"),
            postfix:new HarmonyMethod(typeof(HostProtection),nameof(VenueDensity)));
        new Harmony("deltag.rimracing.host").Patch(AccessTools.Method(typeof(Storyteller),nameof(Storyteller.TryFire)),
            prefix:new HarmonyMethod(typeof(HostProtection),nameof(Defer)));
    }
    static void VenueDensity(Map ___map,ref float __result){if(___map.Parent is AwayVenue)__result=0;}
    // Only newly drawn ordinary raids. Queued incidents, quests and forced incidents keep their original handling.
    internal static bool Defer(FiringIncident fi,bool queued,ref bool __result){
        if(queued || fi.def!=IncidentDefOf.RaidEnemy || fi.parms.forced || fi.parms.quest!=null ||
            fi.parms.target is not Map map)return true;
        int end=map.GetComponent<RaceManager>().ProtectionEnd;
        if(end<=Find.TickManager.TicksGame || !Find.Storyteller.incidentQueue.Add(fi.def,end+1,fi.parms,0))return true;
        __result=true;return false;
    }
}

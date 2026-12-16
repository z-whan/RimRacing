using System;
using HarmonyLib;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

[StaticConstructorOnStartup]
internal static class TrackInteraction {
    static TrackInteraction(){
        var harmony=new Harmony("deltag.rimracing.track");
        harmony.Patch(AccessTools.Method(typeof(Selector),"HandleMapClicks"),
            prefix:new HarmonyMethod(typeof(TrackInteraction),nameof(MapClick)));
        harmony.Patch(AccessTools.Method(typeof(PawnBioAndNameGenerator),"BackstorySelectionWeight"),
            postfix:new HarmonyMethod(typeof(TrackInteraction),nameof(Background)));
    }
    static void Background(BackstoryDef __0,ref float __result){
        // Multiply vanilla weights after work-tag and category filtering.
        __result*=__0?.defName switch {
            "RR_KartChampion"=>.012f,"RR_FormulaPro"=>.045f,"RR_Academy" or "RR_Endurance"=>.25f,
            "RR_Street"=>.4f,"RR_RacingFamily" or "RR_KartJunior"=>.24f,_=>1f
        };
    }
    static bool MapClick(){
        var ev=Event.current;
        if(ev==null || ev.type!=EventType.MouseDown || ev.button!=0 || ev.shift || ev.control || ev.alt ||
            Find.DesignatorManager.SelectedDesignator!=null || Find.WindowStack.MouseObscuredNow ||
            SketchArchitectCancel.DialogOpen || Find.CurrentMap?.GetComponent<RaceManager>() is not {} manager ||
            manager.Pack is not {} race)return true;
        var world=UI.MouseMapPosition();
        var point=new V(world.x-manager.RaceOrigin.x,world.z-manager.RaceOrigin.z);
        RaceEntry pick=null;double nearest=double.PositiveInfinity;
        foreach(var car in race.Cars){
            if(car.Inactive)continue;
            var pose=manager.RenderPose(car);var delta=point-pose.P;
            double along=Math.Abs(delta.Dot(pose.F)),across=Math.Abs(delta.Dot(pose.F.Left));
            if(along>1.65 || across>.66)continue;
            double d=along*along+4*across*across;
            if(d<nearest){pick=car;nearest=d;}
        }
        if(pick==null)return true;
        var panel=Find.WindowStack.WindowOfType<DriverDashboard>();
        if(panel?.Displays(manager)!=true){
            panel?.Close();panel=new DriverDashboard(manager);Find.WindowStack.Add(panel);
        }
        panel.Select(pick);
        ev.Use();return false;
    }
}

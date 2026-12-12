using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LudeonTK;
using RimRacing.Core;
using RimWorld;
using Verse;

namespace RimRacing.Integration;

internal static class PitDiagnostics {
    [DebugAction("RimRacing","维修区测试 / Pit lane diagnostics",allowedGameStates=AllowedGameStates.PlayingOnMap)]
    static void Open(){
        var manager=Find.CurrentMap.GetComponent<RaceManager>();var weekend=manager.Weekend;
        if(weekend?.Run.ModernPits!=true)return;
        var run=weekend.Run;
        var items=new List<FloatMenuOption>{
            new("BOX all · hard",()=>{foreach(var car in run.Cars)weekend.OverridePit(car.Id,Compound.Hard);}),
            new("Service RNG · seed 42",()=>{run.FixedServiceTicks=null;run.ServiceSeed=42;}),
            new("Service RNG · race seed",()=>{run.FixedServiceTicks=null;run.ServiceSeed=null;}),
            new("Write incident snapshot",()=>{
                var path=Path.Combine(GenFilePaths.SaveDataFolderPath,$"RimRacing-incident-{run.Seed}-{run.Ticks}.json");
                File.WriteAllText(path,weekend.Save());Log.Message("[RimRacing] "+path);
            }),
            new("Toggle pit event logging",()=>{
                run.Diagnostics??=new();
                if(run.Diagnostics.PitEvent!=null){run.Diagnostics.PitEvent=null;return;}
                run.Diagnostics.PitEvent=(tick,id,reason,other)=>{
                    string location=id>=0?$" s={run.Cars[id].S:F2} p={run.Cars[id].Pose.P} v={run.Cars[id].Speed:F2}":"";
                    Log.Message($"[RimRacing] {tick} car={id} {reason} other={other}{location}");
                };
            })
        };
        foreach(int ticks in new[]{144,168,180,192,204})
            items.Add(new($"Service · {ticks/60d:F2} s ({ticks} ticks)",()=>run.FixedServiceTicks=ticks));
        Find.WindowStack.Add(new FloatMenu(items));
    }
}

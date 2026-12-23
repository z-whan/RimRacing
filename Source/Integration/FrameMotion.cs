using System;
using HarmonyLib;
using UnityEngine;
using Verse;
using RimRacing.Core;
namespace RimRacing.Integration;

// The race moves in ticks, 60 a second at normal speed, and the screen in frames of its own. Without this a screen that
// is a little faster shows the same place twice every now and then, and the cars judder, most of all under a camera that
// goes along. Each frame shows the cars between the last two ticks, as far on as the game's own clock is towards the
// next one. Only what is drawn: nothing here is written to a race.
internal static class FrameMotion {
    const double Leap=4;   // cells in one tick: put somewhere else, not driven there
    static readonly AccessTools.FieldRef<TickManager,float> waiting=Clock();
    static AccessTools.FieldRef<TickManager,float> Clock(){
        try{return AccessTools.FieldRefAccess<TickManager,float>("realTimeToTickThrough");}
        catch(Exception e){Log.Warning("[RimRacing] Cars are drawn tick by tick: "+e.Message);return null;}
    }
    static (TickManager Clock,float Left,float Rate) asked;static float share=1;
    // 0 shows the tick before the last, 1 the last one. Stays as it is while the game is paused.
    internal static float Share{get{
        var clock=Find.TickManager;
        if(waiting==null || clock.Paused)return share;
        float left=waiting(clock),rate=clock.TickRateMultiplier;
        if(asked==(clock,left,rate))return share;
        asked=(clock,left,rate);
        // The clock holds minus the time to the next tick.
        return share=Mathf.Clamp01(1+left*60*rate);
    }}
    internal static bool Far(BodyPose a,BodyPose b)=>(b.P-a.P).Dot(b.P-a.P)>Leap*Leap || a.F.Dot(b.F)<0;
    internal static BodyPose Between(BodyPose a,BodyPose b){double t=Share;return new(a.P+(b.P-a.P)*t,(a.F+(b.F-a.F)*t).Unit);}
}

public sealed partial class RaceManager {
    BodyPose[] earlier,latest;PackRace shownRace;int shownTick=-1,shownSteps;
    BodyPose trialEarlier,trialLatest;object shownTrial;
    // At the end of every tick of the map on screen.
    internal void KeepPoses(){
        int tick=Find.TickManager.TicksGame;bool next=tick==shownTick+1;shownTick=tick;
        if(Pack is {} race){
            int n=race.Cars.Length;
            if(shownRace!=race || latest?.Length!=n){earlier=new BodyPose[n];latest=new BodyPose[n];next=false;}
            (earlier,latest)=(latest,earlier);shownRace=race;shownSteps=race.Ticks;
            foreach(var c in race.Cars){
                latest[c.Id]=TickPose(c);
                if(!next || FrameMotion.Far(earlier[c.Id],latest[c.Id]))earlier[c.Id]=latest[c.Id];
            }
        }else shownRace=null;
        if(Trial is {} trial){
            var now=new BodyPose(trial.Pose.Position,trial.Pose.Forward);
            trialEarlier=next && shownTrial==trial && !FrameMotion.Far(trialLatest,now)?trialLatest:now;trialLatest=now;shownTrial=trial;
        }else shownTrial=null;
    }
    internal BodyPose RenderPose(RaceEntry car){
        if(shownRace==null || shownRace!=Pack || shownSteps!=shownRace.Ticks || shownTick!=Find.TickManager.TicksGame)return TickPose(car);
        return FrameMotion.Between(earlier[car.Id],latest[car.Id]);
    }
    BodyPose ShownTrial(){
        var now=new BodyPose(Trial.Pose.Position,Trial.Pose.Forward);
        return shownTrial==Trial && shownTick==Find.TickManager.TicksGame && trialLatest.P.Equals(now.P)?FrameMotion.Between(trialEarlier,trialLatest):now;
    }
}

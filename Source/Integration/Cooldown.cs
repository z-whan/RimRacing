using System;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using Verse;
namespace RimRacing.Integration;

// Cars that have taken the flag stay on screen for a slow lap (Core: CooldownLap). Classification, points and prizes
// are settled at the flag as before; only the pause, the results window and the drivers getting out wait for it.
public sealed partial class RaceManager {
    CooldownLap cooldown;
    bool Cooling=>cooldown!=null && cooldown.Race==Pack;
    internal CooldownLap CoolLap=>Cooling?cooldown:null;
    // The race is over and the last cars are still on their way home.
    internal bool Lingering=>Cooling && Weekend?.Data.Phase==WeekendPhase.Complete;
    // For everything that shows cars, here and in the 3D view.
    public bool Driven(RaceEntry c)=>!c.Inactive || Cooling && cooldown.Out(c.Id);
    public V Heading(RaceEntry c)=>Cooling && cooldown.Out(c.Id)?cooldown.Car(c.Id).Pose.F:c.Pose.F;
    public int ShownTicks=>(Pack?.Ticks??0)+(Lingering?cooldown.AfterRace:0);

    internal static bool Finale(RaceWeekend w)=>FraOffice.Current?.Book.Seasons.Values.Any(r=>r.Length>0 && r[^1].Id==w.Data.EventId)==true;
    void CoolDown(RaceWeekend w,int before){
        if(w.Run.Ticks==before || !w.Data.RaceSession)return;
        if(cooldown!=null && (cooldown.Race!=w.Run || map!=Find.CurrentMap))cooldown=null;
        try{
            cooldown?.Step();
            if(!RimRacingMod.Audio.CooldownLap || map!=Find.CurrentMap || !CooldownLap.Possible(w.Run))return;
            foreach(var c in w.Run.Cars){
                var seat=w.Data.Seats[c.Id];
                if(!c.Inactive || seat.Status is not (EntryStatus.Finished or EntryStatus.Lapped) || seat.Flag*60<=before-1)continue;
                cooldown??=new(w.Run,w.Data.Meeting==MeetingType.FraGrandPrix && w.Data.Simulation>=SimulationVersion.Endurance,
                    Finale(w));
                cooldown.Admit(w,c.Id,renderRace==w.Run && renderTick==w.Run.Ticks?renderHistory[c.Id]:c.Pose);
            }
        }catch(Exception e){cooldown=null;Log.Error("[RimRacing] No cool-down lap for this race: "+e);}
    }
    // After the race, once a tick. False when there is nothing left to show.
    internal bool TickCooldown(){
        if(!Lingering)return false;
        if(map!=Find.CurrentMap || !RimRacingMod.Audio.CooldownLap || cooldown.Over || TrackOccupied(Find.TickManager.TicksGame%120==0)){EndCooldown();return true;}
        try{
            int budget=cooldown.Fast && cooldown.Clock%5==0?2:1;
            for(int i=0;i<budget;i++){
                cooldown.Step();
                Radio?.AfterStep(Weekend);
            }
            SampleTelemetry();
        }catch(Exception e){Log.Error("[RimRacing] The cool-down lap ends early: "+e);EndCooldown();}
        return true;
    }
    internal void EndCooldown(){
        cooldown=null;
        if(map==Find.CurrentMap)Find.TickManager.Pause();
        ReleaseAll();
        if(packGate!=null)Messages.Message("RR_W_Complete".Translate(),packGate,MessageTypeDefOf.TaskCompletion,false);
    }
}

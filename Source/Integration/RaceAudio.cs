using System;
using System.Diagnostics;
using System.IO;
using HarmonyLib;
using RimRacing.Core;
using RimRacing.Presentation;
using RimWorld.Planet;
using Verse;
using Waylith.Audio;

namespace RimRacing.Integration;

// Only the observed map owns a native stream. The callback never touches game objects.
internal sealed class EngineStream : IAudioStreamSource {
    internal delegate void PcmTap(ReadOnlySpan<float> samples,int near,double farShare,long renderTicks);
    internal static volatile PcmTap Tap;
    readonly EngineMix mix;
    internal PitMixer Pit;
    internal EngineStream(EngineMix mix)=>this.mix=mix;
    public int Read(Span<float> stereo){
        var tap=Tap;
        if(tap==null){
            mix.Render(stereo);
            Pit?.Render(stereo);
        }
        else{
            long start=Stopwatch.GetTimestamp();
            var plan=mix.Render(stereo);
            Pit?.Render(stereo);
            long elapsed=Stopwatch.GetTimestamp()-start;
            tap(stereo,mix.ActiveNear,plan.FarShare,elapsed);
            // A recording owns this block. Never also send it to the speakers.
            stereo.Clear();
        }
        return stereo.Length/2;
    }
    public bool Seek(long frame)=>true; // Live source, no transport cursor.
}

[StaticConstructorOnStartup]
internal static class RaceAudio {
    static RaceAudio(){
        new Harmony("deltag.rimracing.audio").Patch(AccessTools.Method(typeof(Verse.Profile.MemoryUtility),"ClearAllMapsAndWorld"),
            prefix:new HarmonyMethod(typeof(RaceAudio),nameof(Close)));
    }
    static float[][] bank,pitBank;
    static EngineStream stream;
    static PitCueState[] pitCues;
    static bool[] pitRetired;
    static int pitTick=-1;
    static bool pitMuted;
    static IAudioSound sound;
    static IAudioVoice voice;
    static EngineScene scene;
    static EngineMix mix;
    static SoundCar[] cars;
    static object owner;
    static int trialStep=-1;
    static long next,last;
    static bool paused,failed;
    internal static void Close(){
        voice?.Stop();voice=null;sound?.Release();sound=null;
        stream=null;pitCues=null;pitRetired=null;pitTick=-1;pitMuted=false;
        mix=null;scene=null;cars=null;owner=null;trialStep=-1;next=last=0;paused=false;
    }
    internal static void Update(){
        if(failed)return;
        var map=Find.CurrentMap;
        var manager=map?.GetComponent<RaceManager>();
        var prefs=RimRacingMod.Audio;
        var race=manager?.Pack;
        var weekend=manager?.Weekend;
        object session=null;
        if(race is {Finished:false} && (weekend==null || weekend.Active || weekend.Data.Phase==WeekendPhase.Grid) || manager?.Lingering==true)session=race;
        var trial=manager?.Trial;
        if(race==null && trial is {Finished:false} && trial is not TrackedTrial {Blocked:true})session=trial;
        bool pitAvailable=race?.Course.Pit!=null;
        if(session==null || !WorldRendererUtility.DrawingMap || prefs==null || !prefs.Enabled && !(pitAvailable && prefs.Effects>0)){
            if(owner!=null)Close();
            return;
        }
        if(session!=owner && owner!=null)Close();
        if(Find.TickManager.Paused){
            if(!paused && voice!=null){voice.SetPaused(true);paused=true;}return;
        }
        // Preserve pre-master PCM for a silent capture. Normal playback still honours the game master.
        bool render=Prefs.VolumeMaster>0 || EngineStream.Tap!=null;
        bool skipEffects=Find.TickManager.CurTimeSpeed!=TimeSpeed.Normal || prefs.Effects<=0 ||
            !render || Prefs.VolumeGame<=0 || prefs.Master<=0;
        if(skipEffects && !pitMuted)stream?.Pit?.Clear();
        pitMuted=skipEffects;
        long now=Stopwatch.GetTimestamp();
        if(!paused && now<next)return;
        next=now+Stopwatch.Frequency/45;
        try{
            if(race!=null && !manager.TryTelemetry(0,out _))return;
            if(owner==null){
                if(AudioBackend.Current?.IsInitialized!=true)return;
                bank??=EngineMix.Load(RimRacingMod.EngineFolder);
                owner=session;mix=new(bank);scene=new();cars=new SoundCar[race?.Cars.Length??1];
                stream=new EngineStream(mix);
                if(pitAvailable){
                    pitBank??=EngineMix.LoadClips(Path.Combine(RimRacingMod.EngineFolder,"..","Pit"),PitMixer.ClipNames);
                    stream.Pit=new PitMixer(pitBank,race.Cars.Length);
                    pitCues=new PitCueState[race.Cars.Length];
                    pitRetired=new bool[race.Cars.Length];
                }
                sound=AudioBackend.Current.CreateStreamSound(2,EngineMix.Rate,long.MaxValue/16,stream);
                voice=AudioBackend.Current.Play(sound,null,true,false);
                if(voice==null)throw new InvalidOperationException("Unable to start engine audio");
                paused=true;
            }
            if(race==null)SampleTrial(trial);
            else foreach(var c in race.Cars)
                if(manager.TryTelemetry(c.Id,out var t))cars[c.Id]=new(t,manager.Heading(c));
            var camera=Find.CameraDriver;
            var view=camera.ViewSpacePosition;
            var listener=new V(view.x*map.Size.x,view.y*map.Size.z);
            double width=camera.RootSize*2*camera.MyCamera.aspect;
            double volume=prefs.Enabled && render?prefs.Level*prefs.Master*Prefs.VolumeGame:0;
            if(stream.Pit!=null)UpdatePit(race,manager.RaceOrigin,listener,width,prefs);
            double dt=last==0 || paused?1d/45:(now-last)/(double)Stopwatch.Frequency;
            last=now;
            mix.Publish(scene.Plan(cars,listener,width,volume,prefs.Listening,dt));
            if(paused){voice.SetPaused(false);paused=false;}
        }catch(Exception ex){Close();failed=true;Log.Error("[RimRacing] Engine playback failed: "+ex);}
    }

    static void UpdatePit(PackRace race,IntVec3 origin,V listener,double width,RaceAudioSettings prefs){
        var effects=stream.Pit;
        effects.Volume(pitMuted?0:prefs.Effects*prefs.Master*Prefs.VolumeGame);
        if(race.Ticks==pitTick)return;
        bool emit=!pitMuted && pitTick>=0 && race.Ticks-pitTick is >0 and <=6;
        pitTick=race.Ticks;
        var offset=new V(origin.x,origin.z);
        foreach(var car in race.Cars){
            if(car.Inactive){
                if(!pitRetired[car.Id])effects.Cancel(car.Id);
                pitRetired[car.Id]=true;
                pitCues[car.Id]=default;
                continue;
            }
            int cues=pitCues[car.Id].Observe(car.Pit,car.ServiceTicks,emit);
            for(int i=0;i<PitMixer.ClipNames.Length;i++)
                if((cues&(1<<i))!=0)effects.Enqueue(car.Id,(PitCue)i,car.Pose.P+offset,listener,
                    width*.22,Math.Min(76,prefs.Distance),prefs.StereoWidth);
        }
    }

    static void SampleTrial(ITrial trial){
        if(trialStep==trial.Steps)return;
        var previous=cars[0].Telemetry;
        var pose=trial.Pose;
        double speed=trial.Speed;
        double acceleration=trialStep<0?0:(speed-previous.Speed)/((trial.Steps-trialStep)*TimeTrial.StepSeconds);
        var inputs=trial is TrackedTrial drive?new DriverInputs(drive.Throttle,drive.Brake,0):
            new DriverInputs(Math.Clamp(.35+acceleration*.10,0,1),Math.Clamp(-acceleration*.10,0,1),0);
        var state=trial.Steps==0?MotorState.Idle:MotorState.Racing;
        cars[0]=new(VirtualPowertrain.Step(previous,pose.Position,speed,trial.Plan.Car,inputs,state),pose.Forward);
        trialStep=trial.Steps;
    }
}
public sealed class RaceAudioUpdate : GameComponent {
    public RaceAudioUpdate(Game game){}
    public override void GameComponentUpdate()=>RaceAudio.Update();
}

using System;
using System.Collections.Generic;
using System.IO;
using RimRacing.Core;
using RimRacing.Presentation;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed class RaceAudioSettings : ModSettings {
    internal const float DefaultEngineLevel=.78f, DefaultEffectsLevel=.85f;
    internal bool mainButtonFra=true,mainButtonFr=true;
    internal bool Enabled=true, CycleCircuitPresets=true;
    // X1: read once when a new game starts; saves already running keep whatever they started with.
    internal bool QuickStart,ShowGuide=true;
    internal bool TalkResults;
    internal string GuideVersionSeen;
    // V2: visual only. Smooth circuit edges never change construction, pathing, certification or physics.
    internal bool RealisticSpeed=true, SmoothCircuitEdges=true, TailLights=true, BrakeSparks=true, RacingMoods=true;
    // V3.1: player-level Car Studio preferences, shared by every save. Never part of a livery.
    internal bool StudioSmoothShading=true;
    List<string> studioPresets;
    string[][] presetSlots=LiveryColors.Load(null);
    internal string[] StudioPreset(int slot)=>(string[])presetSlots[slot].Clone();
    internal void SaveStudioPreset(int slot,string[] colors){
        var next=LiveryColors.Decode(LiveryColors.Encode(colors),slot);
        presetSlots[slot]=next;
        studioPresets=LiveryColors.Save(presetSlots);
        Write();
    }
    internal void SaveStudioShading(bool smooth){
        if(StudioSmoothShading==smooth)return;
        StudioSmoothShading=smooth;
        Write();
    }
    internal float Master=1,Level=DefaultEngineLevel,Distance=EngineListening.DefaultRange,StereoWidth=1,Effects=DefaultEffectsLevel;
    internal bool VerticalRaceBar,FoldedRaceBar;
    internal float WheelScale=1;
    internal bool WheelTurns=true;
    internal bool RadioTalk=true;   // orders are answered either way
    internal bool RadioEnglish;     // offered where the interface has another language
    internal bool PitTimes=true;   // a message with the time of every tyre change
    internal bool CooldownLap=true;   // cars stay on screen for a slow lap after the flag
    internal float InactiveRaceBar=.5f;
    internal int NearVoices=EngineScene.Near;
    internal EngineListening Listening=>new(Distance,NearVoices,StereoWidth);

    internal void ResetAudio(){
        Enabled=true;Master=StereoWidth=1;Level=DefaultEngineLevel;Effects=DefaultEffectsLevel;
        Distance=EngineListening.DefaultRange;NearVoices=EngineScene.Near;
    }
    internal void Sanitize(){
        static float Bound(float value,float min,float max,float fallback)=>float.IsFinite(value)?Math.Clamp(value,min,max):fallback;
        WheelScale=Bound(WheelScale,.75f,1.5f,1);
        InactiveRaceBar=Bound(InactiveRaceBar,0,1,.5f);Master=Bound(Master,0,1,1);Level=Bound(Level,0,(float)EngineScene.MaxVolume,DefaultEngineLevel);
        Distance=Bound(Distance,EngineListening.MinRange,EngineListening.MaxRange,EngineListening.DefaultRange);
        Effects=Bound(Effects,0,1,DefaultEffectsLevel);
        StereoWidth=Bound(StereoWidth,0,1,1);
        NearVoices=Math.Clamp(NearVoices,0,EngineScene.Near);
        presetSlots=LiveryColors.Load(studioPresets);
        studioPresets=LiveryColors.Save(presetSlots);
    }
    public override void ExposeData(){
        Scribe_Values.Look(ref mainButtonFra,"mainButtonFra",true);
        Scribe_Values.Look(ref mainButtonFr,"mainButtonFr",true);
        Scribe_Values.Look(ref CycleCircuitPresets,"cycleCircuitPresets",true);
        Scribe_Values.Look(ref ShowGuide,"rrShowGuide",true);
        Scribe_Values.Look(ref GuideVersionSeen,"rrGuideVersionSeen");
        Scribe_Values.Look(ref RealisticSpeed,"rrRealisticSpeed",true);
        Scribe_Values.Look(ref SmoothCircuitEdges,"rrSmoothCircuitEdges",true);
        // The first 0.4 builds used one switch. An old 'off' still disables both.
        Scribe_Values.Look(ref TailLights,"rrRaceEffects",true);
        Scribe_Values.Look(ref BrakeSparks,"rrBrakeSparks",TailLights,forceSave:true);
        Scribe_Values.Look(ref RacingMoods,"rrRacingMoods",true);
        Scribe_Values.Look(ref TalkResults,"rrTalkResults",false);
        Scribe_Values.Look(ref StudioSmoothShading,"rrStudioSmoothShading",true);
        if(Scribe.mode==LoadSaveMode.Saving)studioPresets=LiveryColors.Save(presetSlots);
        Scribe_Collections.Look(ref studioPresets,"rrStudioPresets",LookMode.Value);
        Scribe_Values.Look(ref QuickStart,"quickStart",false);
        Scribe_Values.Look(ref VerticalRaceBar,"rrVerticalRaceBar");Scribe_Values.Look(ref FoldedRaceBar,"rrFoldedRaceBar");
        Scribe_Values.Look(ref WheelScale,"rrWheelScale",1f);
        Scribe_Values.Look(ref WheelTurns,"rrWheelTurns",true);
        Scribe_Values.Look(ref RadioTalk,"rrRadioTalk",true);
        Scribe_Values.Look(ref RadioEnglish,"rrRadioEnglish",false);
        Scribe_Values.Look(ref PitTimes,"rrPitTimes",true);
        Scribe_Values.Look(ref CooldownLap,"rrCooldownLap",true);
        Scribe_Values.Look(ref InactiveRaceBar,"rrIdleBarOpacity",.5f);
        Scribe_Values.Look(ref Enabled,"engineSound",true);
        Scribe_Values.Look(ref Level,"engineVolume",DefaultEngineLevel);
        Scribe_Values.Look(ref Effects,"raceEffectsVolume",DefaultEffectsLevel);
        Scribe_Values.Look(ref Master,"audioMaster",1f);
        Scribe_Values.Look(ref Distance,"listeningDistance",(float)EngineListening.DefaultRange);
        Scribe_Values.Look(ref NearVoices,"nearEngineVoices",EngineScene.Near);
        Scribe_Values.Look(ref StereoWidth,"engineStereoWidth",1f);
        if(Scribe.mode==LoadSaveMode.LoadingVars)Sanitize();
    }
}

public sealed class RacePlaySettings : GameComponent {
    internal bool AutomaticLocalStrategy=true, AutoBoard;
    internal bool PracticeExperience=true;
    // Zero means an old save or a new game that has not made a choice yet. Resolve lazily:
    // GameComponents may be read before the career's saved Quick flag.
    int growthTenths;
    internal int GrowthDefault=>RacingCareer.Current?.Quick==true?DriverExperience.QuickGrowth:DriverExperience.NormalGrowth;
    internal int GrowthTenths {
        get=>growthTenths==0?GrowthDefault:growthTenths;
        set=>growthTenths=Math.Clamp(value,DriverExperience.MinGrowth,DriverExperience.MaxGrowth);
    }
    // A1, Q17: a bought seat races from next season (default) or from the next unfrozen round of this season.
    internal bool ImmediateSeat;
    internal float SpectatorWeight=1f,DrivingJoyFactor=.5f;
    internal int StandbyTicks=1250;
    // C3, Q12: licence thresholds of this save. A change applies only to later applications.
    internal int LicenceFinishes=Authority.DefaultFinishes,LicenceMetres=(int)Authority.DefaultMetres;
    internal static int Finishes=>Current?.LicenceFinishes??Authority.DefaultFinishes;
    internal static long Metres=>Current?.LicenceMetres??Authority.DefaultMetres;
    internal const int MaxLicenceFinishes=10,MaxLicenceMetres=20000;
    public RacePlaySettings(Game game){}
    internal static RacePlaySettings Current=>Verse.Current.ProgramState==ProgramState.Playing?
        Verse.Current.Game?.GetComponent<RacePlaySettings>():null;
    public override void ExposeData(){
        Scribe_Values.Look(ref SpectatorWeight,"rrSpectatorWeight",1f);
        Scribe_Values.Look(ref DrivingJoyFactor,"rrDrivingJoyFactor",.5f);
        Scribe_Values.Look(ref StandbyTicks,"rrDriverStandbyTicks",1250);
        if(Scribe.mode==LoadSaveMode.LoadingVars){
            SpectatorWeight=float.IsFinite(SpectatorWeight)?Math.Clamp(SpectatorWeight,0,3):1;
            DrivingJoyFactor=float.IsFinite(DrivingJoyFactor)?Math.Clamp(DrivingJoyFactor,0,1):.5f;
            StandbyTicks=Math.Clamp(StandbyTicks,0,5000);
        }
        Scribe_Values.Look(ref AutomaticLocalStrategy,"rrDefaultLocalAutomaticStrategy",true,forceSave:true);
        Scribe_Values.Look(ref AutoBoard,"rrAutoBoard");
        Scribe_Values.Look(ref PracticeExperience,"rrPracticeExperienceEnabled",true);
        Scribe_Values.Look(ref growthTenths,"rrDriverGrowthTenths");
        if(Scribe.mode==LoadSaveMode.LoadingVars && growthTenths!=0)GrowthTenths=growthTenths;
        Scribe_Values.Look(ref ImmediateSeat,"rrImmediateSeat",false);
        Scribe_Values.Look(ref LicenceFinishes,"rrLicenceFinishes",Authority.DefaultFinishes);
        Scribe_Values.Look(ref LicenceMetres,"rrLicenceMetres",(int)Authority.DefaultMetres);
        if(Scribe.mode==LoadSaveMode.LoadingVars){
            LicenceFinishes=Math.Clamp(LicenceFinishes,0,MaxLicenceFinishes);
            LicenceMetres=Math.Clamp(LicenceMetres,0,MaxLicenceMetres);
        }
    }
}

public sealed class RimRacingMod : Mod {
    static readonly string[] categories={"General","Display","Audio","Race","Driver"};
    const int GlobalPages=3;
    internal static RaceAudioSettings Audio;
    // Apply once at the UI boundary. Physics and telemetry stay in metres per second.
    const double SpeedMultiplier=3.0;
    public static bool RealisticSpeed=>Audio?.RealisticSpeed!=false;
    public static double SpeedKmh(double metresPerSecond)=>Math.Abs(metresPerSecond)*3.6*(RealisticSpeed?SpeedMultiplier:1);
    internal static float WheelScale=>Audio?.WheelScale??1;
    public static bool ShowTailLights=>Audio?.TailLights!=false;
    public static bool ShowSparks=>Audio?.BrakeSparks!=false;
    public static bool RaceEffects=>ShowTailLights || ShowSparks;
    internal static string EngineFolder,GuideFolder;
    int page;
    Vector2 scroll;

    public RimRacingMod(ModContentPack content):base(content){
        Audio=GetSettings<RaceAudioSettings>();
        LongEventHandler.ExecuteWhenFinished(RacingMainButton.ApplyVisibility);
        GuideFolder=Path.Combine(content.RootDir,"Guides");
        EngineFolder=Path.Combine(content.RootDir,"Sounds","RimRacing","Engine");
    }
    public override void WriteSettings(){
        Audio.Sanitize();
        base.WriteSettings();
        RacingMainButton.ApplyVisibility();
    }
    public override string SettingsCategory()=>"RimRacing";
    static string T(string key)=>("RR_Settings"+key).Translate();

    public override void DoSettingsWindowContents(Rect bounds){
        GUI.BeginGroup(bounds);
        try{DrawSettings(bounds.AtZero());}
        finally{GUI.EndGroup();}
    }

    void DrawSettings(Rect r){
        var play=RacePlaySettings.Current;
        RaceUI.Fill(r,RaceUI.Panel);
        RaceUI.WindowHeader(new(0,0,r.width,38),T(page<GlobalPages?"Global":"Save"));
        float tab=r.width/categories.Length;
        for(int i=0;i<categories.Length;i++){
            if(RaceUI.Tab(new(i*tab,38,tab,34),T(categories[i]),i==page) && i!=page){
                page=i;scroll=default;
            }
        }
        var outer=new Rect(0,72,r.width,Math.Max(1,r.height-117));
        float height=page switch{0=>RacingTalk.Available?514:457,1=>TeamRadio.Foreign?593:536,2=>507,3=>399,_=>285};
        if(page<GlobalPages || play!=null){
            float width=RaceUI.BeginScroll(outer,ref scroll,height);
            try{DrawCategory(width,play);}
            finally{RaceUI.EndScroll(ref scroll);}
        }else RaceUI.FitLabel(outer.ContractedBy(12),T("NoSave"),RaceUI.Muted);
        float footer=r.height-44;
        RaceUI.Fill(new(0,footer,r.width,44),RaceUI.TitleBar);
        if(RaceUI.Button(new(r.width-157,footer+7,149,30),T("Reset"),page<GlobalPages || play!=null?RaceUI.Style.Default:RaceUI.Style.Disabled)){
            switch(page){
                case 0:Audio.InactiveRaceBar=.5f;Audio.VerticalRaceBar=Audio.FoldedRaceBar=false;Audio.CycleCircuitPresets=Audio.mainButtonFr=Audio.mainButtonFra=true;Audio.QuickStart=false;Audio.ShowGuide=true;Audio.RacingMoods=true;SetTalkResults(false);RacingMainButton.ApplyVisibility();break;
                case 1:Audio.WheelScale=1;Audio.RadioEnglish=false;Audio.CooldownLap=Audio.PitTimes=Audio.RadioTalk=Audio.WheelTurns=Audio.RealisticSpeed=Audio.TailLights=Audio.BrakeSparks=Audio.SmoothCircuitEdges=true;CircuitEdges.SettingsChanged();break;
                case 2:Audio.ResetAudio();break;
                case 3:play.AutomaticLocalStrategy=true;play.SpectatorWeight=1;play.ImmediateSeat=false;
                    play.LicenceFinishes=Authority.DefaultFinishes;play.LicenceMetres=(int)Authority.DefaultMetres;break;
                case 4:play.PracticeExperience=true;play.GrowthTenths=play.GrowthDefault;play.StandbyTicks=1250;play.DrivingJoyFactor=.5f;break;
            }
        }
    }

    static void SetTalkResults(bool enabled){
        if(Audio.TalkResults==enabled)return;
        Audio.TalkResults=enabled;
        if(!enabled)RacingTalk.Clear();
        if(Current.ProgramState==ProgramState.Playing)Current.Game?.GetComponent<RaceArchive>()?.RefreshTalk(true);
    }

    void DrawCategory(float width,RacePlaySettings play){
        const float inset=14;
        float y=3,w=width-inset*2;
        void Description(string help,float top,string note=null){
            var font=Text.Font;var color=GUI.color;bool wrap=Text.WordWrap;
            try{
                Text.Font=GameFont.Tiny;GUI.color=RaceUI.Muted;Text.WordWrap=true;
                Widgets.Label(new Rect(inset,top,w,30),note??T(help));
            }finally{Text.Font=font;GUI.color=color;Text.WordWrap=wrap;}
        }
        bool Toggle(string label,string help,bool value){
            RaceUI.FitLabel(new(inset,y,w-36,26),label,RaceUI.Ink);
            if(Widgets.ButtonInvisible(new(inset,y,w-32,26)))value=!value;
            Widgets.Checkbox(width-inset-24,y+2,ref value,21);
            Description(help,y+26);
            y+=57;
            return value;
        }
        float Slider(string label,string help,float value,float min,float max,float step,string formatted,string note=null){
            RaceUI.FitLabel(new(inset,y,w-100,26),label,RaceUI.Ink);
            RaceUI.Tiny(new(width-inset-95,y,95,26),formatted,RaceUI.Accent,TextAnchor.MiddleRight);
            float result=Widgets.HorizontalSlider(new(inset,y+25,w,17),value,min,max,roundTo:step);
            Description(help,y+43,note);
            y+=74;
            return result;
        }
        switch(page){
            case 0:
                bool fr=Toggle(T("FR"),"FRHelp",Audio.mainButtonFr);
                bool fra=Toggle(T("FRA"),"FRAHelp",Audio.mainButtonFra);
                Audio.CycleCircuitPresets=Toggle(T("CyclePresets"),"CyclePresetsHelp",Audio.CycleCircuitPresets);
                Audio.InactiveRaceBar=Slider(T("IdleOpacity"),"IdleOpacityHelp",Audio.InactiveRaceBar,0,1,.05f,Audio.InactiveRaceBar.ToStringPercent());
                Audio.QuickStart=Toggle(T("QuickStart"),"QuickStartHelp",Audio.QuickStart);
                Audio.ShowGuide=Toggle(T("ShowGuide"),"ShowGuideHelp",Audio.ShowGuide);
                Audio.RacingMoods=Toggle(T("RacingMoods"),"RacingMoodsHelp",Audio.RacingMoods);
                if(RacingTalk.Available)SetTalkResults(Toggle(T("TalkResults"),"TalkResultsHelp",Audio.TalkResults));
                if(RaceUI.Button(new(inset,y,w,30),T("ViewGuide")))GameplayGuide.Open();
                if(fr!=Audio.mainButtonFr || fra!=Audio.mainButtonFra){
                    Audio.mainButtonFr=fr;Audio.mainButtonFra=fra;RacingMainButton.ApplyVisibility();
                }
                break;
            case 1:
                bool smooth=Toggle(T("SmoothEdges"),"SmoothEdgesHelp",Audio.SmoothCircuitEdges);
                if(smooth!=Audio.SmoothCircuitEdges){Audio.SmoothCircuitEdges=smooth;CircuitEdges.SettingsChanged();}
                Audio.TailLights=Toggle(T("TailLights"),"TailLightsHelp",Audio.TailLights);
                Audio.BrakeSparks=Toggle(T("BrakeSparks"),"BrakeSparksHelp",Audio.BrakeSparks);
                Audio.RealisticSpeed=Toggle(T("RealisticSpeed"),"RealisticSpeedHelp",Audio.RealisticSpeed);
                // The wheel never leaves the screen, so a small screen may hold it below the size asked for.
                float fits=DriverDashboard.Limit(Audio.WheelScale);
                Audio.WheelScale=Slider(T("WheelSize"),"WheelSizeHelp",Audio.WheelScale,.75f,1.5f,.05f,Audio.WheelScale.ToStringPercent(),
                    fits>=Audio.WheelScale-.004f?null:fits<.75f?T("WheelSizeFolded"):"RR_SettingsWheelSizeLimited".Translate(fits.ToStringPercent()).ToString());
                Audio.WheelTurns=Toggle(T("WheelTurns"),"WheelTurnsHelp",Audio.WheelTurns);
                Audio.RadioTalk=Toggle(T("RadioTalk"),"RadioTalkHelp",Audio.RadioTalk);
                if(TeamRadio.Foreign)Audio.RadioEnglish=Toggle(T("RadioEnglish"),"RadioEnglishHelp",Audio.RadioEnglish);
                Audio.PitTimes=Toggle(T("PitTimes"),"PitTimesHelp",Audio.PitTimes);
                Audio.CooldownLap=Toggle(T("CooldownLap"),"CooldownLapHelp",Audio.CooldownLap);
                break;
            case 2:
                Audio.Enabled=Toggle("RR_EnginesOn".Translate(),"EnginesHelp",Audio.Enabled);
                Audio.Master=Slider(T("Master"),"MasterHelp",Audio.Master,0,1,.01f,Audio.Master.ToStringPercent());
                Audio.Level=Slider("RR_EngineVolume".Translate(),"EngineHelp",Audio.Level,0,(float)EngineScene.MaxVolume,.01f,Audio.Level.ToStringPercent());
                Audio.Distance=Slider(T("Distance"),"DistanceHelp",Audio.Distance,EngineListening.MinRange,EngineListening.MaxRange,5,
                    "RR_SettingsMetres".Translate(Audio.Distance.ToString("F0")));
                Audio.NearVoices=(int)Slider(T("Near"),"NearHelp",Audio.NearVoices,0,EngineScene.Near,1,Audio.NearVoices.ToString());
                Audio.StereoWidth=Slider(T("Width"),"WidthHelp",Audio.StereoWidth,0,1,.01f,Audio.StereoWidth.ToStringPercent());
                Audio.Effects=Slider(T("Effects"),"EffectsHelp",Audio.Effects,0,1,.01f,Audio.Effects.ToStringPercent());
                break;
            case 3:play.AutomaticLocalStrategy=Toggle(T("Strategy"),"StrategyHelp",play.AutomaticLocalStrategy);
                play.SpectatorWeight=Slider(T("Spectate"),"SpectateHelp",play.SpectatorWeight,0,3,.1f,play.SpectatorWeight.ToStringPercent());
                play.ImmediateSeat=Toggle(T("ImmediateSeat"),"ImmediateSeatHelp",play.ImmediateSeat);
                play.LicenceFinishes=Mathf.RoundToInt(Slider(T("LicenceFinishes"),"LicenceFinishesHelp",play.LicenceFinishes,0,RacePlaySettings.MaxLicenceFinishes,1,play.LicenceFinishes.ToString()));
                play.LicenceMetres=Mathf.RoundToInt(Slider(T("LicenceKm"),"LicenceKmHelp",play.LicenceMetres/1000f,0,RacePlaySettings.MaxLicenceMetres/1000f,.5f,
                    (play.LicenceMetres/1000f).ToString("0.0")+" km")*1000);
                if(RacingCareer.Current is {} career){
                    bool open=career.Progress.AllOpen;
                    // Story mode is the default. Opening everything is one-way for this save.
                    if(Toggle(T("AllOpen"),open?"AllOpenDone":"AllOpenHelp",open) && !open)
                        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(T("AllOpenConfirm"),()=>career.OpenAll(),true));
                }
                break;
            case 4:play.PracticeExperience=Toggle(T("Practice"),"PracticeHelp",play.PracticeExperience);
                int growth=play.GrowthTenths;
                int selected=Mathf.RoundToInt(Slider(T("Growth"),"GrowthHelp",growth,
                    DriverExperience.MinGrowth,DriverExperience.MaxGrowth,1,(growth/10f).ToString("0.0")+"×"));
                if(selected!=growth)play.GrowthTenths=selected;
                play.StandbyTicks=(int)Slider(T("Standby"),"StandbyHelp",play.StandbyTicks,0,5000,250,(play.StandbyTicks/2500f).ToString("0.0")+" h");
                play.DrivingJoyFactor=Slider(T("DriveJoy"),"DriveJoyHelp",play.DrivingJoyFactor,0,1,.05f,play.DrivingJoyFactor.ToStringPercent());
                break;
        }
    }
}

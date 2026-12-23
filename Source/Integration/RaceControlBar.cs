using System;
using System.Linq;
using RimWorld;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed partial class RaceManager {
    internal bool ConstructionLocked(StartGate gate)=>
        packGate==gate && (Weekend!=null?Weekend.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted):Pack is {Finished:false}) ||
        trialGate==gate && (Practising || Trial is {Finished:false});
    internal StartGate WeekendGate=>map.Parent is AwayVenue?null:packGate;
    RaceWeekend displayedWeekend;
    WeekendPhase? displayedPhase;
    internal void ShowTiming(){
        if(Weekend?.Data.Phase==WeekendPhase.QualifyingResults)
            Find.WindowStack.Add(new GridWindow(this));
        else if(Weekend?.Data.Phase==WeekendPhase.Complete && Find.WindowStack.WindowOfType<ResultsWindow>()==null)
            Find.WindowStack.Add(new ResultsWindow(this));
        else Find.WindowStack.Add(new StandingsWindow(this));
    }
    void UpdateWeekendWindows(){
        var w=Weekend;
        if(w!=null && Find.WindowStack.WindowOfType<RaceControlBar>()==null)Find.WindowStack.Add(new RaceControlBar(this));
        if(Lingering || displayedWeekend==w && displayedPhase==w?.Data.Phase)return;
        displayedWeekend=w;displayedPhase=w?.Data.Phase;
        if(displayedPhase==WeekendPhase.QualifyingResults)ShowTiming();
        else if(displayedPhase==WeekendPhase.Complete)Find.WindowStack.Add(new ResultsWindow(this));
    }
}

internal sealed class RaceControlBar:PitWallWindow {
    internal override bool IsHud=>true;
    internal override float HeaderStripeHeight=>0;
    readonly RaceManager manager;
    readonly RaceWeekend weekend;
    static readonly string[] Steps={"Prep","Qual","QualResult","Grid","Race","Result"};
    internal RaceControlBar(RaceManager manager){
        this.manager=manager;weekend=manager.Weekend;
        focusWhenOpened=false;drawShadow=doWindowBackground=false;draggable=true;forcePause=false;absorbInputAroundWindow=false;preventCameraMotion=false;
        closeOnClickedOutside=false;closeOnCancel=false;layer=WindowLayer.GameUI;
    }
    float lastActive=Time.realtimeSinceStartup;
    static bool Vertical=>RimRacingMod.Audio.VerticalRaceBar;
    static bool Folded=>RimRacingMod.Audio.FoldedRaceBar;
    const float Height=64,ClickRoom=4;
    static float TitleWidth{get{
        var font=Text.Font;Text.Font=GameFont.Tiny;
        try{return Mathf.Ceil(16+Text.CalcSize(RaceUI.T("RaceControl")).x+8);}finally{Text.Font=font;}
    }}
    // Where the title was pressed, and where the bar stood then. A click folds or opens the bar, a drag moves it.
    (Vector2 At,Rect Bar)? pressed;
    bool wish;
    internal static Rect ReportArea{
        get{
            var area=new Rect(8,75,UI.screenWidth-16,UI.screenHeight-126);
            var bar=Find.WindowStack.WindowOfType<RaceControlBar>();
            if(bar==null || !area.Overlaps(bar.windowRect))return area;
            var hud=bar.windowRect;
            if(Vertical && hud.xMin-area.xMin>=530)area.xMax=hud.xMin-8;
            else if(Vertical && area.xMax-hud.xMax>=530)area.xMin=hud.xMax+8;
            else if(hud.yMin-area.yMin>=280)area.yMax=hud.yMin-8;
            else if(area.yMax-hud.yMax>=280)area.yMin=hud.yMax+8;
            return area;
        }
    }
    public override Vector2 InitialSize=>Folded?new(TitleWidth,22):FullSize;
    Vector2 FullSize=>Vertical?new(200,(manager.WeekendGate==null?203:265)+(weekend.StrategyAvailable?30:0)):new(Mathf.Min(730,UI.screenWidth-16),Height);
    protected override void SetInitialSizeAndPosition(){
        var size=FullSize;windowRect=new(Vertical?UI.screenWidth-8-size.x:(UI.screenWidth-size.x)/2,UI.screenHeight-43-size.y,size.x,size.y);
        if(Folded)windowRect.size=InitialSize;
    }
    public override void WindowUpdate(){
        base.WindowUpdate();
        // Here and not on the click itself: the game sets the window back to its old place after drawing it.
        if(wish){
            wish=false;RimRacingMod.Audio.FoldedRaceBar=!Folded;
            LoadedModManager.GetMod<RimRacingMod>().WriteSettings();
            // The words stay where they were clicked.
            var full=InitialSize;
            windowRect=new(Mathf.Clamp(windowRect.x,0,UI.screenWidth-full.x),Mathf.Clamp(windowRect.y,0,UI.screenHeight-full.y),full.x,full.y);
        }
        var size=InitialSize;
        if(windowRect.size!=size)
            windowRect=new(Mathf.Clamp(windowRect.center.x-size.x/2,0,UI.screenWidth-size.x),Mathf.Clamp(windowRect.center.y-size.y/2,0,UI.screenHeight-size.y),size.x,size.y);
    }
    internal void Locate(){
        windowRect.center=new(UI.screenWidth/2f,UI.screenHeight/2f);
        lastActive=Time.realtimeSinceStartup;Find.WindowStack.Notify_ClickedInsideWindow(this);
    }
    static readonly HarmonyLib.AccessTools.FieldRef<WindowStack,Window> Focus=HarmonyLib.AccessTools.FieldRefAccess<WindowStack,Window>("focusedWindow");
    float Alpha=>Time.realtimeSinceStartup-lastActive<2?1:RimRacingMod.Audio.InactiveRaceBar;
    bool Current=>manager.map==Find.CurrentMap && manager.Weekend==weekend;
    protected override void LateWindowOnGUI(Rect r){
        RaceUI.Opacity=Alpha;
        try{base.LateWindowOnGUI(r);}finally{RaceUI.Opacity=1;}
    }
    public override void DoWindowContents(Rect r){
        if(!Current){Close(false);return;}
        if(Mouse.IsOver(r) || Focus(Find.WindowStack)==this)lastActive=Time.realtimeSinceStartup;
        RaceUI.Opacity=Alpha;
        try{Draw(r);}finally{RaceUI.Opacity=1;}
    }
    void Title(Rect r){
        Widgets.DrawHighlightIfMouseover(r);
        TooltipHandler.TipRegion(r,(Folded?"RR_BarOpen":"RR_BarFold").Translate());
        var ev=Event.current;
        if(ev.type==EventType.MouseDown && ev.button==0 && Mouse.IsOver(r))pressed=(UI.MousePositionOnUIInverted,windowRect);
        else if(ev.rawType==EventType.MouseUp && ev.button==0 && pressed is {} p){
            if((UI.MousePositionOnUIInverted-p.At).magnitude<ClickRoom)wish=true;
            pressed=null;
        }
    }
    void Draw(Rect r){
        var phase=weekend.Data.Phase;var gate=manager.WeekendGate;
        bool closed=phase is WeekendPhase.Complete or WeekendPhase.Aborted;
        bool live=weekend.Active;
        RaceUI.Fill(r,RaceUI.Panel);RaceUI.Fill(new(0,0,r.width,22),RaceUI.TitleBar);
        RaceUI.Fill(new(6,5,4,12),RaceUI.Accent);RaceUI.Tiny(new(16,0,105,22),RaceUI.T("RaceControl"),RaceUI.Ink);
        Title(new(0,0,Folded?r.width:Mathf.Min(TitleWidth,Vertical && live?78:120),22));
        if(Folded)return;
        if(live && manager.Pack!=null && RaceUI.Button(new(r.width-120,1,84,20),"RR_Standings".Translate())){
            var tower=Find.WindowStack.WindowOfType<StandingsWindow>();
            if(tower!=null)tower.ToggleMode();else manager.ShowTiming();
        }
        bool home=manager.Lingering;
        if(home && gate==null && RaceUI.Button(new(r.width-120,1,84,20),"RR_CooldownSkip".Translate(),RaceUI.Style.Primary))manager.EndCooldown();
        if(weekend.StrategyAvailable && TyreStrategyWindow.Link(Vertical?
           new Rect(6,r.height-30,r.width-12,25):new Rect(r.width-218,1,94,20)))TyreStrategyWindow.Open(manager);
        if(!Vertical)RaceUI.TinyFit(new(115,0,r.width-(weekend.StrategyAvailable?337:240),22),WeekendReport.Meeting(weekend),RaceUI.Muted);
        if(RaceUI.Button(new(r.width-32,1,30,20),Vertical?"↔":"↕",RaceUI.Style.Default,"RR_BarLayout".Translate())){
            RimRacingMod.Audio.VerticalRaceBar=!Vertical;
            LoadedModManager.GetMod<RimRacingMod>().WriteSettings();
            return;
        }
        if(phase==WeekendPhase.Aborted)RaceUI.Tag(new(r.width-122,2,84,18),"RR_W_Aborted".Translate(),RaceUI.Bad);
        float actions=gate==null?0:closed?112:222;
        float sw=(r.width-actions-12)/Steps.Length;
        for(int i=0;i<Steps.Length;i++){
            bool active=(int)phase==i,done=(int)phase>i && phase!=WeekendPhase.Aborted;
            var ink=active?RaceUI.Accent:done?RaceUI.Muted:RaceUI.Disabled;float x=Vertical?8:5+i*sw,y=Vertical?25+i*29:25;
            RaceUI.Border(new(x,y+8,15,15),ink);RaceUI.Tiny(new(x,y+4,15,23),done?"✓":(i+1).ToString(),ink,TextAnchor.MiddleCenter);
            RaceUI.Tiny(new(x+18,y,Vertical?r.width-42:sw-19,Vertical?27:36),RaceUI.T("Step"+Steps[i]),ink);
            if(active)RaceUI.Fill(new(x,y+(Vertical?26:36),Vertical?r.width-16:sw-2,2),RaceUI.Accent);
        }
        if(gate==null)return;
        var action=Vertical?new Rect(6,201,r.width-12,27):new Rect(r.width-actions,29,closed?actions-6:130,28);
        if(live){
            string info=weekend.IsQualifying?TimeSpan.FromSeconds(weekend.Remaining/60d).ToString(@"mm\:ss"):
                RaceUI.T("Lap")+" "+Math.Min(weekend.Run.Laps,weekend.Order().First().Laps+1)+" / "+weekend.Run.Laps;
            RaceUI.Tiny(action,RaceUI.T("Live")+" · "+info,RaceUI.Muted,TextAnchor.MiddleCenter);
        }else if(RaceUI.Button(action,(home?"RR_CooldownSkip":closed?"RR_CloseWeekend":"RR_Next_"+phase).Translate(),RaceUI.Style.Primary)){
            if(home)manager.EndCooldown();else if(closed)manager.Cancel(gate);else manager.AdvanceWeekend();
        }
        if(!closed && RaceUI.Button(Vertical?new Rect(6,233,r.width-12,26):new Rect(r.width-88,29,82,28),RaceUI.T("AbortShort")))
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("RR_AbortPrompt".Translate(),()=>{
                if(Current && weekend.Data.Phase is not (WeekendPhase.Complete or WeekendPhase.Aborted))manager.AbortWeekend();
            }));
    }
}

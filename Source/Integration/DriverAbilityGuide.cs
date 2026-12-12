using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

// V3: a small, closable explanation of the five driving abilities, opened from the
// driver profile's "Driving skills" heading. It explains the current model only; the
// "advice for this version" block lives in its own keys so it can be dropped later.
internal sealed class DriverAbilityGuide : PitWallWindow {
    internal static readonly string[] Skills={"Pace","Consistency","Racecraft","Aggression","TyreManagement"};
    readonly Window anchor;
    Vector2 scroll;
    float contentHeight;
    public override Vector2 InitialSize=>new(Mathf.Min(460,UI.screenWidth-20),Mathf.Min(600,UI.screenHeight-60));
    DriverAbilityGuide(Window anchor){
        this.anchor=anchor;draggable=true;doCloseX=false;closeOnClickedOutside=false;
        absorbInputAroundWindow=false;layer=WindowLayer.GameUI;closeOnCancel=true;
    }
    protected override void SetInitialSizeAndPosition(){
        var size=InitialSize;var r=anchor?.windowRect??new Rect((UI.screenWidth-size.x)/2,(UI.screenHeight-size.y)/2,0,0);
        // Beside the profile when there is room, otherwise over its right edge.
        float x=r.xMax+4+size.x<=UI.screenWidth?r.xMax+4:Mathf.Max(0,r.xMax-size.x);
        windowRect=new(Mathf.Clamp(x,0,UI.screenWidth-size.x),Mathf.Clamp(r.y,0,UI.screenHeight-size.y),size.x,size.y);
    }
    internal static void Toggle(Window anchor){
        var prior=Find.WindowStack.WindowOfType<DriverAbilityGuide>();
        if(prior!=null){prior.Close();return;}
        Find.WindowStack.Add(new DriverAbilityGuide(anchor));
    }
    internal static string Tip(string skill)=>RaceUI.T(skill)+"\n\n"+("RR_Ability"+skill+"Desc").Translate();
    // The heading entry: info icon + short label, sized to its text.
    internal static float EntryWidth(){
        var font=Text.Font;
        try{Text.Font=GameFont.Tiny;return 16+4+Text.CalcSize("RR_AbilityGuideButton".Translate()).x+8;}
        finally{Text.Font=font;}
    }
    internal static bool Entry(Rect r){
        bool open=Find.WindowStack.IsOpen<DriverAbilityGuide>(),over=Mouse.IsOver(r);
        if(over || open)RaceUI.Fill(r,over?RaceUI.Hover:RaceUI.Control);
        var icon=new Rect(r.x+3,r.center.y-7,14,14);
        var old=GUI.color;GUI.color=over || open?RaceUI.Accent:RaceUI.Ink;GUI.DrawTexture(icon,VanillaArt.Info,ScaleMode.ScaleToFit);GUI.color=old;
        RaceUI.Tiny(new(icon.xMax+4,r.y,r.xMax-icon.xMax-4,r.height),"RR_AbilityGuideButton".Translate(),over || open?RaceUI.Accent:RaceUI.Ink);
        TooltipHandler.TipRegion(r,"RR_AbilityGuideTip".Translate());
        return Widgets.ButtonInvisible(r);
    }
    public override void WindowUpdate(){
        base.WindowUpdate();
        if(anchor!=null && !Find.WindowStack.IsOpen(anchor))Close(false);
    }
    public override void DoWindowContents(Rect r){
        RaceUI.Fill(r,RaceUI.Surface);
        RaceUI.Title(new(6,0,r.width-34,40),"RR_AbilityGuideTitle".Translate());
        if(Widgets.CloseButtonFor(r)){Close();return;}
        var area=new Rect(4,44,r.width-8,r.height-48);
        if(contentHeight>0)RaceUI.FitWindowHeight(this,Mathf.Min(48+contentHeight,640),240);
        float w=RaceUI.BeginScroll(area,ref scroll,contentHeight);
        try{
            float y=0,pad=8,text=w-pad*2;
            void Header(string title){RaceUI.SectionBar(new(0,y,w,26),title);y+=32;}
            void Heading(string title){RaceUI.Label(new(pad,y,text,24),title,RaceUI.Accent);y+=24;}
            void Body(string body,Color ink,GameFont font=GameFont.Small){
                float h=RaceUI.WrappedHeight(body,text,font);
                RaceUI.Label(new(pad,y,text,h),body,ink,TextAnchor.UpperLeft,font,true);y+=h+8;
            }
            Header("RR_AbilitySkillsHeader".Translate());
            foreach(var skill in Skills){Heading(("RR_Ability"+skill+"Title").Translate());Body(("RR_Ability"+skill+"Desc").Translate(),RaceUI.Ink);}
            y+=4;Header("RR_AbilityValuesHeader".Translate());
            Body("RR_AbilityValuesDesc".Translate(),RaceUI.Ink);
            if("RR_AbilityAdviceHeader".CanTranslate()){
                y+=4;Header("RR_AbilityAdviceHeader".Translate());
                Body("RR_AbilityAdviceIntro".Translate(),RaceUI.Ink);
                Body("RR_AbilityAdvicePriority".Translate(),RaceUI.Accent,GameFont.Medium);
                Body("RR_AbilityAdviceDesc".Translate(),RaceUI.Muted);
            }
            contentHeight=y+4;
        }finally{RaceUI.EndScroll(ref scroll);}
    }
}

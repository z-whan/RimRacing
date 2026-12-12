using UnityEngine;
using Verse;
using RimRacing.Core;

namespace RimRacing.Integration;

public abstract class PitWallWindow : Window
{
    protected override float Margin=>0;
    internal virtual bool IsHud=>false;
    internal virtual float HeaderStripeHeight=>40;

    public override void WindowOnGUI(){
        var stack=Find.WindowStack;
        if(Event.current.type==EventType.MouseDown && stack.GetsInput(this) && stack.GetWindowAt(UI.MousePositionOnUIInverted)==this)
            stack.Notify_ClickedInsideWindow(this);
        base.WindowOnGUI();
    }

    // ExtraOnGUI runs before the window stack is painted in RimWorld 1.7.
    protected override void LateWindowOnGUI(Rect rect){
        base.LateWindowOnGUI(rect);
        if(Event.current.type==EventType.Repaint)RaceUI.WindowFrame(this,rect);
    }
}

internal static partial class RaceUI
{
    internal static readonly Color
        Field=TeamRegistry.Tint(0x121518),
        Surface=TeamRegistry.Tint(0x16191C),
        RowB=TeamRegistry.Tint(0x191D21),
        TitleBar=TeamRegistry.Tint(0x1A1E22),
        Panel=TeamRegistry.Tint(0x1C2024),
        Stripe=TeamRegistry.Tint(0x20252A),
        Frame=TeamRegistry.Tint(0x565E65),
        FrameFocus=TeamRegistry.Tint(0x8A959C),
        FrameHud=TeamRegistry.Tint(0x3A4147),
        Rule=TeamRegistry.Tint(0x2E353B),
        Control=TeamRegistry.Tint(0x252B30),
        Hover=TeamRegistry.Tint(0x2C3238),
        Ink=TeamRegistry.Tint(0xE6EAEC),
        Muted=TeamRegistry.Tint(0xA9B4BB),
        Disabled=TeamRegistry.Tint(0x7D878E),
        Accent=TeamRegistry.Tint(0x4DDCC9),
        Home=TeamRegistry.Tint(0x182A2A),
        Selected=TeamRegistry.Tint(0x1D3533),
        Purple=TeamRegistry.Tint(0xC4A2FF),
        Good=TeamRegistry.Tint(0x5FD38A),
        Warn=TeamRegistry.Tint(0xF0A046),
        Bad=TeamRegistry.Tint(0xFF8A80),
        Green=TeamRegistry.Tint(0x3FBF6A),
        Yellow=TeamRegistry.Tint(0xF2C84B),
        // V2: Grade 1 items not yet met are an unmet qualification, not an error: a muted grey-yellow.
        Pending=TeamRegistry.Tint(0xB3AA86),
        Red=TeamRegistry.Tint(0xFF5A52),
        Track=TeamRegistry.Tint(0x262C31),
        TeamInk=TeamRegistry.Tint(0xC9D1D6),
        Sidebar=TeamRegistry.Tint(0x181B1F);
    internal static string T(string key)=>("RR_UI"+key).Translate();
    // Unity IMGUI breaks wrapped lines only at ASCII spaces, so one space inside a Chinese sentence
    // ("Grade 1 条件") pushes the rest of the sentence to the next line. A no-break space keeps the look
    // and lets Unity fill each line by width. Language files are normalised by Tools/cjk_spacing.py;
    // this also covers spaces added by code or format arguments in wrapped text.
    static bool? cjkWrap;static LoadedLanguage cjkLanguage;
    internal static bool CjkWrap{get{
        var lang=LanguageDatabase.activeLanguage;
        if(cjkWrap==null || lang!=cjkLanguage){
            cjkLanguage=lang;var folder=lang?.folderName??"";
            cjkWrap=folder.StartsWith("Chinese",System.StringComparison.OrdinalIgnoreCase) || folder.StartsWith("Japanese",System.StringComparison.OrdinalIgnoreCase);
        }
        return cjkWrap.Value;
    }}
    internal static string Wrappable(string text)=>text!=null && CjkWrap && text.IndexOf(' ')>=0?text.Replace(' ',' '):text;
    internal static float WrappedHeight(string text,float width,GameFont font){
        var prior=Text.Font;bool wrap=Text.WordWrap;
        try{Text.Font=font;Text.WordWrap=true;return Text.CalcHeight(Wrappable(text),width);}
        finally{Text.WordWrap=wrap;Text.Font=prior;}
    }
    internal static void Label(Rect r,string value,Color ink,TextAnchor align=TextAnchor.MiddleLeft,GameFont font=GameFont.Small,bool wordWrap=false){
        var oldColor=GUI.color;var oldFont=Text.Font;var oldAlign=Text.Anchor;bool wrap=Text.WordWrap;
        try{
            GUI.color=Fade(ink);Text.Font=font;Text.Anchor=align;Text.WordWrap=wordWrap;
            Widgets.Label(r,wordWrap?Wrappable(value):value);
        }finally{Text.WordWrap=wrap;Text.Anchor=oldAlign;Text.Font=oldFont;GUI.color=oldColor;}
    }
    internal static Texture2D FR=>ContentFinder<Texture2D>.Get("RimRacing/Brand/FR");
    internal static Texture2D FRA=>ContentFinder<Texture2D>.Get("RimRacing/Brand/FRA");
    internal static Texture2D Icon(string name)=>ContentFinder<Texture2D>.Get("RimRacing/UI/Commands/"+name);
    internal static Command_Action Command(string label,Texture2D icon,System.Action action)=>new(){
        defaultLabel=label,icon=icon,action=action,
        iconProportions=new Vector2(icon.width,icon.height),iconDrawScale=.83f
    };
    static float DrawLogo(Rect r,bool authority,bool compact=false,bool fixedSlot=false){
        var logo=authority?FRA:FR;
        float height=compact?14:Mathf.Clamp(r.height-16,14,24);
        var bounds=new Rect(r.x,r.center.y-height/2,fixedSlot?height*3.66f:height*logo.width/logo.height,height);
        GUI.DrawTexture(bounds,logo,ScaleMode.ScaleToFit);
        return bounds.xMax+8;
    }
    internal static void Branded(Rect r,string title,bool authority=false){
        float x=DrawLogo(r,authority);
        Title(new Rect(x,r.y,r.xMax-x,r.height),title);
    }
    internal static void Title(Rect r,string title){
        Widgets.DrawBoxSolid(new Rect(r.x,r.y+4,4,r.height-8),Accent);
        Label(new(r.x+12,r.y,r.width-12,r.height),title,Color.white,TextAnchor.MiddleLeft,GameFont.Medium);
    }
    internal static void CheckMark(Rect r,bool ok){
        Vector2 Point(float x,float y)=>new(r.x+x*r.width,r.y+y*r.height);
        var ink=ok?Good:Bad;
        Widgets.DrawLine(Point(.1f,ok?.5f:.1f),Point(ok?.38f:.9f,.88f),ink,2f);
        Widgets.DrawLine(Point(ok?.38f:.1f,.88f),Point(.9f,.1f),ink,2f);
    }
    internal static float Opacity=1;
    static Color Fade(Color color){color.a*=Opacity;return color;}
    internal static void Fill(Rect r,Color c)=>Widgets.DrawBoxSolid(r,Fade(c));
    internal static void WindowFrame(PitWallWindow window,Rect r){
        var color=FrameHud;
        if(!window.IsHud){
            color=Frame;
            var windows=Find.WindowStack.Windows;
            for(int i=windows.Count-1;i>=0;i--){
                var other=windows[i];
                if(other.layer!=window.layer || other is ImmediateWindow)continue;
                if(other==window)color=FrameFocus;
                break;
            }
        }
        // Leave the existing four-unit title stripe exposed at the upper left.
        float stripe=window.HeaderStripeHeight;
        float inset=stripe>0?4:0;
        Fill(new(r.x+inset,r.y,r.width-inset,1),color);
        Fill(new(r.x,r.y+stripe,1,r.height-stripe),color);
        Fill(new(r.xMax-1,r.y,1,r.height),color);
        Fill(new(r.x,r.yMax-1,r.width,1),color);
    }
    internal static void Border(Rect r,Color c,int width=1){
        var old=GUI.color;try{GUI.color=Fade(c);Widgets.DrawBox(r,width);}finally{GUI.color=old;}
    }
    internal static void Tiny(Rect r,string value,Color c,TextAnchor anchor=TextAnchor.MiddleLeft)=>Label(r,value,c,anchor,GameFont.Tiny);
    // One fixed-height line: shortened with an ellipsis when it does not fit, full text on hover.
    internal static void TinyFit(Rect r,string value,Color c){
        if(string.IsNullOrEmpty(value))return;
        var prior=Text.Font;Text.Font=GameFont.Tiny;
        string shown;try{shown=value.Truncate(r.width);}finally{Text.Font=prior;}
        Label(r,shown,c,TextAnchor.MiddleLeft,GameFont.Tiny);
        if(shown!=value)TooltipHandler.TipRegion(r,value);
    }
    internal static float WindowHeader(Rect r,string title,bool authority=false,bool compact=false,bool fixedLogoSlot=false){
        Fill(r,TitleBar);Fill(new(r.x,r.y,4,r.height),Accent);
        var logoRow=r;logoRow.xMin+=6;
        float divider=DrawLogo(logoRow,authority,compact,fixedLogoSlot);
        Fill(new(divider,r.y,1,r.height),Rule);
        float x=divider+8;
        if(title!=null)Label(new(x,r.y,r.xMax-x-28,r.height),title,Ink,TextAnchor.MiddleLeft,r.height>=40?GameFont.Medium:GameFont.Small);
        Fill(new(r.x,r.yMax-1,r.width,1),Rule);
        return x;
    }
    internal static void Section(Rect r,string title)=>SectionBar(r,title);
    internal static void SectionBar(Rect r,string title,string right=null){
        // V1.1: section titles sit on the same 8px inset as table cells.
        Fill(r,Stripe);var text=new Rect(r.x+8,r.y,r.width-16,r.height);
        Tiny(text,title,Accent);
        if(right!=null)Tiny(text,right,Muted,TextAnchor.MiddleRight);
    }
    internal enum Style{Default,On,Primary,Disabled}
    internal static bool Button(Rect r,string title,bool selected=false)=>Button(r,title,selected?Style.On:Style.Default);
    internal static bool Button(Rect r,string title,Style style,string hint=null,Color? textColor=null){
        bool active=style is Style.On or Style.Primary,disabled=style==Style.Disabled;
        bool over=!disabled && Mouse.IsOver(r);
        Fill(r,disabled?Panel:active?Selected:over?Hover:Control);
        if(active)Fill(new(r.x,r.yMax-2,r.width,2),Accent);
        if(over)Border(r,Frame);
        if(disabled)Border(r,Rule);
        // Truncate with a tooltip rather than clipping a label mid-glyph.
        FitLabel(new(r.x+4,r.y,r.width-8,r.height),title,disabled?Disabled:textColor??(active?Accent:Ink),GameFont.Small,style==Style.Primary,TextAnchor.MiddleCenter);
        if(hint!=null)TooltipHandler.TipRegion(r,hint);
        return !disabled && Widgets.ButtonInvisible(r);
    }
    internal static bool Tab(Rect r,string text,bool active){
        bool over=!active && Mouse.IsOver(r);
        if(over)Fill(r,Hover);
        Tiny(r,text,active?Accent:over?Ink:Muted,TextAnchor.MiddleCenter);
        if(active)Fill(new(r.x,r.yMax-2,r.width,2),Accent);
        return Widgets.ButtonInvisible(r);
    }
    internal static void Tag(Rect r,string text,Color color){
        string shown=text;
        var old=Text.Font;try{
            Text.Font=GameFont.Tiny;
            if(Text.CalcSize(text).x+10>r.width)shown=text.Truncate(r.width-10);
            r.width=Mathf.Min(r.width,Text.CalcSize(shown).x+10);
        }finally{Text.Font=old;}
        Border(r,color);Tiny(r,shown,color,TextAnchor.MiddleCenter);
        if(shown!=text)TooltipHandler.TipRegion(r,text);
    }
    internal static void Meter(Rect r,double value,Color fill,double? trained=null){
        Fill(r,Track);var part=r;part.width*=Mathf.Clamp01((float)value);Fill(part,fill);
        if(trained.HasValue){part.width=r.width*Mathf.Clamp01((float)trained.Value);Border(part,Disabled);}
    }
    internal static void RowBackground(Rect r,int index,bool home,bool selected){
        Fill(r,selected?Selected:home?Home:index%2==0?Surface:RowB);
        if(selected)Fill(new(r.x,r.y,2,r.height),Accent);
        Widgets.DrawHighlightIfMouseover(r);
    }
    internal static Color Rubber(Compound c)=>TeamRegistry.Tint(c==Compound.Soft?0xff6a5f:c==Compound.Medium?0xffd54a:0xeef1f2);
    internal static void TyreRing(Rect r,Compound c,float minimum=16,float opacity=1){
        float d=Mathf.Max(minimum,Mathf.Min(r.width,r.height));
        var icon=new Rect(r.center.x-d/2,r.center.y-d/2,d,d);
        int index=c==Compound.Soft?0:c==Compound.Medium?1:2;
        var old=GUI.color;
        try{
            var tint=Rubber(c);tint.a=opacity;GUI.color=tint;
            GUI.DrawTextureWithTexCoords(icon,ContentFinder<Texture2D>.Get("RimRacing/UI/TyreRing"),new Rect(index/3f,0,1f/3f,1));
        }finally{GUI.color=old;}
    }
    internal static Color FlagColor(RaceWeekend w)=>w?.Flag switch{MarshalFlag.Red=>Red,MarshalFlag.Yellow=>Yellow,MarshalFlag.Finished=>Ink,_=>Green};
    internal static void FlagBand(Rect r,RaceWeekend w,string pit){
        Fill(r,Field);float x=8;
        if(w!=null){
            var chip=new Rect(x,r.y+4,25,14);
            if(w.Flag==MarshalFlag.Finished){
                chip.width=24;Fill(chip,Color.black);
                for(int col=0;col<3;col++)Fill(new(chip.x+8*col,chip.y+7*(col%2),8,7),Ink);
            }
            else{
                string flag=T("Flag"+w.Flag);
                var font=Text.Font;try{Text.Font=GameFont.Tiny;chip.width=Text.CalcSize(flag).x+12;}finally{Text.Font=font;}
                Fill(chip,FlagColor(w));Tiny(new(chip.x,r.y,chip.width,22),"<b>"+flag+"</b>",Color.black,TextAnchor.MiddleCenter);
            }
            x+=chip.width+4;
            for(int i=0;i<3;i++,x+=22){
                var sector=new Rect(x,r.y+4,20,14);
                bool hot=w.Flag==MarshalFlag.Red || w.Flag==MarshalFlag.Yellow && w.Data.Control.SectorHold[i]>0;
                Fill(sector,hot?FlagColor(w):Track);Tiny(new(x,r.y,20,r.height),"S"+(i+1),hot?Color.black:Muted,TextAnchor.MiddleCenter);
            }
        }
        float end=pit==null?r.xMax:r.xMax-115;
        var desc=w==null?"":StandingsWindow.FlagText(w)+(w.IsQualifying?" · "+T("FreshSoft"):"");
        var detail=new Rect(x,r.y,end-x,r.height);if(pit!=null)Tiny(detail,desc,Muted);
        if(w!=null)TooltipHandler.TipRegion(new Rect(r.x,r.y,end-r.x,r.height),desc);
        if(pit!=null){Fill(new(end,r.y+3,1,r.height-6),Rule);Tiny(new(end+4,r.y,110,r.height),pit,Muted);}
    }
    static GUIStyle digitStyle;
    internal static void BigNumber(Rect r,string value,Color ink,int size,TextAnchor anchor=TextAnchor.MiddleCenter){
        digitStyle??=new GUIStyle(GUI.skin.label){padding=new RectOffset(),margin=new RectOffset(),wordWrap=false};
        digitStyle.fontSize=size;digitStyle.alignment=anchor;digitStyle.normal.textColor=ink;
        GUI.Label(r,value,digitStyle);
    }
}

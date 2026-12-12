using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

// V1.1 shared layout: scroll only when content overflows, with a thin Pit Wall bar drawn by RimRacing itself.
// The native RimWorld scrollbar style is left untouched for every other window and mod.
internal static partial class RaceUI
{
    // Space reserved beside overflowing content: a 4-unit bar plus breathing room.
    internal const float ScrollGutter=10;
    // Content within this many units of fitting is treated as fitting; the last pixel row may clip instead of scrolling.
    const float FitTolerance=2;
    readonly struct ScrollFrame(Rect outer,float height,bool active){
        internal readonly Rect Outer=outer;internal readonly float Height=height;internal readonly bool Active=active;
    }
    static readonly Stack<ScrollFrame> scrollFrames=new();
    static int scrollDrag;
    static float scrollGrab;

    internal static bool Overflows(Rect outer,float contentHeight)=>contentHeight>outer.height+FitTolerance;
    // The width content may use inside outer: the full width unless a bar is needed.
    internal static float ContentWidth(Rect outer,float contentHeight)=>Overflows(outer,contentHeight)?outer.width-ScrollGutter:outer.width;

    // Begins a clipped content area at (0,0). Returns the usable width; pair with EndScroll.
    internal static float BeginScroll(Rect outer,ref Vector2 position,float contentHeight){
        bool active=Overflows(outer,contentHeight);
        float width=active?outer.width-ScrollGutter:outer.width;
        float height=active?contentHeight:outer.height;
        position.x=0;position.y=active?Mathf.Clamp(position.y,0,contentHeight-outer.height):0;
        Widgets.BeginScrollView(outer,ref position,new Rect(0,0,width,height),false);
        scrollFrames.Push(new(outer,contentHeight,active));
        return width;
    }
    internal static void EndScroll(ref Vector2 position){
        Widgets.EndScrollView();
        var frame=scrollFrames.Pop();
        if(frame.Active)ThinScrollbar(frame.Outer,ref position,frame.Height);
    }

    internal static void ThinScrollbar(Rect outer,ref Vector2 position,float contentHeight){
        float range=contentHeight-outer.height;
        int id=GUIUtility.GetControlID(FocusType.Passive);
        if(range<=0)return;
        var track=new Rect(outer.xMax-7,outer.y+3,4,outer.height-6);
        var hit=new Rect(outer.xMax-ScrollGutter,outer.y,ScrollGutter,outer.height);
        float thumbHeight=Mathf.Max(24,track.height*outer.height/contentHeight);
        float travel=Mathf.Max(1,track.height-thumbHeight);
        var thumb=new Rect(track.x,track.y+travel*Mathf.Clamp01(position.y/range),track.width,thumbHeight);
        var e=Event.current;
        switch(e.type){
        case EventType.MouseDown when e.button==0 && hit.Contains(e.mousePosition):
            if(e.mousePosition.y>=thumb.y && e.mousePosition.y<=thumb.yMax)scrollGrab=e.mousePosition.y-thumb.y;
            else{scrollGrab=thumbHeight/2;position.y=Mathf.Clamp((e.mousePosition.y-track.y-scrollGrab)/travel,0,1)*range;}
            scrollDrag=id;GUIUtility.hotControl=id;e.Use();break;
        case EventType.MouseDrag when GUIUtility.hotControl==id && scrollDrag==id:
            position.y=Mathf.Clamp((e.mousePosition.y-track.y-scrollGrab)/travel,0,1)*range;e.Use();break;
        case EventType.MouseUp when GUIUtility.hotControl==id:
            GUIUtility.hotControl=0;scrollDrag=0;e.Use();break;
        case EventType.Repaint:
            bool hot=GUIUtility.hotControl==id || Mouse.IsOver(hit);
            Fill(track,Field);
            thumb.y=track.y+travel*Mathf.Clamp01(position.y/range);
            Fill(thumb,hot?FrameFocus:Frame);
            break;
        }
    }

    // Grows or shrinks a window to fit its content, within the screen. Smaller screens fall back to scrolling.
    // Talent label that falls back to its short form (RR_UI<key>Short) when the full name does not fit.
    internal static void SkillLabel(Rect r,string key){
        string label=T(key),shortKey="RR_UI"+key+"Short";
        if(shortKey.CanTranslate()){
            var font=Text.Font;
            try{Text.Font=GameFont.Tiny;if(Text.CalcSize(label).x>r.width){TooltipHandler.TipRegion(r,label);label=shortKey.Translate();}}
            finally{Text.Font=font;}
        }
        FitLabel(r,label,Muted,GameFont.Tiny);
    }
    // Height of the vanilla main-button bar along the bottom edge, kept clear of resized windows.
    const float BottomBar=35;
    internal static void FitWindowHeight(Window window,float desired,float minimum=120,float screenMargin=8){
        if(Event.current.type!=EventType.Layout)return;
        float bottom=UI.screenHeight-BottomBar-screenMargin,limit=bottom-screenMargin;
        float height=Mathf.Round(Mathf.Clamp(desired,Mathf.Min(minimum,limit),limit));
        var r=window.windowRect;
        if(Mathf.Abs(r.height-height)<1 && r.yMax<=bottom+1)return;
        r.height=height;
        if(r.yMax>bottom)r.y=Mathf.Max(screenMargin,bottom-height);
        window.windowRect=r;
    }
}

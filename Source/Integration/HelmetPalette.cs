using System;
using System.Linq;
using RimRacing.Showroom;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal static partial class RaceUI
{
    // Shared colour chip for Car Studio and the helmet palette: the colour itself, an accent frame and tick when chosen.
    internal static bool ColorSwatch(Rect r,Color color,bool selected,bool clickable=true){
        bool hover=clickable && Mouse.IsOver(r);
        Fill(r,color);
        Border(r,selected?Accent:hover?Ink:FrameHud,selected?2:1);
        if(selected){
            float s=Mathf.Min(14,Mathf.Min(r.width,r.height)-6);
            var badge=new Rect(r.xMax-s-3,r.y+3,s,s);
            Fill(badge,Field);CheckMark(badge.ContractedBy(2),true);
        }
        return clickable && Widgets.ButtonInvisible(r);
    }
}

// V1.1: helmet colour as a palette of real colours. The stored value and its seven presets are unchanged.
internal sealed class HelmetPalette : PitWallWindow
{
    internal static readonly int[] Presets={0xEDF1F5,0xEF393A,0xFFCF40,0x39CABA,0x214D91,0xF384BD,0x262C32};
    static readonly int[] More=StudioColorPicker.Swatches.Select(h=>Convert.ToInt32(h.TrimStart('#'),16)).Where(c=>!Presets.Contains(c)).ToArray();
    const float Cell=30,Gap=6,Pad=10;
    readonly DriverCardCommand comp;
    readonly Vector2 anchor;

    internal HelmetPalette(DriverCardCommand comp,Vector2 anchor){
        this.comp=comp;this.anchor=anchor;
        closeOnClickedOutside=true;absorbInputAroundWindow=false;doCloseX=false;forcePause=false;
        preventCameraMotion=false;layer=WindowLayer.Dialog;
    }
    internal override float HeaderStripeHeight=>0;
    static int Columns=>8;
    static float GridWidth=>Columns*Cell+(Columns-1)*Gap;
    static float Rows(int count)=>Mathf.Ceil(count/(float)Columns);
    public override Vector2 InitialSize=>new(GridWidth+Pad*2,40+22+Cell+8+4+22+Rows(More.Length)*(Cell+Gap)-Gap+Pad);
    protected override void SetInitialSizeAndPosition(){
        var size=InitialSize;
        windowRect=new Rect(Mathf.Clamp(anchor.x,6,UI.screenWidth-size.x-6),Mathf.Clamp(anchor.y-size.y-6,6,UI.screenHeight-size.y-6),size.x,size.y);
    }
    public override void WindowUpdate(){
        base.WindowUpdate();
        if(comp?.parent is not Pawn {Destroyed:false,Dead:false})Close(false);
    }
    public override void DoWindowContents(Rect r){
        RaceUI.Fill(r,RaceUI.Panel);
        RaceUI.Fill(new(0,0,r.width,32),RaceUI.TitleBar);
        var title=new Rect(Pad,7,18,18);
        RaceUI.ColorSwatch(title,TeamRegistry.Tint(comp.Helmet),false,false);
        RaceUI.FitLabel(new(Pad+26,0,r.width-Pad-60,32),"RR_StudioDriverColor".Translate(),RaceUI.Ink,GameFont.Small,true);
        RaceUI.Fill(new(0,31,r.width,1),RaceUI.Rule);
        if(Widgets.CloseButtonFor(r)){Close();return;}
        float y=40;
        y=Group(y,"RR_HelmetPresets".Translate(),Presets);
        Group(y+4,CarStudio.T("Swatches"),More);
    }
    float Group(float y,string label,int[] colors){
        RaceUI.Tiny(new(Pad,y,GridWidth,20),label,RaceUI.Muted);y+=22;
        for(int i=0;i<colors.Length;i++){
            var cell=new Rect(Pad+(i%Columns)*(Cell+Gap),y+(i/Columns)*(Cell+Gap),Cell,Cell);
            if(RaceUI.ColorSwatch(cell,TeamRegistry.Tint(colors[i]),comp.Helmet==colors[i])){comp.Helmet=colors[i];Close();}
        }
        return y+Rows(colors.Length)*(Cell+Gap)-Gap+8;
    }
}

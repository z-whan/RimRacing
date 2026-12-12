using System;
using System.Collections.Generic;
using RimRacing.Showroom;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class StudioColorPicker : PitWallWindow
{
    internal static readonly string[] Swatches=
    {
        "#EF393A","#FF693E","#F9CC32","#C6FF61","#5FD38A","#39CABA","#55CBE2","#214D91",
        "#30355A","#7A4FD0","#DF7FB3","#811C35","#F1F2E9","#A9B4BB","#4A5258","#191D21"
    };
    static readonly List<string> Recent=new(6);

    readonly Vector2 anchor;
    readonly string label, original;
    readonly Action<string> change;
    readonly Action restore;
    readonly Func<bool> available;
    string current, entry;
    Color wheel;
    float value;
    bool dragging;
    Vector2 scroll;
    const int ControlsHeight=282;
    const string WheelControl="RimRacingStudioColorWheel";

    internal StudioColorPicker(Vector2 anchor,string label,string initial,Action<string> change,Action restore,Func<bool> available)
    {
        this.anchor=anchor;
        this.label=label;
        current=original=entry=initial;
        this.change=change;
        this.restore=restore;
        this.available=available;
        ReadColor(initial);
        closeOnClickedOutside=true;
        absorbInputAroundWindow=true;
        doCloseX=false;
        layer=WindowLayer.Dialog;
    }

    internal override float HeaderStripeHeight=>0;
    public override Vector2 InitialSize=>new(Math.Min(304,UI.screenWidth-12),Math.Min(ControlsHeight+74,UI.screenHeight-12));

    protected override void SetInitialSizeAndPosition()
    {
        var size=InitialSize;
        float x=anchor.x-size.x-8;
        if(x<6) x=anchor.x+24;
        windowRect=new Rect(Mathf.Clamp(x,6,UI.screenWidth-size.x-6),
            Mathf.Clamp(anchor.y-20,6,UI.screenHeight-size.y-6),size.x,size.y);
    }

    public override void WindowUpdate()
    {
        base.WindowUpdate();
        if(!available()) Close(false);
    }

    public override void PostClose()
    {
        if(current!=original)
        {
            Recent.Remove(current);
            Recent.Insert(0,current);
            if(Recent.Count>6) Recent.RemoveAt(6);
        }
        base.PostClose();
    }

    private void ReadColor(string hex)
    {
        Color.RGBToHSV(ShowroomRenderer.Parse(hex),out float hue,out float saturation,out value);
        wheel=Color.HSVToRGB(hue,saturation,1);
    }

    private void SetHex(string hex)
    {
        if(current==hex) return;
        current=hex;
        change(hex);
    }

    private void SetColor(Color color)
    {
        var c=(Color32)color;
        entry=$"#{c.r:X2}{c.g:X2}{c.b:X2}";
        SetHex(entry);
    }

    public override void DoWindowContents(Rect r)
    {
        RaceUI.Fill(r,RaceUI.Panel);
        RaceUI.Fill(new(0,0,r.width,32),RaceUI.TitleBar);
        RaceUI.FitLabel(new(9,0,r.width-38,32),label,RaceUI.Ink,GameFont.Small,true);
        RaceUI.Fill(new(0,31,r.width,1),RaceUI.Rule);
        if(Widgets.CloseButtonFor(r)){Close();return;}

        var area=new Rect(8,36,r.width-16,r.height-74);
        if(area.height<ControlsHeight)
        {
            float width=RaceUI.BeginScroll(area,ref scroll,ControlsHeight);
            try {DrawControls(new(0,0,width,ControlsHeight));}
            finally {RaceUI.EndScroll(ref scroll);}
        }
        else DrawControls(area);

        float w=(r.width-24)/2;
        if(CarStudio.Button(new(8,r.height-33,w,26),CarStudio.T("Restore")))
        {
            restore();
            entry=current=original;
            ReadColor(original);
        }
        if(CarStudio.Button(new(16+w,r.height-33,w,26),CarStudio.T("Done"),RaceUI.Style.Primary)) Close();
    }

    private void DrawControls(Rect area)
    {
        float x=area.x,y=area.y,w=area.width;
        float wheelSize=Math.Min(148,w*.54f);
        var previous=wheel;
        Widgets.HSVColorWheel(new(x,y,wheelSize,wheelSize),ref wheel,ref dragging,1f,WheelControl);

        float right=x+wheelSize+9, panel=area.xMax-right;
        RaceUI.FitLabel(new(right,y+6,panel,20),CarStudio.T("Brightness"),RaceUI.Muted,GameFont.Tiny);
        float next=Widgets.HorizontalSlider(new(right,y+29,panel,18),value,0,1);
        if(previous!=wheel || next!=value)
        {
            value=next;
            Color.RGBToHSV(wheel,out float hue,out float saturation,out _);
            SetColor(Color.HSVToRGB(hue,saturation,value));
        }
        float half=(panel-4)/2;
        RaceUI.FitLabel(new(right,y+56,half,18),CarStudio.T("Original"),RaceUI.Muted,GameFont.Tiny);
        RaceUI.FitLabel(new(right+half+4,y+56,half,18),CarStudio.T("Current"),RaceUI.Muted,GameFont.Tiny);
        Swatch(new(right,y+75,half,24),original,false);
        Swatch(new(right+half+4,y+75,half,24),current,false);

        var field=new Rect(right,y+109,panel,27);
        string typed=Widgets.TextField(field,entry,7);
        if(typed!=entry)
        {
            entry=typed;
            if(CarStudio.NormalizeHex(entry) is {} hex)
            {
                SetHex(hex);
                ReadColor(hex);
            }
        }
        if(CarStudio.NormalizeHex(entry)==null) RaceUI.Border(field,RaceUI.Warn);
        TooltipHandler.TipRegion(field,CarStudio.T("HexHelp"));

        y+=153;
        RaceUI.SectionBar(new(x,y,w,20),CarStudio.T("Swatches"));
        y+=24;
        float cell=(w-7*4)/8;
        for(int i=0;i<Swatches.Length;i++)
            Swatch(new(x+(i%8)*(cell+4),y+(i/8)*25,cell,21),Swatches[i],true);

        y+=55;
        RaceUI.SectionBar(new(x,y,w,20),CarStudio.T("Recent"));
        y+=24;
        if(Recent.Count==0)
            RaceUI.Tiny(new(x+3,y,w-6,21),CarStudio.T("NoRecent"),RaceUI.Muted);
        for(int i=0;i<Recent.Count;i++)
            Swatch(new(x+i*(cell+4),y,cell,21),Recent[i],true);
    }

    private void Swatch(Rect r,string hex,bool clickable)
    {
        TooltipHandler.TipRegion(r,hex);
        if(RaceUI.ColorSwatch(r,ShowroomRenderer.Parse(hex),clickable && hex==current,clickable))
        {
            entry=hex;
            SetHex(hex);
            ReadColor(hex);
        }
    }
}

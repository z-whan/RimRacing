using System;
using System.Globalization;
using System.Linq;
using RimRacing.Core;
using RimRacing.Showroom;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class CarStudio : PitWallWindow
{
    internal static string T(string key)=>("RR_Studio"+key).Translate();
    internal static string PatternName(string id)
    {
        var key="RR_StudioPattern_"+id;
        return key.TryTranslate(out var label)?label.ToString():id;
    }

    static readonly string[] Models={"Sprint","Apex","Launch"};
    static readonly string[] Channels={"Primary","Secondary","Accent","Trim"};
    static readonly string[] Tyres={"RR_Soft","RR_Medium","RR_Hard"};
    static readonly Compound[] Compounds={Compound.Soft,Compound.Medium,Compound.Hard};
    static readonly Color Overlay=new(.078f,.094f,.106f,.78f);
    static readonly Color PreviewFrame=TeamRegistry.Tint(0x6B4A24);
    const int Gap=8, CardHeight=117, PaletteWidth=284;

    readonly GarageCar car;
    Map map;
    TeamRegistry team;
    StudioPaint original, draft;
    StudioColorPicker picker;
    bool dragging, previewWings, autoRotate;
    Vector2 screen;
    Vector2 paintScroll, contentScroll, narrowScroll;
    string error;
    // V3.1: the preset slot the player picked in this window. Never chosen automatically on open.
    int selectedPreset=-1;
    float presetSavedAt=-10;
    readonly System.Random random=new();
    static readonly string[] PresetNames={"Atlantic","Ember","Glacier","Vintage","Scarlet"};
    // Window-local rectangles of the last repaint and the viewport in screen UI units; read by probes only.
    internal readonly System.Collections.Generic.Dictionary<string,Rect> Layout=new();
    internal Rect ViewportOnScreen {get;private set;}
    static void Mark(System.Collections.Generic.Dictionary<string,Rect> layout,string key,Rect r){if(Event.current.type==EventType.Repaint)layout[key]=r;}

    internal ShowroomRenderer View {get;private set;}
    internal bool Editable=>car==null?RacingGarage.TeamEdit:RacingGarage.CanEngineer(car);
    internal bool HasChanges=>draft!=original;
    internal int SelectedPreset=>selectedPreset;
    static RaceAudioSettings Prefs3D=>RimRacingMod.Audio;
    internal bool PresetModified=>View!=null && selectedPreset>=0 && !View.Colors.SequenceEqual(Prefs3D.StudioPreset(selectedPreset));
    StudioPaint EffectivePaint=>draft??team.DefaultPaint;

    internal CarStudio(GarageCar car=null)
    {
        this.car=car;
        doCloseX=false;
    }

    public override Vector2 InitialSize=>new(Math.Min(1020,UI.screenWidth-12),Math.Min(660,UI.screenHeight-12));

    public override void PostOpen()
    {
        base.PostOpen();
        map=Find.CurrentMap;
        screen=new(UI.screenWidth,UI.screenHeight);
        team=TeamRegistry.Current;
        original=draft=car==null?team.DefaultPaint:car.CustomPaint;
        try
        {
            View=new ShowroomRenderer(StudioPaint.Assets,Prefs3D.StudioSmoothShading);
            SetChassis(car==null?Models[0]:StudioPaint.Model(car.Chassis.defName));
            LoadPaint();
        }
        catch(Exception e){Fail(e);}
    }

    (int Front,int Rear) Wings(string model)=>car==null?CarDevelopment.Standard(model):(car.Front,car.Rear);
    static string WingName(bool front,int index)=>GarageCar.Material((front?GarageCar.FrontParts:GarageCar.RearParts)[index-1]).LabelCap;

    void SetChassis(string model)
    {
        View.Chassis=model;
        View.Intake=model=="Launch"?2:1;
        if(!previewWings) (View.Front,View.Rear)=Wings(model);
        View.Dirty=true;
    }

    void LoadPaint()
    {
        var paint=EffectivePaint;
        View.Pattern=Math.Max(0,Array.IndexOf(View.patternIds,paint.Pattern));
        paint.Colors.CopyTo(View.Colors,0);
        View.PaintDirty=View.Dirty=true;
    }

    void Apply(StudioPaint paint)
    {
        if(!Editable || paint==EffectivePaint) return;
        draft=paint;
        LoadPaint();
    }

    internal static string NormalizeHex(string hex)
    {
        hex=hex.TrimStart('#');
        return hex.Length==6 && int.TryParse(hex,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out _)
            ?"#"+hex.ToUpperInvariant():null;
    }

    internal void ChangeColor(int channel,string hex)
    {
        if(View==null || channel<0 || channel>=Channels.Length || NormalizeHex(hex) is not {} color) return;
        var p=EffectivePaint;
        Apply(channel switch
        {
            0=>p with{Primary=color},
            1=>p with{Secondary=color},
            2=>p with{Accent=color},
            _=>p with{Trim=color}
        });
    }

    void ApplyColors(string[] colors)=>Apply(EffectivePaint with{Primary=colors[0],Secondary=colors[1],Accent=colors[2],Trim=colors[3]});

    // Picking a slot only changes the draft in this window.
    internal void SelectPreset(int slot)
    {
        if(!Editable || View==null || slot<0 || slot>=LiveryColors.Slots) return;
        selectedPreset=slot;
        ApplyColors(Prefs3D.StudioPreset(slot));
    }

    // Writes the four draft colours into the selected player preset. The livery is not committed.
    internal void OverwritePreset()
    {
        if(!Editable || View==null || selectedPreset<0) return;
        Prefs3D.SaveStudioPreset(selectedPreset,(string[])View.Colors.Clone());
        presetSavedAt=Time.realtimeSinceStartup;
    }

    // Back to what the selected slot last stored; the pattern stays.
    internal void ResetPreset()
    {
        if(!Editable || View==null || selectedPreset<0) return;
        ApplyColors(Prefs3D.StudioPreset(selectedPreset));
    }

    internal void Randomize(System.Random rng=null)
    {
        if(!Editable || View==null) return;
        ApplyColors(LiveryColors.Random(rng??random));
    }

    internal void SetSmoothShading(bool smooth)
    {
        Prefs3D.SaveStudioShading(smooth);
        if(View!=null) View.Shading=smooth?ShowroomRenderer.ShadingMode.Smooth:ShowroomRenderer.ShadingMode.Faceted;
    }

    internal void Save()
    {
        if(!Editable || View==null || !HasChanges) return;
        if(car==null) team.DefaultPaint=draft;
        else car.CustomPaint=draft;
        Close();
    }

    void Fail(Exception e)
    {
        error=T("Missing");
        Log.Warning("[Car Studio] "+e);
        picker?.Close(false);
        View?.Dispose();
        View=null;
    }

    public override void WindowUpdate()
    {
        base.WindowUpdate();
        if(Current.ProgramState!=ProgramState.Playing || Find.CurrentMap!=map || car is {Destroyed:true})
        {
            Close(false);
            return;
        }
        if(autoRotate && !dragging && View!=null)
        {
            View.Yaw=(View.Yaw+12f*Time.unscaledDeltaTime)%360f;
            View.Dirty=true;
        }
        var now=new Vector2(UI.screenWidth,UI.screenHeight);
        if(now!=screen)
        {
            screen=now;
            var size=InitialSize;
            var pos=new Vector2(Mathf.Clamp(windowRect.x,6,screen.x-size.x-6),
                Mathf.Clamp(windowRect.y,6,screen.y-size.y-6));
            windowRect=new Rect(pos,size);
            picker?.Close(false);
        }
    }

    public override void PostClose()
    {
        picker?.Close(false);
        View?.Dispose();
        View=null;
        autoRotate=dragging=false;
        base.PostClose();
    }

    Pawn PreviewDriver()
    {
        int seat=0;
        if(car!=null)
        {
            seat=Array.IndexOf(team.Vehicles,car.thingIDNumber);
            if(!team.DefaultsSet)
            {
                var fleet=map.GetComponent<RaceManager>().Entries().Take(team.Pilots.Length).ToArray();
                seat=Array.IndexOf(fleet,car);
            }
        }
        if(seat<0 || team.Pilots[seat]<0) return null;
        int id=team.Pilots[seat];
        return Find.Maps.SelectMany(m=>m.mapPawns.FreeColonists).Concat(Find.WorldPawns.AllPawnsAlive)
            .FirstOrDefault(p=>p.thingIDNumber==id && !p.Dead && !p.Destroyed);
    }

    void HandlePointer(Rect bounds,Rect reset,Event e)
    {
        if(e.type==EventType.MouseDown && e.button==0 && bounds.Contains(e.mousePosition) && !reset.Contains(e.mousePosition))
        {
            dragging=true;
            e.Use();
        }
        else if(e.type==EventType.MouseUp && dragging)
        {
            dragging=false;
            e.Use();
        }
        else if(e.type==EventType.MouseDrag && dragging)
        {
            View.Yaw-=e.delta.x*.55f;
            View.Elevation=Math.Clamp(View.Elevation+e.delta.y*.4f,-75,85);
            View.Dirty=true;
            e.Use();
        }
        else if(e.type==EventType.ScrollWheel && bounds.Contains(e.mousePosition))
        {
            View.Zoom=Math.Clamp(View.Zoom*MathF.Exp(-e.delta.y*.09f),.55f,1.85f);
            View.Dirty=true;
            e.Use();
        }
    }

    internal static float Measure(string value,GameFont font=GameFont.Tiny)
    {
        var old=Text.Font;
        try {Text.Font=font;return Text.CalcSize(value).x;}
        finally {Text.Font=old;}
    }

    static float Height(string value,float width)
    {
        var old=Text.Font;
        bool wrap=Text.WordWrap;
        try {Text.Font=GameFont.Tiny;Text.WordWrap=true;return Text.CalcHeight(value,width);}
        finally {Text.Font=old;Text.WordWrap=wrap;}
    }

    private static void Wrapped(Rect r,string value,Color color)
    {
        var old=Text.Font;
        var ink=GUI.color;
        bool wrap=Text.WordWrap;
        try {Text.Font=GameFont.Tiny;Text.WordWrap=true;GUI.color=color;Widgets.Label(r,value);}
        finally {Text.Font=old;Text.WordWrap=wrap;GUI.color=ink;}
    }

    internal static bool Button(Rect r,string value,RaceUI.Style style=RaceUI.Style.Default,string hint=null)
    {
        var old=Text.Font;
        string fit;
        try {Text.Font=GameFont.Small;fit=value.Truncate(r.width-8);}
        finally {Text.Font=old;}
        return RaceUI.Button(r,fit,style,hint??(fit!=value?value:null));
    }

    static bool Segment(Rect r,string label,bool selected,Color? border=null,Compound? tyre=null,string tip=null)
    {
        RaceUI.Fill(r,selected?RaceUI.Selected:Mouse.IsOver(r)?RaceUI.Hover:RaceUI.Control);
        RaceUI.Border(r,border??(selected?RaceUI.Accent:RaceUI.Rule));
        if(tyre.HasValue)
        {
            RaceUI.TyreRing(new(r.x+4,r.y,12,r.height),tyre.Value,10);
            r.xMin+=17;
        }
        RaceUI.FitLabel(r.ContractedBy(2),label,selected?RaceUI.Accent:RaceUI.Ink,GameFont.Tiny,align:TextAnchor.MiddleCenter);
        if(tip!=null) TooltipHandler.TipRegion(r,tip);
        if(tyre.HasValue) r.xMin-=17;
        return Widgets.ButtonInvisible(r);
    }

    public override void DoWindowContents(Rect rect)
    {
        RaceUI.Fill(rect,RaceUI.Panel);
        string title=T(car==null?"TeamTitle":"CarTitle")+"  /  "+(car?.VehicleName??team.Name);
        string status=T(car==null?"TeamDefault":draft==null?"Inherit":"Individual");
        var statusColor=car!=null && draft==null?RaceUI.Muted:RaceUI.Accent;
        float statusWidth=Measure(status)+12;
        bool statusBelow=Measure(title,GameFont.Medium)+statusWidth+124>rect.width;
        float headerHeight=statusBelow?62:40;
        float titleX=RaceUI.WindowHeader(new(0,0,rect.width,40),null);
        RaceUI.FitLabel(new(titleX,0,rect.width-titleX-30-(statusBelow?0:statusWidth+8),40),title,RaceUI.Ink,GameFont.Medium);
        if(statusBelow)
            RaceUI.FitLabel(new(titleX,41,rect.width-titleX-8,20),status,statusColor,GameFont.Tiny);
        else
            RaceUI.Tag(new(rect.width-30-statusWidth,10,statusWidth,20),status,statusColor);
        if(Widgets.CloseButtonFor(rect)){Close();return;}

        if(View==null)
        {
            RaceUI.FitLabel(new(12,headerHeight+4,rect.width-24,34),error??T("Missing"),RaceUI.Warn);
            var legacy=car?.Graphic.MatSingle.mainTexture??ContentFinder<Texture2D>.Get("RimRacing/Sprint");
            GUI.DrawTexture(new Rect(12,headerHeight+45,rect.width-24,Math.Min(330,rect.height-headerHeight-100)),legacy,ScaleMode.ScaleToFit);
            Footer(rect);
            return;
        }

        bool editable=Editable;
        var driver=PreviewDriver();
        string helmet="#"+(driver?.TryGetComp<DriverCardCommand>()?.Helmet??0xedf1f5).ToString("X6");
        if(View.HelmetColor!=helmet)
        {
            View.HelmetColor=helmet;
            if(View.Driver) View.Dirty=true;
        }

        var body=new Rect(Gap,headerHeight+Gap,rect.width-Gap*2,rect.height-headerHeight-FooterHeight(rect)-Gap*2);
        if(body.width<686)
            Stacked(body,editable,driver);
        else
        {
            float leftWidth=body.width-PaletteWidth-Gap;
            DrawLeft(new(body.x,body.y,leftWidth,body.height),driver);
            if(View!=null) DrawPaint(new(body.x+leftWidth+Gap,body.y,PaletteWidth,body.height),editable,ref paintScroll);
        }
        Footer(rect);
    }

    private void Stacked(Rect area,bool editable,Pawn driver)
    {
        // The stacked layout nearly always overflows; size content for the thin bar's gutter.
        float w=area.width-RaceUI.ScrollGutter;
        float h=Math.Min(w/ShowroomRenderer.Aspect,350);
        float leftHeight=h+Gap+CardHeight+(w<394?Gap+CardHeight:0);
        float paintHeight=PaintHeight(w,editable);
        float total=leftHeight+Gap+paintHeight;
        float used=RaceUI.BeginScroll(area,ref narrowScroll,total);
        try
        {
            DrawLeft(new(0,0,used,leftHeight),driver);
            if(View!=null) PaintContents(new(0,leftHeight+Gap,used,paintHeight),editable);
        }
        finally {RaceUI.EndScroll(ref narrowScroll);}
    }

    private void DrawLeft(Rect area,Pawn driver)
    {
        float cardsHeight=area.width<394?2*CardHeight+Gap:CardHeight;
        float ideal=Math.Min(area.width/ShowroomRenderer.Aspect,Math.Max(200,area.height-cardsHeight-Gap));
        if(ideal+cardsHeight+Gap<=area.height+.01f)
        {
            LeftContents(area,ideal,driver);
            return;
        }
        float width=area.width-RaceUI.ScrollGutter;
        float h=Math.Min(width/ShowroomRenderer.Aspect,ideal);
        float height=h+Gap+(width<394?2*CardHeight+Gap:CardHeight);
        float used=RaceUI.BeginScroll(area,ref contentScroll,height);
        try {LeftContents(new(0,0,used,height),h,driver);}
        finally {RaceUI.EndScroll(ref contentScroll);}
    }

    private void LeftContents(Rect area,float height,Pawn driver)
    {
        float width=height*ShowroomRenderer.Aspect;
        var viewport=new Rect(area.x+(area.width-width)/2,area.y,width,height);
        DrawViewport(viewport,driver);
        if(View==null) return;
        float top=viewport.yMax+Gap;
        bool stacked=area.width<394;
        float column=stacked?area.width:(area.width-Gap)/2;
        Configuration(new(area.x,top,column,CardHeight));
        RacePreview(new(stacked?area.x:area.x+column+Gap,stacked?top+CardHeight+Gap:top,column,CardHeight),driver);
    }

    private void DrawViewport(Rect bounds,Pawn driver)
    {
        var v=View;
        var reset=new Rect(bounds.xMax-Measure(T("View"))-18,bounds.y+8,Measure(T("View"))+10,22);
        var orbit=new Rect(reset.x-Measure(T("Orbit"))-16,reset.y,Measure(T("Orbit"))+12,reset.height);
        bool smooth=v.Shading==ShowroomRenderer.ShadingMode.Smooth;
        string smoothLabel=(smooth?"✓ ":"")+T("Smooth");
        var smoothRect=new Rect(orbit.x-Measure(smoothLabel)-16,reset.y,Measure(smoothLabel)+12,reset.height);
        if(!previewWings && (v.Front,v.Rear)!=Wings(v.Chassis)){
            (v.Front,v.Rear)=Wings(v.Chassis);v.Dirty=true;
        }
        Mark(Layout,"smooth",smoothRect);Mark(Layout,"orbit",orbit);Mark(Layout,"view",reset);Mark(Layout,"viewport",bounds);
        if(Event.current.type==EventType.Repaint) ViewportOnScreen=GUIUtility.GUIToScreenRect(bounds);
        HandlePointer(bounds,Rect.MinMaxRect(smoothRect.x,reset.y,reset.xMax,reset.yMax),Event.current);
        if(Event.current.type==EventType.Repaint)
        {
            try
            {
                v.SizeTarget(bounds.width*Prefs.UIScale);
                v.Refresh();
                GUI.DrawTexture(bounds,v.Target,ScaleMode.StretchToFill);
            }
            catch(Exception e){Fail(e);return;}
        }

        RaceUI.Border(bounds,RaceUI.Rule);
        if(Segment(smoothRect,smoothLabel,smooth,tip:T("SmoothHelp"))) SetSmoothShading(!smooth);
        if(Segment(orbit,T("Orbit"),autoRotate,tip:T(autoRotate?"StopOrbit":"StartOrbit"))) autoRotate=!autoRotate;
        if(Segment(reset,T("View"),false,RaceUI.FrameHud))
        {
            autoRotate=false;
            v.Yaw=38;
            v.Elevation=27;
            v.Zoom=1;
            v.Dirty=true;
        }

        Chip(new(bounds.x+8,bounds.y+8,smoothRect.x-bounds.x-14,22),
            $"{v.Chassis.ToUpperInvariant()} · {WingName(true,v.Front)} · {WingName(false,v.Rear)}",RaceUI.Muted);
        if(previewWings)
            Chip(new(bounds.x+8,bounds.y+33,bounds.width-16,20),
                "RR_StudioWingPreviewTag".Translate(WingName(true,v.Front),WingName(false,v.Rear)),RaceUI.Warn);
        string seated=v.Driver?T("Seated")+(driver==null?"":" · "+driver.LabelShortCap):null;
        float seatedWidth=seated==null?0:Math.Min(bounds.width*.46f,Measure(seated)+14);
        Chip(new(bounds.x+8,bounds.yMax-27,bounds.width-16-seatedWidth-(seated==null?0:4),19),T("Hint"),RaceUI.Muted);
        if(seated!=null) Chip(new(bounds.xMax-8-seatedWidth,bounds.yMax-27,seatedWidth,19),seated,RaceUI.Accent);
    }

    static void Chip(Rect r,string text,Color color)
    {
        r.width=Math.Min(r.width,Measure(text)+12);
        if(r.width<=0) return;
        RaceUI.Fill(r,Overlay);
        RaceUI.FitLabel(r.ContractedBy(4),text,color,GameFont.Tiny);
    }

    static void Card(Rect area,string title)
    {
        RaceUI.Fill(area,RaceUI.Surface);
        RaceUI.Border(area,RaceUI.Rule);
        RaceUI.SectionBar(new(area.x+1,area.y+1,area.width-2,21),title);
    }

    private void Configuration(Rect area)
    {
        Card(area,T("Configuration"));
        var v=View;
        float x=area.x+6,w=area.width-12,y=area.y+25;
        if(car==null)
        {
            float label=Math.Min(Measure(T("PreviewOnly"))+8,w*.36f);
            float left=x+w-label;
            RaceUI.FitLabel(new(left,y,label,21),T("PreviewOnly"),RaceUI.Muted,GameFont.Tiny,align:TextAnchor.MiddleRight);
            float modelWidth=(w-label-2*3)/3;
            for(int i=0;i<Models.Length;i++)
                if(Segment(new(x+i*(modelWidth+3),y,modelWidth,21),Models[i],v.Chassis==Models[i])) SetChassis(Models[i]);
        }
        else
        {
            var (front,rear)=Wings(v.Chassis);
            string real=WingName(true,front)+" · "+WingName(false,rear);
            RaceUI.FitLabel(new(x,y,w,21),real,RaceUI.Ink,GameFont.Tiny,true);
        }

        y+=23;
        string wingsPrompt=T("WingPreview");
        if(Segment(new(x,y,w,20),(previewWings?"✓  ":"")+wingsPrompt,previewWings,previewWings?PreviewFrame:null,tip:T("WingPreviewHelp")))
        {
            previewWings=!previewWings;
            if(!previewWings) (v.Front,v.Rear)=Wings(v.Chassis);
            v.Dirty=true;
        }
        y+=22;
        if(previewWings)
        {
            foreach(bool front in new[]{true,false}){
                int current=front?v.Front:v.Rear;
                var r=new Rect(front?x:x+w/2,y,w/2-2,20);
                if(Segment(r,WingName(front,current),true,PreviewFrame)){
                    var options=(front?GarageCar.FrontParts:GarageCar.RearParts).Select((id,index)=>
                        new FloatMenuOption(GarageCar.Material(id).LabelCap,()=>{
                            if(front)v.Front=index+1;else v.Rear=index+1;
                            v.Dirty=true;
                        })).ToList();
                    Find.WindowStack.Add(new FloatMenu(options));
                }
            }
        }
        else
        {
            var (front,rear)=Wings(v.Chassis);
            string text=car==null?$"{WingName(true,front)} · {WingName(false,rear)}  ·  "+T("AeroPerCar"):
                "RR_StudioSetup".Translate(("RR_SetupChoice"+car.Setup).Translate());
            RaceUI.FitLabel(new(x,y,w,20),text,RaceUI.Muted,GameFont.Tiny);
        }
        string link=T(car==null?"TeamLink":"CarLink");
        if(SmallLink(new(x,y+20,w,17),link))
        {
            if(car!=null) RaceWindows.OpenCar(car);
            else if(Find.WindowStack.WindowOfType<TeamOffice>() is {} office)
                Find.WindowStack.Notify_ClickedInsideWindow(office);
            else
                Find.WindowStack.Add(new TeamOffice(map.GetComponent<RaceManager>()){layer=layer});
        }
    }

    private static bool SmallLink(Rect r,string label)
    {
        r.width=Math.Min(r.width,Measure(label)+4);
        RaceUI.FitLabel(r,label,RaceUI.Accent,GameFont.Tiny);
        if(Mouse.IsOver(r)) RaceUI.Fill(new(r.x,r.yMax-1,r.width,1),RaceUI.Accent);
        return Widgets.ButtonInvisible(r);
    }

    private void RacePreview(Rect area,Pawn driver)
    {
        Card(area,T("RacePreview"));
        var v=View;
        float x=area.x+6,w=area.width-12,y=area.y+24;
        RaceUI.FitLabel(new(x,y,w,18),T("RacePreviewHelp"),RaceUI.Muted,GameFont.Tiny);
        y+=20;
        var names=Tyres.Select(k=>k.Translate().ToString()).ToArray();
        float tyreWidth=Math.Min((w-6)/3,names.Max(n=>Measure(n))+27);
        for(int i=0;i<names.Length;i++)
        {
            var tire=new Rect(x+i*(tyreWidth+3),y,tyreWidth,21);
            if(Segment(tire,names[i],v.Compound==i,tyre:Compounds[i],tip:names[i]))
            {
                v.Compound=i;
                v.Dirty=true;
            }
        }
        y+=24;
        string empty=T("Empty"), seated=T("Seated");
        float unit=Math.Min((w-3)/2,Math.Max(Measure(empty),Measure(seated))+16);
        if(Segment(new(x,y,unit,21),empty,!v.Driver)){v.Driver=false;v.Dirty=true;}
        if(Segment(new(x+unit+3,y,unit,21),seated,v.Driver)){v.Driver=true;v.Dirty=true;}
        var source=new Rect(x,y+23,w,17);
        if(driver!=null)
        {
            if(SmallLink(source,T("HelmetLink"))) RaceWindows.OpenDriver(driver);
        }
        else RaceUI.FitLabel(source,T("HelmetDefault"),RaceUI.Muted,GameFont.Tiny);
    }

    private static float Luminance(string color)
    {
        var c=ShowroomRenderer.Parse(color);
        static float Linear(float n)=>n<=.04045f?n/12.92f:MathF.Pow((n+.055f)/1.055f,2.4f);
        return .2126f*Linear(c.r)+.7152f*Linear(c.g)+.0722f*Linear(c.b);
    }

    private void ColorWarnings(out bool dark,out bool lowContrast)
    {
        float primary=Luminance(View.Colors[0]);
        dark=primary<.025f;
        lowContrast=Math.Abs(primary-Luminance(View.Colors[1]))<.08f;
    }

    private float PaintHeight(float width,bool editable)
    {
        ColorWarnings(out bool dark,out bool contrast);
        float warning=(dark?Height(T("DarkWarning"),width-16)+4:0)+(contrast?Height(T("ContrastWarning"),width-16)+4:0);
        return 335+PresetToolsHeight+warning+(editable?0:Height(T("ReadOnly"),width-16)+12);
    }

    private void DrawPaint(Rect area,bool editable,ref Vector2 scroll)
    {
        RaceUI.Fill(area,RaceUI.Surface);
        float height=PaintHeight(area.width,editable);
        if(!RaceUI.Overflows(area,height)){scroll=default;PaintContents(area,editable);return;}
        height=PaintHeight(area.width-RaceUI.ScrollGutter,editable);
        float width=RaceUI.BeginScroll(area,ref scroll,height);
        try {PaintContents(new(0,0,width,height),editable);}
        finally {RaceUI.EndScroll(ref scroll);}
    }

    private void PaintContents(Rect area,bool editable)
    {
        RaceUI.Fill(area,RaceUI.Surface);
        RaceUI.Border(area,RaceUI.Rule);
        float x=area.x+6,w=area.width-12,y=area.y+5;
        var disabled=editable?RaceUI.Ink:RaceUI.Disabled;
        if(!editable)
        {
            float h=Height(T("ReadOnly"),w-4)+8;
            RaceUI.Fill(new(x,y,w,h),PreviewFrame);
            Wrapped(new(x+2,y+4,w-4,h-4),T("ReadOnly"),RaceUI.Ink);
            y+=h+4;
        }
        PaintSection(new(x,y,w,23),T("Pattern"));
        y+=28;
        float cell=(w-4)/2;
        for(int i=0;i<View.patternIds.Length;i++)
        {
            var pattern=new Rect(x+i%2*(cell+4),y+i/2*28,cell,24);
            bool selected=View.Pattern==i;
            if(Button(pattern,PatternName(View.patternIds[i]),!editable?RaceUI.Style.Disabled:selected?RaceUI.Style.On:RaceUI.Style.Default))
                Apply(EffectivePaint with{Pattern=View.patternIds[i]});
            if(selected) RaceUI.Border(pattern,editable?RaceUI.Accent:RaceUI.Disabled);
        }
        y+=112;
        PaintSection(new(x,y,w,23),T("Palette"));
        y+=25;
        float sharedWidth=Math.Min(Measure(T("PresetsShared"))+4,w*.5f);
        RaceUI.FitLabel(new(x,y,w-sharedWidth-4,17),T("Presets"),RaceUI.Muted,GameFont.Tiny);
        RaceUI.FitLabel(new(x+w-sharedWidth,y,sharedWidth,17),T("PresetsShared"),RaceUI.Muted,GameFont.Tiny,align:TextAnchor.MiddleRight);
        y+=19;
        float preset=(w-4*4)/LiveryColors.Slots;
        for(int i=0;i<LiveryColors.Slots;i++)
            Preset(new(x+i*(preset+4),y,preset,22),i,editable);
        y+=29;

        ColorWarnings(out bool dark,out bool contrast);
        float hexWidth=Measure("#FFFFFF",GameFont.Small)+14;
        for(int i=0;i<Channels.Length;i++,y+=28)
        {
            var row=new Rect(x,y,w,25);
            Mark(Layout,"row"+i,row);
            var swatch=new Rect(x+2,y+2,21,21);
            var hex=new Rect(x+w-hexWidth,y,hexWidth,25);
            var color=View.Colors[i];
            if(Mouse.IsOver(row) && editable) RaceUI.Fill(row,RaceUI.Hover);
            RaceUI.Fill(swatch,Swatch(color,editable));
            RaceUI.Border(swatch,RaceUI.FrameHud);
            RaceUI.FitLabel(new(x+30,y,w-hexWidth-50,25),T(Channels[i]),disabled);
            RaceUI.Fill(hex,RaceUI.Field);
            RaceUI.Border(hex,RaceUI.Rule);
            RaceUI.FitLabel(hex.ContractedBy(3),color,disabled,align:TextAnchor.MiddleCenter);
            if(i==0 && (dark||contrast) || i==1 && contrast)
                RaceUI.Tiny(new(hex.x-17,y,15,25),"!",RaceUI.Warn,TextAnchor.MiddleCenter);
            if(editable && Widgets.ButtonInvisible(row)) OpenPicker(i,T(Channels[i]),row);
        }
        y=PresetTools(x,y+2,w,editable);
        if(dark) y=Warning(x,y,w,T("DarkWarning"));
        if(contrast) Warning(x,y,w,T("ContrastWarning"));
    }

    const float PresetToolsHeight=48;

    // Overwrite / Reset / Randomize sit under the four colour rows, inside the palette section.
    // They act on the player presets or the window draft only; the footer Save still commits the livery.
    private float PresetTools(float x,float y,float w,bool editable)
    {
        bool chosen=selectedPreset>=0, modified=PresetModified;
        float unit=(w-2*4)/3;
        var overwrite=new Rect(x,y,unit,24);
        var reset=new Rect(x+unit+4,y,unit,24);
        var randomize=new Rect(x+2*(unit+4),y,unit,24);
        Mark(Layout,"overwrite",overwrite);Mark(Layout,"reset",reset);Mark(Layout,"randomize",randomize);
        string pick=T("PickSlot");
        if(Button(overwrite,T("Overwrite"),editable && chosen && modified?RaceUI.Style.Default:RaceUI.Style.Disabled,
            !editable?T("ReadOnlyShort"):chosen?T("OverwriteHelp"):pick)) OverwritePreset();
        if(Button(reset,T("ResetChanges"),editable && chosen && modified?RaceUI.Style.Default:RaceUI.Style.Disabled,
            !editable?T("ReadOnlyShort"):chosen?T("ResetHelp"):pick)) ResetPreset();
        if(Button(randomize,T("Randomize"),editable?RaceUI.Style.Default:RaceUI.Style.Disabled,
            editable?T("RandomizeHelp"):T("ReadOnlyShort"))) Randomize();
        y+=27;
        string status;
        Color ink=RaceUI.Muted;
        if(!editable) status="";
        else if(!chosen) status=pick;
        else if(Time.realtimeSinceStartup-presetSavedAt<2.5f && !modified) {status="RR_StudioPresetSaved".Translate(selectedPreset+1);ink=RaceUI.Accent;}
        else if(modified) {status="RR_StudioPresetModified".Translate(selectedPreset+1);ink=RaceUI.Warn;}
        else status="RR_StudioPresetMatch".Translate(selectedPreset+1);
        if(status.Length>0) RaceUI.FitLabel(new(x,y,w,17),status,ink,GameFont.Tiny);
        return y+21;
    }

    private void OpenPicker(int channel,string label,Rect row)
    {
        picker?.Close(false);
        // Position from the clicked row in screen GUI units, including scroll group offsets.
        var anchor=GUIUtility.GUIToScreenPoint(new Vector2(row.x,row.y));
        StudioPaint before=draft;
        picker=new StudioColorPicker(anchor,label,View.Colors[channel],hex=>ChangeColor(channel,hex),
            ()=>
            {
                if(!Editable) return;
                draft=before;
                LoadPaint();
            },()=>IsOpen && View!=null && Editable);
        Find.WindowStack.Add(picker);
    }

    static float Warning(float x,float y,float w,string text)
    {
        float height=Height(text,w-4)+4;
        Wrapped(new(x+2,y,w-4,height),text,RaceUI.Warn);
        return y+height;
    }

    static void PaintSection(Rect r,string title)
    {
        RaceUI.SectionBar(r,title);
        RaceUI.FitLabel(new(r.x+Measure(title)+11,r.y,r.width-Measure(title)-15,r.height),T("SavedWithPaint"),
            RaceUI.Muted,GameFont.Tiny,align:TextAnchor.MiddleRight);
    }

    private void Preset(Rect r,int slot,bool editable)
    {
        var colors=Prefs3D.StudioPreset(slot);
        bool selected=slot==selectedPreset;
        Mark(Layout,"slot"+slot,r);
        if(selected) RaceUI.Fill(r,editable?RaceUI.Accent:RaceUI.Disabled);
        var inlay=r.ContractedBy(selected?3:2);
        float width=inlay.width/4;
        for(int i=0;i<4;i++) RaceUI.Fill(new(inlay.x+i*width,inlay.y,width,inlay.height),Swatch(colors[i],editable));
        if(!selected) RaceUI.Border(r,editable && Mouse.IsOver(r)?RaceUI.Ink:RaceUI.FrameHud);
        if(selected && PresetModified)
        {
            // Small corner flag: the draft no longer matches this slot.
            var flag=new Rect(r.xMax-7,r.y,7,7);
            RaceUI.Fill(flag,RaceUI.Warn);
        }
        string initial="RR_Studio"+PresetNames[slot];
        TooltipHandler.TipRegion(r,"RR_StudioPresetTip".Translate(slot+1,initial.Translate())+"\n"+string.Join(" · ",colors));
        if(editable && Widgets.ButtonInvisible(r)) SelectPreset(slot);
    }

    private static Color Swatch(string hex,bool enabled)=>enabled?ShowroomRenderer.Parse(hex):Color.Lerp(ShowroomRenderer.Parse(hex),RaceUI.Panel,.51f);

    private float FooterHeight(Rect r)
    {
        float left=car==null?0:Math.Max(Measure(T("ResetTeam"),GameFont.Small),Measure(T("Inherit"),GameFont.Small))+20;
        float rest=Measure(T("Unsaved"))+Measure(T("Save"),GameFont.Small)+Measure("Cancel".Translate(),GameFont.Small)+76;
        return left+rest>r.width?62:44;
    }

    private void Footer(Rect rect)
    {
        float height=FooterHeight(rect);
        float y=rect.yMax-height, x=Gap;
        RaceUI.Fill(new(0,y,rect.width,height),RaceUI.TitleBar);
        RaceUI.Fill(new(0,y,rect.width,1),RaceUI.Rule);
        float saveWidth=Math.Min(rect.width*.4f,Math.Max(110,Measure(T("Save"),GameFont.Small)+20));
        float cancelWidth=Math.Min(rect.width*.25f,Math.Max(66,Measure("Cancel".Translate(),GameFont.Small)+20));
        float cancelX=rect.xMax-Gap-saveWidth-cancelWidth-6;
        float row=rect.yMax-39;
        if(car!=null && View!=null)
        {
            string text=T(draft==null?"Inherit":"ResetTeam");
            float width=Math.Min(cancelX-x-5,Measure(text,GameFont.Small)+20);
            if(Button(new(x,row,width,30),text,draft!=null && Editable?RaceUI.Style.Default:RaceUI.Style.Disabled))
            {
                draft=null;
                LoadPaint();
            }
            x+=width+Gap;
        }
        if(HasChanges)
        {
            var warning=height>44?new Rect(Gap,y+2,rect.width-Gap*2,19):new Rect(x,row,cancelX-x-4,30);
            RaceUI.FitLabel(warning,"●  "+T("Unsaved"),RaceUI.Warn,GameFont.Tiny);
        }
        if(Button(new(cancelX,row,cancelWidth,30),"Cancel".Translate())) Close();
        if(Button(new(rect.xMax-Gap-saveWidth,row,saveWidth,30),T("Save"),HasChanges && Editable && View!=null?RaceUI.Style.Primary:RaceUI.Style.Disabled))
            Save();
    }
}

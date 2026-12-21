using System;
using System.Globalization;
using System.Linq;
using RimRacing.Core;
using RimRacing.Showroom;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed partial class CarStudio : PitWallWindow
{
    internal static string T(string key)=>("RR_Studio"+key).Translate();
    internal static string PatternName(string id)
    {
        var key="RR_StudioPattern_"+id;
        return key.TryTranslate(out var label)?label.ToString():id;
    }

    static readonly string[] Models={"Sprint","Apex","Launch"};
    static readonly string[] Finishes={"Matte","Satin","Gloss"};
    static readonly string[] Channels={"Primary","Secondary","Accent","Trim"};
    static readonly string[] Tyres={"RR_Soft","RR_Medium","RR_Hard"};
    static readonly Compound[] Compounds={Compound.Soft,Compound.Medium,Compound.Hard};
    static readonly Color Overlay=new(.078f,.094f,.106f,.78f);
    static readonly Color PreviewFrame=TeamRegistry.Tint(0x6B4A24);
    const int Gap=8, CardHeight=78, PaletteWidth=426;

    GarageCar car;
    bool engineering;
    internal GarageCar SelectedCar=>car;
    internal bool EngineeringTab=>engineering;
    static bool PaintUnlocked=>RacingGarage.Researched(RacingGarage.WorkshopTech);
    Map map;
    TeamRegistry team;
    StudioPaint original, draft;
    StudioColorPicker picker;
    bool dragging, previewWings, autoRotate, expanded;
    internal override float HeaderStripeHeight=>expanded?0:base.HeaderStripeHeight;
    Vector2 screen;
    Vector2 paintScroll, contentScroll, engineeringScroll;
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

    internal CarStudio(GarageCar car=null,bool engineering=false)
    {
        this.car=car;
        this.engineering=engineering;
        doCloseX=false;draggable=true;closeOnClickedOutside=false;
    }

    public override Vector2 InitialSize=>new(Math.Min(1090,UI.screenWidth-12),Math.Min(680,UI.screenHeight-12));

    public override void PostOpen()
    {
        base.PostOpen();
        map=Find.CurrentMap;
        screen=new(UI.screenWidth,UI.screenHeight);
        team=TeamRegistry.Current;
        if(!PaintUnlocked){engineering=true;car??=FraOffice.Assets().FirstOrDefault();}
        SelectUpcomingTrack();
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
        int pattern=Math.Max(0,Array.IndexOf(View.patternIds,paint.Pattern));
        var colors=paint.Colors;
        View.PaintDirty|=View.Pattern!=pattern || !View.Colors.SequenceEqual(colors);
        View.Pattern=pattern;
        colors.CopyTo(View.Colors,0);
        View.Finish=paint.Finish;
        View.Dirty=true;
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
        original=draft;
        Close();
    }

    void Fail(Exception e)
    {
        expanded=false;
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
            draft=original;
            Close(false);
            return;
        }
        if(car!=null && View!=null && !previewWings && (View.Front!=car.Front || View.Rear!=car.Rear)){
            (View.Front,View.Rear)=(car.Front,car.Rear);View.Dirty=true;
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
        expanded=autoRotate=dragging=false;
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

    void HandlePointer(Rect bounds,Rect controls,Rect resize,Event e)
    {
        if(e.type==EventType.MouseDown && e.button==0 && bounds.Contains(e.mousePosition) &&
           !controls.Contains(e.mousePosition) && !resize.Contains(e.mousePosition))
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

    void ConfirmDiscard(Action accept){
        if(!HasChanges){accept();return;}
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(L("Discard"),accept,true));
    }

    public override bool OnCloseRequest(){
        if(!HasChanges)return base.OnCloseRequest();
        ConfirmDiscard(()=>{draft=original;Close();});
        return false;
    }

    void SelectCar(GarageCar next,bool openEngineering=false){
        if(car==next)return;
        ConfirmDiscard(()=>{
            if(next!=null && (!next.Spawned || next.Destroyed || next.Faction!=Faction.OfPlayer))return;
            picker?.Close(false);
            car=next;
            if(car==null)engineering=false;
            else if(openEngineering)engineering=true;
            original=draft=car==null?team.DefaultPaint:car.CustomPaint;
            selectedPreset=-1;presetSavedAt=-10;previewWings=dragging=false;
            paintScroll=engineeringScroll=contentScroll=default;
            if(View==null)return;
            SetChassis(car==null?Models[0]:StudioPaint.Model(car.Chassis.defName));
            LoadPaint();
        });
    }

    public override void DoWindowContents(Rect rect)
    {
        RaceUI.Fill(rect,RaceUI.Panel);
        var driver=PreviewDriver();
        if(View!=null){
            string helmet="#"+(driver?.TryGetComp<DriverCardCommand>()?.Helmet??0xedf1f5).ToString("X6");
            if(View.HelmetColor!=helmet){
                View.HelmetColor=helmet;
                if(View.Driver)View.Dirty=true;
            }
            // Reuse the camera and draft. Only the contents of this window change.
            if(expanded){
                DrawViewport(rect,driver);
                return;
            }
        }
        float titleX=RaceUI.WindowHeader(new(0,0,rect.width,40),null);
        var choice=new Rect(rect.width-Math.Min(258,rect.width*.36f)-41,5,Math.Min(258,rect.width*.36f),30);
        RaceUI.FitLabel(new(titleX,0,choice.x-titleX-6,40),T("CarTitle"),RaceUI.Ink,GameFont.Medium);
        if(Button(choice,(car?.VehicleName??team.Name)+" ▾")){
            var items=FraOffice.Assets().Select(c=>new FloatMenuOption(c.VehicleName,()=>SelectCar(c))).ToList();
            if(PaintUnlocked)items.Add(new FloatMenuOption(T("TeamTitle"),()=>SelectCar(null)));
            if(items.Count>0)Find.WindowStack.Add(new FloatMenu(items));
        }
        if(Widgets.CloseButtonFor(rect)){Close();return;}

        var body=new Rect(Gap,40+Gap,rect.width-Gap*2,rect.height-40-44-Gap*2);
        bool narrow=body.width<690;
        float panelWidth=narrow?body.width:Math.Min(PaletteWidth,body.width*.51f);
        var panel=new Rect(body.xMax-panelWidth,body.y,panelWidth,body.height);
        if(!narrow){
            var left=new Rect(body.x,body.y,panel.x-body.x-Gap,body.height);
            if(View!=null)DrawLeft(left,driver);
            else{
                RaceUI.FitLabel(new(left.x,left.y,left.width,30),error??T("Missing"),RaceUI.Warn);
                var legacy=car?.Graphic.MatSingle.mainTexture??ContentFinder<Texture2D>.Get("RimRacing/Sprint");
                GUI.DrawTexture(new Rect(left.x,left.y+34,left.width,left.height-34),legacy,ScaleMode.ScaleToFit);
            }
        }
        var paint=new Rect(panel.x,panel.y,panel.width*.43f,31);
        var tune=new Rect(paint.xMax,paint.y,panel.width-paint.width,31);
        if(PaintUnlocked && View!=null){
            if(RaceUI.Tab(paint,L("Paint"),!engineering))engineering=false;
        }else{
            RaceUI.Fill(paint,RaceUI.Surface);
            RaceUI.Tiny(paint,L("Paint"),RaceUI.Disabled,TextAnchor.MiddleCenter);
            TooltipHandler.TipRegion(paint,!PaintUnlocked?L("PaintLocked"):T("Missing"));
            engineering=true;
        }
        if(RaceUI.Tab(tune,L("Engineering"),engineering)){
            picker?.Close(false);
            if(car==null && FraOffice.Assets().FirstOrDefault() is {} first)SelectCar(first,true);
            else engineering=true;
        }
        panel.yMin+=35;
        if(narrow && View!=null){
            // Leave the controls usable even at extreme UI scale.
            float h=panel.height*.35f;
            DrawViewport(new(panel.x,panel.y,panel.width,h),driver);
            panel.yMin+=h+Gap;
        }
        if(engineering)DrawEngineering(panel);
        else if(View!=null)DrawPaint(panel,Editable,ref paintScroll);
        Footer(rect);
    }

    private void DrawLeft(Rect area,Pawn driver)
    {
        float cardsHeight=(area.width<394?2*CardHeight+Gap:CardHeight)+(car==null?0:92+Gap);
        float ideal=Math.Max(170,area.height-cardsHeight-Gap);
        if(ideal+cardsHeight+Gap<=area.height+.01f)
        {
            LeftContents(area,ideal,driver);
            return;
        }
        float width=area.width-RaceUI.ScrollGutter;
        float h=ideal;
        float height=h+Gap+(width<394?2*CardHeight+Gap:CardHeight)+(car==null?0:92+Gap);
        float used=RaceUI.BeginScroll(area,ref contentScroll,height);
        try {LeftContents(new(0,0,used,height),h,driver);}
        finally {RaceUI.EndScroll(ref contentScroll);}
    }

    private void LeftContents(Rect area,float height,Pawn driver)
    {
        var viewport=new Rect(area.x,area.y,area.width,height);
        DrawViewport(viewport,driver);
        if(View==null) return;
        float top=viewport.yMax+Gap;
        bool stacked=area.width<394;
        float column=stacked?area.width:(area.width-Gap)/2;
        Configuration(new(area.x,top,column,CardHeight));
        RacePreview(new(stacked?area.x:area.x+column+Gap,stacked?top+CardHeight+Gap:top,column,CardHeight),driver);
        if(car!=null)Performance(new(area.x,top+(stacked?2:1)*(CardHeight+Gap),area.width,92),car);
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
        var resize=new Rect(bounds.xMax-40,bounds.yMax-40,32,32);
        Mark(Layout,"expand",resize);
        var tunnel=new Rect(reset.xMax-132,reset.yMax+7,132,30);
        var brake=new Rect(tunnel.x-91,tunnel.y,86,30);
        HandlePointer(bounds,Rect.MinMaxRect(expanded?Math.Min(brake.x,smoothRect.x):smoothRect.x,reset.y,reset.xMax,
            expanded?tunnel.yMax:reset.yMax),resize,Event.current);
        if(Event.current.type==EventType.Repaint)
        {
            try
            {
                v.SizeTarget(bounds.width*Prefs.UIScale,bounds.width/bounds.height);
                v.StepTunnel();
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

        if(expanded){
            Mark(Layout,"tunnel",tunnel);
            if(Segment(tunnel,T(v.Tunnel?"StopTunnel":"Tunnel"),v.Tunnel,tip:T("TunnelTip")))v.ToggleTunnel();
            if(v.Tunnel){
                Mark(Layout,"brake",brake);
                if(Segment(brake,T("Brake"),v.Braking,RaceUI.Warn))v.Brake();
            }
        }
        float chipWidth=smoothRect.x-bounds.x-14;
        string model=v.Chassis.ToUpperInvariant();
        string modelParts=$"{model} · {WingName(true,v.Front)} · {WingName(false,v.Rear)}";
        if(chipWidth>=Measure(model)+10)
            Chip(new(bounds.x+8,bounds.y+8,chipWidth,22),Measure(modelParts)+10<=chipWidth?modelParts:model,RaceUI.Muted);
        if(previewWings)
            Chip(new(bounds.x+8,bounds.y+33,expanded?brake.x-bounds.x-16:bounds.width-16,20),
                "RR_StudioWingPreviewTag".Translate(WingName(true,v.Front),WingName(false,v.Rear)),RaceUI.Warn);
        Chip(new(bounds.x+8,bounds.yMax-27,bounds.width-56,19),T("Hint"),RaceUI.Muted);
        if(ExpandButton(resize,expanded)){
            if(v.Tunnel)v.ToggleTunnel();
            expanded=!expanded;
            dragging=false;
        }
    }

    static bool ExpandButton(Rect r,bool inward)
    {
        if(Event.current.type==EventType.Repaint){
            bool over=Mouse.IsOver(r);
            RaceUI.Fill(r,over?RaceUI.Hover:Overlay);
            RaceUI.Border(r,over?RaceUI.Accent:RaceUI.Frame);
            var ink=over?RaceUI.Accent:RaceUI.Ink;
            // Four mirrored corner strokes. Reverse the elbows when the preview fills the window.
            for(int sx=-1;sx<=1;sx+=2)
            for(int sy=-1;sy<=1;sy+=2){
                float x=r.center.x+(sx<0?-9:2),y=r.center.y+(sy<0?-9:2);
                RaceUI.Fill(new(x,y+((sy>0)^inward?5:0),7,2),ink);
                RaceUI.Fill(new(x+((sx>0)^inward?5:0),y,2,7),ink);
            }
        }
        return Widgets.ButtonInvisible(r);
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
        if(previewWings){
            foreach(bool front in new[]{true,false}){
                int current=front?v.Front:v.Rear;
                var r=new Rect(front?x:x+w/2+1,y,w/2-1,21);
                if(Segment(r,WingName(front,current),true,PreviewFrame)){
                    var options=(front?GarageCar.FrontParts:GarageCar.RearParts).Select((id,index)=>
                        new FloatMenuOption(GarageCar.Material(id).LabelCap,()=>{
                            if(front)v.Front=index+1;else v.Rear=index+1;
                            v.Dirty=true;
                        })).ToList();
                    Find.WindowStack.Add(new FloatMenu(options));
                }
            }
        }else if(car==null){
            float modelWidth=(w-6)/3;
            for(int i=0;i<Models.Length;i++)
                if(Segment(new(x+i*(modelWidth+3),y,modelWidth,21),Models[i],v.Chassis==Models[i]))SetChassis(Models[i]);
        }else{
            var (front,rear)=Wings(v.Chassis);
            string real=WingName(true,front)+" · "+WingName(false,rear);
            RaceUI.FitLabel(new(x,y,w,21),real,RaceUI.Ink,GameFont.Tiny);
        }
        if(Segment(new(x,y+24,w,22),(previewWings?"✓  ":"")+T("WingPreview"),previewWings,previewWings?PreviewFrame:null,tip:T("WingPreviewHelp"))){
            previewWings=!previewWings;
            if(!previewWings)(v.Front,v.Rear)=Wings(v.Chassis);
            v.Dirty=true;
        }
    }

    void ProfileLink(Rect link){
        if(!SmallLink(link,T(car==null?"TeamLink":"CarLink")))return;
        if(car!=null)RaceWindows.OpenCar(car);
        else if(Find.WindowStack.WindowOfType<TeamOffice>() is {} office)
            Find.WindowStack.Notify_ClickedInsideWindow(office);
        else Find.WindowStack.Add(new TeamOffice(map.GetComponent<RaceManager>()){layer=layer});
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
        float x=area.x+6,w=area.width-12,y=area.y+25;
        RaceUI.Tiny(new(x,area.y+1,w-2,21),T("PreviewOnly"),RaceUI.Muted,TextAnchor.MiddleRight);
        string helmet=T("ShowHelmet");
        float unit=Math.Min(w*.43f,Math.Max(w*.29f,Measure(helmet)+14));
        float tyreWidth=(w-unit-9)/3;
        var names=Tyres.Select(k=>k.Translate().ToString()).ToArray();
        bool compact=names.Max(n=>Measure(n))+22>tyreWidth;
        for(int i=0;i<names.Length;i++){
            var tire=new Rect(x+i*(tyreWidth+3),y,tyreWidth,22);
            Mark(Layout,"tyre"+i,tire);
            bool clicked=Segment(tire,compact?"":names[i],v.Compound==i,tyre:compact?null:Compounds[i],tip:names[i]);
            if(compact)RaceUI.TyreRing(new(tire.center.x-8,tire.y,16,tire.height),Compounds[i],14);
            if(clicked){v.Compound=i;v.Dirty=true;}
        }
        var toggle=new Rect(x+w-unit,y,unit,22);
        Mark(Layout,"helmet",toggle);
        if(Segment(toggle,helmet,v.Driver)){v.Driver=!v.Driver;v.Dirty=true;}
        var source=new Rect(x,y+24,w,22);
        if(driver==null)RaceUI.TinyFit(source,T("HelmetDefault"),RaceUI.Muted);
        else if(SmallLink(source,T("HelmetLink")))RaceWindows.OpenDriver(driver);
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

    private float PatternHeight=>28*((View.patternIds.Length+1)/2);

    private float PaintHeight(float width,bool editable)
    {
        ColorWarnings(out bool dark,out bool contrast);
        float warning=(dark?Height(T("DarkWarning"),width-16)+4:0)+(contrast?Height(T("ContrastWarning"),width-16)+4:0);
        return 223+PatternHeight+FinishHeight+PresetToolsHeight+(car==null?0:35)+warning+(editable?0:Height(T("ReadOnly"),width-16)+12);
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
        if(car!=null){
            if(Button(new(x,y,w,30),T("ResetTeam"),editable && draft!=null?RaceUI.Style.Default:RaceUI.Style.Disabled,L("ResetHint")))
                Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(L("ResetConfirm"),()=>{
                    if(!Editable || View==null)return;
                    draft=null;selectedPreset=-1;LoadPaint();
                }));
            y+=35;
        }
        PaintSection(new(x,y,w,23),T("Pattern"));
        y+=28;
        float cell=(w-4)/2;
        for(int i=0;i<View.patternIds.Length;i++)
        {
            var pattern=new Rect(x+i%2*(cell+4),y+i/2*28,cell,24);
            Mark(Layout,"pattern"+i,pattern);
            bool selected=View.Pattern==i;
            if(Button(pattern,PatternName(View.patternIds[i]),!editable?RaceUI.Style.Disabled:selected?RaceUI.Style.On:RaceUI.Style.Default))
                Apply(EffectivePaint with{Pattern=View.patternIds[i]});
            if(selected) RaceUI.Border(pattern,editable?RaceUI.Accent:RaceUI.Disabled);
        }
        y+=PatternHeight;
        FinishRow(x,y,w,editable);
        y+=FinishHeight;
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

    const float FinishHeight=34;
    private void FinishRow(float x,float y,float width,bool editable)
    {
        float title=Math.Min(width*.25f,Measure(T("Finish"))+14);
        RaceUI.FitLabel(new(x,y,title,26),T("Finish"),RaceUI.Muted,GameFont.Tiny);
        float cell=(width-title-8)/3;
        for(int i=0;i<Finishes.Length;i++){
            var item=new Rect(x+title+(cell+4)*i,y,cell,26);
            Mark(Layout,"finish"+i,item);
            bool current=(int)View.Finish==i;
            if(Button(item,T(Finishes[i]),!editable?RaceUI.Style.Disabled:current?RaceUI.Style.On:RaceUI.Style.Default,T("FinishHint")))
                Apply(EffectivePaint with{Finish=(PaintFinish)i});
            if(current)RaceUI.Border(item,editable?RaceUI.Accent:RaceUI.Disabled);
        }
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

    private void Footer(Rect rect)
    {
        float y=rect.yMax-44,row=y+5;
        RaceUI.Fill(new(0,y,rect.width,44),RaceUI.TitleBar);
        RaceUI.Fill(new(0,y,rect.width,1),RaceUI.Rule);
        bool save=!engineering || HasChanges;
        float saveWidth=save?Math.Min(rect.width*.35f,Math.Max(110,Measure(T("Save"),GameFont.Small)+20)):0;
        string exit=HasChanges?"Cancel".Translate():"Close".Translate();
        float cancelWidth=Math.Max(78,Measure(exit,GameFont.Small)+20);
        float cancelX=rect.xMax-Gap-saveWidth-cancelWidth-(save?6:0);
        string state=HasChanges?"●  "+T("Unsaved"):engineering?L(car?.AutoTune==true?"AutoWarning":"TuneHelp"):T(car==null?"TeamDefault":draft==null?"Inherit":"Individual");
        float linkWidth=Math.Min(cancelX*.45f,Measure(T(car==null?"TeamLink":"CarLink"))+12);
        var link=new Rect(Gap,row,linkWidth,30);
        Mark(Layout,"profile",link);
        ProfileLink(link);
        RaceUI.TinyFit(new(link.xMax+Gap,row,cancelX-link.xMax-Gap*2,30),state,HasChanges?RaceUI.Warn:RaceUI.Muted);
        if(Button(new(cancelX,row,cancelWidth,30),exit))Close();
        if(save && Button(new(rect.xMax-Gap-saveWidth,row,saveWidth,30),T("Save"),HasChanges && Editable && View!=null?RaceUI.Style.Primary:RaceUI.Style.Disabled))
            Save();
    }
}

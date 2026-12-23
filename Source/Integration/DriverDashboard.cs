using System;
using System.Linq;
using UnityEngine;
using Verse;
using RimRacing.Core;
namespace RimRacing.Integration;

// The steering wheel of the chosen car above the race control bar. Controls for the view are on its left, the team radio
// is on its right (DashboardRadio.cs). It only reads the race; orders go through PitStrategy and RaceWeekend.
internal sealed partial class DriverDashboard:PitWallWindow {
    internal override bool IsHud=>true;
    internal override float HeaderStripeHeight=>0;
    readonly RaceManager manager;
    readonly PitStrategy strategy;
    readonly RaceWeekend weekend;
    readonly PackRace initialRace;
    readonly bool spectator;
    int selected,rank,rankTick=-100;
    bool following,fastest;
    TimedLap last,best;
    RaceEntry ahead;
    PackRace rankedRace;
    Vector3 cameraTarget;
    internal static string T(string key)=>("RR_Dash"+key).Translate();
    internal DriverDashboard(RaceManager manager){
        this.manager=manager;weekend=manager.Weekend;initialRace=manager.Pack;strategy=new(manager,weekend);
        spectator=weekend!=null && !weekend.Data.Seats.Any(strategy.OwnSeat);
        selected=Identity(Choices()[0]);draggable=true;doCloseX=false;forcePause=false;
        drawShadow=doWindowBackground=false;focusWhenOpened=false;
        absorbInputAroundWindow=false;preventCameraMotion=false;layer=WindowLayer.GameUI;
    }
    internal bool Displays(RaceManager m)=>manager==m && manager.Weekend==weekend && (weekend!=null || initialRace==m.Pack);
    internal static int Identity(RaceEntry c)=>c.Driver?.Profile.Id??c.Id;
    RaceEntry[] Choices(){
        var all=manager.Pack.Cars;
        if(spectator)return all;
        var home=all.Where(c=>weekend?.Data.Seats[c.Id].TeamId==ColonyTeam.Id).ToArray();
        return home.Length==0?all:home;
    }
    RaceEntry Following(){var choices=Choices();return choices[(Array.FindIndex(choices,c=>Identity(c)==selected)+1)%choices.Length];}
    internal int Selected=>selected;
    internal void Next(){
        var c=Following();Select(c);
        if(cockpit)CockpitView.Ride?.Invoke(manager,c);
    }
    internal void Select(RaceEntry c){
        if(Identity(c)!=selected){picking=false;say=default;}
        selected=Identity(c);rankTick=-100;nextFace=0;if(following)Locate();
    }
    RaceEntry Subject=>manager.Pack?.Cars.FirstOrDefault(c=>Identity(c)==selected);
    internal int OnScreen=>Subject?.Id??-1;
    Vector3 WorldPosition(RaceEntry car){
        var p=manager.RenderPose(car).P;
        return new(manager.RaceOrigin.x+(float)p.X,0,manager.RaceOrigin.z+(float)p.Z);
    }
    internal void Locate(){
        if(manager.map!=Find.CurrentMap || Subject is not {} car)return;
        cameraTarget=WorldPosition(car);Aim();
    }
    void Aim()=>Find.CameraDriver.JumpToCurrentMapLoc(cameraTarget+ViewShift);
    // While the wheel covers the middle of the screen, the followed car sits in the free ground above it.
    internal Vector3 ViewShift{get{
        float mid=UI.screenWidth/2f,half=UI.screenHeight/2f;
        if(cockpit || mid<windowRect.xMin || mid>windowRect.xMax || windowRect.center.y<half)return Vector3.zero;
        float room=windowRect.y-65*shape.Scale;if(room<90)room=windowRect.y;
        float y=Mathf.Clamp(room*.7f,Mathf.Min(24,half),half);
        return new(0,0,-(half-y)/Find.CameraDriver.CellSizePixels);
    }}
    internal void ToggleFollow(){following=!following;if(following)Locate();}

    // ---- layout, in units of a wheel at 100% ----
    const float Wide=692,Tall=250,Centre=346,FoldedWheel=.72f,FoldedWide=317,FoldedTall=180;
    internal const float NeedWide=Wide,NeedTall=315;
    struct Shape:IEquatable<Shape>{
        internal float Scale;internal bool Folded,Radio,Cockpit;
        internal readonly bool Small=>Folded || Scale<.9f;
        internal readonly Vector2 Size=>Scale*(Cockpit?Folded?new Vector2(440,25):new(112,Tall):Folded?new(FoldedWide,FoldedTall):new(Radio?Wide:580-14,Tall));
        internal readonly float Middle=>Scale*(Folded?FoldedWide/2:Centre);   // of the wheel, from the left of the window
        public readonly bool Equals(Shape o)=>Scale==o.Scale && Folded==o.Folded && Radio==o.Radio && Cockpit==o.Cockpit;
    }
    Shape shape;
    bool folded,cockpit,moved;
    Rect placed;Vector2 screen;
    // The size asked for, or the largest that fits this screen.
    internal static float Limit(float wanted)=>Mathf.Min(wanted,(UI.screenWidth-16)/NeedWide,(UI.screenHeight-43)/NeedTall);
    Shape Wanted(){
        float wanted=RimRacingMod.WheelScale,scale=Limit(wanted);bool small=scale<.75f;
        if(small)scale=Mathf.Min(wanted,(UI.screenWidth-16)/FoldedWide,(UI.screenHeight-43)/(FoldedTall+65));
        return new(){Scale=scale,Folded=folded || small,Radio=weekend!=null && !spectator,Cockpit=cockpit};
    }
    public override Vector2 InitialSize{get{if(shape.Scale==0)shape=Wanted();return shape.Size;}}
    Rect Home(Shape s){
        var size=s.Size;
        if(s.Cockpit){
            // Beside the wheel of the 3D view, whose size follows the height of the screen.
            if(s.Folded)return new((UI.screenWidth-size.x)/2,CockpitTop,size.x,size.y);
            float x=UI.screenWidth/2f-CockpitHalf-size.x;
            return new(Mathf.Max(4,x),Bottom(new(x,0,2*(UI.screenWidth/2f-x),size.y)),size.x,size.y);
        }
        var area=RaceControlBar.ReportArea;
        float middle=UI.screenWidth/2f,left=s.Middle,right=size.x-s.Middle;
        if(area.width>=size.x)middle=Mathf.Clamp(middle,area.xMin+left,area.xMax-right);
        var home=new Rect(middle-left,0,size.x,size.y);home.y=Bottom(home);
        return home;
    }
    static float Bottom(Rect r){
        float y=UI.screenHeight-50-r.height;
        if(Find.WindowStack.WindowOfType<RaceControlBar>()?.windowRect is {} bar && bar.xMax>r.xMin && bar.xMin<r.xMax && bar.yMax>y && bar.yMin<UI.screenHeight-43 && bar.yMin-7-r.height>=0)
            y=bar.yMin-7-r.height;
        return y;
    }
    static float CockpitHalf=>UI.screenHeight*.3556f+14;
    const float CockpitTop=182;   // under the camera buttons of the 3D view
    protected override void SetInitialSizeAndPosition(){shape=Wanted();moved=false;Put(Home(shape));}
    void Put(Rect r){
        r.x=Mathf.Round(Mathf.Clamp(r.x,0,Mathf.Max(0,UI.screenWidth-r.width)));
        r.y=Mathf.Round(Mathf.Clamp(r.y,0,Mathf.Max(0,UI.screenHeight-r.height)));
        placed=windowRect=r;screen=new(UI.screenWidth,UI.screenHeight);
    }
    void Arrange(){
        if(windowRect.position!=placed.position)moved=true;
        var next=Wanted();
        if(!moved || cockpit || shape.Cockpit){
            // Until the player drags it, the window keeps clear of the race control bar.
            if(next.Cockpit!=shape.Cockpit)moved=false;
            shape=next;draggable=!cockpit;Put(Home(shape));return;
        }
        if(next.Equals(shape) && screen==new Vector2(UI.screenWidth,UI.screenHeight) && windowRect==placed)return;
        // The bottom centre of the wheel stays where the player put it.
        float middle=windowRect.x+shape.Middle,bottom=windowRect.yMax;
        shape=next;var size=shape.Size;
        Put(new(middle-shape.Middle,bottom-size.y,size.x,size.y));
    }
    // Where the wheel was before it was folded or opened, and where that put it. Unless the player has dragged it since,
    // it goes back to exactly there. A click moves the window by a pixel or two, which is not a drag.
    (Rect From,Rect To,bool Moved,float Scale)? way;
    internal void Fold(bool on){
        if(on==folded)return;
        var from=windowRect;bool was=moved || (windowRect.position-placed.position).magnitude>=ClickRoom;
        var back=way is {} w && screen==new Vector2(UI.screenWidth,UI.screenHeight) && w.Scale==shape.Scale && (windowRect.position-w.To.position).magnitude<ClickRoom?way:null;
        if(!was)windowRect.position=placed.position;
        folded=on;picking=false;Arrange();
        if(back is {} b && !cockpit && shape.Size==b.From.size && shape.Folded==on){Put(b.From);moved=b.Moved;}
        way=cockpit?null:(from,windowRect,was,shape.Scale);
        if(following)Locate();
    }
    const float ClickRoom=4;
    // Clicks wait for the next update: the game sets the window back to its old place after drawing it.
    bool? wish;

    public override void PreOpen(){base.PreOpen();folded=false;(manager.Radio??=new(manager)).Listener=this;}
    public override void PostClose(){
        base.PostClose();face.Dispose();
        if(manager.Radio?.Listener==this)manager.Radio.Listener=null;
    }
    public override void WindowUpdate(){
        base.WindowUpdate();
        if(manager.map!=Find.CurrentMap || manager.Pack==null || manager.Weekend!=weekend || weekend==null && manager.Pack!=initialRace){Close();return;}
        var ridden=CockpitView.Riding?.Invoke(manager);
        cockpit=ridden!=null;
        // The camera went to another car: show that one.
        if(ridden!=null && ridden!=lastRidden)Select(ridden);
        lastRidden=ridden;
        if(wish is {} fold){wish=null;Fold(fold);}
        Arrange();
        if(Subject is not {} car)return;
        if(following){
            // Follow the rendered car between map cells, preserving the player's zoom.
            float blend=1f-Mathf.Exp(-24f*Time.unscaledDeltaTime);
            cameraTarget=Vector3.Lerp(cameraTarget,WorldPosition(car),blend);
            Aim();
        }
        if(manager.TryTelemetry(car.Id,out var t))Refresh(car,t);
    }
    RaceEntry lastRidden;

    // ---- what the wheel shows ----
    readonly WheelFace face=new();
    PackRace facedRace;
    int nextFace;
    float faceAfter;
    bool speedScale;
    float turn;
    internal string Says=>face.Says;
    internal float Turn=>turn;
    internal Texture Display=>face.Target;
    bool Own(RaceEntry c)=>weekend!=null && strategy.OwnSeat(weekend.Data.Seats[c.Id]);
    void Refresh(RaceEntry c,CarTelemetry t){
        var race=manager.Pack;
        if(rankedRace!=race || rankTick>race.Ticks || race.Ticks-rankTick>=10){
            rankTick=race.Ticks;rankedRace=race;
            var order=(weekend?.Order()??race.Order()).ToArray();
            rank=Array.FindIndex(order,a=>a.Id==c.Id)+1;ahead=rank>1?order[rank-2]:null;
            var seat=weekend?.Data.Seats[c.Id];
            bool qualifying=weekend?.IsQualifying==true;
            last=(qualifying?seat?.Qualifying:seat?.Race)?.LastOrDefault();best=seat?.Best(qualifying);
            fastest=best!=null && weekend.Data.Seats.All(s=>!(s.Best(qualifying)?.Seconds<best.Seconds));
        }
        // Same proportions as the wheel in the 3D cockpit. The clock of the race moves it, so it rests while paused.
        if(!RimRacingMod.Audio.WheelTurns)turn=0;
        else if(!Find.TickManager.Paused){
            float aim=Mathf.Clamp(Mathf.Atan((float)t.Inputs.Curvature*2.05f)*Mathf.Rad2Deg*.84f*.7f,-12,12);
            turn+=(aim-turn)*(1-Mathf.Exp(-Time.unscaledDeltaTime/.09f));
        }
        if(cockpit)return;
        float width=WheelFace.Width*Unit*(shape.Folded?FoldedWheel:1)*Prefs.UIScale;
        bool resized=face.Target==null || face.Target.width!=WheelFace.Texels(width);
        // Every fourth step, like the wheel in the cockpit, but no more than 25 times a second when time runs fast.
        int now=manager.ShownTicks;   // goes on during the cool-down lap
        bool due=now>=nextFace && Time.realtimeSinceStartup>=faceAfter || now<nextFace-4;
        if(facedRace==race && !resized && !due && speedScale==RimRacingMod.RealisticSpeed && stamp==Stamp(c))return;
        facedRace=race;nextFace=now+4;faceAfter=Time.realtimeSinceStartup+.04f;speedScale=RimRacingMod.RealisticSpeed;stamp=Stamp(c);
        face.Draw(race,c,t,rank,Read(c,t),width);
    }
    // An order given while the game is paused shows at once.
    (int,PitPhase,Compound,bool,StintPace,bool) stamp;
    (int,PitPhase,Compound,bool,StintPace,bool) Stamp(RaceEntry c)=>(c.Id,c.Pit,c.TargetTyre,c.HoldPace,c.PaceMode,shape.Small);
    static readonly Color Dark=TeamRegistry.Tint(0x0C1116);
    WheelFace.State Read(RaceEntry c,CarTelemetry t){
        var s=new WheelFace.State{Simple=shape.Small};
        if(ahead==null)s.Gap="LEAD";
        else{
            bool q=weekend?.IsQualifying==true;var front=q?weekend.Data.Seats[ahead.Id].Best(true):null;
            s.Gap=q?best!=null && front!=null?$"+{best.Seconds-front.Seconds:F2}":"--":
                StandingsWindow.Gap(manager.Pack,c,ahead,false);
            if(s.Gap=="—")s.Gap="--";
            s.To="TO P"+(rank-1);
        }
        void Tag(string text,Color back,Color ink,bool flag=false){s.Tag=text;s.TagBack=back;s.TagInk=ink;if(flag)s.Flag=back;}
        if(t.State==MotorState.Red)Tag("RED",StrokeCanvas.Red,Dark,true);
        else if(c.Pit>PitPhase.Requested)Tag("PIT",StrokeCanvas.Yellow,Dark,true);
        else if(Own(c) && c.Pit==PitPhase.Requested)Tag("BOX",RaceUI.Warn,Dark);
        else if(c.BlueFor!=0)Tag("BLUE",StrokeCanvas.Blue,Dark,true);
        else if(Own(c) && weekend.Data.Phase==WeekendPhase.Race){
            if(!c.HoldPace)Tag("AUTO",TeamRegistry.Tint(0x1F2C30),StrokeCanvas.Dim);
            else if(c.PaceMode==StintPace.Push)Tag("PUSH",StrokeCanvas.Red,Color.white);
            else if(c.PaceMode==StintPace.Conserve)Tag("SAVE",TeamRegistry.Tint(0x1E4A3C),StrokeCanvas.Green);
            else Tag("NORMAL",TeamRegistry.Tint(0x1F3A5C),StrokeCanvas.Ink);
        }
        return s;
    }

    // ---- drawing ----
    float S=>shape.Scale;
    float Unit=>S*440/1320*6.55f;   // one modelling unit of the wheel in the full window
    Rect At(float x,float y,float w,float h)=>new(x*S,y*S,w*S,h*S);
    static Texture2D Shell=>ContentFinder<Texture2D>.Get("RimRacing/UI/Wheel");
    // The turned corners reach past the window, and a window cuts off what it draws outside itself. This runs before the
    // windows and is not cut off; DoWindowContents draws the same wheel again, so that it lies above the windows behind.
    public override void ExtraOnGUI(){
        base.ExtraOnGUI();
        if(Subject is not {} c)return;
        if(!cockpit && Event.current.type==EventType.Repaint)Wheel(windowRect.position,null);
        DrawRadio(c);
        if(cockpit)CockpitParts(c);
    }
    void Wheel(Vector2 at,RaceEntry lit){
        float k=Unit*(shape.Folded?FoldedWheel:1),w=k*1320/6.55f;
        var pivot=at+(shape.Folded?new Vector2(FoldedWide/2*S,(33+102*FoldedWheel)*S):new(Centre*S,135*S));
        var zero=pivot-new Vector2(0,(102-277.6f/3)*k/2.18333f);   // the origin of the model
        var matrix=GUI.matrix;var colour=GUI.color;
        try{
            GUI.color=Color.white;
            UI.RotateAroundPivot(-turn,pivot);
            GUI.DrawTexture(new(zero.x-660/6.55f*k,zero.y-277.6f/6.55f*k,w,w*612/1320),Shell);
            if(face.Target!=null)
                GUI.DrawTexture(new(zero.x+WheelFace.Left*k,zero.y-(WheelFace.Bottom+WheelFace.Height)*k,WheelFace.Width*k,WheelFace.Height*k),face.Target);
            if(lit!=null)foreach(var cap in Caps){
                float glow=Glow(cap,lit);if(glow<=0)continue;
                float r=cap.Radius+4.5f;var ink=cap.Tint;ink.a=glow;GUI.color=ink;
                GUI.DrawTexture(new(zero.x+(cap.X-r)*k,zero.y-(cap.Y+r)*k,2*r*k,2*r*k),DashParts.Halo);
            }
        }finally{GUI.matrix=matrix;GUI.color=colour;}
    }
    // The window has no frame of its own.
    protected override void LateWindowOnGUI(Rect rect){}
    Vector2 pressed;
    public override void DoWindowContents(Rect r){
        var ev=Event.current;
        if(ev.type==EventType.Layout || Subject is not {} c)return;   // nothing here uses automatic layout
        if(cockpit){
            if(!shape.Folded){Controls(c,Vector2.zero);return;}
            InfoBar(c,new(0,0,r.width,r.height));
        }else{
            if(ev.type==EventType.Repaint)Wheel(Vector2.zero,c);
            if(!shape.Folded){
                InfoBar(c,At(126,0,440,25));Controls(c,Vector2.zero);
                if(shape.Radio)Orders(c,new(580*S,0));
                TooltipHandler.TipRegion(At(126,33,440,204),new TipSignal(()=>Details(c),0x52570010));
            }else{
                InfoBar(c,At(0,0,FoldedWide,25));
                TooltipHandler.TipRegion(At(0,33,FoldedWide,FoldedTall-33),new TipSignal(()=>Limit(RimRacingMod.WheelScale)<.75f?Details(c):T("Expand")+"\n\n"+Details(c),0x52570010));
            }
        }
        if(!shape.Folded)return;
        // A click opens it again, a drag moves it.
        if(ev.type==EventType.MouseDown && ev.button==0)pressed=UI.MousePositionOnUIInverted;
        else if(ev.rawType==EventType.MouseUp && ev.button==0 && pressed!=default){
            if((UI.MousePositionOnUIInverted-pressed).magnitude<ClickRoom)wish=false;
            pressed=default;
        }
    }
    string Details(RaceEntry c){
        var race=manager.Pack;var seat=weekend?.Data.Seats[c.Id];
        string text=Name(c)+" · "+(seat?.TeamName??race.Models[c.Model].Id);
        if(c.Tyre is {} tyre){
            text+="\n"+("RR_"+tyre.Compound).Translate()+" · "+TyreStrategyWindow.Condition(tyre,race);
            if(race.Version>=SimulationVersion.GrandPrix)text+="\n"+"RR9_Age".Translate(Math.Max(0,c.Laps-tyre.FittedLap));
            text+="\n"+"RR9_Stops".Translate(c.PitStops);
        }
        return text;
    }
    string Name(RaceEntry c)=>c.Driver==null?"#"+(c.Id+1):manager.DriverName(Identity(c));
    void InfoBar(RaceEntry c,Rect r){
        var race=manager.Pack;
        RaceUI.Fill(r,DashParts.Strip);RaceUI.Fill(new(r.x,r.y,4*S,r.height),StandingsWindow.TeamColor(race,c,weekend));
        int small=DashParts.Size(12,S),big=DashParts.Size(14,S);float pad=8*S;
        var close=new Rect(r.xMax-19*S,r.y,19*S,r.height);
        DashParts.Text(close,"×",Mouse.IsOver(close)?RaceUI.Ink:RaceUI.Muted,big,TextAnchor.MiddleCenter);
        float left=r.x+4*S+pad,right=close.x-2*S;
        // Only over the 3D view, and in the cockpit the camera's own buttons are there anyway.
        if(!cockpit && CockpitView.Bar?.Invoke(manager) is {} shown){
            string label=T("Onboard");float w=DashParts.Measure(label,small)+12*S;
            var b=new Rect(right-w,r.y+3*S,w,r.height-6*S);right=b.x-pad;
            bool over=Mouse.IsOver(b);
            RaceUI.Fill(b,shown?RaceUI.Selected:over?RaceUI.Hover:RaceUI.Control);RaceUI.Border(b,shown?RaceUI.Accent:over?RaceUI.FrameFocus:RaceUI.Frame);
            DashParts.Text(b,label,shown?RaceUI.Accent:RaceUI.Ink,small,TextAnchor.MiddleCenter);
            TooltipHandler.TipRegion(b,T(shown?"OnboardHide":"OnboardShow"));
            if(Widgets.ButtonInvisible(b))CockpitView.ToggleBar(manager,c);
        }
        if(!shape.Folded || cockpit){
            double? delta=last?.Valid==true && best!=null?last.Seconds-best.Seconds:null;
            void Cell(string text,Color ink,float gap){
                float w=DashParts.Measure(text,small);right-=w;
                DashParts.Text(new(right,r.y,w+2,r.height),text,ink,small,TextAnchor.MiddleLeft);right-=gap;
            }
            if(delta is {} d)Cell(d.ToString("+0.000;-0.000;0.000"),d<=0?RaceUI.Good:RaceUI.Bad,pad);
            Cell(best?.Seconds.ToString("F3")??"—",fastest?RaceUI.Purple:RaceUI.Ink,3*S);Cell(T("Best"),RaceUI.Muted,pad);
            Cell(last?.Seconds.ToString("F3")??"—",last?.Valid==false?RaceUI.Bad:RaceUI.Ink,3*S);Cell(T("Last"),RaceUI.Muted,pad);
            TooltipHandler.TipRegion(new Rect(right,r.y,close.x-right,r.height),T("LapDelta"));
        }
        string name=Name(c);float need=DashParts.Measure(name,big,true),room=right-left;
        DashParts.Text(new(left,r.y,Mathf.Min(need+2,room),r.height),name,RaceUI.Ink,big,TextAnchor.MiddleLeft,true);
        left+=need+pad;
        if(!(S<.9f) && right-left>40*S){
            var spec=race.Models[c.Model];var model=DefDatabase<RacingCarDef>.GetNamedSilentFail(spec.Id);
            string team=(weekend?.Data.Seats[c.Id].TeamCode??spec.Id)+" · "+(model?.LabelCap.ToString()??spec.Id);
            DashParts.Text(new(left,r.y,right-left,r.height),team,RaceUI.Muted,small,TextAnchor.MiddleLeft);
        }
        if(Widgets.ButtonInvisible(close))Close();
    }
}

// The 3D view tells the dashboard that the player sits in a car, where another wheel is already in sight.
public static class CockpitView {
    public static Func<RaceManager,RaceEntry> Riding;
    public static Action<RaceManager,RaceEntry> Ride;
    // The camera's buttons: null where there is no 3D view, else whether they are on screen for this race.
    public static Func<RaceManager,bool?> Bar;
    public static Action<RaceManager,RaceEntry> ToggleBar;
    // And the way back: the dashboard, opened or closed from there.
    public static bool DashboardOpen(RaceManager m)=>Find.WindowStack.WindowOfType<DriverDashboard>()?.Displays(m)==true;
    public static void ToggleDashboard(RaceManager m,RaceEntry c){
        var panel=Find.WindowStack.WindowOfType<DriverDashboard>();
        bool open=panel?.Displays(m)==true;panel?.Close();
        if(open)return;
        panel=new DriverDashboard(m);Find.WindowStack.Add(panel);panel.Select(c);
    }
}

// Text at any size, and the few shapes the dashboard repeats.
[StaticConstructorOnStartup]
internal static class DashParts {
    internal static readonly Color Strip=new(.07f,.085f,.1f,.95f);
    internal static readonly Texture2D Plate=Make(448,152,(x,y)=>Cut(x,y,448,152,0)),
        Edge=Make(448,152,(x,y)=>Cut(x,y,448,152,0)*(1-Cut(x,y,448,152,5))),
        Disc=Make(96,96,(x,y)=>Mathf.Clamp01(47.5f-Mathf.Sqrt((x-48)*(x-48)+(y-48)*(y-48)))),
        Halo=Make(128,128,(x,y)=>{float d=Mathf.Sqrt((x-64)*(x-64)+(y-64)*(y-64));
            return Mathf.Max(.28f*Mathf.Clamp01(63.5f-d),Mathf.Clamp01(5-Mathf.Abs(d-51)));});
    // Inside a rectangle whose four corners are cut by 6 of its 112 units.
    static float Cut(float x,float y,float w,float h,float inset){
        float a=Mathf.Min(x,w-x)-inset,b=Mathf.Min(y,h-y)-inset;
        return Mathf.Clamp01(Mathf.Min(Mathf.Min(a,b)+.5f,(a+b-(24-inset*.59f))*.7071f+.5f));
    }
    static Texture2D Make(int w,int h,Func<float,float,float> alpha){
        var px=new Color32[w*h];
        for(int y=0;y<h;y++)for(int x=0;x<w;x++)px[y*w+x]=new(255,255,255,(byte)Mathf.RoundToInt(255*alpha(x+.5f,y+.5f)));
        var t=new Texture2D(w,h,TextureFormat.RGBA32,true){name="RimRacing dashboard shape",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
        t.SetPixels32(px);t.Apply(true,true);return t;
    }
    internal static void Draw(Rect r,Texture2D shape,Color c){
        if(Event.current.type!=EventType.Repaint)return;
        var old=GUI.color;GUI.color=c;GUI.DrawTexture(r,shape);GUI.color=old;
    }
    static GUIStyle style;
    static readonly System.Collections.Generic.Dictionary<(string,int,bool),float> widths=new();
    static readonly System.Collections.Generic.Dictionary<(string,int,bool,int),string> cuts=new();
    internal static int Size(float at100,float scale)=>Mathf.Max(11,Mathf.RoundToInt(at100*scale));
    static GUIStyle Style(int size,bool bold,TextAnchor anchor){
        style??=new GUIStyle(Verse.Text.fontStyles[(int)GameFont.Small]){padding=new RectOffset(),margin=new RectOffset(),contentOffset=Vector2.zero,wordWrap=false,clipping=TextClipping.Overflow,richText=false};
        style.normal.textColor=Color.white;style.fontSize=size;style.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;style.alignment=anchor;
        return style;
    }
    static readonly GUIContent content=new();
    internal static float Measure(string text,int size,bool bold=false){
        if(string.IsNullOrEmpty(text))return 0;
        if(widths.TryGetValue((text,size,bold),out float w))return w;
        if(widths.Count>600)widths.Clear();
        content.text=text;return widths[(text,size,bold)]=Style(size,bold,TextAnchor.MiddleLeft).CalcSize(content).x;
    }
    // What fits in the width, with an ellipsis when some of it does not.
    internal static string Shorten(string text,float width,int size,bool bold){
        if(string.IsNullOrEmpty(text) || Measure(text,size,bold)<=width+.5f)return text;
        var key=(text,size,bold,(int)width);
        if(cuts.TryGetValue(key,out var shown))return shown;
        if(cuts.Count>300)cuts.Clear();
        int n=text.Length;
        do n--;while(n>0 && Measure(text[..n].TrimEnd()+"…",size,bold)>width);
        return cuts[key]=n>0?text[..n].TrimEnd()+"…":"";
    }
    // Text that goes on in the next row instead of being cut.
    static GUIStyle Wrapping(int size){var s=Style(size,false,TextAnchor.MiddleLeft);s.wordWrap=true;return s;}
    internal static float Tall(string text,float width,int size){
        var s=Wrapping(size);content.text=text;float h=s.CalcHeight(content,width);s.wordWrap=false;return h;
    }
    internal static void Wrapped(Rect r,string text,Color ink,int size){
        if(Event.current.type!=EventType.Repaint)return;
        var s=Wrapping(size);var old=GUI.color;GUI.color=ink;GUI.Label(r,text,s);GUI.color=old;s.wordWrap=false;
    }
    internal static void Text(Rect r,string text,Color ink,int size,TextAnchor anchor,bool bold=false){
        if(string.IsNullOrEmpty(text) || r.width<2)return;
        string shown=Shorten(text,r.width,size,bold);
        if(shown!=text)TooltipHandler.TipRegion(r,text);
        if(Event.current.type!=EventType.Repaint)return;
        var s=Style(size,bold,anchor);
        // The engine takes the colour of a label from GUI.color.
        var old=GUI.color;GUI.color=ink;GUI.Label(r,shown,s);GUI.color=old;
    }
}

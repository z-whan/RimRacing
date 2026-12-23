using System;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimRacing.Core;
using RimRacing.Integration;
using RimRacing.Presentation;
using UnityEngine;
using Verse;

namespace RimRacing.IsoRimCompat;

// Looking on from a racing car: click one in the 3D view, then sit in its cockpit or follow behind it. The car goes on
// driving itself; this only tells IsoRim where to look from (its camera poses, Api 66). Nothing is saved.
public static class Onboard
{
    public enum View { Off, Cockpit, Chase, TCam }

    static Func<RaceManager,RaceEntry,BodyPose> renderPose;
    static Func<RaceManager,IntVec3> raceOrigin;
    static RaceManager manager;
    static RaceEntry car;
    static IDisposable held;
    static View view;
    static float yaw;                  // the chase camera's, which swings round after the car
    static bool settled,ready;
    const float RoofOffset=.365f;
    const float Behind=4.1f;           // cells

    // Read by the test probe.
    public static View Current=>held==null?View.Off:view;
    public static RaceEntry Car=>car;
    public static Vector3 LookedFrom;  // the car's place when the camera was last set

    internal static void Install(Harmony harmony)
    {
        if(IsoRim.Api.Version<71)return;
        renderPose=AccessTools.MethodDelegate<Func<RaceManager,RaceEntry,BodyPose>>(AccessTools.Method(typeof(RaceManager),"RenderPose"));
        raceOrigin=AccessTools.MethodDelegate<Func<RaceManager,IntVec3>>(AccessTools.PropertyGetter(typeof(RaceManager),"RaceOrigin"));
        // The panel before the game's own interface, so its buttons come first; the click on a car after every window has had it.
        harmony.Patch(AccessTools.Method(typeof(RimWorld.MapInterface),"MapInterfaceOnGUI_BeforeMainTabs"),prefix:new HarmonyMethod(typeof(Onboard),nameof(Panel)));
        harmony.Patch(AccessTools.Method(typeof(RimWorld.MapInterface),"HandleMapClicks"),prefix:new HarmonyMethod(typeof(Onboard),nameof(Click)));
        harmony.Patch(AccessTools.Method(typeof(RaceManager),"DrawPack"),postfix:new HarmonyMethod(typeof(Onboard),nameof(Screen)));
        try{OnboardSound.Install(harmony);}catch(Exception e){Log.Warning("[RimRacing 3D] The onboard camera hears from the map view: "+e);}
        CockpitView.Riding=m=>m==manager && Current==View.Cockpit?car:null;
        CockpitView.Ride=(m,c)=>{if(m==manager && Current!=View.Off)Choose(m,c);};
        CockpitView.Bar=m=>!ready || Find.CurrentMap!=m.map || !Cars3D.Active || !IsoRim.Api.View3DActive?null:car!=null && m==manager;
        CockpitView.ToggleBar=(m,c)=>{if(car!=null && m==manager)Release();else if(m.Driven(c))Choose(m,c);};
        ready=true;
    }
    // Where the camera's ears are on the map, which way it faces (radians) and how it moves. False off the cars.
    internal static bool Ears(out RaceManager race,out V ear,out double facing,out V motion,out EnginePerspective perspective)
    {
        race=manager;ear=motion=default;facing=0;perspective=default;
        if(held==null || !Running || !manager.TryTelemetry(car.Id,out var t))return false;
        perspective=new(view==View.Cockpit?EngineMic.Cockpit:EngineMic.Chase,car.Id);
        var f=race.Heading(car);double speed=t.State==MotorState.Reverse?-t.Speed:t.Speed;
        motion=new V(f.X*speed,f.Z*speed);ear=t.Position;
        if(view==View.TCam)ear=new V(ear.X-f.X*RoofOffset,ear.Z-f.Z*RoofOffset);
        if(view!=View.Chase || !settled){facing=Math.Atan2(f.X,f.Z);return true;}
        facing=yaw*Mathf.Deg2Rad;
        ear=new V(ear.X-Math.Sin(facing)*Behind,ear.Z-Math.Cos(facing)*Behind);
        return true;
    }
    static bool screenFailed;
    // With the cars, once a frame. Trouble here costs the wheel's display only.
    static void Screen(RaceManager __instance)
    {
        if(screenFailed || Current!=View.Cockpit || __instance!=manager || !Running)return;
        try{var (at,heading)=Place(manager,car);WheelScreen.Draw(manager,car,at,heading);}
        catch(Exception e){screenFailed=true;WheelScreen.Release();Log.Warning("[RimRacing 3D] No display on the steering wheel: "+e);}
    }

    static (Vector3 pos,float yaw) Place(RaceManager m,RaceEntry c)
    {
        var p=renderPose(m,c);var o=raceOrigin(m);
        return (new Vector3((float)p.P.X+o.x,0,(float)p.P.Z+o.z),Mathf.Atan2((float)p.F.X,(float)p.F.Z)*Mathf.Rad2Deg);
    }
    // For the test probe: how far the car is now from where the camera took it to be.
    public static float Drift()=>held==null || !Running?0:(Place(manager,car).pos-LookedFrom).magnitude;
    static bool Running=>manager?.Pack is {} race && manager.Driven(car) && Find.CurrentMap==manager.map && Array.IndexOf(race.Cars,car)>=0 && Cars3D.Active && IsoRim.Api.View3DActive;

    public static void Choose(RaceManager m,RaceEntry c){manager=m;car=c;settled=false;}
    public static void Look(View wanted)
    {
        view=wanted;settled=false;
        if(wanted==View.Off)Leave();
        else if(ready && car!=null && held==null)held=Hold();
    }
    static void Leave(){held?.Dispose();held=null;view=View.Off;}
    internal static void Release(){Leave();manager=null;car=null;WheelScreen.Release();}
    static void Fail(Exception e){Release();ready=false;Log.Warning("[RimRacing 3D] No onboard camera: "+e);}

    [MethodImpl(MethodImplOptions.NoInlining)]
    static IDisposable Hold()=>IsoRim.Api.PushViewPose(typeof(Onboard),Pose);

    // Asked once a frame, before the view is set.
    static IsoRim.ViewPose? Pose()
    {
        if(car==null || !Running)return null;   // the panel gives the view back for good
        var (at,heading)=Place(manager,car);
        LookedFrom=at;
        var ahead=Quaternion.AngleAxis(heading,Vector3.up)*Vector3.forward;
        if(view==View.Cockpit)
        {
            // Where the driver's eyes are, at the visor: the halo's hoop passes above the road ahead, its post before it.
            var eye=at+Vector3.up*.45f-ahead*.024f;
            return new IsoRim.ViewPose{Eye=eye,Yaw=heading,Pitch=3,Perspective=true,Fov=70,Near=.03f};
        }
        if(view==View.TCam){
            var roof=IsoRim.ViewPose.LookAt(at-ahead*RoofOffset+Vector3.up*.805f,at+ahead*2.32f+Vector3.up*.04f,72);
            roof.Near=.028f;
            return roof;
        }
        if(!settled){yaw=heading;settled=true;}
        yaw=Mathf.LerpAngle(yaw,heading,1-Mathf.Exp(-Time.unscaledDeltaTime/.18f));
        var back=Quaternion.AngleAxis(yaw,Vector3.up)*Vector3.back;
        return IsoRim.ViewPose.LookAt(at+back*Behind+Vector3.up*1.55f,at+ahead*1.6f+Vector3.up*.35f,58);
    }

    static void Click()
    {
        if(!ready || Event.current.type!=EventType.MouseDown || Event.current.button!=0)return;
        try
        {
            if(held!=null || !Cars3D.Active || !IsoRim.Api.ModelsOn || Find.DesignatorManager.SelectedDesignator!=null || Find.Targeter.IsTargeting)return;
            var m=Find.CurrentMap?.GetComponent<RaceManager>();
            var hit=m?.Pack==null?null:m.Pack.Cars.Where(m.Driven).Select(c=>(c,d:Reach(m,c,UI.MouseMapPosition()))).Where(x=>x.d<1).OrderBy(x=>x.d).Select(x=>x.c).FirstOrDefault();
            if(hit==null){if(car!=null)Release();return;}
            Choose(m,hit);
            Event.current.Use();
        }
        catch(Exception e){Fail(e);}
    }
    // Below 1 on the car or a little beside it.
    static float Reach(RaceManager m,RaceEntry c,Vector3 mouse)
    {
        var (at,heading)=Place(m,c);
        var d=Quaternion.AngleAxis(-heading,Vector3.up)*(mouse-at);
        return Mathf.Max(Mathf.Abs(d.x)/.9f,Mathf.Abs(d.z)/1.9f);
    }

    static void Panel()
    {
        if(car==null)return;
        try
        {
            // Finished, retired, another map or the flat view; or the player went into a colonist's head instead.
            if(!Running || held!=null && IsoRim.Api.FirstPersonOn){Release();return;}
            if(held!=null && RimWorld.KeyBindingDefOf.Cancel.KeyDownEvent){Leave();Event.current.Use();return;}
            // Keep lifecycle/Cancel handling live while the player hides the game's interface.
            if(Find.UIRoot.screenshotMode.Active)return;
            const float Gap=6,H=30;
            float W=Math.Min(96,(UI.screenWidth-20-6*Gap)/7f),width=7*W+6*Gap+20;
            var r=new Rect((UI.screenWidth-width)/2,112,width,H+34);   // below the colonists; the race control bar has the bottom
            Widgets.DrawWindowBackground(r);
            Text.Anchor=TextAnchor.MiddleCenter;
            Widgets.Label(new Rect(r.x,r.y+2,r.width,24),"RR3D_Onboard".Translate(manager.DriverName(car.Driver?.Profile.Id??car.Id)));
            Text.Anchor=TextAnchor.UpperLeft;
            float x=r.x+10;
            bool Button(string key,bool on=false)
            {
                var b=new Rect(x,r.y+26,W,H);x+=W+Gap;
                bool hit=Widgets.ButtonText(b,key.Translate());
                if(on)Widgets.DrawHighlightSelected(b);
                return hit;
            }
            if(Button("RR3D_Cockpit",Current==View.Cockpit))Look(View.Cockpit);
            if(Button("RR3D_TCam",Current==View.TCam))Look(View.TCam);
            if(Button("RR3D_Chase",Current==View.Chase))Look(View.Chase);
            if(Button("RR3D_Ahead"))Step(-1);
            if(Button("RR3D_Behind"))Step(1);
            if(Button("RR3D_Dashboard",CockpitView.DashboardOpen(manager)))CockpitView.ToggleDashboard(manager,car);
            if(Button("RR3D_Leave"))Release();
        }
        catch(Exception e){Fail(e);}
    }
    // The next car up or down the order of the road.
    public static void Step(int by)
    {
        var order=manager.Pack.Cars.Where(manager.Driven).OrderByDescending(c=>c.S).ToArray();
        int i=Array.IndexOf(order,car);
        if(i>=0)Choose(manager,order[(i+by+order.Length)%order.Length]);
    }
}

using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal abstract class ProfileWindow<T>:PitWallWindow where T:Thing {
    internal T Subject {get; private protected set;}
    static Vector2? lastPosition;
    protected ProfileWindow(T subject){
        Subject=subject;onlyOneOfTypeAllowed=false;draggable=true;doCloseX=false;forcePause=false;absorbInputAroundWindow=false;
        preventCameraMotion=false;closeOnClickedOutside=false;layer=WindowLayer.GameUI;
    }
    protected override void SetInitialSizeAndPosition(){
        var size=InitialSize;
        var previous=Find.WindowStack.Windows.OfType<ProfileWindow<T>>().LastOrDefault(w=>w!=this);
        var position=previous!=null?previous.windowRect.position+new Vector2(24,24):lastPosition??
            new Vector2(Subject is Pawn?Mathf.Max(6,(UI.screenWidth-1272)/2):Mathf.Min(UI.screenWidth-size.x-6,(UI.screenWidth+312)/2),(UI.screenHeight-size.y)/2);
        windowRect=new Rect(Mathf.Clamp(position.x,0,UI.screenWidth-size.x),Mathf.Clamp(position.y,0,UI.screenHeight-size.y),size.x,size.y);
    }
    public override void PostClose(){lastPosition=windowRect.position;base.PostClose();}
}

internal static class RaceWindows {
    internal static TaggedString DriverAway(Pawn pawn)=>(pawn.ParentHolder is FraShuttle?"RR_DriverShuttle":"RR_DriverAway").Translate();
    internal static void LocateDriver(Pawn pawn){
        if(pawn.Spawned)CameraJumper.TryJumpAndSelect(pawn);
        else Messages.Message(DriverAway(pawn),MessageTypeDefOf.RejectInput,false);
    }
    internal static void OpenDriver(Pawn pawn,DriverCard.Page page=DriverCard.Page.Overview){
        if(pawn==null || pawn.Dead || pawn.Destroyed || !pawn.RaceProps.Humanlike)return;
        var window=Find.WindowStack.Windows.OfType<DriverCard>().FirstOrDefault();
        if(window==null)window=new DriverCard(pawn);else window.SelectDriver(pawn);
        window.Selected=page;Show(window);
    }
    internal static void OpenCar(GarageCar car){
        if(car?.Spawned!=true)return;
        Show(Find.WindowStack.Windows.OfType<CarPanel>().FirstOrDefault(w=>w.Subject==car)??new CarPanel(car));
    }
    internal static void OpenCar(string id){
        var car=Find.Maps.SelectMany(m=>m.GetComponent<RaceManager>().Entries()).FirstOrDefault(c=>c.VehicleId==id);
        if(car!=null)OpenCar(car);else Messages.Message("RR_CarNotFound".Translate(),MessageTypeDefOf.RejectInput,false);
    }
    static void Show(Window window){
        // A profile opened inside a dialog must share its layer to receive clicks.
        var parent=Find.WindowStack.Windows.LastOrDefault(w=>w.layer==WindowLayer.Dialog);
        if(parent!=null)window.layer=WindowLayer.Dialog;
        if(window.IsOpen)Find.WindowStack.Notify_ClickedInsideWindow(window);
        else Find.WindowStack.Add(window);
    }
    internal static Pawn Driver(string key)=>key==null?null:Find.Maps.SelectMany(m=>m.mapPawns.FreeColonistsSpawned).FirstOrDefault(p=>ColonyDrivers.Key(p)==key);
    internal static void Career(string key,string label=null){
        if(Driver(key) is {} p)OpenDriver(p,DriverCard.Page.Career);
        else Find.WindowStack.Add(new HistoryWindow(driver:key,displayName:label));
    }
    internal static bool Link(Rect box,string label){
        RaceUI.Label(box,label.Truncate(box.width),RaceUI.Accent);
        if(Mouse.IsOver(box))RaceUI.Fill(new(box.x,box.yMax-3,Mathf.Min(box.width,Text.CalcSize(label).x),1),RaceUI.Accent);
        return Widgets.ButtonInvisible(box);
    }
}

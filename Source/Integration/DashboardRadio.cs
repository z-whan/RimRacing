using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;
using RimWorld;
using RimRacing.Core;
namespace RimRacing.Integration;

// The two columns beside the wheel. A cap on the wheel lights up with the button that carries the same letter.
internal sealed partial class DriverDashboard {
    internal readonly struct Cap {
        internal readonly string Key,Letter;internal readonly float X,Y,Radius;internal readonly Color Tint;
        internal Cap(string key,string letter,float x,float y,float radius,int rgb){Key=key;Letter=letter;X=x;Y=y;Radius=radius;Tint=TeamRegistry.Tint(rgb);}
    }
    static readonly Cap
        SwitchCap=new("Switch","C",-66,23,4.9f,0xBA89FF),FollowCap=new("Follow","N",-53,12,4.5f,0xFFB031),LocateCap=new("Locate","−",-53,-3,4.5f,0xFC4236),
        TyresCap=new("Tyres","L",-52,-18,4,0x30E5BD),HideCap=new("Hide",null,-25,-36,8,0x5699FF),
        BoxCap=new("Box","X",66,23,4.9f,0xFC4236),PushCap=new("Push","P",53,12,4.5f,0x30E5BD),NormalCap=new("Normal","+",53,-3,4.5f,0x5699FF),
        SaveCap=new("Save","R",52,-18,4,0xE3F0E9),AutoCap=new("Auto",null,25,-36,8,0x30E5BD),
        SoftCap=new("Soft","S",0,0,0,0xFF6A5F),MediumCap=new("Medium","M",0,0,0,0xFFD54A),HardCap=new("Hard","H",0,0,0,0xEEF1F2),BackCap=new("Back","<",0,0,0,0x95A4AD);
    internal static readonly Cap[] Caps={SwitchCap,FollowCap,LocateCap,TyresCap,HideCap,BoxCap,PushCap,NormalCap,SaveCap,AutoCap};
    string flashed;
    float flashEnds;
    bool picking;
    float Glow(Cap cap,RaceEntry c){
        if(flashed==cap.Key && Time.realtimeSinceStartup<flashEnds)return 1;
        if(cap.Key=="Follow")return following?.6f:0;
        if(!Own(c) || c.Inactive || weekend.Data.Phase!=WeekendPhase.Race)return 0;
        return cap.Key switch{
            "Box"=>c.Pit!=PitPhase.Track?.45f+.35f*Mathf.Sin(Time.realtimeSinceStartup*7.1f):0,
            "Push"=>Held(c,StintPace.Push)?.75f:0,"Normal"=>Held(c,StintPace.Normal)?.75f:0,"Save"=>Held(c,StintPace.Conserve)?.75f:0,
            "Auto"=>TeamDecides(c)?.6f:0,_=>0
        };
    }
    static bool Held(RaceEntry c,StintPace mode)=>c.HoldPace && c.PaceMode==mode;
    bool TeamDecides(RaceEntry c)=>!c.HoldPace && weekend.Data.Seats[c.Id].Automatic;

    internal enum Look{Plain,On,Waiting,Disabled}
    // One dark plate with cut corners. The cap is on the side of the wheel.
    internal static bool PlateButton(Rect r,string title,string sub,Cap cap,bool capRight,Look look,string hint,float s){
        bool off=look==Look.Disabled,over=!off && Mouse.IsOver(r);
        var ink=look switch{Look.On=>RaceUI.Accent,Look.Waiting=>RaceUI.Warn,Look.Disabled=>RaceUI.Disabled,_=>RaceUI.Ink};
        DashParts.Draw(r,DashParts.Plate,look switch{Look.On=>RaceUI.Selected,Look.Waiting=>TeamRegistry.Tint(0x3A2A16),Look.Disabled=>RaceUI.Panel,_=>over?RaceUI.Hover:RaceUI.Control});
        DashParts.Draw(r,DashParts.Edge,look is Look.On or Look.Waiting?ink:over?RaceUI.FrameFocus:off?RaceUI.Rule:RaceUI.Frame);
        float d=23*s,x=capRight?r.xMax-7*s-d:r.x+7*s;var spot=new Rect(x,r.center.y-d/2,d,d);
        float shade=off?.35f:1;var rim=RaceUI.Muted;rim.a=shade;var tint=cap.Tint;tint.a=shade;
        DashParts.Draw(spot,DashParts.Disc,rim);DashParts.Draw(spot.ContractedBy(2*s),DashParts.Disc,tint);
        var letter=new Color(.05f,.07f,.09f,shade);
        if(cap.Letter!=null)DashParts.Text(spot,cap.Letter,letter,DashParts.Size(12,s),TextAnchor.MiddleCenter,true);
        else{
            // The two rotary knobs.
            DashParts.Draw(spot.ContractedBy(5.5f*s),DashParts.Disc,letter);
            float dot=4*s;DashParts.Draw(new(spot.center.x+(capRight?-3.6f:1)*s-dot/4,spot.center.y-4.6f*s,dot,dot),DashParts.Disc,new(1,1,1,shade));
        }
        var text=capRight?new Rect(r.x+8*s,r.y,x-r.x-10*s,r.height):new Rect(x+d+6*s,r.y,r.xMax-x-d-10*s,r.height);
        bool two=s>=.9f && !string.IsNullOrEmpty(sub);
        if(two){
            DashParts.Text(new(text.x,r.y+3*s,text.width,18*s),title,ink,DashParts.Size(14,s),TextAnchor.MiddleLeft);
            DashParts.Text(new(text.x,r.y+20*s,text.width,14*s),sub,look==Look.Plain?RaceUI.Muted:ink,DashParts.Size(11,s),TextAnchor.MiddleLeft);
        }else DashParts.Text(text,title,ink,s<.9f?12:DashParts.Size(14,s),TextAnchor.MiddleLeft);
        // The second line is left out on a small wheel. Hovering still says it.
        string tip=hint;if(!two && !string.IsNullOrEmpty(sub))tip=tip==null?title+" · "+sub:title+" · "+sub+"\n"+tip;
        if(tip!=null)TooltipHandler.TipRegion(r,tip);
        return !off && Widgets.ButtonInvisible(r);
    }
    bool Press(int row,Vector2 at,string title,string sub,Cap cap,bool right,Look look,string hint=null){
        if(sub!=null && sub.Equals(title,StringComparison.OrdinalIgnoreCase))sub=null;
        if(!PlateButton(new(at.x,at.y+(31+44*row)*S,112*S,38*S),title,sub,cap,!right,look,hint,S))return false;
        flashed=cap.Key;flashEnds=Time.realtimeSinceStartup+.24f;return true;
    }
    void Heading(Vector2 at,string text,Color ink){
        var r=new Rect(at.x,at.y,112*S,25*S);RaceUI.Fill(r,DashParts.Strip);
        DashParts.Text(r.ContractedBy(3*S,0),text,ink,DashParts.Size(12,S),TextAnchor.MiddleCenter);
    }
    void Controls(RaceEntry c,Vector2 at){
        Heading(at,T("Controls"),RaceUI.Muted);
        var next=Following();
        if(Press(0,at,T("Switch"),next==c?null:Name(next),SwitchCap,false,Look.Plain))Next();
        if(Press(1,at,T("Follow"),T(following?"On":"Off"),FollowCap,false,following?Look.On:Look.Plain))ToggleFollow();
        if(Press(2,at,T("Locate"),null,LocateCap,false,Look.Plain))Locate();
        var seat=weekend?.Data.Seats[c.Id];
        bool guide=weekend?.StrategyAvailable==true && (spectator || strategy.OwnSeat(seat));
        if(Press(3,at,T("Tyres"),null,TyresCap,false,guide?Look.Plain:Look.Disabled,guide?null:"RR_GuideReadOnly".Translate().ToString()))TyreStrategyWindow.Open(manager,seat);
        if(Press(4,at,T("Hide"),null,HideCap,false,Look.Plain))wish=true;
    }

    // Why no order reaches this car now, or null.
    string Refusal(RaceEntry c){
        if(!Own(c))return "RR_PitNotEntrant".Translate();
        if(weekend.Data.Phase!=WeekendPhase.Race)return "RR_PitRaceOnly".Translate();
        return strategy.CanCommand(c)?null:"RR_PitCarUnavailable".Translate().ToString();
    }
    void Orders(RaceEntry c,Vector2 at){
        string refusal=Refusal(c);
        if(refusal!=null || c.Pit!=PitPhase.Track)picking=false;
        Heading(at,refusal!=null?Own(c)?refusal:T("RadioOwn"):T(picking?"WhichTyre":"Radio"),refusal!=null?RaceUI.Muted:RaceUI.Accent);
        if(picking){
            for(int i=0;i<3;i++){
                var tyre=i==0?Compound.Soft:i==1?Compound.Medium:Compound.Hard;string name=("RR_"+tyre).Translate();
                if(Press(i,at,name,null,tyre==Compound.Soft?SoftCap:tyre==Compound.Medium?MediumCap:HardCap,true,Look.Plain))CallBox(c,tyre);
            }
            if(Press(3,at,T("Back"),null,BackCap,true,Look.Plain))picking=false;
            return;
        }
        string blocked=refusal??strategy.Blocked(c);
        bool called=refusal==null && c.Pit==PitPhase.Requested,busy=refusal==null && c.Pit>PitPhase.Requested;
        string box="BOX",sub=T("OrderBox");
        if(called){box+=" "+c.TargetTyre.ToString()[..1];sub=c.Visit?.Deferred==true?"RR_PitNextLap".Translate().ToString():T("TapCancel");}
        else if(busy)sub=T(c.Pit.ToString());
        if(Press(0,at,box,sub,BoxCap,true,called?Look.Waiting:blocked!=null?Look.Disabled:Look.Plain,called?T("TapCancel"):blocked)){
            if(called)CancelBox(c);else picking=true;
        }
        bool pace=refusal==null && weekend.StrategyAvailable && !weekend.BeforeStart;
        string wait=refusal??(pace?null:"RR_PitCarUnavailable".Translate().ToString());
        void Pace(int row,string title,string key,Cap cap,StintPace mode){
            bool on=refusal==null && Held(c,mode);
            if(Press(row,at,title,("RR_Guide"+key).Translate(),cap,true,!pace?Look.Disabled:on?Look.On:Look.Plain,wait))Ask(c,mode);
        }
        Pace(1,"PUSH","Push",PushCap,StintPace.Push);
        Pace(2,"NORMAL","Normal",NormalCap,StintPace.Normal);
        Pace(3,"SAVE","Conserve",SaveCap,StintPace.Conserve);
        if(Press(4,at,"AUTO",T("OrderAuto"),AutoCap,true,!pace?Look.Disabled:TeamDecides(c)?Look.On:Look.Plain,wait))HandBack(c);
    }
    bool Refused(RaceEntry c){
        if(Refusal(c) is not {} why)return false;
        Messages.Message(why,MessageTypeDefOf.RejectInput,false);return true;
    }
    static void Failed(string why)=>Messages.Message(why??"RR_PitCarUnavailable".Translate().ToString(),MessageTypeDefOf.RejectInput,false);
    void CallBox(RaceEntry c,Compound tyre){
        picking=false;if(Refused(c))return;
        string blocked=strategy.Blocked(c);
        if(blocked!=null || !strategy.OrderPit(c,tyre)){Failed(blocked);return;}
        Answer(c,c.Visit?.Deferred==true?RadioEvent.BoxLate:tyre==Compound.Soft?RadioEvent.BoxSoft:tyre==Compound.Medium?RadioEvent.BoxMedium:RadioEvent.BoxHard);
    }
    void CancelBox(RaceEntry c){
        if(Refused(c))return;
        if(!strategy.OrderPit(c,null)){Failed(strategy.Blocked(c));return;}
        Answer(c,RadioEvent.BoxCancel);
    }
    void Ask(RaceEntry c,StintPace mode){
        if(Refused(c))return;
        bool again=Held(c,mode);
        if(!weekend.SelectPace(c.Id,mode)){Failed(null);return;}
        Answer(c,mode==StintPace.Push?RadioEvent.Push:mode==StintPace.Normal?RadioEvent.Normal:RadioEvent.Save,again);
    }
    void HandBack(RaceEntry c){
        if(Refused(c))return;
        if(!weekend.SelectPace(c.Id,null)){Failed(null);return;}
        strategy.SetAutomatic(c,true);Answer(c,RadioEvent.Auto);
    }
    void Answer(RaceEntry c,RadioEvent order,bool again=false)=>manager.Radio?.Answer(weekend,c,order,again);

    // ---- the reply ----
    const float Between=1.2f;
    // The lines of one exchange. They come one after another, and the last two stay on the strip.
    struct Exchange{
        internal (string text,bool driver)[] Lines;internal float Start,Ends;
        internal readonly bool Over=>Lines==null || Time.realtimeSinceStartup>=Ends;
        internal readonly int Said=>Mathf.Min(Lines.Length,1+(int)((Time.realtimeSinceStartup-Start)/Between));
    }
    Exchange say;
    internal string[] Heard=>say.Over?[]:say.Lines[Mathf.Max(0,say.Said-2)..say.Said].Select(l=>l.text).ToArray();
    // The one place where an exchange of the team radio comes out, by its key. Replaces whatever was being said.
    internal void Speak(RaceEntry c,string key){
        if((c??=Subject)==null)return;
        var lines=new List<(string key,bool driver)>();
        for(int n=1;TeamRadio.Has($"{key}_{n}D") || TeamRadio.Has($"{key}_{n}E");n++){
            bool driver=TeamRadio.Has($"{key}_{n}D");
            lines.Add(($"{TeamRadio.Prefix}{key}_{n}{(driver?"D":"E")}",driver));
        }
        if(lines.Count==0)return;
        // One exchange is all in one language: without English for every line it stays in that of the interface.
        bool english=RimRacingMod.Audio.RadioEnglish && TeamRadio.Foreign && lines.All(l=>TeamRadio.English(l.key)!=null);
        string Words(string k)=>english?TeamRadio.English(k)??k.Translate():k.Translate();
        // The name stays in one piece where the text goes on in the next row.
        string Say((string key,bool driver) l)=>l.driver?Words("RR_DashSayDriver").Formatted(Name(c).Replace(' ','\u00a0'),Words(l.key)):Words("RR_DashSayWall").Formatted(Words(l.key));
        float now=Time.realtimeSinceStartup;
        say=new(){Lines=lines.Select(l=>(Say(l),l.driver)).ToArray(),Start=now,Ends=now+Mathf.Max(4,Between*(lines.Count-1)+2.4f)};
    }
    void DrawRadio(RaceEntry c){
        if(say.Over)return;
        float s=S,w=(shape.Folded && !cockpit?FoldedWide:440)*s,x=42*s,room=w-x-8*s,pad=7*s,between=3*s;
        int said=say.Said,first=Mathf.Max(0,said-2);
        var shown=say.Lines[first..said];var tall=new float[shown.Length];float h=2*pad+between*(shown.Length-1);
        for(int i=0;i<shown.Length;i++)h+=tall[i]=DashParts.Tall(shown[i].text,room,Size(shown[i].driver));
        float top=Mathf.Max(pad,(60*s-h)/2+pad);h=Mathf.Max(60*s,h);
        float middle=cockpit?UI.screenWidth/2f:windowRect.x+shape.Middle;
        var r=new Rect(Mathf.Clamp(middle-w/2,0,Mathf.Max(0,UI.screenWidth-w)),cockpit?CockpitTop+31*s:Mathf.Max(0,windowRect.y-5*s-h),w,h);
        // Its own small window, so the map stays free while nobody speaks.
        Find.WindowStack.ImmediateWindow(0x52570001,r,WindowLayer.GameUI,()=>{
            RaceUI.Fill(new(0,0,w,h),DashParts.Strip);RaceUI.Fill(new(0,0,w,2),RaceUI.Accent);
            for(int i=0;i<5;i++){
                float bar=(6+8*Mathf.Abs(Mathf.Sin(Time.realtimeSinceStartup*6+i*1.7f)))*s;
                RaceUI.Fill(new((12+4*i)*s,h/2-bar/2,1.6f*s,bar),RaceUI.Accent);
            }
            float y=top;
            for(int i=0;i<shown.Length;y+=tall[i++]+between)
                DashParts.Wrapped(new(x,y,room,tall[i]),shown[i].text,shown[i].driver?RaceUI.Ink:RaceUI.Muted,Size(shown[i].driver));
        },false,false,0);
        int Size(bool driver)=>DashParts.Size(driver?16:14,s);
    }
    // In the cockpit the 3D wheel has the middle: the orders go to its right and the names to the top.
    void CockpitParts(RaceEntry c){
        if(shape.Folded)return;
        float s=S;
        Find.WindowStack.ImmediateWindow(0x52570002,new((UI.screenWidth-440*s)/2,CockpitTop,440*s,25*s),WindowLayer.GameUI,()=>InfoBar(c,new(0,0,440*s,25*s)),false,false,0);
        if(shape.Radio)Find.WindowStack.ImmediateWindow(0x52570003,new(Mathf.Min(UI.screenWidth/2f+CockpitHalf,UI.screenWidth-112*s-4),windowRect.y,112*s,Tall*s),WindowLayer.GameUI,
            ()=>Orders(c,Vector2.zero),false,false,0);
    }
}

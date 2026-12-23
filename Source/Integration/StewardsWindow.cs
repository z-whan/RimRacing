using System.Linq;
using RimRacing.Core;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

// The referee's log of a finished race. It explains what was seen and changes nothing.
internal sealed class StewardsWindow:PitWallWindow {
    readonly RaceManager manager;
    readonly RaceWeekend weekend;
    readonly ConductCase[] cases;
    readonly int clear;
    bool all;
    internal Rect AllButton {get;private set;}
    internal int Shown=>all?cases.Length:clear;
    Vector2 scroll;
    StewardsWindow(RaceManager manager){
        this.manager=manager;weekend=manager.Weekend;
        cases=weekend.Data.Stewards.Cases.OrderBy(c=>c.Tick).ToArray();
        clear=cases.Count(c=>c.Excuse==0);
        draggable=true;forcePause=false;absorbInputAroundWindow=false;preventCameraMotion=false;closeOnClickedOutside=false;layer=WindowLayer.GameUI;
    }
    internal static bool Has(RaceWeekend w)=>w?.Data.Stewards!=null;
    internal static void Open(RaceManager manager){
        if(!Has(manager.Weekend))return;
        Find.WindowStack.WindowOfType<StewardsWindow>()?.Close(false);
        Find.WindowStack.Add(new StewardsWindow(manager));
    }
    public override Vector2 InitialSize=>new(Mathf.Min(900,UI.screenWidth-20),Mathf.Min(560,UI.screenHeight-60));
    static string S(string key)=>("RR_Stewards"+key).Translate();
    static string Clock(int tick)=>$"{tick/3600}:{tick/60%60:D2}";
    static string Excuses(ConductExcuse e)=>e==0?"—":string.Join(" · ",System.Enum.GetValues(typeof(ConductExcuse)).Cast<ConductExcuse>().Where(x=>x!=0 && (e&x)!=0).Select(x=>S(x.ToString())));
    string Name(int car){var s=weekend.Data.Seats[car];return s.TeamCode+" "+manager.DriverName(s.Driver.Id);}
    public override void DoWindowContents(Rect r){
        if(manager.map!=Find.CurrentMap || manager.Weekend!=weekend){Close(false);return;}
        Fill(r,Panel);WindowHeader(new(0,0,r.width,40),S("Title"));
        var shown=all?cases:cases.Where(c=>c.Excuse==0).ToArray();
        Label(new(12,46,r.width-190,26),"RR_StewardsCount".Translate(cases.Length,clear),Muted);
        if(Button(AllButton=new(r.width-172,45,162,28),S(all?"Clear":"All"),all)){all=!all;scroll=Vector2.zero;return;}
        string[] keys={"Time","Lap","Bend","Car","Rival","Rule","Metres","Gap","Excuse"};
        float[] widths={44,30,30,150,150,132,46,44,0};
        var view=new Rect(0,100,r.width,r.height-134);float w=ContentWidth(view,shown.Length*26);
        widths[8]=w-widths.Sum()-12-8*5;
        var xs=new float[9];xs[0]=6;for(int i=1;i<9;i++)xs[i]=xs[i-1]+widths[i-1]+5;
        Fill(new(0,78,r.width,22),Stripe);
        for(int i=0;i<9;i++)Tiny(new(xs[i],78,widths[i],22),S(keys[i]),Muted);
        BeginScroll(view,ref scroll,shown.Length*26);
        try{for(int n=0;n<shown.Length;n++){
            var c=shown[n];float y=n*26;var row=new Rect(0,y,w,25);
            RowBackground(row,n,weekend.Data.Seats[c.Car].TeamId==ColonyTeam.Id,false);
            string excuse=Excuses(c.Excuse);var ink=c.Excuse==0?Ink:Muted;
            string[] cells={Clock(c.Tick),c.Lap.ToString(),c.Bend.ToString(),Name(c.Car).Truncate(widths[3]),Name(c.Rival).Truncate(widths[4]),
                S(c.Rule.ToString()),c.Metres.ToString("F1"),c.Gap.ToString("F2"),excuse.Truncate(widths[8])};
            for(int i=0;i<9;i++)Tiny(new(xs[i],y,widths[i],25),cells[i],ink);
            string tip=c.Rule==ConductRule.CarWidth?"RR_StewardsRoomTip":"RR_StewardsTip";
            TooltipHandler.TipRegion(row,tip.Translate(Name(c.Car),Name(c.Rival),S(c.Rule+"Tip"),c.Metres.ToString("F1"),c.Gap.ToString("F2"),excuse));
        }}finally{EndScroll(ref scroll);}
        if(shown.Length==0)Label(new(0,100,r.width,60),S("None"),Muted,TextAnchor.MiddleCenter);
        Fill(new(0,r.height-34,r.width,34),TitleBar);
        Tiny(new(12,r.height-34,r.width-24,34),S("Note"),Muted);
        if(Widgets.CloseButtonFor(r))Close();
    }
}

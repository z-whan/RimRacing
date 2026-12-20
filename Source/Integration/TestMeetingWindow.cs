using System;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class TestTalentWindow : Window {
    readonly Pawn pawn;
    readonly string[] values;
    static readonly string[] labels={"Pace","Consistency","Racecraft","Aggression","TyreManagement"};
    internal TestTalentWindow(Pawn p){
        pawn=p;doCloseX=true;forcePause=true;
        var t=Current.Game.GetComponent<ColonyDrivers>().Talent(p);
        if(t==null)return;
        values=new[]{t.Pace,t.Consistency,t.Racecraft,t.Aggression,t.TyreManagement}.Select(x=>(100*x).ToString("G15",CultureInfo.InvariantCulture)).ToArray();
    }
    public override Vector2 InitialSize=>new(390,340);
    public override void DoWindowContents(Rect r){
        if(values==null || !ColonyDrivers.OfAge(pawn)){Close(false);return;}
        Widgets.Label(new(0,0,r.width,32),"Permanent talent / 永久天赋   ·   0–100");
        for(int i=0;i<5;i++){
            Widgets.Label(new(0,43+i*38,170,32),RaceUI.T(labels[i]));
            values[i]=Widgets.TextField(new(180,43+i*38,110,32),values[i]);
        }
        if(Widgets.ButtonText(new(0,245,180,35),"Apply / 应用") && Prefs.DevMode && DebugSettings.godMode){
            var v=new double[5];
            for(int i=0;i<5;i++)if(!double.TryParse(values[i],NumberStyles.Float,CultureInfo.InvariantCulture,out v[i]) || !(v[i]>=0 && v[i]<=100))return;
            var data=Current.Game.GetComponent<ColonyDrivers>();
            data.SetTalent(pawn,data.Talent(pawn) with {Pace=v[0]/100,Consistency=v[1]/100,Racecraft=v[2]/100,Aggression=v[3]/100,TrainedTyreManagement=v[4]/100});Close();
        }
    }
}

internal sealed class TestMeetingWindow : Window {
    readonly StartGate gate;
    string draft,error;
    Vector2 scroll;
    static readonly JsonSerializerOptions editor=new(){WriteIndented=true,IgnoreReadOnlyProperties=true,Converters={new System.Text.Json.Serialization.JsonStringEnumConverter()}};
    internal TestMeetingWindow(StartGate gate){
        this.gate=gate;forcePause=true;doCloseX=true;absorbInputAroundWindow=true;
        var bases=DefDatabase<RacingCarDef>.AllDefsListForReading.OrderBy(d=>d.defName,StringComparer.Ordinal).Select(d=>d.Spec).ToArray();
        var teams=CompetitionTeams.Tiered(bases,42);
        var models=teams.Select(t=>t.Specification.Thaw()).ToArray();
        var grid=teams.SelectMany((team,i)=>team.Drivers.Select(d=>TestGridSeat.From(d.Talent,i))).Take(gate.Traffic.Slots.Count).ToArray();
        draft=JsonSerializer.Serialize(new TestMeeting(42,FormulaStandard.Laps(gate.Track.Length),models,grid,new()),editor);
    }
    public override Vector2 InitialSize=>new(Math.Min(730,UI.screenWidth-20),Math.Min(720,UI.screenHeight-20));
    public override void DoWindowContents(Rect r){
        Widgets.Label(new(0,0,r.width-24,58),"S7 Test · Grid order = P1 → last · Driver attributes 0–100\n独立测试赛事 · Grid 数组按发车顺序排列 · 遥测保存到 RimRacingTests");
        var view=new Rect(0,60,r.width,r.height-110);
        var inner=new Rect(0,0,view.width-20,Math.Max(view.height,Text.CalcHeight(draft,view.width-34)+100));
        Widgets.BeginScrollView(view,ref scroll,inner);draft=Widgets.TextArea(inner,draft);Widgets.EndScrollView();
        Widgets.Label(new(0,r.height-42,r.width-180,42),error??"");
        if(Widgets.ButtonText(new(r.width-175,r.height-40,175,36),"Start test / 开始测试")){
            try{
                var test=JsonSerializer.Deserialize<TestMeeting>(draft,editor);
                if(gate.Map.GetComponent<RaceManager>().StartTestPack(gate,test))Close();else error="Test unavailable / 当前无法开始测试";
            }catch(Exception e){error=e.Message;}
        }
    }
}


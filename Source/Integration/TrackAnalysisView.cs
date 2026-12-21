using System;
using System.Linq;
using RimRacing.Core;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;
using static RimRacing.Integration.CircuitDesk;

namespace RimRacing.Integration;

internal sealed class TrackAnalysisView
{
    readonly StartGate gate;
    readonly TrackAnalysis report;
    internal AnalysisLayer Mode {get;private set;}
    int region,depth=3,surveyRevision=-1;
    bool allZones;
    SafetyZone[] zones;
    Cell[] preview;
    bool[] safetyStations;
    readonly bool[] passingBins;
    int previewFrame,previewZone;
    readonly GravelConstruction gravel;
    internal void Survey(){
        zones=SafetyDesign.Survey(report,depth,gravel.Open,gravel.Obstacle);
        safetyStations=new bool[report.Points.Length];
        foreach(var zone in zones)safetyStations[(int)(zone.Station/report.Step)%safetyStations.Length]=true;
        surveyRevision=gate.SafetyRevision;preview=null;
        region=Math.Min(region,Math.Max(0,zones.Length-1));
    }
    internal void PreviewAllSafety(bool value){allZones=value;}
    internal Cell[] PreviewSafety(){
        int selection=allZones?-1:region;
        if(preview==null || previewZone!=selection || Time.frameCount-previewFrame>=30){
            preview=(allZones?zones:zones.Skip(region).Take(1)).SelectMany(z=>z.Cells).Distinct().Where(gravel.CanBuild).ToArray();
            previewFrame=Time.frameCount;previewZone=selection;
        }
        return preview;
    }
    internal void BuildSafety(){
        var shown=PreviewSafety().ToHashSet();Survey();
        foreach(var c in PreviewSafety().Where(shown.Contains))gravel.Place(c);
        Survey();
    }
    double DisplayStep=>report.Step;
    double DisplayLength=>DisplayStep*report.Points.Length;
    readonly string[] stats;
    readonly string advantage,pit;
    static string T(string key)=>("RR_Ana"+key).Translate();
    static string Radius(double? r)=>!r.HasValue?"—":double.IsPositiveInfinity(r.Value)?"∞":$"{r:F1} m";
    string ModelName(int i)=>DefDatabase<RacingCarDef>.GetNamed(report.Models[i].Id).label.Split(' ','\u00A0').Last();
    internal TrackAnalysisView(StartGate gate,TrackAnalysis report){
        this.gate=gate;this.report=report;gravel=new(gate.Map);
        var c=report.Course;var p=report.Points;
        passingBins=new bool[p.Length];
        foreach(var span in report.Regions[(int)AnalysisLayer.Passing])
            for(int i=0;i<span.Count;i++)passingBins[(span.First+i)%p.Length]=true;
        stats=new[]{ $"{c.Track.Length:F0} m",$"{report.Length:F0} m",
            $"{p.Min(x=>x.Station.Width):F1}–{p.Max(x=>x.Station.Width):F1} m",
            Radius(report.TopologyRadius),Radius(report.DrivenRadius),$"{report.LongestParallel:F0} m",
            $"{c.Slots.Count} / {c.Recommended}",
            "—"};
        var finishers=Enumerable.Range(0,report.Models.Length).Where(i=>report.Flying[i].HasValue)
            .OrderBy(i=>report.Flying[i]).ToArray();
        advantage=finishers.Length<2?"":string.Format(T("Edge"),ModelName(finishers[0]),ModelName(finishers[1]),
            report.Flying[finishers[1]].Value-report.Flying[finishers[0]].Value);
        pit=c.Pit is PitLane lane ? $"{T("Pit")} {lane.Length:F0} m   ·   {T("Merge")} {lane.Exit%c.Track.Length:F0} m / {c.Track.Sample(lane.Exit).Width:F1} m" : gate.PitStatus??T("NoPit");
    }
    void EnsureSurvey(){if(zones==null || surveyRevision!=gate.SafetyRevision)Survey();}
    internal void SelectLayer(AnalysisLayer mode){Mode=mode;region=0;if(mode==AnalysisLayer.Safety)EnsureSurvey();}
    internal void Locate(){
        if(Mode==AnalysisLayer.Safety){
            if(zones.Length>0){
                var point=report.Points[(int)(zones[region].Station/report.Step)%report.Points.Length];
                var position=point.Motion?.Pose.P??point.Station.Position;
                CameraJumper.TryJump(GravelConstruction.Pos(position.Cell),gate.Map);
            }
            return;
        }
        var runs=report.Regions[(int)Mode];if(runs.Length==0)return;
        var r=runs[region];var pos=report.DisplayStation(Mode,(r.First+r.Count/2)%report.Points.Length).Position.Cell;
        CameraJumper.TryJump(new IntVec3(pos.X,0,pos.Z),gate.Map);
    }
    internal void Advance()=>report.Pack?.Advance();
    internal void Draw(Rows rows){
        if(report.MinimumSpeed is double min && report.MaximumSpeed is double max)
            stats[^1]=$"{RimRacingMod.SpeedKmh(min):F0}–{RimRacingMod.SpeedKmh(max):F0} km/h";
        string[] labels={"RR_AnaTopologyLength","RR_AnaLineLength","RR_AnaWidth","RR_AnaTopologyRadius",
            "RR_AnaDrivenRadius","RR_AnaParallel","RR_AnaGrid","RR_AnaMeasuredSpeed"};
        for(int row=0;row<3;row++){
            var r=rows.Next(40);
            int columns=row==2?2:3;
            for(int col=0;col<columns;col++){
                int i=row*3+col;var cell=Part(r,col,columns);
                Tiny(new(cell.x+4,cell.y,cell.width-5,17),labels[i].Translate(),Muted);
                Label(new(cell.x+4,cell.y+16,cell.width-5,22),"<b>"+stats[i]+"</b>",Ink);
                if(col<columns-1)Fill(new(cell.xMax,cell.y,1,38),Rule);
            }
        }
        rows.Note(D("Flying"));
        var best=report.Flying.Min();
        for(int i=0;i<report.Models.Length;i++){
            var r=rows.Next(18);var lap=report.Flying[i];
            Tiny(new(r.x,r.y,60,18),ModelName(i),Ink);
            Meter(new(r.x+61,r.y+6,r.width-121,6),(best/lap)??0,lap==best?Purple:TeamInk);
            Tiny(new(r.xMax-56,r.y,56,18),lap?.ToString("F2")??"—",Ink,TextAnchor.MiddleRight);
        }
        if(advantage.Length>0)rows.Note(advantage);
        rows.Note(pit);
        var tabs=rows.Next(28);
        for(int i=0;i<6;i++){
            var mode=(AnalysisLayer)i;
            if(Button(Part(tabs,i,6),T(mode.ToString()),mode==Mode))SelectLayer(mode);
        }
        Strip(rows.Next(16));
        var scale=rows.Next(18);
        Tiny(scale,"0 m",Muted);Tiny(scale,$"{DisplayLength/2:F0} m",Muted,TextAnchor.MiddleCenter);
        Tiny(scale,$"{DisplayLength:F0} m",Muted,TextAnchor.MiddleRight);
        rows.Note(T("Hint"+Mode));
        if(!report.Flying[0].HasValue && (Mode is AnalysisLayer.Speed or AnalysisLayer.Braking or AnalysisLayer.Passing or AnalysisLayer.Safety))
            rows.Note(T("TrialIncomplete"));
        if(Mode==AnalysisLayer.Safety)SafetyCard(rows);else RegionCard(rows);
        rows.Section(D("Pack"));PackControls(rows);
    }
    void Strip(Rect r){
        int n=report.Points.Length,pixels=Math.Max(1,(int)r.width);
        if(Mode==AnalysisLayer.Safety)EnsureSurvey();
        var spans=Mode==AnalysisLayer.Safety?null:report.Regions[(int)Mode];
        SimpleColor Bin(int pixel){
            int first=pixel*n/pixels,end=Math.Max(first+1,(pixel+1)*n/pixels);
            var shade=Shade(first);
            for(int i=first+1;i<end;i++){
                var next=Shade(i);
                if(next is SimpleColor.Orange or SimpleColor.Red or SimpleColor.Yellow or SimpleColor.Magenta)return next;
            }
            return shade;
        }
        int start=0;var color=Bin(0);
        for(int x=1;x<=pixels;x++){
            var next=x<pixels?Bin(x):color;
            if(x<pixels && next==color)continue;
            Fill(new(r.x+start,r.y,x-start,14),Mode==AnalysisLayer.Safety && color==SimpleColor.White?Rule:Tint(color));start=x;color=next;
        }
        void Underline(int first,int count)=>Fill(new(r.x+r.width*first/n,r.y+14,Math.Max(2,r.width*count/n),2),Ink);
        if(spans==null){if(zones.Length>0)Underline((int)(zones[region].Station/report.Step),1);return;}
        if(spans.Length==0)return;
        var span=spans[region];int tail=Math.Min(span.Count,n-span.First);
        Underline(span.First,tail);if(tail<span.Count)Underline(0,span.Count-tail);
    }
    void Navigation(Rect r,int count){
        if(Button(new(r.xMax-148,r.y+2,66,25),T("Next")))region=(region+1)%count;
        if(Button(new(r.xMax-78,r.y+2,76,25),T("Locate")))Locate();
    }
    void RegionCard(Rows rows){
        var runs=report.Regions[(int)Mode];if(runs.Length==0){rows.Note(T("None"));return;}
        var span=runs[region];var r=rows.Next(31);Fill(r,Panel);
        int end=span.First+span.Count;
        double startMetres=span.First*DisplayStep;
        string distance=end>report.Points.Length
            ? $"{startMetres:F0}–{DisplayLength:F0} / 0–{(end-report.Points.Length)*DisplayStep:F0} m"
            : $"{startMetres:F0}–{end*DisplayStep:F0} m";
        Label(new(r.x+4,r.y,r.width-156,31),$"<b>{region+1}/{runs.Length}</b>   {distance}",Ink);
        int index=(span.First+span.Count/2)%report.Points.Length;
        var point=report.Points[index];
        var station=report.DisplayStation(Mode,index);
        Navigation(r,runs.Length);
        if(Mode==AnalysisLayer.Passing && report.Pack is { } experiment){
            int count=0;
            for(int j=0;j<span.Count;j++)count+=experiment.Passes[(span.First+j)%report.Points.Length];
            rows.Note(string.Format(T("ObservedPasses"),count));
        }
        else if(Mode==AnalysisLayer.Bottleneck)
            rows.Note(string.Format(T("CentreRoom"),point.CentreRoom));
        else if((Mode is AnalysisLayer.Speed or AnalysisLayer.Braking) && point.Motion is { } m)
            rows.Note(string.Format(T("Pedals"),RimRacingMod.SpeedKmh(m.Speed),m.Throttle,point.PeakBrake));
        else
            rows.Note($"{T("Width")} {station.Width:F1} m");
    }
    void SafetyCard(Rows rows){
        if(zones.Length==0){rows.Note(T("None"));return;}
        var z=zones[region];var r=rows.Next(31);Fill(r,Panel);
        Label(new(r.x+4,r.y,110,31),$"{region+1}/{zones.Length} · {z.Station:F0} m",Ink);
        Tag(new(r.x+115,r.y+5,r.width-268,21),T("Risk"+z.Risk),z.Risk switch{SafetyRisk.Obstacle=>Bad,SafetyRisk.TightBend=>Accent,_=>Warn});
        Navigation(r,zones.Length);
        var settings=rows.Next(30);
        for(int i=0;i<3;i++)if(Button(Part(settings,i,5),(i+2)+" m",depth==i+2)){depth=i+2;Survey();}
        if(Button(Part(settings,3,5),T("SingleZone"),!allZones))allZones=false;
        if(Button(Part(settings,4,5),T("AllZones"),allZones))allZones=true;
        int count=PreviewSafety().Length;
        if(count==0)rows.Note(T("NoSpace"));
        else if(Button(rows.Next(30),T("BuildSafety")+" · "+count+" "+T("Cells"),Style.Primary))BuildSafety();
    }
    void PackControls(Rows rows){
        var exp=report.Pack;
        if(exp==null){
            if(report.Course.Slots.Count>=2 && Button(rows.Next(30),T("Run")))report.StartPack();
            return;
        }
        var race=exp.Race;var finish=race.Cars.Where(c=>c.Finish>=0).Select(c=>c.Finish).ToArray();
        rows.Note($"{T(exp.Done?"Result":"Running")} · {race.Ticks/60d:F1} s");
        var top=rows.Next(38);var bottom=rows.Next(38);
        void Stat(Rect r,string key,string value){
            Tiny(new(r.x+3,r.y,r.width-5,16),T(key),Muted);
            Label(new(r.x+3,r.y+15,r.width-5,22),value,Ink);
        }
        Stat(Part(top,0,2),"Finish",$"{finish.Length}/{race.Cars.Length}");
        Stat(Part(top,1,2),"Pass",(race.LeftPasses+race.RightPasses-race.LappingPasses).ToString());
        Stat(Part(bottom,0,2),"Clear",finish.Length<2?"—":$"{finish.Max()-finish.Min():F1} s");
        Stat(Part(bottom,1,2),"Queue",exp.DelaySeconds>0?$"{exp.Hotspot*exp.BinSize:F0} m · {exp.DelaySeconds:F1} s":T("NoQueue"));
    }
    internal void DrawMap(){
        if(Mode==AnalysisLayer.Safety){
            EnsureSurvey();
            GenDraw.DrawFieldEdges(PreviewSafety().Select(GravelConstruction.Pos).ToList(),new Color(1,.74f,.22f));return;
        }
        var pts=report.Points;
        var runs=report.Regions[(int)Mode];
        for(int i=0;i<pts.Length;i++){
            var a=report.DisplayStation(Mode,i);
            var shade=Shade(i);
            Line(report.Boundary(Mode,i),report.Boundary(Mode,(i+1)%pts.Length),shade,.25f);
            if(Mode==AnalysisLayer.Width && i%3==0)
                Line(a.Position-a.Forward.Left*a.RightWidth,a.Position+a.Forward.Left*a.LeftWidth,shade,.12f);
        }
        if(runs.Length>0){
            var r=runs[region];var st=report.DisplayStation(Mode,(r.First+r.Count/2)%pts.Length);
            Line(st.Position-st.Forward.Left*st.RightWidth,st.Position+st.Forward.Left*st.LeftWidth,SimpleColor.White,.35f);
        }
    }
    SimpleColor Shade(int i){var p=report.Points[i];return Mode switch{
                AnalysisLayer.Speed=>p.Motion==null?SimpleColor.White:p.High?SimpleColor.Yellow:SimpleColor.Blue,
                AnalysisLayer.Width=>SimpleColor.Cyan,
                AnalysisLayer.Braking=>p.Motion==null?SimpleColor.White:p.Brake?SimpleColor.Red:SimpleColor.Blue,
                AnalysisLayer.Bottleneck=>p.Narrow?SimpleColor.Red:SimpleColor.Green,
                AnalysisLayer.Safety=>safetyStations[i]?SimpleColor.Orange:SimpleColor.White,
                _=>passingBins[i]?SimpleColor.Magenta:SimpleColor.Blue
            };
    }
    static void Line(V a,V b,SimpleColor color,float width){
        Vector3 At(V p)=>new((float)p.X,AltitudeLayer.MetaOverlays.AltitudeFor(),(float)p.Z);
        GenDraw.DrawLineBetween(At(a),At(b),SolidColorMaterials.SimpleSolidColorMaterial(Tint(color),false),width);
    }
    static Color Tint(SimpleColor color)=>color switch{
            SimpleColor.Orange=>new Color(1,.74f,.22f),SimpleColor.Blue=>new Color(.25f,.53f,1),SimpleColor.Cyan=>Color.cyan,SimpleColor.Red=>Color.red,
            SimpleColor.Magenta=>Color.magenta,SimpleColor.Green=>Color.green,SimpleColor.Yellow=>Color.yellow,_=>Color.white
        };
}

using System;
using System.Linq;
using RimRacing.Core;
using RimRacing.Presentation;
using UnityEngine;
using Verse;
using static RimRacing.Integration.PressText;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

// A read-only index into existing rosters and classifications. Rebuild only when opened.
internal sealed class LineageWindow : PitWallWindow {
    sealed record Line(int Year,int Color,string Name,string Result,string Owner,string Car,string People,
        string[] Changes,float Top,float Height);
    readonly Line[] lines;
    readonly string heading,first,seat,brand;
    readonly float height;
    Vector2 scroll;
    internal Rect BackButton {get;private set;}
    internal int Count=>lines.Length;
    internal string CurrentBrand=>heading;

    static string Investor(TeamOrigin owner)=>owner?.Control switch {
        null=>L("Unknown"),
        ControlKind.Management=>L("ByManagement"),
        ControlKind.Trust=>L("ByTrust"),
        _ when owner.Owner==FactionTeams.Fra=>L("ByFra"),
        _=>owner.Investor??L("Unknown")
    };

    internal LineageWindow(string id,FinishRow[] archive,WindowLayer parent){
        draggable=true;forcePause=false;doCloseX=false;absorbInputAroundWindow=false;
        preventCameraMotion=false;closeOnClickedOutside=false;layer=parent;
        var record=PaddockHistory.Entry(id,FraOffice.Current.Championships,archive);
        heading=record.Years.FirstOrDefault()?.Team.Name??L("Unknown");
        first=record.Years.Length>0?L("OnFile",record.Years[^1].Year):"";
        seat=L("Honours",record.SeatTitles,record.SeatWins);
        brand=L("Honours",record.BrandTitles,record.BrandWins);
        float y=0;
        lines=record.Years.Select(s=>{
            var team=s.Team;var d=team.Department;
            var badge=s.LastBadge();
            var drivers=s.Starts.Where(r=>r.DriverName!=null).DistinctBy(r=>r.CompetitorKey??r.DriverName)
                .Select(r=>DriverText.Show(r)).ToArray();
            bool raced=drivers.Length>0;
            if(!raced)drivers=team.Drivers?.Select(r=>DriverText.Show(r)).ToArray()??[];
            var people=L(raced?"Raced":"Roster",string.Join("   /   ",drivers));
            var parts=s.Package;
            string machine=parts==null?"—":((char)('A'+parts.Model)).ToString()+"   /   "+
                L(!parts.Aero?"StockAero":parts.Wing==1?"LowDrag":parts.Wing==2?"HighLoad":"Balanced");
            string car=d==null?machine:machine+"   /   "+L("Chief",d.Unit,DriverText.Engineer(d),d.Grade);
            string result=s.Standing==null?L("Pending"):L("YearResult",s.Rank,s.Standing.Points,s.Standing.Places.FirstOrDefault());
            if(s.Standing?.Mixed==true)result=L("SharedSeat")+"   ·   "+result;
            string[] changes=s.Changes.Select(c=>L("Day",c.Day)+"   /   "+Ownership(c)).ToArray();
            float h=92+changes.Length*24;
            var line=new Line(s.Year,badge.Color,badge.Code+"   "+badge.Name,result,
                L("Backer",Investor(badge.Origin)),car,people,changes,y,h);
            y+=h;return line;
        }).ToArray();
        height=y;
    }

    public override Vector2 InitialSize=>new(Math.Min(UI.screenWidth-26,914),Math.Min(UI.screenHeight-40,578));
    public override void DoWindowContents(Rect r){
        Fill(r,Surface);
        float x=WindowHeader(new(0,0,r.width,42),null,fixedLogoSlot:true);
        float stamp=Math.Max(x+174,r.width*.56f);
        FitLabel(new(x,0,stamp-x-6,42),L("Lineage")+"   /   "+heading,Ink,GameFont.Medium,true);
        FitLabel(new(stamp,3,Math.Min(211,r.width-stamp-42),36),first,Muted);
        if(Widgets.CloseButtonFor(r)){Close();return;}
        float half=r.width*.5f;
        for(int i=0;i<2;i++){
            float start=i*half;
            Fill(new(start,43,half-1,62),i==0?Panel:Home);
            FitLabel(new(start+15,44,half-28,25),i==0?L("EntryRecord"):L("BrandRecord",heading),i==0?Muted:Accent);
            FitLabel(new(start+15,68,half-28,34),i==0?seat:brand,Ink,GameFont.Medium,true);
        }
        var area=new Rect(0,109,r.width,r.height-156);
        float w=BeginScroll(area,ref scroll,height);
        try{
            foreach(var row in lines){
                float y=row.Top;
                if(y>scroll.y+area.height)break;
                if(y+row.Height<scroll.y)continue;
                var block=new Rect(0,y,w,row.Height-3);
                Fill(block,Mouse.IsOver(block)?Hover:Panel);
                Fill(new(75,y+10,4,row.Height-23),TeamRegistry.Tint(row.Color));
                FitLabel(new(9,y+4,64,35),row.Year.ToString(),Ink,GameFont.Medium,true);
                float split=w*.5f;
                FitLabel(new(93,y+3,split-98,29),row.Name,Ink,GameFont.Small,true);
                FitLabel(new(split,y+3,w-split-14,29),row.Result,Accent,GameFont.Small,true,TextAnchor.MiddleRight);
                FitLabel(new(93,y+31,split-98,25),row.Owner,Muted);
                FitLabel(new(split,y+31,w-split-14,25),row.Car,Muted,GameFont.Small,false,TextAnchor.MiddleRight);
                FitLabel(new(93,y+57,w-107,25),row.People,Ink);
                for(int j=0;j<row.Changes.Length;j++)FitLabel(new(93,y+82+j*24,w-107,24),row.Changes[j],Warn);
            }
        }finally{EndScroll(ref scroll);}
        BackButton=new(10,r.height-39,137,30);
        if(Button(BackButton,L("BackToResults")))Close(false);
        FitLabel(new(160,r.height-43,r.width-174,37),L("LineageNote"),Muted,GameFont.Tiny);
    }
}

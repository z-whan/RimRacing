using System;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using Verse;
using RimRacing.Core;

namespace RimRacing.Integration;

internal static partial class RaceUI {
    internal static void FitLabel(Rect r,string value,Color color,GameFont font=GameFont.Small,bool bold=false,TextAnchor align=TextAnchor.MiddleLeft){
        if(string.IsNullOrEmpty(value) || r.width<4)return;
        var old=Text.Font;string shown;
        try{Text.Font=font;shown=value.Truncate(r.width-2);}finally{Text.Font=old;}
        Label(r,bold?"<b>"+shown+"</b>":shown,color,align,font);
        if(shown!=value)TooltipHandler.TipRegion(r,value);
    }
    internal sealed class StandingsTable {
        readonly ChampionshipSeason.Standing[] ranks;
        readonly CalendarRound[] rounds;
        readonly bool teams;
        readonly string[] info;
        readonly Color[] colors;
        readonly bool[] home;
        readonly (string text,Color color,bool bold)[,] cells;
        Vector2 scroll,pinnedScroll;
        int offset=-1;
        internal StandingsTable(ChampionshipSeason season,CalendarRound[] rounds,FinishRow[] history,bool teams){
            this.teams=teams;this.rounds=rounds;
            ranks=(teams?season.Final?.Teams:season.Final?.Drivers)??season.Table(history,teams);
            colors=new Color[ranks.Length];info=new string[ranks.Length];home=new bool[ranks.Length];
            cells=new (string,Color,bool)[ranks.Length,rounds.Length];
            var registered=season.Teams.Where(t=>t.Id!=season.Admission?.Replaced).ToArray();
            var local=season.Admission?.Application;
            for(int i=0;i<ranks.Length;i++){
                string id=ranks[i].Id;
                var mine=history.Where(r=>(teams?r.TeamId:r.CompetitorKey)==id).ToArray();
                var team=registered.FirstOrDefault(t=>teams?t.Id==id:t.Drivers.Any(d=>"rr-driver-"+d.Talent.Id==id));
                home[i]=teams?id==local?.Team:local?.Regulars.Any(s=>s?.Driver==id)==true || mine.Any(r=>r.TeamId==ColonyTeam.Id);
                colors[i]=TeamRegistry.Tint(mine.LastOrDefault()?.TeamColor??(home[i]?TeamRegistry.Current.Color:team?.Color??0x687177));
                // V1.1: drivers show the full team name in the shared second column; codes stay in the tooltip-free tower.
                info[i]=teams?string.Join(" / ",mine.Where(r=>r.Grid>0).Select(r=>DriverText.Show(r)).Where(n=>n!=null).Distinct()):
                    mine.LastOrDefault()?.TeamName??(home[i]?local?.Name:team?.Name)??mine.LastOrDefault()?.TeamCode??"—";
                if(teams && info[i].Length==0)info[i]=string.Join(" / ",home[i]?local.Regulars.Select(s=>DriverText.Show(s.Driver,s.Name)):team?.Drivers.Select(d=>DriverText.Show(d))??Enumerable.Empty<string>());
                for(int j=0;j<rounds.Length;j++){
                    string key=rounds[j].Id;var rows=mine.Where(r=>r.EventId==key).ToArray();var row=rows.FirstOrDefault();
                    var cell=("·",Disabled,false);
                    if(season.Decisions.GetValueOrDefault(key)=="Complete"){
                        if(teams){int pts=rows.Sum(ChampionshipSeason.RoundPoints);cell=(pts.ToString(),pts==0?Disabled:Ink,false);}
                        else if(row==null || row.Status==EntryStatus.DNS)cell=("—",Disabled,false);
                        else if(row.Status is not (EntryStatus.Finished or EntryStatus.Lapped))cell=("R",Bad,false);
                        else{
                            bool fast=row.Best.HasValue && row.Best==history.Where(a=>a.EventId==key).Min(a=>a.Best);
                            cell=(row.Rank?.ToString()??"—",fast?Purple:row.Rank==1?Yellow:row.Rank<=3?Ink:row.Rank<=10?TeamInk:Disabled,fast || row.Rank<=3);
                        }
                    }else if(season.Decisions.ContainsKey(key))cell=("—",Disabled,false);
                    cells[i,j]=cell;
                }
            }
        }
        internal int RoundOffset=>offset;
        // V1.1: both championship tables share one column grid so the round, points and gap columns line up between tabs.
        const float PosW=32,StripeW=8,WinsW=48,PodiumW=56,PtsW=56,GapW=52,MinRound=36,MaxRound=46;
        internal void Draw(Rect r,int next){
            float line=teams?32:24,bodyWidth=r.width-ScrollGutter;
            float fixedW=PosW+StripeW+WinsW+PodiumW+PtsW+GapW;
            float nameW=Mathf.Clamp(bodyWidth*.2f,130,210),infoW=Mathf.Clamp(bodyWidth*.18f,110,200);
            int vis=Mathf.Clamp((int)((bodyWidth-fixedW-nameW-infoW)/MinRound),1,8);
            int limit=Math.Max(0,rounds.Length-vis);
            offset=Math.Clamp(offset<0?next-vis+2:offset,0,limit);
            float y=r.y;
            if(limit>0){
                Fill(new(r.x,y,r.width,28),RowB);
                Tiny(new(r.x+8,y,230,28),"RR_FraPageRange".Translate(offset+1,Math.Min(offset+vis,rounds.Length),rounds.Length),Muted);
                Tiny(new(r.x+240,y,r.width-310,28),FraWindow.T("PageHint"),Disabled,TextAnchor.MiddleRight);
                if(Button(new(r.xMax-62,y+3,26,22),"◀",offset>0?Style.Default:Style.Disabled))offset=Math.Max(0,offset-4);
                if(Button(new(r.xMax-31,y+3,26,22),"▶",offset<limit?Style.Default:Style.Disabled))offset=Math.Min(limit,offset+4);
                y+=28;
            }
            int columns=Math.Min(vis,rounds.Length);
            float roundW=Mathf.Clamp((bodyWidth-fixedW-nameW-infoW)/Math.Max(1,columns),MinRound,MaxRound);
            // Width left after the round columns reach their cap goes to the two text columns, never to a blank edge.
            float spare=Math.Max(0,bodyWidth-fixedW-nameW-infoW-columns*roundW);
            nameW+=spare*.5f;infoW+=spare*.5f;
            void DrawLine(float x,float top,int i){
                bool header=i<0;
                void Cell(float width,string label,Color color,bool bold=false,TextAnchor align=TextAnchor.MiddleLeft){
                    FitLabel(new(x+3,top,width-5,header?24:line),label,color,header?GameFont.Tiny:GameFont.Small,bold,align);x+=width;
                }
                Cell(PosW,header?FraWindow.T("Pos"):(i+1).ToString(),header?Muted:i==0?Yellow:Ink,false,TextAnchor.MiddleCenter);
                if(!header)Fill(new(x,top+5,4,line-10),colors[i]);x+=StripeW;
                Cell(nameW,header?T(teams?"Team":"Driver"):teams?ranks[i].Name:DriverText.Show(ranks[i].Id,ranks[i].Name),header?Muted:home[i]?Accent:Ink,!header && home[i]);
                Cell(infoW,header?T(teams?"Driver":"Team"):info[i],Muted);
                for(int j=0;j<columns;j++){
                    int k=offset+j;
                    if(header)Cell(roundW,(j==0 && offset>0?"‹":"")+"R"+(k+1)+(j==columns-1 && offset<limit?"›":""),next==k?Warn:Muted,false,TextAnchor.MiddleCenter);
                    else{var c=cells[i,k];Cell(roundW,c.text,c.color,c.bold,TextAnchor.MiddleCenter);}
                }
                var places=header?null:ranks[i].Places is {Length:>=3} p?p:new int[3];
                Cell(WinsW,header?"RR_ProfileWins".Translate().ToString():places[0].ToString(),header?Muted:places[0]>0?Ink:Disabled,false,TextAnchor.MiddleRight);
                int podiums=header?0:places.Take(3).Sum();
                Cell(PodiumW,header?"RR_ProfilePodiums".Translate().ToString():podiums.ToString(),header?Muted:podiums>0?Ink:Disabled,false,TextAnchor.MiddleRight);
                Cell(PtsW,header?FraWindow.T("Pts"):ranks[i].Points.ToString(),header?Muted:Ink,!header,TextAnchor.MiddleRight);
                Cell(GapW,header?FraWindow.T("Gap"):i==0?"—":"−"+(ranks[0].Points-ranks[i].Points),Muted,false,TextAnchor.MiddleRight);
            }
            void Row(float top,int i){
                var box=new Rect(0,top,bodyWidth,line);
                RowBackground(box,i,home[i],false);DrawLine(0,top,i);
                if(i==9)Fill(new(0,box.yMax-2,bodyWidth,2),Rule);
                if(Widgets.ButtonInvisible(box)){
                    if(teams)Find.WindowStack.Add(new HistoryWindow(team:ranks[i].Id));else RaceWindows.Career(ranks[i].Id);
                }
            }
            Fill(new(r.x,y,r.width,24),Stripe);DrawLine(r.x,y,-1);y+=24;
            float available=r.yMax-y-28,body=available;
            int[] pinned=Array.Empty<int>();
            // Shrinking the viewport can uncover another local driver at its lower edge.
            for(int n=0;n<=ranks.Length;n++){
                scroll.y=Mathf.Clamp(scroll.y,0,Mathf.Max(0,ranks.Length*line-body));
                pinned=Enumerable.Range(0,ranks.Length).Where(i=>home[i] && (i*line+line<=scroll.y || i*line>=scroll.y+body)).ToArray();
                float updated=available-(pinned.Length==0?0:Math.Min(available*.45f,22+pinned.Length*line));
                if(Math.Abs(body-updated)<1)break;body=updated;
            }
            BeginScroll(new Rect(r.x,y,bodyWidth+ScrollGutter,body),ref scroll,ranks.Length*line);
            try{for(int i=0;i<ranks.Length;i++)Row(i*line,i);}finally{EndScroll(ref scroll);}
            if(pinned.Length>0){
                float py=y+body;Fill(new(r.x,py,r.width,2),Accent);Tiny(new(r.x+6,py+2,r.width-12,20),FraWindow.T("Pinned"),Accent);
                BeginScroll(new Rect(r.x,py+22,bodyWidth+ScrollGutter,available-body-22),ref pinnedScroll,pinned.Length*line);
                try{for(int j=0;j<pinned.Length;j++)Row(j*line,pinned[j]);}finally{EndScroll(ref pinnedScroll);}
            }
            FitLabel(new(r.x+6,r.yMax-27,r.width-12,26),FraWindow.T(teams?"WccLegend":"WdcLegend"),Muted,GameFont.Tiny);
        }
    }
}

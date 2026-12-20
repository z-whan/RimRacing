using System;
using System.Linq;
using System.Collections.Generic;
using RimWorld;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class HostDesk:PitWallWindow {
    readonly int year;
    readonly string eventId;
    string selectedTeam;
    Vector2 scroll;
    float measured=391;
    static string T(string key)=>("RR_Host"+key).Translate();
    internal HostDesk(int year,string eventId){
        this.year=year;this.eventId=eventId;draggable=true;forcePause=false;absorbInputAroundWindow=false;preventCameraMotion=false;closeOnClickedOutside=false;
    }
    public override Vector2 InitialSize=>new(Math.Min(570,UI.screenWidth-16),Math.Min(560,UI.screenHeight-32));
    public override void DoWindowContents(Rect rect){
        var office=FraOffice.Current;var r=office.Book.Seasons.GetValueOrDefault(year)?.FirstOrDefault(q=>q.Id==eventId);
        if(r==null){Close(false);return;}
        var gate=office.HostGate(r);var season=office.Championships.GetValueOrDefault(year);var manager=gate?.Map.GetComponent<RaceManager>();
        float w=rect.width;
        RaceUI.Fill(rect,RaceUI.Panel);RaceUI.WindowHeader(new(0,0,w,40),r.Name+" GP",true);
        RaceUI.Tag(new(w-107,9,68,21),FraWindow.T("HomeTag"),RaceUI.Accent);
        if(Widgets.CloseButtonFor(rect)){Close();return;}
        int days=(year-FraOffice.Year)*60+r.Day-FraOffice.Day;
        RaceUI.Fill(new(0,40,w,44),RaceUI.RowB);RaceUI.Tiny(new(8,40,w*.6f,44),r.Id+" · "+year+" · "+FraWindow.DayLabel(r.Day)+" · "+r.Laps+" "+FraWindow.T("Laps"),RaceUI.Muted);
        RaceUI.Tiny(new(w*.59f,40,w*.4f,44),days==0?T("Today"):days>0?"RR_HostDaysLeft".Translate(days):"RR_FraPassed".Translate(-days),days==0?RaceUI.Warn:RaceUI.Muted,TextAnchor.MiddleRight);
        if(season?.Decisions.TryGetValue(r.Id,out var decision)==true){
            RaceUI.Label(new(12,90,w-24,30),FraWindow.T(decision),RaceUI.Muted);
            if(decision=="Complete" && RaceUI.Button(new(12,130,w-24,30),T("Results")))Find.WindowStack.Add(new HistoryWindow(eventId:r.Id));
            return;
        }
        if(season?.OnSite.ContainsKey(r.Id)==true){
            if(manager?.Weekend?.Data.EventId==r.Id && RaceUI.Button(new(12,90,w-24,30),T("Standings")))Find.WindowStack.Add(new StandingsWindow(manager));
            return;
        }
        string status=office.HostStatus(r);
        bool area=gate!=null && ViewingArea.Usable(gate.Map,gate.SpectatorArea);
        bool canStart=days==0 && area && status=="Ready" && season!=null && season.Final==null && r.Day>=season.FirstDay;
        float footer=rect.height-53;
        RaceUI.Fill(new(0,footer,w,53),RaceUI.RowB);
        bool relinquish=season!=null && year==FraOffice.Year && FraOffice.Day<=r.Day;
        if(RaceUI.Button(new(7,footer+11,155,30),T("Decline"),relinquish?RaceUI.Style.Default:RaceUI.Style.Disabled,null,RaceUI.Bad))
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(T("Withdraw"),()=>{
                if(!season.OnSite.ContainsKey(r.Id))season.Decisions.TryAdd(r.Id,"NotHeld");
            }));
        string reason=days!=0?T("OnlyRaceDay"):!area?T("PickArea"):T(status);
        RaceUI.FitLabel(new(169,footer+5,w-348,42),canStart?"":reason,RaceUI.Muted,GameFont.Tiny);
        if(RaceUI.Button(new(w-175,footer+11,168,30),T("Start"),canStart?RaceUI.Style.Primary:RaceUI.Style.Disabled,reason)){
            if(office.StartHost(r,gate.SpectatorArea)){Close();Find.WindowStack.Add(new StandingsWindow(manager));}
            else Messages.Message(T("CheckArea"),MessageTypeDefOf.RejectInput,false);
        }
        var teams=season?.Teams??Array.Empty<RivalTeam>();var app=season?.Admission?.Application;
        var seats=office.Entries.Invitations.GetValueOrDefault(r.Id)?.Seats;
        string local=seats?.Any(s=>s!=null)==true?string.Join(" / ",seats.Where(s=>s!=null).Select(s=>DriverText.Show(s.Driver,s.Name))):T("External");
        // V1.1: the body is measured each frame; the window grows or shrinks to it within the screen.
        var body=new Rect(0,84,w,footer-84);
        RaceUI.FitWindowHeight(this,84+measured+53);
        w=RaceUI.BeginScroll(body,ref scroll,measured);
        float y=0;
        try{
            Rect Row(float h){var box=new Rect(7,y,w-14,h);y+=h;return box;}
            RaceUI.SectionBar(Row(25),T("Requirements"));
            void Check(string key,bool ok){
                var row=Row(24);RaceUI.CheckMark(new(13,row.y+5,14,14),ok);RaceUI.Label(new(36,row.y,w-50,24),T(key),RaceUI.Ink);
            }
            Check("Certificate",office.HostCertificate(gate,r));
            Check("MapFree",manager!=null && !manager.ActivityBusy);
            Check("Clear",gate!=null && !GenHostility.AnyHostileActiveThreatToPlayer(gate.Map));Check("Viewing",area);
            RaceUI.FitLabel(Row(24),T("Deadline"),RaceUI.Muted,GameFont.Tiny);
            RaceUI.SectionBar(Row(25),T("Grid"),T("TeamHint"));
            float width=(w-14)/5;int index=0;float top=y;string names="";
            foreach(var team in teams){
                bool home=team.Id==season.Admission?.Replaced;string id=home?app.Team:team.Id;
                var chip=new Rect(7+index%5*width,top+(index/5)*27,width-3,24);
                if(RaceUI.Button(chip,home?app.Code:team.Code,id==selectedTeam || home))selectedTeam=id;
                RaceUI.Fill(new(chip.x+2,chip.y+4,3,16),home?ColonyTeam.Paint(0):TeamRegistry.Tint(team.Color));
                if(selectedTeam==id)names=home?local:string.Join(" / ",team.Drivers.Select(d=>DriverText.Show(d)));index++;
            }
            y+=Mathf.CeilToInt(index/5f)*27;
            RaceUI.FitLabel(Row(23),names,RaceUI.Ink);RaceUI.FitLabel(Row(24),T("Local")+" · "+local,RaceUI.Muted);
            RaceUI.SectionBar(Row(25),T("Viewing"));y+=5;
            if(gate!=null)ViewingArea.Picker(Row(28),gate,gate.SpectatorArea,a=>gate.SpectatorArea=a,true,this);
        }finally{RaceUI.EndScroll(ref scroll);measured=y+8;}
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimRacing.Presentation;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;
using static RimRacing.Integration.PressText;

namespace RimRacing.Integration;

// This window is the single place to subscribe and browse the colony's annuals.
// Only the selected year resolves race detail.
internal sealed class AnnualWindow : PitWallWindow
{
    readonly RaceArchive archive=Current.Game.GetComponent<RaceArchive>();
    readonly Color ivory=TeamRegistry.Tint(0xF2F0E7),navy=TeamRegistry.Tint(0x182731);
    internal readonly Dictionary<string,Rect> Layout=new();
    Vector2 scroll,page;
    int group,year;
    int[] groups=Array.Empty<int>();
    bool confirming;
    string headline,byline;
    List<(string tag,string body)> stories=new();
    int revision=-1;

    internal static void Open()
    {
        if(!RacingCareer.Local)return;
        var view=Find.WindowStack.WindowOfType<AnnualWindow>();
        if(view!=null)Find.WindowStack.Notify_ClickedInsideWindow(view);
        else Find.WindowStack.Add(new AnnualWindow());
    }

    AnnualWindow()
    {
        draggable=true;forcePause=false;doCloseX=false;absorbInputAroundWindow=false;
        preventCameraMotion=false;closeOnClickedOutside=false;
    }
    public override Vector2 InitialSize=>new(Math.Min(UI.screenWidth-24,1040),Math.Min(UI.screenHeight-36,620));
    void Select(int y)
    {
        year=y;group=y-y%5;page=default;
        if(y==0)return;
        var book=archive.Edition(y);
        headline=SeasonTitle(book);
        byline=L("Teams")+"   /   "+(book.Constructors.Length==0?"—":Names(book.Constructors,true));
        stories=SeasonNotes(book);
    }

    public override void DoWindowContents(Rect r)
    {
        if(!RacingCareer.Local){Close(false);return;}
        var shelf=archive.Annuals;
        if(revision!=shelf.Revision){
            revision=shelf.Revision;scroll=default;Layout.Clear();confirming=false;
            groups=shelf.Years.Select(y=>y-y%5).Distinct().Reverse().ToArray();
            Select(shelf.Contains(year)?year:shelf.Years.LastOrDefault());
        }
        Fill(r,Surface);
        float logo=WindowHeader(new(0,0,r.width,44),null,true,fixedLogoSlot:true);
        FitLabel(new(logo,0,r.width-logo-210,44),L("Shelf"),Ink,GameFont.Medium,true);
        if(Widgets.CloseButtonFor(r)){Close();return;}
        var current=new Rect(r.width-185,7,143,30);
        Layout["current"]=current;
        if(Button(current,L("Name"))){PressWindow.Open();Close(false);return;}

        SectionBar(new Rect(0,44,r.width,28),L("Subscribe"),L("ThisSave"));
        var years=shelf.Years;
        // A second click at the old unsubscribe position must never confirm deletion.
        if(confirming){
            Label(new(176,76,r.width-340,64),L("ConfirmText",Math.Max(0,years.Count-1)),Warn,TextAnchor.MiddleLeft,GameFont.Small,true);
            var cancel=Layout["cancel"]=new Rect(r.width-148,91,132,32);
            var yes=Layout["confirm"]=new Rect(16,91,144,32);
            if(Button(cancel,L("CancelOff")))confirming=false;
            if(Button(yes,L("ConfirmOff"),Style.Default,textColor:Warn)){
                confirming=false;archive.Subscribe(PressDelivery.Off);return;
            }
        }else{
            float w=(r.width-48)/3;
            for(int i=0;i<3;i++){
                var option=(PressDelivery)i;
                var card=Layout[option.ToString()]=new Rect(16+i*(w+8),80,w,32);
                bool on=shelf.Delivery==option;
                if(Button(card,L("Mode"+option),on?Style.On:Style.Default,L("Hint"+option)) && !on){
                    if(option==PressDelivery.Off)confirming=true;
                    else archive.Subscribe(option);
                    return;
                }
            }
            TinyFit(new(16,113,r.width-32,28),L("Hint"+shelf.Delivery),shelf.Delivery==PressDelivery.Off?Warn:Muted);
        }
        SectionBar(new Rect(0,143,r.width,28),L("Volumes"),L("IssueCount",years.Count));
        if(years.Count==0){
            Label(new(20,180,r.width-40,r.height-224),L("EmptyShelf"),Muted,TextAnchor.MiddleCenter,GameFont.Small,true);
            return;
        }
        var pane=new Rect(10,179,Math.Clamp(r.width*.24f,175,246),r.height-221);
        int count=0;
        for(int n=group;n<group+5;n++)if(shelf.Contains(n))count++;
        float heightNeeded=groups.Length*40+count*34;
        bool clipped=Overflows(pane,heightNeeded);
        if(!clipped)scroll=default;
        float width=clipped?BeginScroll(pane,ref scroll,heightNeeded):pane.width;
        float left=clipped?0:pane.x;
        int pick=0;
        void MarkRow(string key,Rect rect){
            if(clipped)rect.position+=pane.position-scroll;
            Layout[key]=rect;
        }
        try{
            float y=clipped?0:pane.y;
            foreach(int start in groups){
                if(clipped && y>scroll.y+pane.height)break;
                bool active=start==group;
                var row=new Rect(left,y,width-4,36);
                if(!clipped || y+36>=scroll.y){
                    MarkRow("group"+start,row);
                    if(Button(row,(active?"▾   ":"▸   ")+start+" – "+(start+4),active) && !active)
                        pick=years.Last(n=>n-n%5==start);
                }
                y+=40;
                if(!active)continue;
                for(int n=start+4;n>=start;n--){
                    if(!shelf.Contains(n))continue;
                    var sub=new Rect(left+14,y,width-18,31);
                    MarkRow("year"+n,sub);
                    Fill(sub,n==year?Selected:Mouse.IsOver(sub)?Hover:Panel);
                    Fill(new(left+14,y,3,31),n==year?Accent:Rule);
                    FitLabel(new(left+28,y,width-38,31),L("Issue",n),n==year?Accent:Ink);
                    if(Widgets.ButtonInvisible(sub))pick=n;
                    y+=34;
                }
            }
        }finally{if(clipped)EndScroll(ref scroll);}
        if(pick!=0){
            Select(pick);
            scroll.y=Math.Min(scroll.y,Array.IndexOf(groups,group)*40);
        }
        var sheet=new Rect(pane.xMax+8,pane.y,r.width-pane.xMax-20,pane.height);
        Fill(sheet,ivory);
        float x=sheet.x+18,usable=sheet.width-36;
        FitLabel(new(x,sheet.y+8,usable-144,34),year+"   /   "+L("Annual"),navy,GameFont.Medium,true);
        var read=Layout["read"+year]=new Rect(sheet.xMax-147,sheet.y+10,130,30);
        if(Button(read,L("Read"),Style.Primary)){PressWindow.Open(year,"summary");Close(false);return;}
        Fill(new(x,sheet.y+48,usable,2),navy);
        float body=usable-ScrollGutter;
        float h=WrappedHeight(headline,body,GameFont.Medium)+10;
        float Height(string text)=>WrappedHeight(text,body,GameFont.Small)+46;
        BeginScroll(new(x,sheet.y+57,usable,sheet.height-66),ref page,h+36+stories.Sum(p=>Height(p.body)));
        try{
            Label(new(0,0,body,h),headline,navy,TextAnchor.MiddleLeft,GameFont.Medium,true);
            FitLabel(new(0,h,body,28),byline,navy,GameFont.Small,true);
            float top=h+36;
            foreach(var story in stories){
                float height=Height(story.body);
                Fill(new(0,top,body,1),TeamRegistry.Tint(0xBBC7C2));
                FitLabel(new(0,top+4,body,24),story.tag,TeamRegistry.Tint(0x08665D),GameFont.Small,true);
                Label(new(0,top+29,body,height-30),story.body,navy,TextAnchor.UpperLeft,GameFont.Small,true);
                top+=height;
            }
        }finally{EndScroll(ref page);}
        TinyFit(new(16,r.height-34,r.width-32,27),L("KeepResults"),Muted);
    }
}

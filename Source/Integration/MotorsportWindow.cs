using System;
using System.Collections.Generic;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

// A paused management view. Driver standings and market prices are captured
// once per transaction. The confirmation path checks the quote again.
internal sealed class MotorsportWindow : PitWallWindow {
    readonly FraOffice office=FraOffice.Current;
    int page;
    internal Rect AnnualButton {get;private set;}
    MarketDriver[] drivers;
    Vector2 scroll;
    float w,y,content=600;
    bool showFree;
    internal bool ShowingFree=>showFree;
    static string L(string key,params NamedArgument[] args)=>("RR9_"+key).Translate(args);
    static readonly string[] Tabs=["Research","Market","Accounts"];
    public override Vector2 InitialSize=>new(Math.Min(854,UI.screenWidth-22),Math.Min(664,UI.screenHeight-32));
    internal MotorsportWindow(int page=0){
        this.page=page;
        forcePause=true;draggable=true;absorbInputAroundWindow=true;
        closeOnClickedOutside=false;doCloseX=false;
    }
    Rect Line(float h=30){var box=new Rect(8,y,w-16,h);y+=h+4;return box;}
    void Heading(string title,string note=null){SectionBar(new(0,y,w,27),title,note);y+=31;}
    void Note(string value,Color? color=null)=>TinyFit(Line(21),value,color??Muted);
    static Rect Part(Rect r,float a,float b,float inset=0)=>new(r.x+r.width*a+inset,r.y,(b-a)*r.width-2*inset,r.height);
    void Paragraph(string value){
        var font=Text.Font;
        try{
            Text.Font=GameFont.Small;
            float h=Text.CalcHeight(value,w-32)+10;
            var r=Line(h);
            Label(new(r.x+8,r.y+3,r.width-16,h-6),value,Ink,TextAnchor.UpperLeft,GameFont.Small,true);
        }finally{Text.Font=font;}
    }
    public override void DoWindowContents(Rect area){
        Fill(area,Panel);float x=WindowHeader(new(0,0,area.width,43),null);
        FitLabel(new(x,0,Math.Max(90,area.width-x-380),43),L("Operations"),Ink,GameFont.Medium);
        AnnualButton=new Rect(area.width-366,7,150,29);
        if(Button(AnnualButton,PressText.L("Shelf"),RacingCareer.Local?Style.Primary:Style.Disabled))AnnualWindow.Open();
        Tiny(new(area.width-214,0,170,43),ColonyTeam.Code+"   /   FR "+FraOffice.Year,Accent,TextAnchor.MiddleRight);
        if(Widgets.CloseButtonFor(area)){Close();return;}
        float step=area.width/Tabs.Length;
        for(int i=0;i<Tabs.Length;i++)if(Tab(new(i*step,43,step,33),L(Tabs[i]),i==page) && page!=i){
            page=i;scroll=default;content=600;drivers=null;
        }
        var body=new Rect(0,80,area.width,area.height-80);
        y=0;w=BeginScroll(body,ref scroll,content);
        try{
            switch(page){
                case 0:Workshop();break;
                case 1:Contracts();break;
                case 2:Accounts();break;
            }
        }finally{EndScroll(ref scroll);content=y+6;}
    }
    void Workshop(){
        var prog=office.Research;var engineer=office.Engineer;
        int grade=office.Crew,tick=Find.TickManager.TicksGame;
        var next=prog.Next(grade);
        string status=prog.Done==12?L("Finished"):grade==0?L("Assign"):!RacingGarage.Researched(RacingGarage.PartsTech)?L("Prerequisite"):
            next==null?L("Senior"):tick<prog.Ready?L("Cooling",((prog.Ready-tick)/60000d).ToString("F1")):L("Ready",L(next.ToString()));
        Heading(L("Engineer"),L("Development",prog.Done));
        var top=Line(33);
        if(Button(Part(top,0,.32f,1),(engineer?.LabelShortCap.ToString()??L("Assign"))+" ▾",Style.Primary)){
            var menu=FraOffice.Colonists().Where(p=>!p.WorkTypeIsDisabled(WorkTypeDefOf.Research) && FraOffice.Competence(p)>0)
                .Select(p=>new FloatMenuOption(p.LabelShortCap+" · "+L("Grade",FraOffice.Competence(p)),()=>prog.Engineer=p.thingIDNumber)).ToList();
            menu.Add(new FloatMenuOption(L("Clear"),()=>{prog.Engineer=-1;prog.Automatic=false;}));
            Find.WindowStack.Add(new FloatMenu(menu));
        }
        if(Button(Part(top,.32f,.64f,2),L("Focus",L(prog.Focus.ToString()))+" ▾")){
            Find.WindowStack.Add(new FloatMenu(Enum.GetValues<DevelopmentArea>().Select(a=>
                new FloatMenuOption(L(a.ToString())+"  "+prog.Levels[(int)a]+"/"+ResearchProgramme.Limit(a),()=>prog.Focus=a)).ToList()));
        }
        if(Button(Part(top,.64f,1,1),L("Auto",L(prog.Automatic?"Yes":"No")),prog.Done==12?Style.Disabled:prog.Automatic?Style.On:Style.Default,L("ResearchHelp")))
            prog.Automatic=!prog.Automatic;
        var line=Line(26);
        FitLabel(Part(line,0,.6f),L("Influence",grade>0?L("Grade",grade):L("Vacant"),(Engineering.PowerFactor(grade)-1).ToString("+0.##%;-0.##%;0%"),
            Engineering.WearFactor(grade).ToString("P0"),Engineering.ServiceShift(grade)),Ink,GameFont.Tiny);
        FitLabel(Part(line,.6f,1),status,next==null?Warn:Accent,GameFont.Tiny,false,TextAnchor.MiddleRight);
        Meter(Line(4),prog.Done/12d,Accent);
        Note(L("ResearchHelp"));
        Heading(L("Research"),L("UnitLimit",prog.UnitLimit));
        for(int n=0;n<CarStudio.DisplayOrder.Length;n++){
            var area=CarStudio.DisplayOrder[n];
            int i=(int)area,level=prog.Levels[i],limit=ResearchProgramme.Limit(area);
            var row=Line(42);
            RowBackground(row,n,false,false);
            FitLabel(Part(row,0,.28f,6),L(area.ToString()),Ink);
            bool finished=level>=limit;
            string state=finished?L("Finished"):L("NextGrade",ResearchProgramme.Required(area,level+1));
            var bar=Part(row,.28f,.57f,6);
            for(int j=0;j<limit;j++){
                float step=bar.width/limit;
                Fill(new(bar.x+step*j,bar.center.y-4,step-3,8),j<level?Accent:Rule);
            }
            Tiny(Part(row,.57f,.68f,6),level+" / "+limit,Ink);
            TinyFit(Part(row,.68f,1,6),state,finished?Good:next==area?Accent:Muted);
        }
        var link=Line(32);
        TinyFit(Part(link,0,.71f),L("StudioHint"),Muted);
        var cars=FraOffice.Assets();
        if(Button(Part(link,.71f,1), "RR_StudioCarTitle".Translate(),cars.Length>0?Style.Default:Style.Disabled))
            Find.WindowStack.Add(new CarStudio(cars[0],engineering:true));
    }
    void Contracts(){
        var year=FraOffice.Year;var market=office.Market;
        drivers??=office.CandidatesForHire();
        var deals=market.Contracts.Where(c=>!c.Released && c.Year>=year).OrderBy(c=>c.Year).ToArray();
        Heading(L("Signed"),L("Places",market.For(year).Count(),market.For(year+1).Count()));
        Note(L("Terms"));
        if(!office.Entries.Holds)Note(L("BuySeat"),Warn);
        else if(office.Entries.Owned(year)==null || office.RoundsLeft==0)Note(L("FutureOnly"),Warn);
        else if(office.Round!=null)Note(L("RosterLocked"),Warn);
        foreach(var deal in deals){
            bool pending=deal.Year>year;
            var row=Line(32);
            FitLabel(Part(row,0,.48f),FraOffice.DriverName(deal.Driver)+" · "+deal.Year+" · "+deal.Bill.Total,Ink);
            if(!pending){
                bool renewed=market.Protected(deal.Driver.Id,year+1);
                if(Button(Part(row,.48f,.74f,2),L(deal.Ending?"Ending":"Release"),
                    deal.Ending?Style.Disabled:Style.Default,renewed?L("RenewalHelp"):null))
                    ConfirmRelease(deal,false,market.Credit(deal,year,false,0,0));
            }
            int credit=market.Credit(deal,year,true,office.RoundsLeft,office.Calendar(year).Length);
            if(Button(Part(row,.74f,1,1),L(pending?"CancelDeal":"ReleaseNow",credit),office.LockedContract(deal)?Style.Disabled:Style.Default,L("RefundHelp"),Warn))
                ConfirmRelease(deal,true,credit);
        }
        Note(L("AllLicensed"),Accent);
        static bool Free(MarketDriver d)=>d.Id==DriverMarket.Legend || d.Pool || d.Team==null;
        int free=drivers.Count(Free);
        var groups=Line(31);
        string active=L("Active"),agents=L("FreeAgents");
        if(Button(Part(groups,0,.5f,2),active+"   "+(drivers.Length-free),!showFree))showFree=false;
        if(Button(Part(groups,.5f,1,2),agents+"   "+free,showFree))showFree=true;
        if((showFree?free:drivers.Length-free)==0)Note(L("EmptyMarket"));
        else Candidates(drivers.Where(d=>Free(d)==showFree),showFree?agents:active,year,market);
    }
    void Candidates(IEnumerable<MarketDriver> rows,string group,int year,DriverMarket market){
        var header=Line(27);
        Fill(new(0,header.y,w,header.height),Stripe);
        Tiny(Part(header,0,.31f,8),group,Accent);
        for(int i=0;i<5;i++){
            var col=Part(header,.31f+.062f*i,.372f+.062f*i);
            string key=DriverAbilityGuide.Skills[i];
            Tiny(col,("RR_UI"+key+"Short").Translate(),Muted,TextAnchor.MiddleCenter);
            TooltipHandler.TipRegion(col,RaceUI.T(key));
        }
        for(int i=0;i<2;i++)
            Tiny(Part(header,.62f+i*.19f,.81f+i*.19f),"FR "+(year+1-i),Muted,TextAnchor.MiddleCenter);
        int number=0;
        foreach(var d in rows){
            var r=Line(48);
            RowBackground(r,number++,false,false);
            string name=FraOffice.DriverName(d);
            var team=d.Pool?null:office.CurrentSeason.Teams.FirstOrDefault(t=>t.Id==d.Team);
            bool hired=market.Protected(d.Id,year);
            Fill(new(r.x,r.y+4,3,40),hired?TeamInk:team==null?Muted:TeamRegistry.Tint(team.Color));
            var label=Part(r,0,.31f,8);
            if(!hired && d.Pilot.Deal is {} terms)
                TooltipHandler.TipRegion(label,d.Pilot.Name+"\n"+L("Agreement",terms.Through,terms.Salary));
            else if(name!=d.Pilot.Name)TooltipHandler.TipRegion(label,d.Pilot.Name);
            if(RaceWindows.Link(new(label.x,r.y+1,label.width,24),name))RaceWindows.Career(d.Key,name);
            TinyFit(new(label.x,r.y+24,label.width,21),(hired?ColonyTeam.Name:team?.Name??L("Free"))+" · "+L("Points",d.Points),Muted);
            var p=d.Pilot.Talent;
            var values=new[]{p.Pace,p.Consistency,p.Racecraft,p.Aggression,p.TyreManagement};
            for(int i=0;i<5;i++){
                var box=Part(r,.31f+.062f*i,.372f+.062f*i,4);
                Tiny(new(box.x,r.y+4,box.width,22),(values[i]*100).ToString("F0"),Ink,TextAnchor.MiddleCenter);
                Meter(new(box.x,r.y+31,box.width,4),values[i],i==3?Warn:Accent);
                TooltipHandler.TipRegion(box,RaceUI.T(DriverAbilityGuide.Skills[i]));
            }
            for(int i=0;i<2;i++){
                bool now=i==1;
                var quote=market.Quote(d,year,now);
                var action=Part(r,.62f+i*.19f,.81f+i*.19f,3);action.y+=8;action.height=32;
                if(market.Protected(d.Id,now?year:year+1)){
                    Tag(action,L("Confirmed"),Accent);continue;
                }
                string bill=L("Bill",name,now?year:year+1,quote.Base,quote.Premium,quote.Compensation,quote.Total);
                if(Button(action,L(now?"Now":"Next",quote.Total),office.CanSign(d,now)?Style.Default:Style.Disabled,bill)){
                    Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(bill,()=>{
                        if(!office.Sign(d.Id,now,quote))Messages.Message(L("Changed"),MessageTypeDefOf.RejectInput,false);
                        else Messages.Message(L("SignedTip",name),MessageTypeDefOf.PositiveEvent,false);
                        drivers=null;
                    }));
                }
            }
        }
    }
    void ConfirmRelease(DriverContract c,bool now,int credit){
        string note=L("Refund",FraOffice.DriverName(c.Driver),c.Year,credit)+"\n"+L("RefundHelp");
        var next=office.Market.For(FraOffice.Year+1).FirstOrDefault(d=>d.Driver.Id==c.Driver.Id);
        if(c.Year==FraOffice.Year && next!=null)
            note+="\n\n"+L("KeepsNext",c.Year+1,next.Bill.Total,credit-next.Bill.Total);
        if(next!=null && office.Entries.Applications.GetValueOrDefault(next.Year)?.Regulars.Any(s=>s?.Pawn==c.Driver.Token)==true)
            note+="\n\n"+L("Reapply",next.Year);
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(note,()=>{
            if(!office.Dismiss(c,now,credit))Messages.Message(L("Changed"),MessageTypeDefOf.RejectInput,false);
            drivers=null;
        },true));
    }
    void Accounts(){
        Heading(L("PrizeScale"));
        Paragraph(L("Prizes"));
        foreach(var pay in office.Sport.Paid.Values.OrderByDescending(v=>v.Year))
            Note(pay.Year+" · "+L("Award",pay.Place,pay.Base,pay.Bonus,pay.Total),Accent);
        Heading(L("Staff"),L("Balance"));
        int n=0;
        foreach(var t in office.CurrentSeason?.Teams??[]){
            if(t.Department is not {} d || office.CurrentSeason.Admission?.Replaced==t.Id)continue;
            var r=Line(37);RowBackground(r,n++,false,false);Fill(new(r.x,r.y,4,r.height),TeamRegistry.Tint(t.Color));
            FitLabel(Part(r,0,.28f,8),t.Name,Ink);
            FitLabel(Part(r,.28f,.62f,4),DriverText.Engineer(d)+" · "+L("Grade",d.Grade),Accent);
            FitLabel(Part(r,.62f,.84f,3),L("Policy"+(d.Strategy+1)),Muted,GameFont.Tiny);
            FitLabel(Part(r,.84f,1,6),"P"+d.Unit+" · "+d.Funds,Ink,GameFont.Tiny,false,TextAnchor.MiddleRight);
            string note=L("Since",d.Since,d.Changes)+(d.Previous==null?"":"\n"+DriverText.Engineer(d,true)+" · "+L(d.Reason));
            if(d.Development is {} plan){
                var a=plan.Accounts;
                note+="\n"+L("Standing",plan.Heritage,plan.Form)+"\n"+L("Income",a.Year,a.Entry,a.Prize,a.Sponsors,a.Support)
                    +"\n"+L("Spending",a.Operations,a.Drivers,a.Engineer,a.Upkeep)+"\n"+L("Winter",a.Research,plan.Advanced,a.Recruitment)
                    +"\n"+L("CashFlow",a.Opening,a.Relief,a.Distribution,a.Closing)+"\n"+L("Capital",a.Capital,a.TransferIncome);
            }
            TooltipHandler.TipRegion(r,note);
        }
        Heading(L("Ledger"));
        foreach(var c in office.Market.Contracts.OrderByDescending(c=>c.Year))
            Note(L("LedgerLine",c.Year,FraOffice.DriverName(c.Driver),c.Bill.Base,c.Bill.Premium,c.Bill.Compensation,c.Refunded));
    }
}

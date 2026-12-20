using System;
using RimRacing.Core;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

internal sealed partial class TyreStrategyWindow {
    // Keep the ruler and all three alternatives visible at 1366 × 768
    // from 1× to 1.5×. At smaller sizes only the chart needs to scroll.
    int Density=>UI.screenHeight<600?2:UI.screenHeight<653?1:0;
    int RailHeight=>Density switch {2=>84,1=>106,_=>126};
    int RowHeight=>Density switch {2=>58,1=>72,_=>80};
    int Caption=>Density switch {2=>20,1=>25,_=>30};
    int Legend=>Density==2?22:27;
    int Ruler=>Density==2?25:33;
    int ChartHeight(int count)=>RailHeight+Legend+Ruler+count*RowHeight+Caption;

    void Board(Rect area,RaceEntry car){
        float height=ChartHeight(rows.Length);
        // The command strip is above the live chart so a changing number
        // of alternatives never moves a button under the cursor.
        FitWindowHeight(this,82+CommandHeight+height);
        float w=BeginScroll(area,ref scroll,height);
        try{
            if(Event.current.type!=EventType.Repaint)return;
            Compounds(w);
            bool pending=car?.Pit is PitPhase.Requested or PitPhase.Inbound or PitPhase.Service;
            string topic=pending?"RR_GuideAfter".Translate(TyreName(car.TargetTyre)).ToString():G("Plan");
            var strip=new Rect(0,RailHeight,w,Legend);
            Fill(strip,Stripe);
            FitLabel(new(15,strip.y,w*.49f-15,Legend),topic,Accent,GameFont.Tiny,true);
            FitLabel(new(w*.5f,strip.y,w*.5f-14,Legend),G("Elapsed")+"   /   "+G("Window"),TeamInk,GameFont.Tiny,false,TextAnchor.MiddleRight);
            TooltipHandler.TipRegion(strip,G("WindowTip"));
            float left=Math.Min(164,w*.215f),width=w-left-28;
            float X(double at)=>left+width*(float)Math.Clamp((at-guide.From)/(guide.Finish-guide.From),0,1);
            Scale(left,width,strip.yMax,pending,X);
            for(int i=0;i<rows.Length;i++)Timeline(w,strip.yMax+Ruler+RowHeight*i,i,X);
            var caption=new Rect(16,height-Caption,w-32,Caption);
            string note=guide.Risk switch {
                PitRisk.Bay=>G("BayRisk"),PitRisk.Rejoin=>G("ExitRisk"),
                PitRisk.Bay|PitRisk.Rejoin=>G("BothRisks"),
                _=>rows.Length==1?G("Single"):G("Rule")
            };
            FitLabel(caption,note,guide.Risk==PitRisk.None?Muted:Warn,GameFont.Tiny);
            TooltipHandler.TipRegion(caption,guide.Risk==PitRisk.None?G("WindowTip"):G("PitTip"));
        }finally{EndScroll(ref scroll);}
    }

    void Compounds(float w){
        float right=Math.Min(200,w*.245f);
        float rail=w-right;
        float h=RailHeight,y=Mathf.Round(h*.5f)-2;
        Fill(new(0,0,w,h),Surface);
        Fill(new(rail,10,1,h-20),Rule);
        Tiny(new(16,1,rail*.5f,20),G("Selection"),Ink);
        FitLabel(new(rail*.45f,1,rail*.55f-15,20),G("Range"),Muted,GameFont.Tiny,false,TextAnchor.MiddleRight);
        float step=(rail-12)/5;
        for(int i=0;i<5;i++){
            float x=Mathf.Round(6+step*(i+.5f));
            bool active=i>0 && i<4;
            Compound c=active?Dry[i-1]:Compound.Hard;
            Color color=active?Rubber(c):Disabled;
            float d=active?Math.Min(Math.Min(58,h-46),step*.79f):Math.Min(36,h*.32f);
            if(i>0)Fill(new(x-step+31,y,Math.Max(0,step-62),1),Rule);
            var face=new Rect(x-d/2,y-d/2,d,d);
            TyreRing(face,c,opacity:active?1:.24f);
            if(!active)Fill(new(x-d*.20f,y-d*.28f,d*.4f,d*.56f),Surface);
            string text="C"+(i+1)+(active && step>=82?"  "+TyreName(c):"");
            FitLabel(new(x-step/2,h-(Density==2?26:31),step,24),text,color,GameFont.Small,active,TextAnchor.MiddleCenter);
            if(active)Fill(new(x-20,h-3,40,3),color);
        }
        var range=new Rect(0,0,rail,h);
        if(Mouse.IsOver(range))TooltipHandler.TipRegion(range,G("RangeTip")+"\n\n"+MediumHint());
        float at=rail+16;
        FitLabel(new(at,h*.05f,right-25,21),G("PitLoss"),TeamInk,GameFont.Tiny,true);
        if(double.IsFinite(guide.Loss)){
            BigNumber(new(at,y-21,right-20,42),"+"+guide.Loss.ToString("F1")+"s",Accent,right<152 || Density==2?26:34,TextAnchor.MiddleLeft);
            // A compact preview of the winning sequence. The lap chart
            // below carries the detailed lengths and windows.
            var legs=rows[0].Stints;
            float spacing=Math.Min(42,(right-28)/legs.Length);
            int count=Math.Min(legs.Length,(int)((right-22)/22));
            for(int i=0;i<count;i++){
                float x=at+i*Math.Max(spacing,22);
                if(i>0 && spacing>=36)Tiny(new(x-17,h*.70f,16,20),"›",Muted,TextAnchor.MiddleCenter);
                TyreRing(new(x,h*.70f,20,20),legs[i].Tyre);
            }
        }else FitLabel(new(at,24,right-24,h-28),G("Closed"),Warn,GameFont.Small,true);
        TooltipHandler.TipRegion(new(rail,0,right,h),G("PitTip"));
    }

    // Only the first medium stint of each displayed route. A hidden
    // alternative is not evidence that this tyre is unsuitable.
    string MediumHint(){
        string hint="";
        for(int i=0;i<rows.Length;i++){
            var legs=rows[i].Stints;
            for(int j=0;j<legs.Length;j++){
                if(legs[j].Tyre!=Compound.Medium)continue;
                string distance=(legs[j].End-legs[j].Start).ToString("0.#");
                if(hint.Length>0)hint+="\n";
                hint+=j==0?"RR_GuideMediumFirst".Translate(i+1,distance).ToString():
                    "RR_GuideMediumLater".Translate(i+1,Gate(legs[j-1]),distance).ToString();
                break;
            }
        }
        return hint.Length>0?hint:G("MediumNone");
    }
    static string Gate(TyreStint leg)=>leg.Open.ToString()+(leg.Open==leg.Close?"":"–"+leg.Close);

    void Scale(float left,float width,float y,bool pending,Func<double,float> x){
        Tiny(new(16,y,left-32,Ruler),pending?"BOX L"+(Math.Floor(guide.From)+1):G(guide.From>0?"Now":"Start"),Muted);
        float axis=y+Ruler-4;
        Fill(new(left,axis,width,1),Frame);
        int step=1;
        while(step*width/(guide.Finish-guide.From)<40)step++;
        if(step>2 && step<5)step=5;
        float last=left-20;
        for(int n=(int)Math.Floor(guide.From)+1;n<=guide.Finish;n++){
            bool end=n==guide.Finish;
            float at=x(n);
            bool label=end || n%step==0 && at-last>=36 && left+width-at>=36;
            Fill(new(at,axis-(label?5:2),1,label?7:4),label?FrameFocus:Frame);
            if(!label)continue;
            Tiny(new(at-20,y,40,Ruler-7),"L"+n,end?Ink:Muted,TextAnchor.MiddleCenter);
            last=at;
        }
    }

    void Timeline(float w,float y,int index,Func<double,float> x){
        var route=rows[index];
        bool fastest=index==0;
        int stops=route.Stints.Length-1;
        float left=x(guide.From);
        Fill(new(0,y,w,RowHeight-3),fastest?Home:Surface);
        if(fastest)Fill(new(0,y,4,RowHeight-3),Accent);
        var title=new Rect(15,y+RowHeight*.08f,left-26,24);
        string diff=fastest?G("Fastest"):"+"+(route.Seconds-rows[0].Seconds).ToString("F2")+"s";
        FitLabel(title,diff,fastest?Accent:Ink,GameFont.Small,true);
        string count=stops==0?G("Nonstop"):stops==1?G("Stop"):"RR_GuideStops".Translate(stops).ToString();
        if(route==guide.TeamStart)count+=" · "+G("Auto");
        FitLabel(new(15,y+RowHeight*.48f,left-23,26),count,TeamInk,GameFont.Small);
        TooltipHandler.TipRegion(new(0,y,left,RowHeight-3),G("Delta"));
        float nextLabel=left;
        foreach(var leg in route.Stints){
            float a=x(leg.Start),b=x(leg.End);
            Color ink=Rubber(leg.Tyre);
            var bar=new Rect(a,y+(Density==2?25:32),Math.Max(1,b-a-2),Density==2?26:31);
            Fill(bar,ink);
            double distance=leg.End-leg.Start;
            string laps=distance.ToString("0.#");
            string run=laps=="1"?G("Lap"):"RR_GuideLaps".Translate(laps).ToString();
            string pace=G(leg.Mode.ToString());
            if(leg.AfterLine is StintPace later)pace+=" → "+G(later.ToString());
            string label=leg.Tyre.ToString()[0].ToString();
            if(bar.width>=65)label+="  "+(bar.width>=110?run:laps+"L");
            if(bar.width>=161)label+="   /   "+pace;
            if(bar.width>20)FitLabel(bar,label,Field,GameFont.Small,true,TextAnchor.MiddleCenter);
            string hint=TyreName(leg.Tyre)+"   ·   "+run+"   ·   "+pace;
            if(leg.Stop!=0){
                string gate=Gate(leg);
                hint+="\n"+"RR_GuideGate".Translate(gate,leg.Stop);
                // Position the bracket on the same entry plane as the
                // optimiser, even when the pit straddles the timing line.
                float lo=x(leg.End+leg.Open-leg.Stop),hi=x(leg.End+leg.Close-leg.Stop);
                Fill(new(lo-1,bar.y-5,Math.Max(2,hi-lo+2),2),Accent);
                Fill(new(b-1,bar.y-7,2,7),Accent);
                if(leg.Open!=leg.Close){
                    Fill(new(lo-1,bar.y-7,1,4),Accent);
                    Fill(new(hi+1,bar.y-7,1,4),Accent);
                }
                float size=leg.Open==leg.Close?56:82;
                float at=Mathf.Clamp((lo+hi-size)/2,left,w-size-5);
                if(at>=nextLabel-1){
                    var mark=new Rect(at,y,size,bar.y-y-6);
                    Tiny(mark,"PIT "+gate,Accent,TextAnchor.MiddleCenter);
                    nextLabel=at+size;
                    TooltipHandler.TipRegion(mark,hint);
                }
            }
            TooltipHandler.TipRegion(bar,hint);
        }
    }
}

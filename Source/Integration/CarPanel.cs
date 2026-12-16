using System;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class CarPanel:ProfileWindow<GarageCar> {
    Vector2 scroll;
    internal CarPanel(GarageCar car):base(car){}
    public override Vector2 InitialSize=>new(Math.Min(480,UI.screenWidth-12),Math.Min(640,UI.screenHeight-16));
    public override void DoWindowContents(Rect r){
        var car=Subject;
        if(!car.Spawned){Close(false);return;}
        RaceUI.Fill(r,RaceUI.Panel);
        float titleX=RaceUI.WindowHeader(new(0,0,r.width,40),null);
        RaceUI.FitLabel(new(titleX,0,r.width-titleX-28,40),car.VehicleName,RaceUI.Ink,GameFont.Medium);
        var worker=car.ServiceWorker();
        bool offMap=car.Map!=Find.CurrentMap;
        string reason=offMap?"RR_CarOffMap".Translate().ToString():car.Locked?"RR_CarLocked".Translate().ToString():null;
        string busy=reason??(worker==null?null:"RR_WorkshopInProgress".Translate(worker.LabelShort).ToString());
        float y=40;
        if(busy!=null){
            RaceUI.Fill(new(0,y,r.width,28),TeamRegistry.Tint(0x2A2418));RaceUI.Fill(new(0,y,3,28),RaceUI.Warn);
            RaceUI.FitLabel(new(12,y,r.width-18,28),busy,offMap?RaceUI.Muted:RaceUI.Warn,GameFont.Tiny);y+=28;
        }
        float height=584;var outer=new Rect(0,y,r.width,r.height-y);
        RaceUI.FitWindowHeight(this,y+height);
        float width=RaceUI.BeginScroll(outer,ref scroll,height),x=16,w=width-32;
        try{
            RaceUI.Fill(new(x,10,4,40),car.DrawColor);
            RaceUI.FitLabel(new(x+12,6,w-184,25),ColonyTeam.Name,RaceUI.Ink);
            RaceUI.FitLabel(new(x+12,32,w-184,23),RaceUI.T("Livery")+" · "+CarStudio.PatternName((car.CustomPaint??TeamRegistry.Current.DefaultPaint).Pattern),car.DrawColor,GameFont.Tiny);
            if(RaceUI.Button(new(width-161,4,145,25),"RR_RenameCar".Translate(),offMap || car.Faction!=Faction.OfPlayer?RaceUI.Style.Disabled:RaceUI.Style.Default,offMap?reason:null))
                Find.WindowStack.Add(new GarageCarNameDialog(car));
            if(RaceUI.Button(new(width-161,32,145,25),"RR_StudioCarTitle".Translate(),offMap?RaceUI.Style.Disabled:RaceUI.Style.Primary,reason))
                Find.WindowStack.Add(new CarStudio(car,engineering:true));
            RaceUI.SectionBar(new(0,61,width,25),RaceUI.T("Mechanical"));
            var condition=car.Condition<VehicleCare.Critical?RaceUI.Bad:car.Condition<VehicleCare.Caution?RaceUI.Yellow:RaceUI.Accent;
            RaceUI.Label(new(x,90,w,31),RaceUI.T("Condition"),RaceUI.Muted);
            RaceUI.BigNumber(new(x,88,w,33),car.Condition.ToString("P1"),condition,23,TextAnchor.MiddleRight);
            var gauge=new Rect(x,122,w,6);
            RaceUI.Meter(gauge,car.Condition,condition);
            void Threshold(double fraction,Color color,string tip){
                float at=Mathf.Round(gauge.x+gauge.width*(float)fraction);
                RaceUI.Fill(new(at-2.5f,gauge.y-5,5,16),RaceUI.Field);
                RaceUI.Fill(new(at-1.5f,gauge.y-4,3,14),color);
                TooltipHandler.TipRegion(new(at-12,gauge.y-8,24,22),tip.Translate());
            }
            Threshold(VehicleCare.Critical,RaceUI.Red,"RR9_CriticalWear");
            Threshold(VehicleCare.Caution,RaceUI.Yellow,"RR9_CautionWear");
            void Pair(int top,string key,string value,Color ink){
                RaceUI.Label(new(x,top,w,21),key,RaceUI.Muted);
                RaceUI.Label(new(x,top,w,21),value,ink,TextAnchor.MiddleRight);
            }
            Pair(134,RaceUI.T("Distance"),$"{car.Metres/1000:F1} km",RaceUI.Ink);
            Pair(156,"RR_SinceService".Translate(),$"{(car.Metres-car.ServicedAt)/1000:F1} km",RaceUI.Ink);
            CarStudio.Performance(new(0,187,width,92),car);
            RaceUI.SectionBar(new(0,283,width,25),"RR_ProfileSetup".Translate(),car.AutoTune?"RR9_AutoBadge".Translate():null);
            var hardware=car.Hardware;
            for(int row=0;row<CarStudio.DisplayOrder.Length;row++){
                var area=CarStudio.DisplayOrder[row];
                int i=(int)area;
                float top=310+row*36;
                int amount=i==2?car.PowerLevel:car.Sheet.Get(i),limit=i==2?car.PowerLimit:hardware[i];
                RaceUI.RowBackground(new(0,top,width,35),row,false,false);
                RaceUI.TinyFit(new(x,top,w*.29f,35),("RR9_"+area).Translate(),RaceUI.Ink);
                CarStudio.Strip(new(x+w*.29f,top+3,w*.4f,29),area,amount,limit);
                RaceUI.FitLabel(new(x+w*.70f,top,w*.30f,35),CarStudio.TrimLabel(area,amount),
                    i==2 && amount>3?RaceUI.Purple:RaceUI.Muted,GameFont.Tiny,false,TextAnchor.MiddleRight);
            }
            CarStudio.StripLegend(new(x,528,w,24));
            RaceUI.TinyFit(new(x,552,w,25),GarageCar.Material(GarageCar.FrontParts[car.Front-1]).LabelCap+"  /  "+
                GarageCar.Material(GarageCar.RearParts[car.Rear-1]).LabelCap,RaceUI.Ink);
        }finally{RaceUI.EndScroll(ref scroll);}
        if(Widgets.CloseButtonFor(r))Close();
    }
}

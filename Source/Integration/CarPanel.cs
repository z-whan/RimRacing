using System;
using System.Linq;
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
        string job=GarageCar.Operation(worker?.CurJob);
        bool offMap=car.Map!=Find.CurrentMap;
        string reason=offMap?"RR_CarOffMap".Translate().ToString():car.Locked?"RR_CarLocked".Translate().ToString():null;
        string busy=reason??(worker==null?null:"RR_WorkshopInProgress".Translate(worker.LabelShort).ToString());
        float y=40;
        if(busy!=null){
            RaceUI.Fill(new(0,y,r.width,28),TeamRegistry.Tint(0x2A2418));RaceUI.Fill(new(0,y,3,28),RaceUI.Warn);
            RaceUI.FitLabel(new(12,y,r.width-18,28),busy,offMap?RaceUI.Muted:RaceUI.Warn,GameFont.Tiny);y+=28;
        }
        float height=652;var outer=new Rect(0,y,r.width,r.height-y);
        RaceUI.FitWindowHeight(this,y+height);
        float width=RaceUI.BeginScroll(outer,ref scroll,height),x=16,w=width-32;
        try{
            RaceUI.Fill(new(x,10,4,40),car.DrawColor);
            RaceUI.FitLabel(new(x+12,6,w-184,25),ColonyTeam.Name,RaceUI.Ink);
            RaceUI.FitLabel(new(x+12,32,w-184,23),RaceUI.T("Livery")+" · "+CarStudio.PatternName((car.CustomPaint??TeamRegistry.Current.DefaultPaint).Pattern),car.DrawColor,GameFont.Tiny);
            var paint=car.RepaintCommand();
            if(RaceUI.Button(new(width-161,4,145,25),"RR_RenameCar".Translate(),offMap || car.Faction!=Faction.OfPlayer?RaceUI.Style.Disabled:RaceUI.Style.Default,offMap?reason:null))
                Find.WindowStack.Add(new GarageCarNameDialog(car));
            if(RaceUI.Button(new(width-161,32,145,25),paint.defaultLabel,busy!=null || paint.Disabled?RaceUI.Style.Disabled:RaceUI.Style.Default,busy??paint.disabledReason))paint.action();
            RaceUI.SectionBar(new(0,61,width,25),RaceUI.T("Mechanical"));
            var condition=car.Condition<.8?RaceUI.Warn:RaceUI.Accent;
            RaceUI.Label(new(x,90,w,31),RaceUI.T("Condition"),RaceUI.Muted);
            RaceUI.BigNumber(new(x,88,w,33),car.Condition.ToString("P1"),condition,23,TextAnchor.MiddleRight);
            RaceUI.Meter(new(x,122,w,6),car.Condition,condition);
            void Pair(int top,string key,string value,Color ink){
                RaceUI.Label(new(x,top,w,21),key,RaceUI.Muted);
                RaceUI.Label(new(x,top,w,21),value,ink,TextAnchor.MiddleRight);
            }
            Pair(134,RaceUI.T("Distance"),$"{car.Metres/1000:F1} km",RaceUI.Ink);
            Pair(156,"RR_SinceService".Translate(),$"{(car.Metres-car.ServicedAt)/1000:F1} km",RaceUI.Ink);
            int kits=car.KitCount;
            Pair(178,"RR_ServiceKits".Translate(),kits.ToString(),kits==0?RaceUI.Warn:RaceUI.Ink);
            void OrderRow(int top,string operation,string label,string buttonLabel,string unavailable,bool installed=false,string effect=null){
                bool active=job==operation, queued=car.HasServiceOrder(operation);
                float buttonWidth=83, stateWidth=w*.39f;
                var labelBox=new Rect(x,top,w-stateWidth-buttonWidth-12,28);
                RaceUI.FitLabel(labelBox,label,RaceUI.Ink);
                if(effect!=null)TooltipHandler.TipRegion(labelBox,effect);
                string state=operation==GarageCar.RepairJob?"":"RR_NotInstalled".Translate();
                if(active)state="RR_WorkshopWorking".Translate();
                else if(queued){
                    var key=car.Locked?"RR_WorkshopAwaitCar":!car.Needs(operation)?"RR_WorkshopAwaitGarage":
                        kits==0?"RR_WorkshopAwaitKit":"RR_WorkshopAwaitWorker";
                    state=key.Translate();
                }else if(installed)state="RR_Installed".Translate();
                var stateBox=new Rect(x+w-stateWidth-buttonWidth-6,top,stateWidth,28);
                RaceUI.FitLabel(stateBox,state,active?RaceUI.Accent:queued?RaceUI.Warn:installed?RaceUI.Good:RaceUI.Muted,GameFont.Tiny);
                if(state.Length>0)TooltipHandler.TipRegion(stateBox,state);
                var button=new Rect(x+w-buttonWidth,top,buttonWidth,28);
                if(queued){
                    if(RaceUI.Button(button,"Cancel".Translate(),offMap?RaceUI.Style.Disabled:RaceUI.Style.Default,offMap?reason:null))car.CancelService(operation);
                }else if(!active && !installed && RaceUI.Button(button,buttonLabel,unavailable==null?RaceUI.Style.Default:RaceUI.Style.Disabled,unavailable))
                    car.OrderService(operation);
            }
            var repair=car.RepairCommand();var button=new Rect(x,206,w,30);
            OrderRow(206,GarageCar.RepairJob,repair.defaultLabel,"RR_WorkshopQueue".Translate(),reason??(repair.Disabled?repair.disabledReason:null));
            string help="RR_ProfileServiceHelp".Translate();
            RaceUI.FitLabel(new(x,239,w-112,22),help,RaceUI.Muted,GameFont.Tiny);
            string work="RR_ProfileWork".Translate(GenText.ToStringWorkAmount(GarageCar.ServiceTicks));
            RaceUI.Tiny(new(x+w-112,239,112,22),work,RaceUI.Muted,TextAnchor.MiddleRight);
            TooltipHandler.TipRegion(button,help);
            RaceUI.SectionBar(new(0,268,width,25),RaceUI.T("Performance"));
            var spec=car.EntrySpec;
            void Metric(float left,string key,string value){
                RaceUI.Tiny(new(left,298,w/2,19),RaceUI.T(key),RaceUI.Muted);RaceUI.Label(new(left,316,w/2,28),value,RaceUI.Ink,TextAnchor.MiddleLeft,GameFont.Medium);
            }
            Metric(x,"SpeedCap",$"{spec.PredictedTopSpeed*3.6:F0} km/h");Metric(x+w/2,"Drive",$"{spec.DriveForce/1000:F2} kN");
            string fitReason=reason??(car.MayFit?null:"RR_BayPartsRequired".Translate().ToString());
            void ComponentRow(int top,string current,string[] options){
                string pending=car.ServiceOrders.FirstOrDefault(op=>options.Contains(op));
                var button=new Rect(x+w-88,top,88,27);
                RaceUI.FitLabel(new(x,top,w-94,27),current,RaceUI.Ink);
                if(pending!=null){
                    string state=job==pending?"RR_WorkshopWorking":car.Locked?"RR_WorkshopAwaitCar":!car.MayFit?"RR_WorkshopAwaitGarage":
                        car.Available(pending)==0?"RR_PartWaiting":"RR_WorkshopAwaitWorker";
                    RaceUI.FitLabel(new(x,top+26,w,22),GarageCar.Material(pending).LabelCap+" · "+state.Translate(),RaceUI.Warn,GameFont.Tiny);
                    if(RaceUI.Button(button,"Cancel".Translate(),offMap?RaceUI.Style.Disabled:RaceUI.Style.Default))car.CancelService(pending);
                }else{
                    bool max=options==GarageCar.UnitParts && car.PowerLevel==3;
                    if(RaceUI.Button(button,"RR_ProfileInstall".Translate(),fitReason!=null || max?RaceUI.Style.Disabled:RaceUI.Style.Default,fitReason)){
                        var menu=options.Select(op=>{
                            var preview=car.Preview(op);
                            string delta=op==GarageCar.Unit?"RR_PowerDelta".Translate((preview.WheelPower/1000).ToString("F1"),(preview.DriveForce/1000).ToString("F2")):
                                "RR_WingDelta".Translate((preview.Drag/spec.Drag-1).ToString("+0.0%;-0.0%;0%"),(preview.Downforce/spec.Downforce-1).ToString("+0.0%;-0.0%;0%"));
                            return new FloatMenuOption(GarageCar.Material(op).LabelCap+" ×"+car.Available(op)+" · "+delta,
                                car.CanInstall(op)?()=>car.OrderService(op):null);
                        }).ToList();Find.WindowStack.Add(new FloatMenu(menu));
                    }
                    RaceUI.TinyFit(new(x,top+27,w,20),fitReason??(max?"RR_UnitMax".Translate():car.Aero && options!=GarageCar.UnitParts?"RR_LegacyWing".Translate():""),RaceUI.Muted);
                }
            }
            ComponentRow(348,GarageCar.Material(GarageCar.FrontParts[car.Front-1]).LabelCap,GarageCar.FrontParts);
            ComponentRow(403,GarageCar.Material(GarageCar.RearParts[car.Rear-1]).LabelCap,GarageCar.RearParts);
            ComponentRow(458,"RR_UnitLevel".Translate(car.PowerLevel),GarageCar.UnitParts);
            RaceUI.SectionBar(new(0,546,width,25),"RR_ProfileSetup".Translate());
            var tuningReason=busy??(RacingGarage.CanEngineer(car)?null:"RR_BayWorkshopRequired".Translate().ToString());
            foreach(var setup in Enum.GetValues<WingSetup>()){
                var box=new Rect(x+(int)setup*w/3,580,w/3-2,30);
                if(RaceUI.Button(box,("RR_SetupChoice"+setup).Translate(),tuningReason!=null?RaceUI.Style.Disabled:setup==car.Setup?RaceUI.Style.On:RaceUI.Style.Default,tuningReason))
                    for(int i=0;i<2 && setup!=car.Setup;i++)car.CycleSetup();
            }
            RaceUI.Tiny(new(x,616,w,28),RaceUI.T("Hint"+car.Setup),RaceUI.Muted);
        }finally{RaceUI.EndScroll(ref scroll);}
        if(Widgets.CloseButtonFor(r))Close();
    }
}

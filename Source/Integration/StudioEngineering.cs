using System;
using System.Linq;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

internal sealed partial class CarStudio {
    // UI order only. Saved trims, hardware and job IDs use DevelopmentArea.
    internal static readonly DevelopmentArea[] DisplayOrder=[
        DevelopmentArea.Front,DevelopmentArea.Rear,DevelopmentArea.Suspension,
        DevelopmentArea.Transmission,DevelopmentArea.Power,DevelopmentArea.Brakes
    ];
    string trackId;
    CircuitTraits? homeTraits;
    string homeName;
    static string L(string key,params NamedArgument[] args)=>("RR9_"+key).Translate(args);

    void SelectUpcomingTrack(){
        var office=FraOffice.Current;
        var round=office.Calendar(FraOffice.Year).FirstOrDefault(r=>r.Day>=FraOffice.Day && office.CurrentSeason?.Decisions.ContainsKey(r.Id)!=true);
        if(round?.Home==true && office.RoundTraits(round) is {} traits){
            homeTraits=traits;homeName=round.Name;
        }
        trackId=CircuitTemplates.Find(round?.Track)?.Id??CircuitTemplates.Calendar[0].Id;
    }

    void TrackMenu(){
        var menu=CircuitTemplates.Official.Select(t=>new FloatMenuOption(CircuitLibrary.TemplateLabel(t),()=>{
            trackId=t.Id;homeTraits=null;
        })).ToList();
        foreach(var gate in Find.Maps.Where(m=>m.IsPlayerHome).SelectMany(m=>m.listerBuildings.allBuildingsColonist.OfType<StartGate>()).Where(g=>g.Track!=null))
            menu.Add(new FloatMenuOption(gate.CircuitName,()=>{homeName=gate.CircuitName;homeTraits=CircuitTraits.Measure(gate.Track);}));
        Find.WindowStack.Add(new FloatMenu(menu));
    }

    internal static string TrimLabel(DevelopmentArea area,int amount)=>area==DevelopmentArea.Power?
        (amount>=4?"FR  ":"")+"Lv."+amount:amount==0?L("Neutral"):L(area+(amount>0?"High":"Low"))+" "+Math.Abs(amount);

    // Wing and suspension positions are choices centred on zero, not progress.
    // Only the physical engine upgrade is cumulative. Level 0 is a stock engine.
    internal static void Strip(Rect r,DevelopmentArea area,int current,int limit,Action<int> set=null){
        bool power=area==DevelopmentArea.Power;
        int range=SetupSheet.Range(area,ResearchProgramme.Limit(area)),count=power?6:range*2+1;
        limit=SetupSheet.Range(area,limit);
        float step=(r.width+3)/count;
        for(int n=0;n<count;n++){
            int value=power?n+1:n-range;
            bool lit=power?value<=current:value==current;
            bool locked=!lit && Math.Abs(value)>limit;
            var hit=new Rect(r.x+n*step,r.y,step-3,r.height);
            bool clickable=!power && set!=null && !locked && !lit;
            bool hover=clickable && Mouse.IsOver(hit);
            var box=new Rect(hit.x,hit.center.y-5,hit.width,10);
            var active=power && value>3?Purple:Accent;
            Fill(box,lit?active:locked?Field:hover?FrameFocus:RaceUI.Frame);
            if(locked){
                Border(box,Rule);
                Fill(new(box.center.x-3,box.center.y-1,6,2),Disabled);
            }else if(hover)Border(box,Accent);
            if(Mouse.IsOver(hit)){
                string state=L(lit?"Applied":locked?"Locked":"Available");
                string desc=power?L("Output",Engineering.Power(value).ToString("P1"))+" · "+L("FrSpec"):L(area+"Help");
                TooltipHandler.TipRegion(hit,TrimLabel(area,value)+" · "+state+"\n"+desc);
            }
            if(clickable && Widgets.ButtonInvisible(hit))set(value);
        }
    }

    internal static void StripLegend(Rect box){
        float w=box.width/4;
        for(int j=0;j<4;j++){
            float x=box.x+j*w;
            var swatch=new Rect(x,box.center.y-4,12,8);
            Fill(swatch,j switch {0=>Accent,1=>RaceUI.Frame,2=>Field,_=>Purple});
            if(j==2){Border(swatch,Rule);Fill(new(x+3,swatch.center.y-1,6,2),Disabled);}
            TinyFit(new(x+16,box.y,w-18,box.height),L(j switch {0=>"Applied",1=>"Available",2=>"NotOpen",_=>"FR"}),Muted);
        }
    }

    internal static void Performance(Rect box,GarageCar vehicle){
        var spec=vehicle.EntrySpec;
        Fill(box,Surface);
        SectionBar(new(box.x,box.y,box.width,23),RaceUI.T("Performance"),vehicle.SetupLabel);
        string[] keys=["SpeedCap","Drive","BrakeForce","Grip"];
        string[] values=[$"{RimRacingMod.SpeedKmh(spec.PredictedTopSpeed):F0} km/h",$"{spec.DriveForce/1000:F2} kN",$"{spec.BrakeForce/1000:F2} kN",$"{spec.LateralGrip:F3}"];
        float w=(box.width-8)/4;
        for(int j=0;j<4;j++){
            float x=box.x+8+w*j;
            TinyFit(new(x,box.y+25,w-6,19),j<2?RaceUI.T(keys[j]):L(keys[j]),Muted);
            FitLabel(new(x,box.y+43,w-5,24),values[j],Ink);
        }
        TinyFit(new(box.x+8,box.y+68,box.width-16,22),L("Performance", (spec.WheelPower/1000).ToString("F1"),
            (100+spec.ScrubPercent)+"%",spec.Drag.ToString("F3"),spec.Downforce.ToString("F3")),Muted);
    }

    void DrawEngineering(Rect area){
        Fill(area,Surface);
        if(car?.Spawned!=true){
            FitLabel(new(area.x+8,area.y,area.width-16,36),L("PickCar"),Muted);
            return;
        }
        var office=FraOffice.Current;
        int grade=office.Crew;
        var worker=car.ServiceWorker();
        string job=GarageCar.Operation(worker?.CurJob);
        bool offMap=car.Map!=Find.CurrentMap;
        string reason=offMap?"RR_CarOffMap".Translate().ToString():car.Locked?"RR_CarLocked".Translate().ToString():null;
        string tuning=reason??(worker!=null?"RR_WorkshopInProgress".Translate(worker.LabelShort).ToString():
            !RacingGarage.CanEngineer(car)?"RR_BayWorkshopRequired".Translate().ToString():null);
        string fitting=reason??(car.MayFit?null:"RR_BayPartsRequired".Translate().ToString());
        bool can=tuning==null;
        var hardware=car.Hardware;
        float height=32+34+34+32+6*52+26+53+4+(can?0:24);
        float width=BeginScroll(area,ref engineeringScroll,height);
        try{
            float x=6,w=width-12,y=1;
            float third=(w-6)/3,half=(w-4)/2;
            var crew=office.Engineer;
            TinyFit(new(x,y,w*.62f,29),L("Engineer")+"  ·  "+(crew==null?L("Vacant"):crew.LabelShortCap+"  /  "+L("Grade",grade)),grade==0?Warn:Ink);
            if(Button(new(x+w*.63f,y,w*.37f,28),L("Research")))Find.WindowStack.Add(new MotorsportWindow());
            y+=32;
            if(!can){
                TinyFit(new(x,y,w,22),tuning,Warn);y+=24;
            }
            var track=CircuitTemplates.Find(trackId);
            string trackName=homeTraits.HasValue?homeName:CircuitLibrary.TemplateLabel(track);
            bool ready=FraOffice.Traits.TryGetValue(trackId,out var traits);
            if(homeTraits.HasValue){traits=homeTraits.Value;ready=true;}
            var selector=new Rect(x,y,half,30);
            string hint=ready && Mouse.IsOver(selector)?L("TrackTraits",traits.Longest.ToString("0"),
                (100*traits.Straight).ToString("0"),(100*traits.Fast).ToString("0"),(100*traits.Tight).ToString("0")):null;
            if(Button(selector,trackName+" ▾",Style.Default,hint))TrackMenu();
            if(Button(new(x+half+4,y,half,30),L("Recommend"),can && ready && grade>0?Style.Primary:Style.Disabled,
                tuning??(grade==0?L("Assign"):L("TuneHelp"))))
                car.Sheet=car.Recommended(traits,grade);
            y+=34;
            if(Button(new(x,y,w,30),L("AutoTune",L(car.AutoTune?"Yes":"No")),reason!=null?Style.Disabled:car.AutoTune?Style.On:Style.Default,reason??L("AutoHelp")))
                car.AutoTune=!car.AutoTune;
            y+=34;
            foreach(var preset in Enum.GetValues<WingSetup>()){
                bool available=can && (preset==WingSetup.Balanced || hardware[0]+hardware[1]>0);
                if(Button(new(x+(int)preset*(third+3),y,third,28),("RR_SetupChoice"+preset).Translate(),
                    !available?Style.Disabled:car.CurrentPreset==preset?Style.On:Style.Default,tuning??L("PresetHelp")))
                    car.ApplyPreset(preset);
            }
            y+=32;
            for(int rowIndex=0;rowIndex<DisplayOrder.Length;rowIndex++,y+=52){
                var areaId=DisplayOrder[rowIndex];
                int i=(int)areaId;
                bool power=i==2;
                int value=power?car.PowerLevel:car.Sheet.Get(i);
                int level=power?car.PowerLimit:hardware[i];
                float actionWidth=Math.Clamp(w*.33f,105,146),span=w-actionWidth-9;
                var action=new Rect(x+span+9,y+11,actionWidth,30);
                var row=new Rect(0,y,width,51);
                RowBackground(row,rowIndex,false,false);
                var caption=new Rect(x,y,span,23);
                string label=L(areaId.ToString())+"   ·   "+TrimLabel(areaId,value);
                TinyFit(caption,label,power && value>3?Purple:Ink);
                var bar=new Rect(x,y+23,span,26);
                Strip(bar,areaId,value,level,can && !power?n=>car.Sheet=car.Sheet.Set(i,n):null);
                string[] parts=i switch {
                    0=>GarageCar.FrontParts,1=>GarageCar.RearParts,2=>GarageCar.UnitParts,_=>null
                };
                string pending=parts!=null?car.ServiceOrders.FirstOrDefault(op=>parts.Contains(op)):
                    car.HasServiceOrder(GarageCar.Conversions[i-3])?GarageCar.Conversions[i-3]:null;
                string help=power?L("FrSpec"):L(areaId+"Help");
                TooltipHandler.TipRegion(caption,help);
                if(pending!=null)Pending(action,pending,job,offMap);
                else if(parts!=null)PartMenu(action,parts,fitting);
                else{
                    string op=GarageCar.Conversions[i-3];
                    bool available=car.CanConvert(i-3);
                    string tip=L("ConvertHelp",GarageCar.PartsNeeded(op),GarageCar.WorkshopTime(op),car.Available(op));
                    if(Button(action,available?L("Upgrade",GarageCar.PartsNeeded(op)):L("AtLimit"),
                        available && fitting==null?Style.Default:Style.Disabled,fitting??tip))car.OrderService(op);
                }
            }
            StripLegend(new(x,y,w,24));
            y+=26;
            SectionBar(new(0,y,width,23),RaceUI.T("Mechanical"),car.Condition.ToString("P1"));
            y+=24;
            var repair=car.RepairCommand();
            var assign=new Rect(x+w*.67f,y,w*.33f,29);
            TinyFit(new(x,y,w*.66f,29),"RR_ServiceKits".Translate()+" ×"+car.KitCount+"   ·   "+"RR_ProfileWork".Translate(GenText.ToStringWorkAmount(GarageCar.ServiceTicks)),Muted);
            if(car.HasServiceOrder(GarageCar.RepairJob))Pending(assign,GarageCar.RepairJob,job,offMap);
            else if(Button(assign,repair.defaultLabel,reason!=null || repair.Disabled?Style.Disabled:Style.Default,reason??repair.disabledReason??repair.defaultDesc))repair.action();
        }finally{EndScroll(ref engineeringScroll);}
    }

    void Pending(Rect action,string op,string job,bool offMap){
        string state=job==op?"RR_WorkshopWorking":car.Locked?"RR_WorkshopAwaitCar":!car.Needs(op)?"RR_WorkshopAwaitGarage":
            car.Available(op)<GarageCar.PartsNeeded(op)?"RR_PartWaiting":"RR_WorkshopAwaitWorker";
        string hint=GarageCar.Material(op).LabelCap+" ×"+GarageCar.PartsNeeded(op)+" · "+state.Translate();
        if(Button(action,"Cancel".Translate(),offMap?Style.Disabled:Style.On,hint))car.CancelService(op);
    }

    void PartMenu(Rect action,string[] parts,string reason){
        bool unit=parts==GarageCar.UnitParts;
        bool max=unit && car.PowerLevel>=car.PowerLimit;
        string info=unit?L("Output",Engineering.Power(car.PowerLevel).ToString("P1")):
            WingName(parts==GarageCar.FrontParts,parts==GarageCar.FrontParts?car.Front:car.Rear);
        if(car.Aero && !unit)info+="\n"+"RR_LegacyWing".Translate();
        if(max)info+="\n"+(car.PowerLimit<6?"RR9_ResearchCap".Translate(car.PowerLimit):"RR_UnitMax".Translate());
        if(!Button(action,unit?L("FitKit"):L("Wings"),reason!=null || max?Style.Disabled:Style.Default,reason??info))return;
        var spec=car.EntrySpec;
        var menu=parts.Select(op=>{
            var preview=car.Preview(op);
            string delta=unit?"RR_PowerDelta".Translate((preview.WheelPower/1000).ToString("F1"),(preview.DriveForce/1000).ToString("F2")):
                "RR_WingDelta".Translate((preview.Drag/spec.Drag-1).ToString("+0.0%;-0.0%;0%"),(preview.Downforce/spec.Downforce-1).ToString("+0.0%;-0.0%;0%"));
            return new FloatMenuOption(GarageCar.Material(op).LabelCap+" ×"+car.Available(op)+" · "+delta,
                car.CanInstall(op)?()=>car.OrderService(op):null);
        }).ToList();
        Find.WindowStack.Add(new FloatMenu(menu));
    }
}

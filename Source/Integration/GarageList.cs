using System;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class GarageList : PitWallWindow
{
    private const float HeaderHeight=67,RowHeight=49;
    private Vector2 scroll;
    public override Vector2 InitialSize=>new(Math.Min(500,UI.screenWidth-16),
        Math.Min(HeaderHeight+Math.Clamp(OwnedCars().Length,1,7)*RowHeight+4,UI.screenHeight-36));
    internal GarageList(){draggable=true;}

    internal static GarageCar[] OwnedCars()=>FraOffice.Assets().Concat(Find.WorldObjects.AllWorldObjects.OfType<AwayVenue>()
        .Where(v=>v.Ship!=null).SelectMany(v=>v.Ship.GetDirectlyHeldThings().OfType<GarageCar>()))
        .Where(c=>!c.Destroyed && c.Faction==Faction.OfPlayer).Distinct().OrderBy(c=>c.thingIDNumber).ToArray();

    internal static void Locate(GarageCar car){
        if(!car.Spawned){
            Messages.Message("RR_FleetAway".Translate(),MessageTypeDefOf.RejectInput,false);
            return;
        }
        var garage=RacingGarage.At(car.Map,car.Position);
        CameraJumper.TryJumpAndSelect(garage?.Car==car?(Thing)garage:car);
        RaceWindows.OpenCar(car);
    }

    public override void DoWindowContents(Rect r){
        RaceUI.Fill(r,RaceUI.Panel);
        RaceUI.WindowHeader(new(0,0,r.width,40),"RR_HubGarage".Translate());
        if(Widgets.CloseButtonFor(r)){Close();return;}
        var cars=OwnedCars();
        if(cars.Length==0){
            RaceUI.Label(new(0,40,r.width,r.height-40),"RR_FleetEmpty".Translate(),RaceUI.Muted,TextAnchor.MiddleCenter);
            return;
        }

        Rect body=new(0,HeaderHeight,r.width,r.height-HeaderHeight);
        float height=RowHeight*cars.Length,w=RaceUI.ContentWidth(body,height);
        float[] columns={0,w*.4f,w*.57f,w};
        Rect Cell(int col,float y,float h)=>new(columns[col]+8,y,columns[col+1]-columns[col]-15,h);
        string[] headers={"RR_FleetName".Translate(),RaceUI.T("Condition"),"RR_FleetLocation".Translate()};
        RaceUI.Fill(new(0,40,r.width,27),RaceUI.Stripe);
        for(int i=0;i<headers.Length;i++)RaceUI.FitLabel(Cell(i,40,27),headers[i],RaceUI.Muted,GameFont.Tiny);

        RaceUI.BeginScroll(body,ref scroll,height);
        try{
            for(int i=0;i<cars.Length;i++){
                var c=cars[i];float y=i*RowHeight;
                var row=new Rect(0,y,w,RowHeight-1);
                var home=RacingGarage.Home(c);
                bool away=!c.Spawned, parked=!away && home!=null && home.Map==c.Map && home.Anchor==c.Position;
                string location=away?"RR_FleetShuttle".Translate().ToString():c.Map.Parent.LabelCap.ToString();
                string bay=parked?home.LabelCap+" #"+home.thingIDNumber:away?
                    home==null?"":"RR_FleetReservedBay".Translate(home.LabelCap,home.thingIDNumber).ToString():
                    "RR_FleetNoBay".Translate().ToString();
                RaceUI.RowBackground(row,i,false,Mouse.IsOver(row));
                RaceUI.FitLabel(Cell(0,y,RowHeight),c.VehicleName,RaceUI.Accent);
                RaceUI.FitLabel(Cell(1,y,RowHeight),c.Condition.ToString("P1"),c.Condition<.8?RaceUI.Warn:RaceUI.Ink);
                RaceUI.FitLabel(Cell(2,y+3,22),location,RaceUI.Ink);
                RaceUI.FitLabel(Cell(2,y+24,20),bay,RaceUI.Muted,GameFont.Tiny);
                TooltipHandler.TipRegion(row,away?"RR_FleetAway".Translate().ToString():location+" · "+bay+"\n"+"RR_FleetLocate".Translate());
                if(Widgets.ButtonInvisible(row)){
                    if(!away)Close(false);
                    Locate(c);
                    return;
                }
            }
        }finally{RaceUI.EndScroll(ref scroll);}
    }
}

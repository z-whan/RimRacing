using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using RimRacing.Core;
using UnityEngine;
using Verse;
using RimWorld;

namespace RimRacing.Integration;

public static class ColonyTeam
{
    public static string Code=>TeamRegistry.Current.Code;
    public static string Name=>TeamRegistry.Current.Name;
    public static string Id=>"colony-"+Faction.OfPlayer.loadID;
    public static Color Paint(int preset)=>preset==1?new Color(.95f,.45f,.12f):TeamRegistry.Tint(TeamRegistry.Current.Color);
}

public sealed class ChassisLink : DefModExtension { public RacingCarDef chassis; }

public sealed partial class GarageCar : Building, IRenameable
{
    internal StudioPaint CustomPaint;
    private string customName;
    public int PaintIndex;
    public RacingCarDef Chassis=>def.GetModExtension<ChassisLink>()?.chassis??DefDatabase<RacingCarDef>.GetNamed("RR_A");
    int modelNumber;
    private string DefaultVehicleName=>Chassis.LabelCap+(modelNumber>1?" "+modelNumber:"");
    // A local fleet ordinal disambiguates identical chassis. Never show Verse's load ID.
    void NameInFleet(){
        if(modelNumber>0 || Faction!=Faction.OfPlayer)return;
        var taken=GarageList.OwnedCars().Where(c=>c!=this && c.Chassis==Chassis).Select(c=>c.modelNumber).ToHashSet();
        modelNumber=1;
        while(taken.Contains(modelNumber))modelNumber++;
    }
    internal string VehicleName=>customName??DefaultVehicleName;
    public override string LabelNoCount=>VehicleName;
    string IRenameable.BaseLabel=>DefaultVehicleName;
    string IRenameable.InspectLabel=>VehicleName;
    string IRenameable.RenamableLabel{
        get=>VehicleName;
        set{
            if(!Spawned || Faction!=Faction.OfPlayer)return;
            var name=value?.Trim();
            customName=string.IsNullOrEmpty(name) || name==DefaultVehicleName?null:name;
        }
    }
    public string VehicleId=>GetUniqueLoadID();
    public string TeamId=>Faction==Faction.OfPlayer?ColonyTeam.Id:null;
    public override void SpawnSetup(Map map,bool respawningAfterLoad){
        EnsureParts();
        base.SpawnSetup(map,respawningAfterLoad);
        NameInFleet();
        if(!respawningAfterLoad)RacingGarage.At(map,Position)?.Receive(this);
    }
    public override void DeSpawn(DestroyMode mode=DestroyMode.Vanish){
        var manager=Map.GetComponent<RaceManager>();
        if(manager.PracticeLock(this))manager.EndPractice();
        else if(LocalMeetSite.Claim(VehicleId) is {} site)site.Manager?.WithdrawVehicle(VehicleId);
        else if(AwayVenue.Claim(this) is {} away)away.CarLost(this);
        else if(Locked)manager.WithdrawVehicle(VehicleId); // R2: DNS before a session, DNF during one
        base.DeSpawn(mode);
    }
    protected override void DrawAt(Vector3 loc,bool flip=false){
        if(!StudioSprites.Current.Draw(StudioPaint.Model(Chassis.defName),CustomPaint??TeamRegistry.Current.DefaultPaint,Compound.Medium,null,loc,Rotation.AsQuat,SurfaceModel))base.DrawAt(loc,flip);
    }
    public override Color DrawColor=>ColonyTeam.Paint(PaintIndex);
    public override string GetInspectString()
    {
        var inherited = base.GetInspectString()?.Trim();
        var details = ColonyTeam.Name+" · "+DefaultVehicleName+"\n"+MaintenanceLabel;
        return string.IsNullOrEmpty(inherited) ? details : inherited + "\n" + details;
    }
    public override IEnumerable<Gizmo> GetGizmos(){
        foreach(var g in base.GetGizmos())yield return g;
        if(Faction==Faction.OfPlayer){
            yield return RaceUI.Command(RaceUI.T("CarDetails"),Graphic.MatSingle.mainTexture as Texture2D,()=>RaceWindows.OpenCar(this));
            yield return RaceUI.Command("RR_History".Translate(),RaceUI.Icon("History"),()=>Find.WindowStack.Add(new HistoryWindow(car:VehicleId)));
            yield return RepairCommand();
        }
        if(Faction==Faction.OfPlayer)yield return RepaintCommand();
    }
    // V3: the paint and service commands are shared by the car and its garage bay, so both show the same icon.
    internal Command_Action RepaintCommand()=>RaceUI.Command("RR_StudioCarTitle".Translate(),RaceUI.Icon("Repaint"),()=>Find.WindowStack.Add(new CarStudio(this,engineering:true)));
    public override void ExposeData(){
        base.ExposeData();ExposeMaintenance();Scribe_Values.Look(ref modelNumber,"rrModelNumber");Scribe_Values.Look(ref customName,"rrCarName");Scribe_Values.Look(ref PaintIndex,"rrPaint");
        StudioPaint.Expose(ref CustomPaint,"rrCarLivery");
        if(Scribe.mode==LoadSaveMode.LoadingVars && PaintIndex==1){CustomPaint??=StudioPaint.From(0xf2731f);PaintIndex=0;}
    }
}

internal sealed class GarageCarNameDialog : Dialog_Rename<GarageCar>
{
    internal GarageCarNameDialog(GarageCar car):base(car){}
    protected override int MaxNameLength=>32;
    protected override AcceptanceReport NameIsValid(string name)=>string.IsNullOrWhiteSpace(name)?AcceptanceReport.WasAccepted:base.NameIsValid(name);
}

public sealed partial class RaceArchive : GameComponent
{
    private Dictionary<string,string> events=new();
    // Read on the game thread. Store only appends immutable classification payloads.
    readonly Dictionary<string,FinishRow[]> decoded=new();
    public RaceArchive(Game game){RacingTalk.Clear();}
    internal int EventCount=>events.Count;
    internal string Result(string id)=>events.TryGetValue(id,out var rows)?rows:null;
    internal FinishRow[] ClassificationRows(string id){
        if(!events.TryGetValue(id,out var payload))return Array.Empty<FinishRow>();
        if(!decoded.TryGetValue(id,out var rows))decoded.Add(id,rows=JsonSerializer.Deserialize<FinishRow[]>(payload)??Array.Empty<FinishRow>());
        return rows;
    }
    internal IEnumerable<FinishRow> History(string competitorKey=null,string vehicleId=null,string teamId=null){
        foreach(var id in events.Keys){
            foreach(var row in ClassificationRows(id))
                if((competitorKey==null || row.CompetitorKey==competitorKey) &&
                   (vehicleId==null || row.VehicleId==vehicleId) && (teamId==null || row.TeamId==teamId))
                    yield return row;
        }
    }
    internal void Store(RaceWeekend w,string course=null,IEnumerable<FinishRow> absences=null){
        if(events.ContainsKey(w.Data.EventId))return;
        var results=Classification.Capture(w,course,Find.TickManager.TicksGame/60000+1).ToArray();
        // A released regular may already be competing again for their parent team.
        var present=results.Select(r=>r.CompetitorKey).Where(k=>k!=null).ToHashSet();
        var rows=absences==null?results:results.Concat(absences.Where(a=>a.CompetitorKey==null || present.Add(a.CompetitorKey))).ToArray();
        // Only colonists: a professional's birth year is on file.
        var people=PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonists.Concat(FraOffice.Colonists())
            .DistinctBy(p=>p.thingIDNumber).ToLookup(ColonyDrivers.Key);
        rows=rows.Select(r=>r.CompetitorKey!=null && people[r.CompetitorKey].FirstOrDefault()?.ageTracker is {} age?
            r with {Age=age.AgeBiologicalYears}:r).ToArray();
        events.Add(w.Data.EventId,JsonSerializer.Serialize(rows));
        RacingMoods.Classified(w,rows);
        if(w.Data.Phase==WeekendPhase.Complete)FraOffice.Current?.CheckBeacon(rows);
        if(w.Data.Meeting!=MeetingType.FraGrandPrix && course!=null && w.Data.Phase==WeekendPhase.Complete)
            Current.Game.GetComponent<ColonyDrivers>().Credit(w,course);
        if(w.Data.Phase==WeekendPhase.Complete)QueueNews(w.Data.EventId,w.Data.Meeting);
        KeepReplay(w);
    }
    public override void ExposeData(){
        ExposePress();ExposeReplays();
        if(Scribe.mode==LoadSaveMode.LoadingVars)decoded.Clear();
        Scribe_Collections.Look(ref events,"rrClassifications",LookMode.Value,LookMode.Value);events??=new();
    }
}
public sealed partial class RaceManager
{
    internal GarageCar[] Entries()=>map.listerBuildings.allBuildingsColonist
        .OfType<GarageCar>().Where(c=>c.Faction==Faction.OfPlayer).OrderBy(c=>c.thingIDNumber).ToArray();
    private void Archive(){
        if(homeRound!=null)FinishHost();
        else{
            Current.Game.GetComponent<RaceArchive>().Store(Weekend,frozenKey??packGate.CourseKey);SettleLocal();RacingCareer.Current?.CheckSecondContact(Weekend);
            if(map.IsPlayerHome && Weekend.Data.Phase==WeekendPhase.Complete)RacingMoods.Hosted(Weekend.Data.Meeting);
        }
    }
}

using System.Linq;
using System.Text.Json;
using RimRacing.Core;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

public sealed class TeamRegistry : GameComponent
{
    public TeamRegistry(Game game){}
    internal string Name="Colony Racing",Code="COL";
    private StudioPaint defaultPaint;
    private System.Collections.Generic.Dictionary<string,StudioPaint> externalPaint=new();
    // Keep saved paints for frozen races. A new owner can use the same seat with a different colour.
    readonly System.Collections.Generic.Dictionary<(string,int),StudioPaint> resolved=new();
    internal StudioPaint External(string id,int identity){
        if(resolved.TryGetValue((id,identity),out var cached))return cached;
        if(!externalPaint.TryGetValue(id,out var result) ||
            !string.Equals(result?.Primary,"#"+(identity&0xffffff).ToString("X6"),System.StringComparison.OrdinalIgnoreCase))
            result=StudioSprites.Current.Rival(identity,id);
        externalPaint.TryAdd(id,result);
        return resolved[(id,identity)]=result;
    }
    internal StudioPaint DefaultPaint {get=>defaultPaint??=StudioPaint.From(Color);set=>defaultPaint=value;}
    internal int Color=0x19c2ba;
    internal int[] Pilots={-1,-1},Vehicles={-1,-1};
    internal bool DefaultsSet;
    private RivalTeam[] rivals;
    internal RivalTeam[] Rivals(CarSpec[] chassis){
        if(rivals==null){
            rivals=FactionSeats.Initial(chassis);
            FraOffice.Current.BindOpeningRoster(rivals);
        }
        var modern=chassis[0].Version;
        if(rivals.All(t=>t.Specification.Generation==modern))return rivals;
        return rivals.Select(t=>{
            var saved=t.Specification;
            var target=chassis.FirstOrDefault(c=>c.Id==saved.Id);
            var def=DefDatabase<RacingCarDef>.GetNamedSilentFail(saved.Id);
            if(target==null || def==null || saved.Generation==modern)return t;
            var source=def.ForVersion(saved.Generation);
            return t with {Specification=CarDevelopment.Rebase(saved,source,target)};
        }).ToArray();
    }
    internal RivalTeam[] Known=>rivals;
    internal void SetRivals(RivalTeam[] roster)=>rivals=roster;
    public override void FinalizeInit()=>FactionSeats.EnsureFra();
    internal static TeamRegistry Current=>Verse.Current.Game.GetComponent<TeamRegistry>();
    internal static Color Tint(int rgb)=>new Color32((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb,255);
    public override void ExposeData(){
        Scribe_Values.Look(ref Name,"rrTeamName","Colony Racing");Scribe_Values.Look(ref Code,"rrTeamCode","COL");
        Scribe_Values.Look(ref Color,"rrTeamColor",0x19c2ba);Scribe_Values.Look(ref DefaultsSet,"rrRegularSeats");
        for(int i=0;i<2;i++){Scribe_Values.Look(ref Pilots[i],"rrRegularPilot"+i,-1);Scribe_Values.Look(ref Vehicles[i],"rrRegularCar"+i,-1);}
        StudioPaint.Expose(ref defaultPaint,"rrDefaultPaint");
        if(Scribe.mode==LoadSaveMode.LoadingVars)defaultPaint??=StudioPaint.From(Color);
        string liveries=Scribe.mode==LoadSaveMode.Saving?JsonSerializer.Serialize(externalPaint):null;
        Scribe_Values.Look(ref liveries,"rrExternalLiveries");
        if(Scribe.mode==LoadSaveMode.LoadingVars)resolved.Clear();
        if(Scribe.mode==LoadSaveMode.LoadingVars&&liveries!=null)externalPaint=JsonSerializer.Deserialize<System.Collections.Generic.Dictionary<string,StudioPaint>>(liveries)??new();
        string json=Scribe.mode==LoadSaveMode.Saving && rivals!=null?JsonSerializer.Serialize(rivals):null;
        Scribe_Values.Look(ref json,"rrRivalTeams");
        if(Scribe.mode==LoadSaveMode.LoadingVars && json!=null)rivals=JsonSerializer.Deserialize<RivalTeam[]>(json);
    }
}

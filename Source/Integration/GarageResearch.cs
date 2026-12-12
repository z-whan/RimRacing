using Verse;

namespace RimRacing.Integration;

// Both historical project IDs keep their saved progress. A completed old chassis project
// also grants its new prerequisites and the shared chassis unlock once on migration.
public sealed class GarageResearch : GameComponent
{
    private int version;
    public GarageResearch(Game game){}
    public override void StartedNewGame(){version=1;}
    public override void LoadedGame(){
        if(version>=1)return;
        if(RacingGarage.Researched("RR_DevelopApex") || RacingGarage.Researched("RR_DevelopLaunch")){
            foreach(var id in new[]{RacingGarage.BasicTech,RacingGarage.WorkshopTech,"RR_DevelopApex"}){
                var project=DefDatabase<ResearchProjectDef>.GetNamed(id);
                if(!project.IsFinished)Find.ResearchManager.FinishProject(project,false,null,false);
            }
        }
        version=1;
    }
    public override void ExposeData()=>Scribe_Values.Look(ref version,"rrGarageResearchVersion");
}

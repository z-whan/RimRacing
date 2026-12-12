using System.Collections.Generic;
using System.Linq;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace RimRacing.Integration;

// V2: every Club and Open meet has a vanilla quest entry, accepted from the start like a worksite.
// The quest only mirrors the site: rules, prizes and the lifecycle stay with LocalMeetSite.
public sealed class QuestPart_LocalMeet : QuestPart {
    internal LocalMeetSite Site;
    public override IEnumerable<GlobalTargetInfo> QuestLookTargets{get{
        if(Site is {Destroyed:false})yield return Site;
    }}
    public override string DescriptionPart{get{
        if(Site==null)return null;
        var r=Site.Rules;
        var lines=new List<string>{
            "RR_LocalQuestType".Translate(Site.Label).ToString(),
            "RR_LocalQuestCars".Translate(Site.Cars).ToString(),
            "RR_LocalQuestDistance".Translate(r.Distance).ToString(),
            "RR_LocalQuestFee".Translate(r.EntryFee).ToString(),
            "RR_LocalQuestPrizes".Translate(string.Join(" / ",r.Prizes)).ToString(),
            Site.StatusLine,
        };
        return string.Join("\n",lines.Where(l=>!string.IsNullOrEmpty(l)));
    }}
    public override void ExposeData(){base.ExposeData();Scribe_References.Look(ref Site,"rrLocalMeetSite");}
}

internal static class LocalMeetQuest {
    static QuestScriptDef Root=>DefDatabase<QuestScriptDef>.GetNamedSilentFail("RR_LocalMeetQuest");
    // A save loaded from before V2, or a quest already made for this site, is never duplicated.
    internal static Quest Find(LocalMeetSite site)=>Verse.Find.QuestManager.QuestsListForReading
        .FirstOrDefault(q=>q.PartsListForReading.OfType<QuestPart_LocalMeet>().Any(p=>p.Site==site));
    internal static Quest Create(LocalMeetSite site){
        if(Find(site) is {} existing)return existing;
        var quest=Quest.MakeRaw();
        quest.root=Root;
        quest.name=site.Label+" · "+site.VenueName;
        quest.description="RR_LocalQuestIntro".Translate(site.Label);
        quest.hiddenInUI=false;
        quest.AddPart(new QuestPart_LocalMeet{Site=site});
        quest.SetInitiallyAccepted();
        Verse.Find.QuestManager.Add(quest);
        return quest;
    }
    internal static void End(Quest quest,bool success){
        if(quest==null || quest.State!=QuestState.Ongoing)return;
        quest.End(success?QuestEndOutcome.Success:QuestEndOutcome.Unknown,false,false);
    }
}

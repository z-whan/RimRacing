using System;
using System.Collections.Generic;
using LudeonTK;
using Verse;

namespace RimRacing.Integration;

internal static class RacingDebugMenu
{
    // Keep the node path stable across languages. Only the displayed label is translated.
    static DebugActionNode Node(string key,Action action=null,AllowedGameStates states=AllowedGameStates.PlayingOnMap,
        Action<Pawn> pawn=null,Func<List<DebugActionNode>> children=null)
    {
        var type=pawn==null?DebugActionType.Action:DebugActionType.ToolMapForPawns;
        return new DebugActionNode(key,type,action,pawn){
            category="RimRacing",labelGetter=()=>key.Translate(),childGetter=children,
            sourceAttribute=new DebugActionAttribute("RimRacing",key){allowedGameStates=states,actionType=type}
        };
    }

    [DebugActionYielder]
    static IEnumerable<DebugActionNode> Actions()
    {
        yield return Node("RR_DebugContact1",DebugGrandPrix.FirstContact,AllowedGameStates.Playing);
        yield return Node("RR_DebugContact2",DebugGrandPrix.SecondContact,AllowedGameStates.Playing);
        yield return Node("RR_DebugHomeGP",DebugGrandPrix.HomeNow);
        yield return Node("RR_DebugAwayGP",DebugGrandPrix.AwayNow);
        yield return Node("RR_DebugClubMeet",LocalCircuit.DebugClub,AllowedGameStates.Playing);
        yield return Node("RR_DebugOpenMeet",LocalCircuit.DebugOpen,AllowedGameStates.Playing);
        yield return Node("RR_DebugPreset",children:PresetCircuit.ChoosePreset);
        yield return Node("RR_DebugOval",RaceManager.ToggleDemo);
        yield return Node("RR_DebugCareer",RacingCareer.DebugAdvance,AllowedGameStates.Playing);
        yield return Node("RR_DebugMaxDriver",pawn:RacingCareer.DebugMaximise);
        yield return Node("RR_DebugMaxAll",RacingCareer.DebugMaximiseColonists);
        yield return Node("RR_DebugRadio",TeamRadio.PlayAny);
    }
}

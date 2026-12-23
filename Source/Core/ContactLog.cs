using System;
using System.Collections.Generic;

namespace RimRacing.Core;

// Who touched whom, written down where the race counts a contact. The race itself never reads it and it is not saved:
// after loading it starts empty.
internal readonly record struct Touch(int Tick,int Car,int Other);   // Other is -1 when more than one car was involved
public sealed partial class PackRace {
    const int Nobody=-1,Several=-2;
    readonly int[] stoppedBy,ranInto;
    internal readonly List<Touch> Touches=new();
    static void Meet(int[] with,int car,int other)=>with[car]=with[car]==Nobody || with[car]==other?other:Several;
    void NoteTouch(RaceEntry c,int[] with){
        int other=with[c.Id];
        // Nose to tail in the pit lane is a queue.
        if(c.Pit>=PitPhase.Inbound || other>=0 && Cars[other].Pit>=PitPhase.Inbound)return;
        Touches.Add(new(Ticks,c.Id,Math.Max(-1,other)));
    }
}

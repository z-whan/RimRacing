using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Presentation;

// Only the issue catalog belongs to the subscriber. AnnualResult and FinishRow are independent,
// permanent sporting records. Keep a watermark even when the subscription changes.
internal enum PressDelivery { Notify, Silent, Off }

internal sealed class AnnualCollection
{
    internal PressDelivery Delivery {get;private set;}
    readonly List<int> issues=new();
    internal IReadOnlyList<int> Years=>issues;
    internal int Revision {get;private set;}
    internal bool Alerts=>Delivery==PressDelivery.Notify;

    internal void Restore(PressDelivery delivery,IEnumerable<int> saved)
    {
        Delivery=Enum.IsDefined(delivery)?delivery:PressDelivery.Notify;
        var ordered=saved.Where(y=>y>0).Distinct().OrderBy(y=>y).ToArray();
        issues.Clear();issues.AddRange(ordered);
        Trim();Revision++;
    }
    internal bool Collect(int year)
    {
        if(year<=0 || issues.Count>0 && year<=issues[^1])return false;
        issues.Add(year);Trim();Revision++;
        return true;
    }
    internal void Select(PressDelivery choice)
    {
        if(Delivery==choice || !Enum.IsDefined(choice))return;
        Delivery=choice;Trim();Revision++;
    }
    void Trim()
    {
        if(Delivery==PressDelivery.Off && issues.Count>1)issues.RemoveRange(0,issues.Count-1);
    }
    internal bool Contains(int year)=>issues.BinarySearch(year)>=0;
}

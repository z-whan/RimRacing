using System;
namespace RimRacing.Core;

internal readonly record struct RoadSpan(Cell Left,Cell Right,int Width);
internal static class StartingStraight
{
    internal static RoadSpan Measure(Cell p,int dx,int dz,Func<Cell,bool> road){
        if(!road(p))return default;
        Cell a=p,b=p;
        while(road(a.Shift(-dz,dx)))a=a.Shift(-dz,dx);
        while(road(b.Shift(dz,-dx)))b=b.Shift(dz,-dx);
        return new(a,b,Math.Abs(a.X-b.X)+Math.Abs(a.Z-b.Z)+1);
    }
    internal static void Validate(Circuit track,Cell start,Cell finish,V forward,Func<Cell,bool> road){
        var delta=finish.Center-start.Center;
        double length=delta.Dot(forward);
        if(Math.Abs(length)<1 || Math.Abs(length)>track.Length/2)throw new TrackError(TrackFault.StartStraight,start);
        for(int m=(int)Math.Min(length,0)-2;m<=Math.Max(length,0)+2;m++){
            var station=track.Sample(m-length);
            var anchor=(start.Center+forward*m).Cell;
            var span=Measure(anchor,(int)forward.X,(int)forward.Z,road);
            double across=(station.Position-anchor.Center).Dot(forward.Left);
            if(span.Width<3 || station.Forward.Dot(forward)<.97 || Math.Abs(station.Curvature)>.075 ||
                Math.Abs((station.Position-anchor.Center).Dot(forward))>1 ||
                !road(station.Position.Cell) ||
                across>(span.Left.Center-anchor.Center).Dot(forward.Left)+.5 ||
                across<(span.Right.Center-anchor.Center).Dot(forward.Left)-.5)
                throw new TrackError(TrackFault.StartStraight,anchor);
        }
    }
}

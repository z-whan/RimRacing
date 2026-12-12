using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;
public static class TrackBuilder
{
    // Clockwise 8-neighbour order required by two-pass topology-preserving thinning.
    private static readonly (int X, int Z)[] Around =
    {
        (0, 1),
        (1, 1),
        (1, 0),
        (1, -1),
        (0, -1),
        (-1, -1),
        (-1, 0),
        (-1, 1)
    };
    internal static HashSet<Cell> Connected(Cell seed,Func<Cell,bool> contains){
        var cells=new HashSet<Cell>();
        if(!contains(seed))return cells;
        var queue=new Queue<Cell>();
        cells.Add(seed);queue.Enqueue(seed);
        while(queue.TryDequeue(out var at)){
            for(int i=0;i<8;i+=2){
                var next=at.Shift(Around[i].X,Around[i].Z);
                if(!cells.Contains(next) && contains(next)){cells.Add(next);queue.Enqueue(next);}
            }
        }
        return cells;
    }

    public static Circuit Build(IEnumerable<Cell> cells, Cell gate, V direction, double width = 1, double length = 3)
        => Build(cells,gate,direction,width,length,null);

    internal static Circuit Build(IEnumerable<Cell> cells,Cell gate,V direction,double width,double length,V[] design)
    {
        if (width <= 0 || length <= 0 || !double.IsFinite(width + length) || !double.IsFinite(direction.Norm) || direction.Norm == 0)
            throw new ArgumentException("Invalid vehicle or gate direction");
        var road = new RoadSurface(cells);
        if (!road.Contains(gate))
            throw new TrackError(TrackFault.MissingAsphalt, gate);
        var visited = Connected(gate,road.Contains);
        if (visited.Count != road.Cells.Count)
            throw new TrackError(TrackFault.Detached, road.Cells.First(c => !visited.Contains(c)));
        var loops = road.Boundaries();
        var thin = Thin(road.Cells);
        var graph = thin.ToDictionary(p => p, p => Neighbours(thin, p).ToList());
        if (loops.Count == 1)
        {
            var ends = graph.Where(pair => pair.Value.Count <= 1).Select(pair => pair.Key).ToArray();
            var location = ends.Length > 0 ? ends[0] : gate;
            if (ends.Length == 2)
            {
                var a = ends[0].Center;
                var gap = ends[1].Center - a;
                int probes = (int)Math.Ceiling(gap.Norm * 4);
                for (int i = 1; i < probes; i++)
                {
                    var candidate = (a + gap * ((double)i / probes)).Cell;
                    if (!road.Contains(candidate))
                    {
                        location = candidate;
                        break;
                    }
                }
            }

            throw new TrackError(TrackFault.Open, location);
        }

        if (loops.Count != 2)
        {
            var junction = graph.FirstOrDefault(pair => pair.Value.Count > 2);
            throw new TrackError(TrackFault.MultipleLoops, junction.Value == null ? gate : junction.Key);
        }

        // Peel dead ends. Short diagonal spurs arise from rasterized wide corners.
        var tips = graph.Where(k => k.Value.Count == 1).Select(k => k.Key).ToArray();
        foreach (var tip in tips)
        {
            var p = tip;
            double distance = 0;
            while (graph.TryGetValue(p, out var links) && links.Count == 1)
            {
                var next = links[0];
                distance += (next.Center - p.Center).Norm;
                graph[next].Remove(p);
                graph.Remove(p);
                p = next;
            }

            double localRadius = Around.Min(d => road.RayWidth(p.Center, new V(d.X, d.Z).Unit));
            if (distance > Math.Max(1.45, localRadius + 0.35))
                throw new TrackError(TrackFault.Branch, tip);
        }

        foreach (var pair in graph)
            if (pair.Value.Count != 2)
                throw new TrackError(TrackFault.Junction, pair.Key);
        if (graph.Count < 5)
            throw new TrackError(TrackFault.SmallLoop, gate);
        var start = graph.Keys.OrderBy(p => (p.Center - gate.Center).Norm).ThenBy(p => p.X).ThenBy(p => p.Z).First();
        var line = new List<V>();
        var node = start;
        var last = start;
        do
        {
            line.Add(node.Center);
            var links = graph[node];
            var next = links[0] != last ? links[0] : links[1];
            last = node;
            node = next;
        }
        while (node != start);
        if (line.Count != graph.Count)
            throw new TrackError(TrackFault.MultipleCycles, start);
        if(design!=null)
            return new Circuit(road,loops,DesignRibbon.Order(design,gate,direction),width,length,gate,direction);
        for (int pass = 0; pass < 8; pass++)
        {
            var result = new List<V>(line.Count);
            for (int i = 0; i < line.Count; i++)
            {
                var prev = line[(i + line.Count - 1) % line.Count];
                var p = line[i];
                var next = line[(i + 1) % line.Count];
                var normal = (next - prev).Unit.Left;
                double offset = (road.RayWidth(p, normal) - road.RayWidth(p, normal * (-1))) / 2;
                var candidate = p + (prev + next - p * 2) * 0.25 + normal * (pass < 3 ? Math.Clamp(offset, -0.45, 0.45) * 0.35 : 0);
                result.Add(road.Contains(candidate.Cell) ? candidate : p);
            }

            line = result;
        }

        // A Euclidean nearest neighbour can be on the far side of a one-cell
        // infield. Keep the gate cross-section inside its own ribbon of asphalt.
        int k = -1;
        double best = double.PositiveInfinity;
        for(int i=0;i<line.Count;i++)
        {
            var delta=line[i]-gate.Center;
            double distance=delta.Norm;
            if(distance>=best || (distance>0 && road.RayWidth(gate.Center,delta)<distance))continue;
            best=distance;
            k=i;
        }
        if(k<0)throw new TrackError(TrackFault.GateOnBend,gate);
        var tangent = (line[(k + 1) % line.Count] - line[(k + line.Count - 1) % line.Count]).Unit;
        double alignment = tangent.Dot(direction.Unit);
        if (Math.Abs(alignment) < 0.55)
            throw new TrackError(TrackFault.GateDirection, gate);
        var ordered = Enumerable.Range(0, line.Count).Select(i => line[(k + line.Count + i * Math.Sign(alignment)) % line.Count]).ToArray();
        return CertifyOrdered(road,loops,ordered,width,length,gate,direction);
    }

    internal static Circuit CertifyOrdered(RoadSurface road,List<List<V>> loops,V[] ordered,
        double width,double length,Cell gate,V direction)
    {
        try { return new Circuit(road, loops, ordered, width, length, gate, direction); }
        catch (TrackError e) when (e.Fault == TrackFault.BodyClearance)
        {
            // Topology has passed. An off-road tail on the initial spline is
            // not proof that the ribbon cannot accommodate a rotated vehicle.
            var reference = new Circuit(road, loops, ordered, width, length, gate, direction, certify:false);
            var alternatives = new DrivableCorridor(reference,recover:true).Candidates;
            if (alternatives.Count == 0) throw;
            var certified=alternatives[0];
            certified.OriginalTopology=reference;
            return certified;
        }
    }

    private static IEnumerable<Cell> Neighbours(HashSet<Cell> set, Cell c)
    {
        foreach (var d in Around)
        {
            var p = c.Shift(d.X, d.Z);
            if (!set.Contains(p))
                continue;
            if (d.X != 0 && d.Z != 0 && (set.Contains(c.Shift(d.X, 0)) || set.Contains(c.Shift(0, d.Z))))
                continue;
            yield return p;
        }
    }

    private static HashSet<Cell> Thin(HashSet<Cell> cells)
    {
        var mask = new HashSet<Cell>(cells);
        var remove = new List<Cell>();
        bool changed;
        do
        {
            changed = false;
            for (int phase = 0; phase < 2; phase++)
            {
                remove.Clear();
                foreach (var p in mask)
                {
                    int bits = 0, count = 0, runs = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        var d = Around[i];
                        if (mask.Contains(p.Shift(d.X, d.Z)))
                        {
                            bits |= 1 << i;
                            count++;
                        }
                    }

                    if (count < 2 || count > 6)
                        continue;
                    for (int i = 0; i < 8; i++)
                        if ((bits & (1 << i)) == 0 && (bits & (1 << ((i + 1) % 8))) != 0)
                            runs++;
                    if (runs != 1)
                        continue;
                    int a = phase == 0 ? 21 : 69, b = phase == 0 ? 84 : 81;
                    if ((bits & a) != a && (bits & b) != b)
                        remove.Add(p);
                }

                foreach (var p in remove)
                    mask.Remove(p);
                changed |= remove.Count != 0;
            }
        }
        while (changed);
        return mask;
    }
}

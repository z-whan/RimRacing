using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// Adaptations from bacinger/f1-circuits fda4a2f. See docs/F1_CIRCUITS_LICENSE.md.
// Keep the eight calendar indices stable. The Styrian layout is a reserve.
public static partial class CircuitTemplates {
    public static readonly string[] VenueNames=["Catalan Valley","Monza Nord","Silver Heath","Ardennes Heights",
        "St Lawrence Island","Sakhir Ridge","Caspian Coast","Twin Lakes Park"];
    internal static readonly CircuitTemplate[] CalendarV4=[
        // es-1991 · T1, long right, back straight, stadium and final sweep
        new("catalan-valley",true, 511,20,7,6,20,16,-37,34,
            [new(-73,38),new(57,38),new(67,20),new(78,10),new(63,-16),new(21,-16),
             new(23,0),new(53,5),new(27,18),new(7,13),new(-18,-30),new(-58,3),
             new(-58,-13),new(-37,-37),new(-70,-28),new(-78,10)]){MapSize=175},
        // it-1922 · Rettifilo, Curva Grande, Lesmos, Ascari and Parabolica
        new("monza-nord",true, 418,20,9,6,20,18,-42,32,
            [new(-76,43),new(62,43),new(59,28),new(72,14),new(78,-16),new(71,-44),
             new(54,-46),new(37,-21),new(15,-5),new(2,10),new(-24,13),new(-35,20),
             new(-66,19),new(-79,27)]){MapSize=175},
        // gb-1948 · Hangar Straight as grid, Stowe, Vale and fast direction changes
        new("silver-heath",true, 544,20,7,7,20,19,-27,38,
            [new(-71,46),new(67,46),new(74,18),new(56,5),new(15,-38),new(-30,-32),
             new(-53,-13),new(-25,4),new(-4,-12),new(22,-4),new(32,14),new(5,24),
             new(-19,24),new(-37,11),new(-52,19),new(-69,17)]){MapSize=175},
        // be-1925 · Kemmel, Les Combes, Pouhon, Stavelot and a compressed return
        new("ardennes-heights",true, 546,20,7,5,20,18,-41,35,
            [new(-74,40),new(76,40),new(71,23),new(47,11),new(29,17),new(-10,7),
             new(-33,-8),new(-29,-26),new(-6,-31),new(12,-19),new(33,-38),new(35,-54),
             new(16,-59),new(-14,-45),new(-41,-37),new(-65,-10),new(-76,11),new(-68,25)]){MapSize=175},
        // ca-1978 · island hairpin, Casino straight, chicanes
        new("st-lawrence",true, 374,20,7,5,20,15,-31,33,
            [new(-78,26),new(74,26),new(67,12),new(79,-1),new(65,-17),new(22,-30),
             new(5,-21),new(-30,-26),new(-45,-11),new(-61,-10),new(-79,9)]){MapSize=175},
        // bh-2002 · first hairpin, infield braking, two hard traction exits
        new("sakhir-ridge",true, 523,20,9,5,20,19,-32,32,
            [new(-69,43),new(64,43),new(52,21),new(61,6),new(47,-39),new(24,-27),
             new(18,-10),new(3,2),new(34,1),new(40,18),new(-32,19),new(-29,-1),
             new(-10,-19),new(-24,-36),new(-63,9)]){MapSize=175},
        // az-2016 · sea front, square city blocks, narrow castle loop
        new("caspian-coast",true, 445,20,7,5,20,15,-42,34,
            [new(-78,-33),new(78,-33),new(78,11),new(20,11),new(20,-13),new(-14,-13),
             new(-27,0),new(-27,28),new(-58,28),new(-61,9),new(-75,-4)]){MapSize=175},
        // br-1940 · Senna S, opposite straight and slow infield climb
        new("twin-lakes",true, 532,20,7,5,20,19,-28,34,
            [new(-68,-44),new(64,-44),new(58,-26),new(69,-6),new(51,9),new(-15,45),
             new(-24,23),new(16,-9),new(1,-24),new(-31,-15),new(-20,1),new(-43,12),
             new(-56,35),new(-73,18),new(-66,-6)]){MapSize=175}
    ];
    // New layouts keep the certified centre line, radii, timing, pits and lap count.
    // The listed controls are 9 cells wide, the rest 7. P0-P1 is the grid straight.
    public static readonly CircuitTemplate[] Calendar=CalendarV4.Select(t=>t.Id switch {
        "catalan-valley"=>t.PassingZones(14,15,0,1,2,3,4,5,6),
        "monza-nord"=>t.PassingZones(0,1,2,3,4,5,9,10,11),
        "silver-heath"=>t.PassingZones(14,15,0,1,2,4,5),
        "ardennes-heights"=>t.PassingZones(16,17,0,1,2,3,4,5,6,7),
        "caspian-coast"=>t.PassingZones(10,0,1),
        "twin-lakes"=>t.PassingZones(0,1,2,3,4,5,6,7,8,9),
        _=>t
    }).ToArray();
    // at-1969 · second straight carries the grid, uphill hairpin and double left
    public static readonly CircuitTemplate Reserve=new("styrian-ring",true, 515,20,7,6,20,28,-32,35,
        [new(-58,55),new(69,55),new(30,-30),new(13,-42),new(3,-28),new(21,8),
         new(-12,14),new(-20,-18),new(-51,-52),new(-75,-40),new(-72,22)]){MapSize=175};
    public static IEnumerable<CircuitTemplate> Official=>Calendar.Append(Reserve);
}

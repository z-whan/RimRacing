using System;
using System.Collections.Generic;
using System.Linq;

namespace RimRacing.Core;

// Local Club and Open meets. Opponents are profiles only: amateurs from a world-seeded pool,
// plus a few professionals from the FR rival teams at an Open.
public sealed record LocalRules(MeetingType Tier,int MinCars,int MaxCars,int Distance,int EntryFee,int[] Prizes,
    int LifetimeDays,int IntervalDays,int MaxActive,int PrizeField,int MinPros,int MaxPros,int MinTiles,int MaxTiles);

public sealed record LocalDriver(int Id,string Name,string Club,string Code,int Color,DriverProfile Talent)
{
    public string Key=>"rr-local-"+Id;
}

// One planned meet: what the site shows before anyone arrives.
public sealed record LocalMeetPlan(MeetingType Tier,int Cars,int Pros,string Track,int Seed,int Promotion=0){
    public bool Advertised {get;init;}
    public static LocalMeetPlan Home(MeetingType tier,int count,int seed,int promotion,bool advertised=false){
        int guests=promotion<40?0:Math.Min(count-3,1+(promotion-40)/20);
        return new(tier,count,Math.Max(0,guests),null,seed,promotion){Advertised=advertised || promotion>0};
    }
}

public sealed record LocalEntry(WeekendSeat Seat,CarSpec Spec);

public static class LocalRacing
{
    public const int StartDelayTicks=15000; // Six in-game hours after the venue map is generated.
    public const int TicksPerDay=60000;
    public static readonly LocalRules Club=new(MeetingType.Club,6,10,2000,0,new[]{150,90,50},5,6,2,4,0,0,2,10);
    public static readonly LocalRules Open=new(MeetingType.Open,12,16,4000,100,new[]{600,350,200},8,15,1,8,1,3,5,20);
    public static LocalRules Rules(MeetingType tier)=>tier==MeetingType.Open?Open:tier==MeetingType.Club?Club:throw new ArgumentOutOfRangeException(nameof(tier));
    public static readonly string[] ClubTracks={"club-sprint","club-esses","club-technical"};
    public static readonly string[] OpenTracks={"horizon","apex-gp","copper-valley","north-reach","prism-bay","high-mesa","frost-harbour","cinder-hills","tern-coast","orchard-park"};

    public static int Laps(int distance,double lapMetres)=>Math.Clamp((int)Math.Ceiling(distance/Math.Max(1,lapMetres)),1,50);

    // A deterministic stream per world and meet serial, independent of the game RNG.
    static Random Stream(int worldSeed,int serial,int salt)=>new(unchecked(worldSeed*486187739 ^ serial*16777619 ^ salt));

    public static LocalMeetPlan Plan(MeetingType tier,int worldSeed,int serial){
        var rules=Rules(tier);var rng=Stream(worldSeed,serial,(int)tier*7919);
        var tracks=tier==MeetingType.Open?OpenTracks:ClubTracks;
        int cars=rng.Next(rules.MinCars,rules.MaxCars+1);
        int pros=rules.MaxPros==0?0:rng.Next(rules.MinPros,rules.MaxPros+1);
        return new(tier,cars,pros,tracks[rng.Next(tracks.Length)],rng.Next());
    }

    static readonly string[] First={"Ash","Bram","Cora","Dell","Edda","Finn","Gale","Hale","Isla","Jory","Kade","Lena","Milo","Nell","Oren","Pia","Quin","Rook","Sage","Tova","Ula","Vesk","Wren","Yara","Zev","Bryn","Cass","Dax","Esk","Fern"};
    static readonly string[] Last={"Ashby","Barrow","Cobb","Dunmore","Ellery","Fenwick","Garnet","Holloway","Ingram","Jessop","Kettle","Lowry","Marsh","Nettle","Orrin","Pike","Quarry","Rusk","Slade","Thorne","Underhill","Vance","Whitlock","Yarrow"};
    static readonly string[] Places={"Dustway","Saltpan","Redrock","Kettle Ford","Ironmoor","Brackwater","Sunhollow","Greywell","Lanternfield","Mossgate","Copperlane","Windrift"};

    // Amateurs sit below the colony band; nobody here is a professional.
    public static LocalDriver[] Pool(int worldSeed,int size=48){
        var drivers=new LocalDriver[size];var rng=Stream(worldSeed,0,0x10ca1);
        var used=new HashSet<string>();
        for(int i=0;i<size;i++){
            string name;
            do name=First[rng.Next(First.Length)]+" "+Last[rng.Next(Last.Length)];while(!used.Add(name) && used.Count<First.Length*Last.Length);
            var place=Places[rng.Next(Places.Length)];
            var raw=DriverTalent.Generate(5000+i,worldSeed);
            double Band(double v,double low,double width)=>Math.Round((.34+.30*(v-low)/width)*1024)/1024;
            var talent=raw with {Pace=Band(raw.Pace,.40,.56),Consistency=Band(raw.Consistency,.38,.58),Racecraft=Band(raw.Racecraft,.38,.58),
                TrainedTyreManagement=Band(raw.TyreManagement,.40,.56)};
            // A small, stable group of local prospects. Identity stays the
            // same when a promoter invites the better part of the pool.
            if((uint)unchecked(worldSeed+i*7919)%23==0)talent=talent with {Pace=talent.Pace+.24,Consistency=talent.Consistency+.21,
                Racecraft=talent.Racecraft+.18,TrainedTyreManagement=talent.TyreManagement+.22};
            int color=rng.Next(0x404040,0xf0f0f0);
            drivers[i]=new(5000+i,name,place+" RC",place[..3].ToUpperInvariant(),color,talent);
        }
        return drivers;
    }

    // Builds the individual entry list: colony entries first (team order 0), then locals and visiting professionals.
    public static RaceWeekend Build(TrafficCourse course,LocalMeetPlan plan,int count,int laps,LocalDriver[] pool,RivalTeam[] pros,CarSpec[] chassis,
        IReadOnlyList<LocalEntry> colony,string eventId){
        if(count<2 || count>course.Slots.Count || colony.Count>2 || colony.Count>count)throw new ArgumentOutOfRangeException(nameof(count));
        var rng=new Random(plan.Seed);
        var field=new List<LocalEntry>(colony);
        var traits=CircuitTraits.Measure(course.Track);
        int professionals=Math.Min(plan.Pros,Math.Max(0,count-field.Count));
        if(professionals>0 && pros.Length>0){
            var drivers=pros.SelectMany(t=>t.Drivers.Select((d,i)=>(t,d,i))).ToArray();rng.Shuffle(drivers);
            foreach(var (t,d,i) in drivers.Take(professionals))
                field.Add(new(new WeekendSeat{TeamId=t.Id,TeamCode=t.Code,TeamName=t.Name,TeamColor=t.Color,Driver=d.Talent,DriverLabel=d.Name,
                    VehicleId=t.Cars[i].Id,CompetitorKey="rr-driver-"+d.Talent.Id,Automatic=true},CompetitionTeams.RaceCar(t,chassis[0].Version,traits)));
        }
        var locals=pool.ToArray();rng.Shuffle(locals);
        if(plan.Promotion>0){
            var strength=locals.Select((d,i)=>(d,weight:CompetitionTeams.Score(d.Talent)*plan.Promotion/100d-.4*i/locals.Length))
                .OrderByDescending(e=>e.weight);
            locals=strength.Select(e=>e.d).ToArray();
        }
        foreach(var d in locals.Take(count-field.Count)){
            // Privateers run lightly developed stock chassis.
            var basis=chassis[rng.Next(chassis.Length)];
            var standard=CarDevelopment.Standard(basis.Id);
            int level=rng.Next(Math.Min(3,plan.Promotion/35),4);
            var spec=CarDevelopment.Compose(basis,level,standard.Front,standard.Rear,false,(WingSetup)rng.Next(3),.9+.1*rng.NextDouble());
            field.Add(new(new WeekendSeat{TeamId="rr-local-club-"+d.Id,TeamCode=d.Code,TeamName=d.Club,TeamColor=d.Color,Driver=d.Talent,DriverLabel=d.Name,
                VehicleId="rr-local-car-"+d.Id,CompetitorKey=d.Key,Automatic=true},spec));
        }
        if(field.Count<2)throw new ArgumentOutOfRangeException(nameof(count));
        // Colony entries keep the front of the seat list order; the grid itself is decided by qualifying.
        var grid=field.ToArray();
        var specs=grid.Select(e=>e.Spec).Distinct().ToArray();
        var w=new RaceWeekend(course,specs,grid.Length,laps,plan.Seed,eventId,individualField:true);
        w.Data.Meeting=plan.Tier;
        for(int i=0;i<grid.Length;i++){
            var c=w.Run.Cars[i];var e=grid[i];var s=w.Data.Seats[i]=e.Seat;
            s.TeamModel=i<colony.Count?0:i+1;
            s.Model=c.Model=Array.IndexOf(specs,e.Spec);c.Driver=DriverState.Start(s.Driver,w.Run.Seed);
        }
        w.PrepareBays();return w;
    }

    // Prize money for the colony: away podiums always pay; at home only one eligible Open podium payout per year.
    public static int Prize(MeetingType tier,int? rank,bool classified)=>
        classified && rank is int r && r>=1 && r<=3?Rules(tier).Prizes[r-1]:0;
    public static bool Qualifying(MeetingType tier,int cars)=>cars>=Rules(tier).PrizeField;
}

// When the next meet of each tier is due. Club meets appear on a fixed interval while fewer than two are open;
// an Open is checked on its own interval and never overlaps another Open.
public sealed class LocalSchedule
{
    public int NextClub {get;set;}=-1;
    public int NextOpen {get;set;}=-1;
    public int Serial {get;set;}
    public int OpenPrizeYear {get;set;}=-1;
    public int ClubBonusYear {get;set;}=-1;
    public int OpenBonusYear {get;set;}=-1;
    // Positive promotion also identifies publicity in saves from before the explicit switch.
    public int HomeBonus(int year,MeetingType tier,int promotion,int cars,bool advertised=false){
        if((!advertised && promotion<=0) || !LocalRacing.Qualifying(tier,cars) ||
            (tier==MeetingType.Open?OpenBonusYear:ClubBonusYear)>=year)return 0;
        bool club=tier==MeetingType.Club;
        return Math.Max(club?5:15,Math.Clamp(promotion,0,100)*(cars-2)/(club?8:4));
    }
    public int HomePayment(int year,MeetingType tier,int promotion,int cars,int podium,bool advertised=false){
        if(!LocalRacing.Qualifying(tier,cars))return 0;
        int bonus=HomeBonus(year,tier,promotion,cars,advertised);
        if(tier==MeetingType.Club){
            if(bonus>0)ClubBonusYear=year;
            return bonus;
        }
        if(bonus>0)OpenBonusYear=year;
        // Hosting and placing on the podium can happen in different races.
        return bonus+(podium>0 && ClaimHomeOpenPrize(year)?podium:0);
    }

    public MeetingType? Due(int tick,int activeClub,int activeOpen){
        if(NextClub<0)NextClub=tick+LocalRacing.Club.IntervalDays*LocalRacing.TicksPerDay/2;
        if(NextOpen<0)NextOpen=tick+LocalRacing.Open.IntervalDays*LocalRacing.TicksPerDay/2;
        if(tick>=NextOpen){
            NextOpen=tick+LocalRacing.Open.IntervalDays*LocalRacing.TicksPerDay;
            if(activeOpen<LocalRacing.Open.MaxActive)return MeetingType.Open;
        }
        if(tick>=NextClub){
            NextClub=tick+LocalRacing.Club.IntervalDays*LocalRacing.TicksPerDay;
            if(activeClub<LocalRacing.Club.MaxActive)return MeetingType.Club;
        }
        return null;
    }
    // Only the first qualifying home Open podium of a year pays FRA prize money.
    public bool ClaimHomeOpenPrize(int year){
        if(OpenPrizeYear>=year)return false;
        OpenPrizeYear=year;return true;
    }
}

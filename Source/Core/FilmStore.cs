using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using RimRacing.Integration;

namespace RimRacing.Core;

// Finished films are files of their own, so any number of saves of one colony share them. The newest
// few races are kept automatically. What the player keeps goes to a folder that nothing here clears.
// A save only remembers the key of each film, so it never plays the film of another outcome.
public sealed class FilmStore {
    public const int Automatic=3;
    const string Ending=".rrfilm";
    static readonly object gate=new(); // written from a worker, read from the interface
    readonly string auto,kept;
    public FilmStore(string root,string colony){auto=Path.GetFullPath(Path.Combine(root,Clean(colony)));kept=Path.Combine(auto,"Kept");}
    // An event ID or a colony never reaches the disk as a path.
    static string Clean(string s)=>new((s??"").Select(c=>char.IsAsciiLetterOrDigit(c) || c=='-'?c:'_').ToArray());
    static string Name(string race,string key)=>Clean(race)+"."+Clean(key)+Ending;
    static string Key(byte[] film)=>Convert.ToHexString(SHA256.HashData(film))[..12];

    // RPL1 stored up to ten films inside a save. Import directly to Kept, never rotate other saves' files.
    internal string Import(string race,string text,FinishRow[] results){
        var bytes=Convert.FromBase64String(text);
        var film=RaceFilm.Read(bytes);
        if(string.IsNullOrEmpty(race) || film?.Seats==null || film.Length<=0 || film.Laps<=0 ||
            film.RaceAt(film.Length).Flag!=MarshalFlag.Finished || results.Count(r=>r.Grid>0)!=film.Seats.Length)
            throw new InvalidDataException("Missing film or classification");
        for(int i=0;i<film.Seats.Length;i++){
            var seat=film.Seats[i];var last=film.At(i,film.Length);
            if(!results.Any(r=>r.EventId==race && r.Meeting==MeetingType.FraGrandPrix && r.Grid==i+1 &&
                r.DriverId==seat.Driver && r.CompetitorKey==seat.Key && r.TeamId==seat.Team &&
                r.Rank==last.Place && r.Status==last.Status))
                throw new InvalidDataException("Film does not match its classification");
        }
        string key=Key(bytes),path=Path.Combine(kept,Name(race,key));
        lock(gate){
            if(File.Exists(path)){
                if(!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))throw new IOException("Existing kept film differs");
                return key;
            }
            Directory.CreateDirectory(kept);
            string part=path+"."+Guid.NewGuid().ToString("N")+".part";
            try{
                File.WriteAllBytes(part,bytes);
                File.Move(part,path);
            }finally{if(File.Exists(part))File.Delete(part);}
        }
        return key;
    }

    // Throws when the disk refuses. The caller logs it and the race loses its replay, nothing more.
    public string Add(string race,byte[] film){
        string key=Key(film);
        lock(gate){
            if(File.Exists(Path.Combine(kept,Name(race,key))))return key;
            Directory.CreateDirectory(auto);
            string path=Path.Combine(auto,Name(race,key)),part=path+".part";
            File.WriteAllBytes(part,film);File.Move(part,path,true);File.SetLastWriteTimeUtc(path,DateTime.UtcNow);
            // The same race run again from an older save replaces its automatic film.
            var mine=new DirectoryInfo(auto).GetFiles("*"+Ending,SearchOption.TopDirectoryOnly).Where(f=>Ours(f.Name))
                .OrderByDescending(f=>f.FullName==path).ThenByDescending(f=>f.LastWriteTimeUtc).ToArray();
            string same=Clean(race)+".";int count=0;
            foreach(var f in mine){
                bool stale=f.FullName!=path && f.Name.StartsWith(same,StringComparison.Ordinal);
                if(!stale && ++count<=Automatic)continue;
                try{f.Delete();}catch(Exception e) when(e is IOException or UnauthorizedAccessException){} // next time
            }
        }
        return key;
    }
    // race.key.rrfilm and nothing else. Anything the player puts there stays.
    static bool Ours(string name){
        var p=name.Split('.');
        return p.Length==3 && p[0].Length>0 && p[1].Length==12 && p[1].All(char.IsAsciiHexDigitUpper) && "."+p[2]==Ending && Clean(p[0])==p[0];
    }
    string Find(string race,string key){
        if(string.IsNullOrEmpty(race) || string.IsNullOrEmpty(key))return null;
        return new[]{kept,auto}.Select(d=>Path.Combine(d,Name(race,key))).FirstOrDefault(File.Exists);
    }
    public bool Has(string race,string key)=>Find(race,key)!=null;
    public bool IsKept(string race,string key)=>Has(race,key) && File.Exists(Path.Combine(kept,Name(race,key)));
    // Null when the file is gone, damaged or from a newer version.
    public RaceFilm Open(string race,string key){
        try{lock(gate)return Find(race,key) is {} path?RaceFilm.Read(File.ReadAllBytes(path)):null;}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return null;}
    }
    // The player's own decisions. False when the disk refuses or the film is gone.
    public bool Keep(string race,string key){
        try{
            lock(gate){
                if(IsKept(race,key))return true;
                if(!Has(race,key))return false;
                Directory.CreateDirectory(kept);File.Move(Path.Combine(auto,Name(race,key)),Path.Combine(kept,Name(race,key)));return true;
            }
        }catch(Exception e) when(e is IOException or UnauthorizedAccessException){return false;}
    }
    public bool Delete(string race,string key){
        try{lock(gate){while(Find(race,key) is {} path)File.Delete(path);return true;}}
        catch(Exception e) when(e is IOException or UnauthorizedAccessException){return false;}
    }
}

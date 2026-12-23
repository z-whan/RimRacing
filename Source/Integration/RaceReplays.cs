using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using RimRacing.Core;
using Verse;

namespace RimRacing.Integration;

// Films of official Grands Prix are files next to the saves, see FilmStore. A save only holds the key of each film.
// Whatever goes wrong here costs a replay, never a result or a save.
public sealed partial class RaceArchive {
    internal static string ReplayFolder=>Path.Combine(GenFilePaths.SaveDataFolderPath,"RimRacing","Replays");
    // Drawn when the world is made, so every save of a colony has the same one.
    internal static string ReplayColony=>Find.World.info.persistentRandomValue.ToString("X8");
    static FilmStore Films=>new(ReplayFolder,ReplayColony);
    Dictionary<string,string> replayKeys=new();
    List<string> embeddedIds,embeddedFilms;
    bool importPending;
    readonly Queue<(string Id,Task<string> Key,bool Embedded)> writing=new();
    static int replayChanges;
    (string Id,int Changes,string Key,bool Kept) lookedUp;

    // The key of a film that is on the disk, or null. Asks the disk once until another race is chosen or a film comes or goes.
    internal string Replay(string id){
        if(lookedUp.Id!=id || lookedUp.Changes!=replayChanges)
            lookedUp=(id,replayChanges,id!=null && replayKeys.TryGetValue(id,out var key) && Films.Has(id,key)?key:null,replayKeys.TryGetValue(id??"",out var k) && Films.IsKept(id,k));
        return lookedUp.Key;
    }
    // Of the race asked for last.
    internal bool ReplayKept=>lookedUp.Kept;
    internal static bool KeepFilm(string id,string key){bool done=Films.Keep(id,key);ReplaysChanged();return done;}
    internal static void ReplaysChanged()=>replayChanges++;
    void KeepReplay(RaceWeekend w){
        try{
            var film=w.Film;w.Film=null; // later saves of this weekend carry no film
            if(w.Data.Phase!=WeekendPhase.Complete || film==null)return;
            string id=w.Data.EventId;var films=Films;
            writing.Enqueue((id,Task.Run(()=>films.Add(id,film.Bytes())),false));
        }catch(Exception e){Log.Warning("[RimRacing] Replay not kept: "+e.Message);}
    }
    // Start after the world and classification dictionary have both loaded. Keep the original
    // pair in subsequent saves until its private file has been written successfully.
    void ImportReplays(){
        importPending=false;
        if(embeddedIds==null || embeddedIds.Count!=embeddedFilms?.Count || embeddedIds.Count>10)return;
        for(int i=0;i<embeddedIds.Count;i++){
            string id=embeddedIds[i],text=embeddedFilms[i];
            if(string.IsNullOrEmpty(id) || string.IsNullOrEmpty(text) || replayKeys.ContainsKey(id) ||
                embeddedIds.IndexOf(id)!=embeddedIds.LastIndexOf(id))continue;
            try{
                var results=ClassificationRows(id);var films=Films;
                writing.Enqueue((id,Task.Run(()=>films.Import(id,text,results)),true));
            }catch(Exception e){Log.Warning("[RimRacing] Embedded replay retained: "+e.Message);}
        }
    }
    void CollectReplays(bool wait){
        if(importPending)ImportReplays();
        while(writing.Count>0 && (wait || writing.Peek().Key.IsCompleted)){
            var (id,key,embedded)=writing.Dequeue();
            try{
                replayKeys[id]=key.GetAwaiter().GetResult();
                if(embedded){
                    int i=embeddedIds.IndexOf(id);
                    embeddedIds.RemoveAt(i);embeddedFilms.RemoveAt(i);
                }
            }
            catch(Exception e){Log.Warning(embedded?"[RimRacing] Embedded replay retained: "+e.Message:"[RimRacing] Replay not kept: "+e.Message);}
            ReplaysChanged();
        }
    }
    public override void GameComponentUpdate(){if(importPending || writing.Count>0)CollectReplays(false);}
    void ExposeReplays(){
        if(Scribe.mode==LoadSaveMode.Saving)CollectReplays(true);
        Scribe_Collections.Look(ref replayKeys,"rrReplayKeys",LookMode.Value,LookMode.Value);
        if(Scribe.mode==LoadSaveMode.LoadingVars || Scribe.mode==LoadSaveMode.Saving && (embeddedIds?.Count>0 || embeddedFilms?.Count>0)){
            Scribe_Collections.Look(ref embeddedIds,"rrReplayIds",LookMode.Value);
            Scribe_Collections.Look(ref embeddedFilms,"rrReplayFilms",LookMode.Value);
        }
        if(Scribe.mode==LoadSaveMode.LoadingVars){
            replayKeys??=new();importPending=embeddedIds?.Count>0;
        }
    }
}

using System.Collections.Generic;

namespace RimRacing.Core;

// Story stages only ever advance. Each one opens a group of racing entry points.
public enum CareerStage {Colony=0,Local=1,Professional=2,Team=3}
// FRA first contact. An invitation never expires: a declined one can be accepted later from a comms console.
public enum FraContact {None=0,Invited=1,Declined=2,Accepted=3}

public sealed class CareerProgress
{
    public CareerStage Stage {get;set;}
    // "All open" exposes every entry point and cannot be withdrawn in the same save.
    public bool AllOpen {get;set;}
    public Dictionary<CareerStage,int> Reached {get;set;}=new();
    public FraContact Contact {get;set;}

    public bool Unlocked(CareerStage stage)=>AllOpen || Stage>=stage;

    public bool Advance(CareerStage stage,int tick){
        if(stage<=Stage || stage>CareerStage.Team)return false;
        for(var s=Stage+1;s<=stage;s++)Reached.TryAdd(s,tick);
        Stage=stage;
        return true;
    }
    public bool OpenAll(){
        if(AllOpen)return false;
        AllOpen=true;
        return true;
    }
    public bool Invite(){
        if(Contact!=FraContact.None)return false;
        Contact=FraContact.Invited;return true;
    }
    public bool Decline(){
        if(Contact!=FraContact.Invited)return false;
        Contact=FraContact.Declined;return true;
    }
    // Accepting is the second way into local racing; it never moves a later stage back.
    public bool Accept(int tick){
        if(Contact==FraContact.Accepted)return false;
        Contact=FraContact.Accepted;Advance(CareerStage.Local,tick);return true;
    }
    public bool MayAccept=>Contact is FraContact.Invited or FraContact.Declined;
    // C3, Q11 A: a complete Club or Open race with a prize-size field (Club 4, Open 8) in which at least one
    // colonist started. Retiring counts too; finished says which letter to send. Practice, time trials,
    // quick races and qualifying-only sessions never count.
    public static bool SecondContact(MeetingType meeting,bool completeRace,int cars,IEnumerable<EntryStatus> colony,out bool finished){
        finished=false;
        if(!completeRace || meeting is not (MeetingType.Club or MeetingType.Open) || !LocalRacing.Qualifying(meeting,cars))return false;
        bool raced=false;
        foreach(var s in colony){
            if(s==EntryStatus.DNS)continue;
            raced=true;finished|=s is EntryStatus.Finished or EntryStatus.Lapped;
        }
        return raced;
    }
    public CareerStage? Next=>Stage<CareerStage.Team?Stage+1:null;

    // A save from before story stages keeps what it already used.
    public static CareerStage Infer(bool basicResearch,bool racingActivity,bool championshipAdmission)=>
        championshipAdmission?CareerStage.Team:racingActivity?CareerStage.Professional:
        basicResearch?CareerStage.Local:CareerStage.Colony;
    // Saves already racing professionally skip the welcome call and its gift car.
    public static FraContact InferContact(CareerStage stage)=>stage>=CareerStage.Professional?FraContact.Accepted:FraContact.None;
}

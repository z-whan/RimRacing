using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEngine;
using Verse;

namespace RimRacing.Integration;

internal sealed class GameplayGuide : PitWallWindow {
    sealed class Chapter(string title) {
        internal readonly string Title=title;
        internal readonly List<(string Text,int Indent)> Blocks=new();
    }
    readonly List<Chapter> chapters=new();
    int selected;
    Vector2 navigation,reading;
    float measuredWidth=-1,bodyHeight;
    readonly List<Rect> lines=new();

    internal const string Edition="0.3.0";
    internal string Title=>chapters[0].Title+"  v"+Edition;
    // Update reminders belong to this installation, not to a colony or its save schema.
    internal static void Schedule(bool newGame){
        var game=Current.Game;
        LongEventHandler.ExecuteWhenFinished(()=>{
            var settings=RimRacingMod.Audio;
            if(Current.Game!=game || settings==null)return;
            if(settings.GuideVersionSeen!=Edition || (newGame && settings.ShowGuide))Open();
        });
    }
    public override void PostOpen(){
        base.PostOpen();
        var settings=RimRacingMod.Audio;
        if(settings==null || settings.GuideVersionSeen==Edition)return;
        settings.GuideVersionSeen=Edition;
        settings.Write();
    }
    internal static void Open(){
        if(Find.WindowStack.WindowOfType<GameplayGuide>()!=null)return;
        var guide=new GameplayGuide();
        if(guide.chapters.Count>0)Find.WindowStack.Add(guide);
        else Log.Warning("[RimRacing] Gameplay guide unavailable. Check the Guides folder.");
    }
    GameplayGuide(){
        forcePause=true;absorbInputAroundWindow=true;doCloseX=false;
        var language=LanguageDatabase.activeLanguage.folderName.StartsWith("ChineseSimplified",StringComparison.OrdinalIgnoreCase)?"zh-CN":"en";
        var path=Path.Combine(RimRacingMod.GuideFolder,"GameplayGuide."+language+".md");
        if(!File.Exists(path))path=Path.Combine(RimRacingMod.GuideFolder,"GameplayGuide.en.md");
        if(!File.Exists(path))return;
        foreach(var raw in File.ReadLines(path)){
            string line=raw.Trim();
            if(line.Length==0)continue;
            if(line.StartsWith("# ") || line.StartsWith("## ") || line.StartsWith("### ")){
                chapters.Add(new Chapter(line.TrimStart('#',' ')));continue;
            }
            if(chapters.Count==0)continue;
            line=line.Replace("`","");
            int indent=0;
            if(line.StartsWith("- ")){
                indent=raw.Length-raw.TrimStart().Length>0?34:14;
                line="•  "+line.Substring(2);
            }else if(Regex.IsMatch(line,@"^\d+\. "))indent=14;
            line=Regex.Replace(line,@"\*\*(.+?)\*\*","<b>$1</b>");
            // Wrapped body text: Chinese spaces must not become early line breaks (see RaceUI.Wrappable).
            chapters[^1].Blocks.Add((RaceUI.Wrappable(line),indent));
        }
    }
    public override Vector2 InitialSize=>new(Math.Min(UI.screenWidth-16,960),Math.Min(UI.screenHeight-16,680));
    public override void DoWindowContents(Rect r){
        RaceUI.Fill(r,RaceUI.Panel);
        RaceUI.WindowHeader(new(0,0,r.width,40),Title);
        float side=Math.Min(282,r.width*.33f),height=r.height-96;
        var nav=new Rect(0,42,side,height);
        RaceUI.Fill(nav,RaceUI.Sidebar);
        float navWidth=RaceUI.BeginScroll(nav,ref navigation,chapters.Count*46);
        try{
            for(int i=0;i<chapters.Count;i++){
                var button=new Rect(6,i*46+3,navWidth-12,40);
                string title=chapters[i].Title;
                if(RaceUI.Button(button,title.Truncate(button.width-10),i==selected?RaceUI.Style.On:RaceUI.Style.Default,title)){
                    selected=i;reading=default;measuredWidth=-1;
                }
            }
        }finally{RaceUI.EndScroll(ref navigation);}
        var outer=new Rect(side+14,48,r.width-side-24,height-8);
        float width=outer.width-RaceUI.ScrollGutter;
        var chapter=chapters[selected];
        var font=Text.Font;bool wrap=Text.WordWrap;var ink=GUI.color;var anchor=Text.Anchor;
        try{
            Text.WordWrap=true;Text.Anchor=TextAnchor.UpperLeft;
            if(width!=measuredWidth){
                measuredWidth=width;lines.Clear();bodyHeight=0;
                void Measure(string value,int indent,GameFont size){
                    Text.Font=size;
                    float h=Mathf.Ceil(Text.CalcHeight(value,width-indent))+2;
                    lines.Add(new Rect(indent,bodyHeight,width-indent,h));bodyHeight+=h+9;
                }
                Measure(RaceUI.Wrappable(chapter.Title),0,GameFont.Medium);
                foreach(var block in chapter.Blocks)Measure(block.Text,block.Indent,GameFont.Small);
            }
            RaceUI.BeginScroll(outer,ref reading,bodyHeight);
            try{
                Text.Font=GameFont.Medium;GUI.color=RaceUI.Accent;Widgets.Label(lines[0],RaceUI.Wrappable(chapter.Title));
                Text.Font=GameFont.Small;GUI.color=RaceUI.Ink;
                for(int i=0;i<chapter.Blocks.Count;i++)Widgets.Label(lines[i+1],chapter.Blocks[i].Text);
            }finally{RaceUI.EndScroll(ref reading);}
        }finally{Text.Font=font;Text.WordWrap=wrap;Text.Anchor=anchor;GUI.color=ink;}
        if(RaceUI.Button(new(r.width-300,r.height-42,164,32),"RR_GuideDismiss".Translate())){
            RimRacingMod.Audio.ShowGuide=false;RimRacingMod.Audio.Write();Close();
        }
        if(RaceUI.Button(new(r.width-128,r.height-42,116,32),"Close".Translate()))Close();
    }
}

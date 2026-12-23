using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using RimRacing.Core;
using RimWorld;
using UnityEngine;
using Verse;
using static RimRacing.Integration.RaceUI;

namespace RimRacing.Integration;

// Experimental. Plays a recorded Grand Prix in a window of its own. It reads the film and nothing else:
// no weekend, no race manager, no map.
internal sealed class ReplayWindow : PitWallWindow {
    const double Pace=75;    // race steps a second, the green flag speed of a live race
    const int Texels=4;      // per cell
    const float ListWidth=232,RowHeight=20,KeepWidth=128;
    static readonly int[] Speeds={1,2,4,8};
    sealed class Scene {
        internal RaceFilm Film;
        internal bool Kept;
        internal Color32[] Pixels;
        internal int West,South,Wide,High; // cells
    }
    readonly Task<Scene> loading;
    readonly FilmStore films=new(RaceArchive.ReplayFolder,RaceArchive.ReplayColony);
    readonly string race,key,title;
    readonly Dictionary<int,Texture2D> bodies=new();
    Scene scene;Texture2D ground;string[] names;bool failed;
    RaceFilm.View[] views;int[] order;
    double at;bool playing=true,seeking;int speed=1;
    int? followed;float zoom=1;Vector2 centre,scroll;
    static ReplayWindow open;

    internal ReplayWindow(string race,string key,string title,WindowLayer layer){
        this.race=race;this.key=key;this.title=title;this.layer=layer;
        draggable=true;forcePause=false;doCloseX=false;absorbInputAroundWindow=false;preventCameraMotion=false;closeOnClickedOutside=false;
        loading=Task.Run(()=>Load(films,race,key));
    }
    internal static void Open(string race,string key,string title,WindowLayer layer){
        open?.Close(false);
        Find.WindowStack.Add(open=new(race,key,title,layer));
    }
    public override Vector2 InitialSize=>new(Math.Min(UI.screenWidth-30,1040),Math.Min(UI.screenHeight-40,660));

    // Runs on another thread. Null when the film or its circuit cannot be read.
    static Scene Load(FilmStore films,string race,string key){
        var film=films.Open(race,key);
        if(film?.Seats==null || film.Length==0)return null;
        var course=ChampionshipTracks.Build(film.Course,out var road,out var pit,out var markers);
        var gravel=course.Gravel?.Cells.ToArray()??Array.Empty<Cell>();
        var all=road.Concat(pit).Concat(gravel).ToArray();
        const int edge=5;
        var s=new Scene{Film=film,Kept=films.IsKept(race,key),West=all.Min(c=>c.X)-edge,South=all.Min(c=>c.Z)-edge};
        s.Wide=all.Max(c=>c.X)+edge+1-s.West;s.High=all.Max(c=>c.Z)+edge+1-s.South;
        s.Pixels=new Color32[s.Wide*s.High*Texels*Texels];
        Array.Fill(s.Pixels,new Color32(36,46,32,255));
        void Paint(Cell c,Color32 ink,int left=0,int low=0,int wide=Texels,int high=Texels){
            int x=(c.X-s.West)*Texels+left,z=(c.Z-s.South)*Texels+low;
            for(int j=0;j<high;j++)Array.Fill(s.Pixels,ink,(z+j)*s.Wide*Texels+x,wide);
        }
        foreach(var c in gravel)Paint(c,new(92,82,62,255));
        foreach(var c in pit)Paint(c,new(50,54,62,255));
        foreach(var c in road)Paint(c,new(66,72,79,255));
        // The finish line, across the road from the gate.
        var gate=markers[0];bool east=Math.Abs(course.Track.TimingPlanes[0].Normal.X)>.5;
        foreach(int way in new[]{1,-1})
            for(var c=way>0?gate:gate.Shift(east?0:-1,east?-1:0);road.Contains(c);c=c.Shift(east?0:way,east?way:0))
                Paint(c,new(235,238,240,255),0,0,east?2:Texels,east?Texels:2);
        return s;
    }
    void Ready(){
        if(scene!=null || failed || !loading.IsCompleted)return;
        var done=loading.IsCompletedSuccessfully?loading.Result:null;
        if(done==null){_=loading.Exception;failed=true;return;}
        ground=new Texture2D(done.Wide*Texels,done.High*Texels,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
        ground.SetPixels32(done.Pixels);ground.Apply(false,true);done.Pixels=null;
        names=done.Film.Seats.Select(s=>DriverText.Show(s.Key,s.Name)??"#"+s.Driver).ToArray();
        views=new RaceFilm.View[names.Length];order=Enumerable.Range(0,names.Length).ToArray();
        centre=Middle(done);scene=done;
    }
    static Vector2 Middle(Scene s)=>new(s.West+s.Wide/2f,s.South+s.High/2f);
    public override void WindowUpdate(){
        base.WindowUpdate();Ready();
        if(scene==null || !playing || seeking)return;
        at+=Time.unscaledDeltaTime*Pace*speed;
        if(at>=scene.Film.Length){at=scene.Film.Length;playing=false;}
    }
    public override void PostClose(){
        base.PostClose();
        if(open==this)open=null;
        if(ground!=null)UnityEngine.Object.Destroy(ground);
        foreach(var t in bodies.Values)UnityEngine.Object.Destroy(t);
        bodies.Clear();ground=null;scene=null;views=null;failed=true;
    }
    // The game drops its windows without closing them when another save is loaded.
    internal static void Release()=>open?.PostClose();

    public override void DoWindowContents(Rect r){
        Fill(r,Surface);
        if(scene==null){
            Label(new(20,40,r.width-40,r.height-40),failed?"RR_ReplayFailed".Translate():"RR_ReplayLoading".Translate(),failed?Ink:Muted,TextAnchor.MiddleCenter,GameFont.Small,true);
        }else{
            var film=scene.Film;
            for(int i=0;i<views.Length;i++)views[i]=film.At(i,at);
            Array.Sort(order,(a,b)=>views[a].Place.CompareTo(views[b].Place));
            float foot=r.height-62;
            Circuit(new(ListWidth+1,40,r.width-ListWidth-1,foot-40));
            Fill(new(0,40,ListWidth,foot-40),Surface);
            Status(new(0,40,ListWidth,26));
            Ranking(new(0,66,ListWidth,foot-66));
            Fill(new(ListWidth,40,1,foot-40),Rule);
            Fill(new(0,foot,r.width,r.height-foot),Panel);
            Controls(new(8,foot+6,r.width-16,28));
        }
        FitLabel(new(8,r.height-24,r.width-16,22),"RR_ReplayNote".Translate(),Muted,GameFont.Tiny);
        float x=WindowHeader(new(0,0,r.width,40),null,fixedLogoSlot:true);
        FitLabel(new(x,0,r.width-x-210,40),title,Ink,GameFont.Medium);
        Tiny(new(r.width-204,0,170,40),"RR_Replay".Translate(),Muted,TextAnchor.MiddleRight);
        if(Widgets.CloseButtonFor(r))Close();
    }
    void Status(Rect r){
        Fill(r,Stripe);
        var now=scene.Film.RaceAt(at);
        int lap=Math.Clamp(views[order[0]].Lap+1,1,scene.Film.Laps);
        Label(new(8,r.y,70,r.height),lap+" / "+scene.Film.Laps,Ink);
        var chip=new Rect(82,r.y+5,24,16);
        if(now.Lights>0)for(int i=0;i<5;i++)Fill(new(82+i*14,r.y+8,10,10),i<now.Lights?Red:Track);
        else if(now.Flag==MarshalFlag.Finished){
            Fill(chip,Color.black);
            for(int i=0;i<3;i++)Fill(new(chip.x+8*i,chip.y+8*(i%2),8,8),Ink);
        }else{
            string text=T("Flag"+now.Flag);var font=Text.Font;
            try{Text.Font=GameFont.Tiny;chip.width=Text.CalcSize(text).x+12;}finally{Text.Font=font;}
            Fill(chip,now.Flag==MarshalFlag.Red?Red:now.Flag==MarshalFlag.Yellow?Yellow:Green);
            Tiny(new(chip.x,r.y,chip.width,r.height),"<b>"+text+"</b>",Color.black,TextAnchor.MiddleCenter);
        }
    }
    void Ranking(Rect r){
        BeginScroll(r,ref scroll,order.Length*RowHeight);
        try{
            float wide=ContentWidth(r,order.Length*RowHeight);
            for(int n=0;n<order.Length;n++){
                int car=order[n];var v=views[car];var seat=scene.Film.Seats[car];
                var row=new Rect(0,n*RowHeight,wide,RowHeight);
                bool gone=v.Status is EntryStatus.Retired or EntryStatus.Timeout or EntryStatus.Aborted or EntryStatus.DNS;
                RowBackground(row,n,seat.Team==ColonyTeam.Id,followed==car);
                Label(new(4,row.y,24,RowHeight),v.Place.ToString(),gone?Disabled:Ink,TextAnchor.MiddleRight);
                var tint=TeamRegistry.Tint(seat.Color);if(gone)tint.a=.4f;
                Fill(new(33,row.y+3,3,14),tint);
                string tag=gone?("RR_Hist"+v.Status).Translate():v.Status==EntryStatus.Running && v.Pit is PitPhase.Inbound or PitPhase.Service or PitPhase.Outbound?("RR_Pit"+v.Pit).Translate():null;
                float right=wide-24;
                if(tag!=null){
                    var font=Text.Font;float w;
                    try{Text.Font=GameFont.Tiny;w=Mathf.Min(Text.CalcSize(tag).x+10,84);}finally{Text.Font=font;}
                    right-=w+4;
                    if(gone)Tiny(new(right,row.y,w,RowHeight),tag,Disabled,TextAnchor.MiddleRight);
                    else Tag(new(right,row.y+1,w,18),tag,Accent);
                }
                FitLabel(new(41,row.y,right-43,RowHeight),names[car],gone?Disabled:Ink);
                if(v.Tyre is {} tyre)TyreRing(new(wide-20,row.y+2,16,16),tyre,16,gone?.4f:1);
                if(Widgets.ButtonInvisible(row))Follow(car);
            }
        }finally{EndScroll(ref scroll);}
    }
    void Follow(int car){
        if(followed==car){followed=null;zoom=1;centre=Middle(scene);}
        else{followed=car;zoom=Math.Max(zoom,3.5f);}
    }
    static bool Moving(RaceFilm.View v)=>v.Status==EntryStatus.Running;
    void Circuit(Rect r){
        float fit=Math.Min(r.width/scene.Wide,r.height/scene.High),most=Math.Max(1,42/fit);
        zoom=Mathf.Clamp(zoom,1,most);
        if(followed is {} f)centre=new((float)views[f].Pose.P.X,(float)views[f].Pose.P.Z);
        var e=Event.current;var mouse=e.mousePosition;
        if(e.type==EventType.ScrollWheel && r.Contains(mouse)){
            // Without a car to follow, the spot under the pointer stays where it is.
            var spot=mouse-r.center;float before=fit*zoom;
            zoom=Mathf.Clamp(zoom*(e.delta.y>0?1/1.2f:1.2f),1,most);
            if(followed==null){
                float change=1/before-1/(fit*zoom);
                centre+=new Vector2(spot.x*change,-spot.y*change);
            }
            e.Use();
        }
        float k=fit*zoom;
        if(followed==null){
            // Never past the edge of the picture.
            float Hold(float v,float low,float size,float seen)=>seen>=size?low+size/2:Mathf.Clamp(v,low+seen/2,low+size-seen/2);
            centre=new(Hold(centre.x,scene.West,scene.Wide,r.width/k),Hold(centre.y,scene.South,scene.High,r.height/k));
        }
        Vector2 Place(double x,double z)=>new(r.width/2+((float)x-centre.x)*k,r.height/2-((float)z-centre.y)*k);
        float size=Math.Max(k,5); // a car stays visible on a small picture
        if(e.type==EventType.MouseDown && e.button==0 && r.Contains(mouse)){
            int hit=-1;float near=Math.Max(12,size*1.6f);
            for(int i=0;i<views.Length;i++)if(Moving(views[i])){
                float d=(Place(views[i].Pose.P.X,views[i].Pose.P.Z)+r.position-mouse).magnitude;
                if(d<near){near=d;hit=i;}
            }
            if(hit>=0){Follow(hit);e.Use();}
        }
        if(e.type!=EventType.Repaint)return;
        Fill(r,new Color32(36,46,32,255));
        GUI.BeginGroup(r);
        try{
            var corner=Place(scene.West,scene.South+scene.High);
            GUI.DrawTexture(new(corner.x,corner.y,scene.Wide*k,scene.High*k),ground);
            // Leaders last, on top of the others.
            for(int n=order.Length-1;n>=0;n--)if(Moving(views[order[n]]) && order[n]!=followed)Car(order[n],Place,size,r);
            if(followed is {} own && Moving(views[own]))Car(own,Place,size,r);
        }finally{GUI.EndGroup();}
    }
    void Car(int car,Func<double,double,Vector2> place,float size,Rect area){
        var pose=views[car].Pose;var p=place(pose.P.X,pose.P.Z);
        if(p.x<0 || p.y<0 || p.x>area.width || p.y>area.height)return;
        var matrix=GUI.matrix;
        try{
            UI.RotateAroundPivot((float)(Math.Atan2(pose.F.X,pose.F.Z)*180/Math.PI),p);
            var box=new Rect(p.x-size/2,p.y-size*1.5f,size,size*3);
            GUI.DrawTexture(box,Body(scene.Film.Seats[car].Color));
            if(car==followed)Border(box.ExpandedBy(3),Accent,2);
        }finally{GUI.matrix=matrix;}
    }
    Texture2D Body(int colour){
        if(bodies.TryGetValue(colour,out var done))return done;
        const int w=16,h=48;var pixels=new Color32[w*h];
        Color32 paint=TeamRegistry.Tint(colour),tyre=new(16,17,19,255);paint.a=255;
        void Block(int x,int y,int wide,int high,Color32 ink){for(int j=y;j<y+high;j++)Array.Fill(pixels,ink,j*w+x,wide);}
        Block(5,2,6,44,paint);Block(3,14,10,16,paint);        // nose to tail, side pods
        Block(1,44,14,3,paint);Block(2,1,12,3,paint);         // wings
        foreach(int x in new[]{0,12}){Block(x,34,4,8,tyre);Block(x,6,4,9,tyre);}
        Block(6,22,4,5,new(236,238,240,255));                 // helmet
        done=new Texture2D(w,h,TextureFormat.RGBA32,false){wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear};
        done.SetPixels32(pixels);done.Apply(false,true);
        return bodies[colour]=done;
    }
    void Delete(){
        bool done=films.Delete(race,key);RaceArchive.ReplaysChanged();
        if(done)Close();else Refused();
    }
    internal static void Refused(){RaceArchive.ReplaysChanged();Messages.Message("RR_ReplayRefused".Translate(),MessageTypeDefOf.RejectInput,false);}
    static string Clock(double steps){int s=(int)(steps/60);return s/60+":"+(s%60).ToString("00");}
    void Controls(Rect r){
        var play=new Rect(r.x,r.y,44,r.height);
        if(Button(play,"")){
            if(!playing && at>=scene.Film.Length)at=0;
            playing=!playing;
        }
        var mid=play.center;
        if(playing){Fill(new(mid.x-5,mid.y-6,4,12),Ink);Fill(new(mid.x+1,mid.y-6,4,12),Ink);}
        else for(int i=0;i<12;i++)Fill(new(mid.x-5+i,mid.y-6+i*.5f,1,12-i),Ink);
        float x=play.xMax+6;
        foreach(int s in Speeds){if(Button(new(x,r.y,38,r.height),s+"×",speed==s))speed=s;x+=41;}
        var keep=new Rect(r.xMax-KeepWidth,r.y,KeepWidth,r.height);
        if(Button(keep,(scene.Kept?"RR_ReplayDelete":"RR_ReplayKeep").Translate(),!scene.Kept)){
            if(scene.Kept)Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("RR_ReplayDeleteConfirm".Translate(),Delete,true));
            else if(RaceArchive.KeepFilm(race,key))scene.Kept=true;
            else Refused();
        }
        string time=Clock(at)+" / "+Clock(scene.Film.Length);
        var clock=new Rect(keep.x-8-104,r.y,104,r.height);
        Label(clock,time,Ink,TextAnchor.MiddleRight);
        var bar=new Rect(x+10,r.y,clock.x-x-20,r.height);
        var line=new Rect(bar.x,bar.center.y-3,bar.width,6);
        float part=(float)(at/scene.Film.Length);
        Fill(line,Track);Fill(new(line.x,line.y,line.width*part,6),Accent);
        Fill(new(line.x+line.width*part-3,bar.center.y-8,6,16),Ink);
        var e=Event.current;
        if(e.type==EventType.MouseDown && e.button==0 && bar.ExpandedBy(4,0).Contains(e.mousePosition))seeking=true;
        else if(e.rawType==EventType.MouseUp && seeking){seeking=false;if(e.type==EventType.MouseUp)e.Use();}
        if(!seeking || e.type is not (EventType.MouseDown or EventType.MouseDrag))return;
        at=Mathf.Clamp01((e.mousePosition.x-line.x)/line.width)*scene.Film.Length;
        e.Use();
    }
}

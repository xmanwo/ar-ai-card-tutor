using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>Real Unity checks of Live evidence, retained inventory, UI borders and manual-mode isolation.</summary>
public static class LiveHandStabilityChecks
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
    static int checks;
    static GameObject root;
    sealed class OfflineSource:ICardScanSource
    {
        public string DisplayName=>"Offline fixture";
        public bool IsAvailable=>true;
        public IEnumerator Scan(ScanFrame frame,Action<CardScanResult> success,Action<string> failure)
        {throw new Exception("A camera/server request must never run in these checks.");}
    }
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
    static object Call(object target,string method,params object[] args)=>target.GetType().GetMethod(method,Flags).Invoke(target,args);
    static object Get(object target,string name)=>target.GetType().GetField(name,Flags).GetValue(target);
    static void Set(object target,string name,object value)
    {
        var field=target.GetType().GetField(name,Flags);
        if(field!=null)field.SetValue(target,value);else target.GetType().GetProperty(name,Flags).SetValue(target,value);
    }
    static GameObject New(string name){var go=new GameObject(name);go.transform.SetParent(root.transform,false);return go;}
    static List<CardEntry> Cards(params string[] labels)
    {
        var list=new List<CardEntry>();int x=10;
        foreach(string label in labels)
        {var card=CardEntry.FromLabel(label,.9f,new float[]{x,10,x+20,40});card.matchingObservations=5;list.Add(card);x+=40;}
        return list;
    }
    static GameSessionState Session(string top,params string[] hand)
    {
        var session=New("Session").AddComponent<GameSessionState>();
        if(hand.Length>0)Check(session.TrySave(ScanTarget.Hand,Cards(hand),null,out _),"Fixture hand could not be saved.");
        if(top!=null)Check(session.TrySave(ScanTarget.Discard,Cards(top),null,out _),"Fixture top could not be saved.");
        return session;
    }
    static bool Apply(GameSessionState session,List<CardEntry> cards)=>session.TryApplyLiveHandScan(cards,session.Hand.Count,null,out _);
    static TutorService Tutor(GameSessionState session)
    {var tutor=New("Tutor").AddComponent<TutorService>();tutor.session=session;tutor.logEvaluations=false;Call(tutor,"Awake");tutor.Evaluate();return tutor;}

    [MenuItem("Tools/AR AI Card Tutor/Check Live hand stability and isolation")]
    public static void Run()
    {
        checks=0;var scene=EditorSceneManager.NewPreviewScene();root=new GameObject("Live checks");SceneManager.MoveGameObjectToScene(root,scene);
        try
        {
            Evidence();Inventory();DrawsAndWilds();IsolationAndView();ExtraDetectionDoesNotVetoPlay();DrawRoundEvidence();
            string folder=Path.GetFullPath(Path.Combine(Application.dataPath,"../../../output/live_stability"));Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder,"checks.json"),"{\"checks_passed\":"+checks+",\"manual_live_isolated\":true,\"headset_verified\":false,\"network_requests\":0}");
            Debug.Log("Live stability and manual isolation checks passed: "+checks);
        }
        finally{EditorSceneManager.ClosePreviewScene(scene);root=null;}
    }
    static void Evidence()
    {
        var client=New("Voting").AddComponent<CardScanClient>();
        var type=typeof(CardScanClient).GetNestedType("Track",BindingFlags.NonPublic);
        var track=Activator.CreateInstance(type,true);Set(track,"hits",4);Set(track,"bestLabel","Red 8");Set(track,"bestConf",.99f);
        var votes=(Dictionary<string,int>)Get(track,"votes");votes["Blue 5"]=4;
        var confidence=(Dictionary<string,float>)Get(track,"labelConfidence");confidence["Blue 5"]=.88f;confidence["Red 8"]=.99f;
        ((Dictionary<string,float[]>)Get(track,"labelBoxes"))["Blue 5"]=new float[]{10,20,30,50};
        ((IList)Get(client,"tracks")).Add(track);
        Check((bool)Call(client,"AllTracksMature"),"The original manual three-hit maturity rule changed.");
        Set(client,"LiveTracking",true);Check(!(bool)Call(client,"AllTracksMature"),"Live accepted only four matching replies.");
        votes["Blue 5"]=5;Set(track,"hits",6);votes["Red 8"]=1;
        Check((bool)Call(client,"AllTracksMature"),"Five agreeing replies did not mature a Live card.");
        var result=(List<CardEntry>)Call(client,"BuildResultCards");
        Check(result[0].DisplayName=="Blue 5" && result[0].matchingObservations==5,"One high-confidence error defeated five matching votes.");
        Check(Mathf.Abs(result[0].confidence-.88f)<.001f && result[0].bbox[1]==20,"The best observation of the winning face was not retained.");
        var initial=Session("Red 5");var four=Cards("Blue 1");four[0].matchingObservations=4;
        Check(!Apply(initial,four) && !initial.HasHand,"Four observations initialized the retained Live hand.");
        Check(Apply(initial,Cards("Blue 1")) && initial.Hand.Count==1,"Five observations did not initialize Live without manual Confirm.");
        Set(client,"LiveTracking",false);
    }
    static void Inventory()
    {
        var session=Session("Red 5","Red 3","Blue 5","Green 4");var original=session.Hand;var top=session.Discard;
        for(int i=0;i<3;i++)Check(!Apply(session,Cards("Blue 5")) && session.Hand==original && session.Discard==top,"Repeated broad occlusion removed a held card.");
        Check(!Apply(session,Cards("Blue 5","Yellow 8")) && session.Hand==original,"A broad loss plus a new false label changed the hand.");
        Check(!Apply(session,Cards("Yellow 9","Blue 5","Green 4")) && session.Hand==original,"An established face was replaced by a single scan round.");
        Check(!Apply(session,Cards("Red 3","Blue 5")),"One illegal disappearance changed the hand.");
        Check(!Apply(session,Cards("Red 3","Blue 5")) && session.LastPlayed==null,"An illegal card was recorded as played.");
        var missing=Cards("Blue 5","Green 4");
        Check(!Apply(session,missing) && session.Hand==original,"One absent scan immediately recorded a legal play.");
        Apply(session,Cards("Red 3","Blue 5","Green 4"));
        Check(!Apply(session,missing),"A recovered card failed to reset the missing scan streak.");
        Apply(session,Cards("Blue 5"));
        Check(!Apply(session,missing),"A broad occlusion counted toward the single-card play streak.");
        Check(Apply(session,missing) && session.Hand.Count==2 && session.Discard.DisplayName=="Red 3" && session.LastPlayed==session.Discard,
            "Two consecutive single legal disappearances did not transfer one card to the discard.");
        var duplicate=Session("Red 5","Red 3","Red 3","Blue 1");
        Apply(duplicate,Cards("Red 3","Blue 1"));Apply(duplicate,Cards("Red 3","Blue 1"));
        Check(duplicate.Hand.Count==2 && duplicate.Hand[0].DisplayName=="Red 3","Playing one duplicate swallowed both copies.");
        var final=Session("Red 5","Red 3");Apply(final,Cards());
        Check(Apply(final,Cards()) && final.Hand.Count==0 && final.LastPlayed.DisplayName=="Red 3","The last legal card could not leave the hand.");
    }
    static void DrawsAndWilds()
    {
        var session=Session("Red 5","Blue 1","Green 4");var original=session.Hand;
        Check(!Apply(session,Cards("Blue 1","Green 4","Yellow 8","Blue 9")) && session.Hand==original,"Two unexpected additions were treated as a draw.");
        var weak=Cards("Blue 1","Green 4","Red 7");weak[2].matchingObservations=4;
        Check(!Apply(session,weak) && session.Hand==original,"An unverified new card was recorded as a draw.");
        Check(!Apply(session,Cards("Blue 1","Green 4","Red 7")) && session.Hand==original,"One scan round admitted a draw.");
        Check(!Apply(session,Cards("Blue 1","Green 4","Red 7")) && session.Hand==original,"Two scan rounds admitted a draw.");
        Check(Apply(session,Cards("Blue 1","Green 4","Red 7")) && session.Hand.Count==3,"Three verified rounds did not admit a draw.");
        Check(session.IsRecentlyDrawn(session.Hand[2].id) && !session.IsRecentlyDrawn(session.Hand[0].id),"The blue draw marker attached to an old card.");
        Apply(session,Cards("Blue 1","Green 4","Red 7"));
        Check(session.IsRecentlyDrawn(session.Hand[2].id),"An unchanged frame cleared the draw marker.");
        var canPlay=Session("Red 5","Red 3","Blue 1");
        Check(!Apply(canPlay,Cards("Red 3","Blue 1","Green 4")) && canPlay.Hand.Count==2,"A blocked-draw policy admitted a new card while an old legal play remained.");
        var duplicates=Session("Red 5","Green 4");
        Apply(duplicates,Cards("Green 4","Green 4"));Apply(duplicates,Cards("Green 4","Green 4"));
        Check(Apply(duplicates,Cards("Green 4","Green 4")) && duplicates.Hand.Count==2 && duplicates.IsRecentlyDrawn(duplicates.Hand[1].id),"Drawing an identical face was collapsed into the original card.");
        var wild=Session("Red 5","Wild","Blue 1");Apply(wild,Cards("Blue 1"));
        Check(Apply(wild,Cards("Blue 1")) && wild.Hand.Count==1 && wild.WaitingForWildDiscard && wild.ActiveColor==null,
            "A played Wild did not leave the hand while waiting for its chosen colour.");
        Check(!wild.ReadyForTutor && !Tutor(wild).Current.Ready,"A pending Wild invented an active colour or usable advice.");
        Check(wild.TrySave(ScanTarget.Discard,Cards("Wild"),"Blue",out _) && wild.Hand.Count==1 && wild.ActiveColor=="Blue", "Wild colour confirmation removed a second card.");
        var blockedFour=Session("Red 5","Wild Draw 4","Red 3","Blue 1");
        Apply(blockedFour,Cards("Red 3","Blue 1"));Apply(blockedFour,Cards("Red 3","Blue 1"));
        Check(blockedFour.Hand.Count==3 && blockedFour.LastPlayed==null,"Wild Draw Four bypassed the no-active-colour restriction.");
    }
    static void IsolationAndView()
    {
        var manual=Session("Red 5","Red 3","Green 4");var manualHand=manual.Hand;var manualTop=manual.Discard;
        var tutor=Tutor(manual);var manualAdvice=tutor.Current;
        var owner=New("Panel");var panel=owner.AddComponent<ScanPanel>();panel.session=manual;panel.tutor=tutor;panel.automaticHandScan=false;panel.showTutorialOnStart=false;
        var scanner=New("Scanner");var client=scanner.AddComponent<CardScanClient>();panel.client=client;
        client.capture=scanner.AddComponent<FrameCapture>();Set(client,"view",panel);Set(client,"source",new OfflineSource());
        Set(client,"State",ScanState.Reviewing);Set(client,"ActiveTarget",ScanTarget.Hand);Set(client,"Notice","manual draft");
        var draft=Cards("Blue 8")[0];client.Cards.Add(draft);
        var texture=new Texture2D(8,8,TextureFormat.RGBA32,false);texture.SetPixel(0,0,Color.red);texture.Apply();Set(client,"lastFrame",texture);
        try
        {
            Check(client.ToggleLive(),"Live could not start through the normal control.");Call(client.LiveTutor,"Awake");
            Check(client.LiveSession!=manual && client.LiveTutor!=tutor && !client.LiveSession.HasHand,"Live reused or inherited the manually confirmed hand.");
            Check(client.LiveSession.Discard==manualTop,"Live did not read the initial discard snapshot.");
            var ai=owner.AddComponent<AiTutorClient>();ai.tutor=tutor;
            Check(ai.EffectiveTutor==client.LiveTutor,"AI/local teaching context still pointed to the manual hand during Live.");
            Call(client,"CompleteLiveRound",Cards("Blue 1","Green 4"),true);
            Check(client.LiveCards.Count==2 && manual.Hand==manualHand && tutor.Current==manualAdvice,"Live initialization mutated manual hand/advice.");
            for(int i=0;i<3;i++)Call(client,"CompleteLiveRound",Cards("Blue 1","Green 4","Red 7"),true);
            Check(client.LiveSession.Hand.Count==3 && client.LiveSession.IsRecentlyDrawn(client.LiveSession.Hand[2].id),"Live draw did not update its independent inventory.");
            var drawnId=client.LiveSession.Hand[2].id;client.StopLive();client.ToggleLive();
            Check(client.LiveSession.IsRecentlyDrawn(drawnId),"Switching modes erased the separate Live draw record.");
            var view=owner.AddComponent<CardHandView>();view.Initialize(panel);
            Set(panel,"cardFaces",view);
            Check(view.IsAvailable,"UNO textures are missing from the actual Unity view check.");view.Render(ScanState.Confirmed,ScanTarget.Hand,Cards("Yellow 9"));
            var row=(RectTransform)Get(view,"handRow");var fresh=row.Find("Card_Red_7");
            Check(row.childCount==3 && row.Find("Card_Yellow_9")==null,"Live fan rendered the raw draft instead of its retained cards.");
            Check(fresh!=null && fresh.Find("DrawnBorder")!=null && fresh.Find("PlayableBorder")!=null,"A playable drawn card lost either its blue or green border.");
            var green=fresh.Find("PlayableBorder").GetComponent<RectTransform>();
            Check(green.anchorMin.x>0 && green.Find("Top").GetComponent<RectTransform>().sizeDelta.y>=5,"Live green border was not thick or hid the blue edge.");
            Call(client,"CompleteLiveRound",Cards("Blue 1"),true);
            Check(client.LiveCards.Count==3 && client.LiveSession.Hand.Count==3 && manual.Hand==manualHand,"A two-card loss flashed a smaller Live hand.");
            Call(client,"CompleteLiveRound",Cards("Blue 1","Yellow 9"),false);
            Check(client.LiveCards.Count==3,"An unstable timeout replaced the retained Live fan.");
            Call(client,"CompleteLiveRound",Cards("Blue 1","Green 4"),true);Call(client,"CompleteLiveRound",Cards("Blue 1","Green 4"),true);
            Check(client.LiveSession.Discard.DisplayName=="Red 7" && manual.Discard==manualTop && manual.LastPlayed==null,"A Live play overwrote the manually confirmed discard.");
            texture.SetPixel(0,0,Color.blue);texture.Apply();client.StopLive();
            Check(client.State==ScanState.Reviewing && client.Cards.Count==1 && client.Cards[0]==draft && client.Notice=="manual draft", "Stopping Live destroyed the manual review state.");
            Check(((Texture2D)Get(client,"lastFrame")).GetPixel(0,0)==Color.red,"Live capture mutated the original manual review photo.");
            Check(manual.Hand==manualHand && manual.Discard==manualTop && tutor.Current==manualAdvice && ai.EffectiveTutor==tutor,"Stopping Live did not restore the independent manual context.");
            view.Render(ScanState.Confirmed,ScanTarget.Hand,null);var manualCard=row.Find("Card_Red_3");
            Check(manualCard!=null && manualCard.Find("PlayableBorder")==null && manualCard.Find("Face").GetComponent<Outline>()!=null,"Manual card styling was replaced by the Live border system.");
            Check(client.ToggleLive(),"Live could not resume.");
            Check(client.LiveSession.Hand.Count==2 && client.LiveSession.Discard.DisplayName=="Red 7","Resuming Live discarded its own retained state or reset to the old manual discard.");
            client.StopLive();manual.TrySave(ScanTarget.Discard,Cards("Blue 3"),null,out _);client.ToggleLive();
            Check(client.LiveSession.Discard.DisplayName=="Blue 3" && client.LiveSession.Hand.Count==2 && manual.Hand==manualHand,"An explicit new table scan did not update only the Live table input.");
            client.StopLive();
        }
        finally{UnityEngine.Object.DestroyImmediate(texture);}
    }

    static void DrawRoundEvidence()
    {
        var manual=Session("Red 5");var owner=New("DrawPanel");var panel=owner.AddComponent<ScanPanel>();
        panel.session=manual;panel.tutor=Tutor(manual);panel.automaticHandScan=false;panel.showTutorialOnStart=false;
        var scanner=New("DrawScanner");var client=scanner.AddComponent<CardScanClient>();panel.client=client;
        client.capture=scanner.AddComponent<FrameCapture>();Set(client,"view",panel);Set(client,"source",new OfflineSource());
        client.ToggleLive();Call(client.LiveTutor,"Awake");Call(client,"CompleteLiveRound",Cards("Blue 1","Green 4"),true);
        var texture=new Texture2D(1024,1024,TextureFormat.RGBA32,false);
        try
        {
            for(int round=0;round<3;round++)
            {
                Call(client,"BeginRound");Set(client,"scanStartedAt",Time.unscaledTime-1.6f);
                for(int request=1;request<=5;request++)
                {
                    Set(client,"requestCount",request);Call(client,"ApplyDetections",Cards("Blue 1","Green 4","Red 7"),texture);
                    Set(client,"liveReplies",request);Set(client,"lastLiveReply",Time.unscaledTime);
                    if(request==4)Check(!(bool)Call(client,"TryFreeze",3),"Live froze before the new draw could gather five replies.");
                }
                Check((bool)Call(client,"TryFreeze",3),"Five draw replies could not complete a stable round.");
                Check(client.LiveSession.Hand.Count==(round<2?2:3),"Draw was not admitted after exactly three full qualified rounds.");
            }
        }
        finally{client.StopLive();UnityEngine.Object.DestroyImmediate(texture);}
    }
    static void ExtraDetectionDoesNotVetoPlay()
    {
        // Reproduces the user's 08:42 screenshots: Yellow +2 left the fan, while
        // the front Red 3 intermittently produced a second detection.
        var manual=Session("Yellow 7");var owner=New("ReplayPanel");var panel=owner.AddComponent<ScanPanel>();
        panel.session=manual;panel.tutor=Tutor(manual);panel.automaticHandScan=false;panel.showTutorialOnStart=false;
        var scanner=New("ReplayScanner");var client=scanner.AddComponent<CardScanClient>();panel.client=client;
        client.capture=scanner.AddComponent<FrameCapture>();Set(client,"view",panel);Set(client,"source",new OfflineSource());
        client.ToggleLive();Call(client.LiveTutor,"Awake");
        Call(client,"CompleteLiveRound",Cards("Blue Skip","Green Skip","Yellow Draw 2","Red Skip","Red 9","Blue 5","Red 3"),true);
        Check(client.LiveSession.Hand.Count==7,"Replay did not establish the seven verified cards.");
        var texture=new Texture2D(1024,1024,TextureFormat.RGBA32,false);
        try
        {
            for(int round=0;round<2;round++)
            {
                Call(client,"BeginRound");Set(client,"scanStartedAt",Time.unscaledTime-1.6f);
                for(int request=1;request<=4;request++)
                {
                    var observed=Cards("Blue Skip","Green Skip","Red Skip","Red 9","Blue 5","Red 3");
                    if(request%2==0)
                    {var duplicate=Cards("Red 3")[0];duplicate.bbox=new float[]{500,500,520,530};observed.Add(duplicate);}
                    Set(client,"requestCount",request);Call(client,"ApplyDetections",observed,texture);
                }
                Check((bool)Call(client,"AllTracksMature"),"Previously verified faces were forced to repeat five-vote enrollment.");
                var history=(List<int>)Get(client,"activeCountHistory");
                Check(history.Count==4 && history.TrueForAll(n=>n==6),"An intermittent extra corner destabilized the retained-card presence count.");
                Set(client,"liveReplies",4);Set(client,"lastLiveReply",Time.unscaledTime);
                Check((bool)Call(client,"TryFreeze",7),"Extra track births prevented a completed Live verification round.");
                Check(client.LiveSession.Hand.Count==(round==0 ? 7 : 6),"Single-card disappearance was not confirmed after exactly two completed rounds.");
            }
            Check(client.LiveSession.LastPlayed.DisplayName=="Yellow Draw 2" && client.LiveSession.Discard==client.LiveSession.LastPlayed,
                "A duplicate Red 3 vetoed transfer of the absent playable Yellow +2.");
            Check(client.LiveCards.Count==6 && manual.Discard.DisplayName=="Yellow 7","The displayed hand or isolated manual discard was inconsistent after replay.");
        }
        finally{client.StopLive();UnityEngine.Object.DestroyImmediate(texture);}
        var session=Session("Yellow 7","Yellow Draw 2","Red 3");var extra=Cards("Red 3","Blue 9");
        extra[1].matchingObservations=1;extra[1].uncertain=true;
        Check(!Apply(session,extra),"An extra label bypassed the first absence confirmation.");
        Check(Apply(session,extra) && session.Hand.Count==1 && session.LastPlayed.DisplayName=="Yellow Draw 2",
            "An unrelated unverified label reset a legal-card disappearance.");
        Check(session.Hand[0].DisplayName=="Red 3" && !session.IsRecentlyDrawn(session.Hand[0].id),
            "An extra observation was incorrectly saved as a simultaneous draw.");
    }
}

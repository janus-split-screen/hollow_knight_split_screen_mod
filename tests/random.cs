using System;using System.Collections;using System.Collections.Generic;using System.Linq;using System.Text;using System.Reflection;using UnityEngine;using HutongGames.PlayMaker;using GlobalEnums;using SplitScreenHarness;using Object=UnityEngine.Object;
using SplitScreen;using InControl;// The players have to be in the game already. Set these:
public static class Snip { const string SCENE="Crossroads_01", GATE="left1"; const int N=2, SEED=61; const float TIME=90;
 static StringBuilder o=new StringBuilder(); static void W(object s){o.Append(s).Append('\n');}
public static IEnumerator Run(){ 
 GameManager.instance.BeginSceneTransition(new GameManager.SceneLoadInfo{SceneName=SCENE,EntryGateName=GATE,HeroLeaveDirection=GatePosition.right,EntryDelay=0,WaitForSceneTransitionCameraFade=true,Visualization=GameManager.SceneLoadVisualizations.Default}); { float t0=Time.realtimeSinceStartup; yield return new WaitForSecondsRealtime(1f); while(Time.realtimeSinceStartup-t0<40 && !(Coop.Playing && HeroController.instance.acceptingInput && Coop.Slots.TrueForAll(s=>s.Hero==null||s.State==Presence.Active))) yield return null; yield return new WaitForSecondsRealtime(0.5f); }
 var rnd=new System.Random(SEED); int n=N; var until=new float[n]; var dx=new float[n]; var dy=new float[n]; var keys=new string[n]; var pref=new float[n];
 var fails=new Dictionary<string,int>(); var off=new Dictionary<int,float>(); var stuck=new Dictionary<int,float>(); var dead=new Dictionary<int,float>(); float notPlaying=0, waitAll=0; int rooms=0, frames=0; float worst=0; var seen=new HashSet<string>(); int deaths=0, back=0, waits=0, maxv=0; float maxz=0;
 System.Action<string> fail=m=>{ fails.TryGetValue(m,out var c); fails[m]=c+1; if(c==0){ W("FAIL "+m+" t="+(Time.realtimeSinceStartup).ToString("0.0")); W(St()); } };
 string lastScene=GameManager.instance.sceneName; Dictionary<int,(Presence,string)> before=new(); float start=Time.realtimeSinceStartup; float prefNext=0;
 while(Time.realtimeSinceStartup-start<TIME){
  float now=Time.realtimeSinceStartup, dt=Time.unscaledDeltaTime; frames++; if(Coop.Playing) worst=Math.Max(worst,dt);
  if(now>prefNext){ prefNext=now+18; float side=rnd.Next(2)==0?-1:1; for(int i=0;i<n;i++) pref[i]=rnd.Next(5)==0?-side:side; }
  for(int i=0;i<n;i++) if(now>until[i]){ until[i]=now+(float)(0.08+rnd.NextDouble()*0.5); dx[i]=rnd.Next(10)<6?pref[i]:rnd.Next(3)-1; dy[i]=rnd.Next(6)==0?rnd.Next(3)-1:0; string k=""; if(rnd.Next(10)<4)k+="A"; if(rnd.Next(10)<4)k+="X"; if(rnd.Next(10)<2)k+="D"; if(rnd.Next(25)==0)k+="B"; if(rnd.Next(60)==0)k+="L"; if(Coop.Slots.Count>i&&Coop.Slots[i].State==Presence.Waiting&&rnd.Next(10)<8)k=k.Replace("A",""); keys[i]=k;
   // Half of the time somebody goes to help.
   if(Coop.Slots.Count>i&&Coop.Slots[i].Alive&&Coop.Slots[i].Health>1&&Coop.Slots.Find(s=>s.State==Presence.Dead&&s.Hero!=null) is {} down&&(i+(int)(now/8))%2==0){ float gap=down.Hero.transform.position.x-Coop.Slots[i].Hero.transform.position.x; if(Mathf.Abs(gap)<1.5f&&Mathf.Abs(down.Hero.transform.position.y-Coop.Slots[i].Hero.transform.position.y)<2f){ dx[i]=0; dy[i]=1; k=""; until[i]=now+1.6f; } else dx[i]=Mathf.Sign(gap); }
   P(i).Set(dx[i],dy[i],k); }
  var gm=GameManager.instance;
  if(Coop.Playing){ notPlaying=0;
   foreach(var s in Coop.Slots){ var h=s.Hero; if(h==null){ fail("no hero P"+(s.Id+1)); continue; } var p=(Vector2)h.transform.position;
    if(float.IsNaN(p.x)||float.IsNaN(p.y)) fail("NaN P"+(s.Id+1));
    bool active=s.State==Presence.Active&&!h.cState.dead&&!h.cState.hazardDeath&&!h.cState.transitioning;
    off.TryGetValue(s.Id,out var o); o=active&&(Views.Room(s)<-0.5f)?o+dt:0; off[s.Id]=o; if(o>2f){ fail("off screen P"+(s.Id+1)); off[s.Id]=-20; }
    stuck.TryGetValue(s.Id,out var q); q=active&&(h.controlReqlinquished||!h.acceptingInput)&&s.Talker==null&&s.Hero.GetComponents<PlayMakerFSM>().First(f=>f.FsmName=="Surface Water").ActiveStateName=="Inactive"?q+dt:0; stuck[s.Id]=q; if(q>6f){ fail("no control P"+(s.Id+1)); stuck[s.Id]=-30; }
    if(s.State==Presence.Active&&!h.renderer.enabled&&!h.cState.hazardDeath&&!h.cState.hazardRespawning&&!h.cState.dead){ off.TryGetValue(100+s.Id,out var v); v+=dt; off[100+s.Id]=v; if(v>3f){ fail("invisible P"+(s.Id+1)); off[100+s.Id]=-30; } } else off[100+s.Id]=0;
    dead.TryGetValue(s.Id,out var d); if(s.State==Presence.Dead){ if(d==0) deaths++; d+=Time.deltaTime; if(Plugin.Death.Value==DeathRule.Respawn&&d>Plugin.RespawnDelay.Value+2){ fail("not back P"+(s.Id+1)); d=-100; } } else if(s.State==Presence.Following){} else { if(d>0&&gm.sceneName==lastScene){ back++; if(s.State==Presence.Active&&s.Health<1) fail("back without masks P"+(s.Id+1)); } d=0; } dead[s.Id]=d;
    if(p.x<-4||p.y<-4||p.x>gm.sceneWidth+4||p.y>gm.sceneHeight+4){ off.TryGetValue(200+s.Id,out var v); v+=dt; off[200+s.Id]=v; if(v>3f){ fail("outside the room P"+(s.Id+1)); off[200+s.Id]=-30; } } else off[200+s.Id]=0;
    if(before.TryGetValue(s.Id,out var was)&&was.Item1!=Presence.Waiting&&s.State==Presence.Waiting) waits++;
    before[s.Id]=(s.State,s.Exit?.Key);
   }
   if(Coop.Cur!=0) fail("context left on "+Coop.Cur);
   if(Coop.Slots.Count!=n) fail("players "+Coop.Slots.Count);
   maxv=Math.Max(maxv,Views.Count); maxz=Math.Max(maxz,Zoom.Now); if(Zoom.Now>2.01f||(n==2&&Zoom.Now>1.51f)) fail("zoom "+Zoom.Now);
   if(Coop.Slots.TrueForAll(s=>s.State==Presence.Waiting)&&Coop.Slots.Select(s=>s.Exit.Key).Distinct().Count()==1){ waitAll+=dt; if(waitAll>3){ fail("all wait at one exit"); waitAll=-30; } } else waitAll=0;
  } else if(gm.gameState!=GameState.PAUSED){ notPlaying+=dt; if(notPlaying>25){ fail("not playing "+gm.gameState); notPlaying=-60; } }
  if(gm.sceneName!=lastScene){ lastScene=gm.sceneName; seen.Add(lastScene); rooms++; }
  yield return null;
 }
 for(int i=0;i<n;i++) P(i).Set(0,0);
 W("players "+N+" seed "+SEED+": frames "+frames+" rooms "+rooms+" ["+string.Join(" ",seen)+"] solo deaths "+deaths+" got up "+back+" waits "+waits+" most views "+maxv+" zoom "+maxz.ToString("0.00")+" worst frame ms "+(worst*1000).ToString("0")+" errors "+Harness.Errors.Count+" fails "+string.Join("; ",fails.Select(f=>f.Key+" x"+f.Value)));
 Err();
 Harness.Reply(o.ToString()); }
static string St(){ var b=new StringBuilder(); b.Append("cur "+Coop.Cur+" state "+GameManager.instance.gameState+" scene "+GameManager.instance.sceneName+" views "+Views.Count+" zoom "+Zoom.Now.ToString("0.00")+" errors "+Harness.Errors.Count+"\n"); foreach(var s in Coop.Slots){ var h=s.Hero??HeroController.instance; b.Append("  P"+(s.Id+1)+" "+s.State+" pos "+(Vector2)h.transform.position+" hp "+s.Health+" mp "+s.Mp+" ctl "+!h.controlReqlinquished+"/"+h.acceptingInput+" "+h.hero_state+" ground "+h.cState.onGround+" vis "+h.renderer.enabled+" cam "+s.View+" talk "+(s.Talker as Fsm)?.Name+" room "+(Coop.Joined?Views.Room(s).ToString("0.0"):"")+"\n"); } return b.ToString(); }
static FakePad P(int i){ while(Harness.Pads.Count<=i) Harness.AddPad(); var p=Harness.Pads[i]; if(!p.IsAttached && !Lost.Contains(i)) InputManager.AttachDevice(p); return p; }
static HashSet<int> Lost=new();
static IEnumerator Tap(int i,string k,float t=0.12f,float x=0,float y=0){ P(i).Set(x,y,k); yield return new WaitForSecondsRealtime(t); P(i).Set(0,0,""); yield return new WaitForSecondsRealtime(0.1f); }
static void Err(){ foreach(var e in Harness.Errors.GroupBy(x=>x).Take(8)) W("ERR x"+e.Count()+" "+e.Key.Substring(0,Math.Min(900,e.Key.Length))); Harness.Errors.Clear(); }
}
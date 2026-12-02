using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
namespace Seabreeze
{
    public sealed class NpcConversationCoordinator : MonoBehaviour
    {
        sealed class Conversation
        {
            public string id,stage;
            public NpcPresence first,second;
            public bool player,cancelled,sending,introductionReported;
            public float started;
            public int playerTurns, npcReplies;
            public string lastEvidence;
            public readonly Dictionary<NpcPresence,bool> previous = new Dictionary<NpcPresence,bool>();
        }
        MemoryGameController memory; GameSession session; WorldDirector world;
        readonly Dictionary<string,Conversation> sessions = new Dictionary<string,Conversation>();
        readonly Dictionary<NpcPresence,Conversation> held = new Dictionary<NpcPresence,Conversation>();
        readonly Dictionary<string,float> cooldown = new Dictionary<string,float>();
        Conversation player; float nextDecision, playerApproachCooldownUntil; int planner;
        public NpcPresence PlayerActor => player?.first;
        public NpcPresence First => sessions.Values.FirstOrDefault(c=>!c.player)?.first;
        public NpcPresence Second => sessions.Values.FirstOrDefault(c=>!c.player)?.second;
        public string ActiveId => player?.id ?? sessions.Values.FirstOrDefault()?.id ?? "";
        public string Stage => player?.stage ?? sessions.Values.FirstOrDefault()?.stage ?? "等待";
        public bool Sending => player?.sending ?? false;
        public int CompletedConversations {get; private set;}
        public int CommittedNpcLines {get; private set;}
        public string LastIntentReason {get; private set;}="";
        public string[] LastRecalledMemoryIds {get; private set;}=Array.Empty<string>();
        bool WorldReady => session!=null&&session.IsReady&&world?.Stage!=null&&!world.IsTransitioning&&(!session.NonPlayerInputBlocked || session.FirstDay?.PreparingHarbor == true)&&Time.timeScale>0;
        bool Present(NpcPresence a)=>a!=null&&a.IsPresent&&a.isActiveAndEnabled&&a.Movement!=null&&a.Movement.IsReady&&a.gameObject.scene==world.Stage.gameObject.scene;
        bool Eligible(NpcPresence a)=>Present(a)&&!memory.Spawner.IsAmbientMoving(a.npcId)&&!held.ContainsKey(a)&&!a.Movement.InteractionHeld&&!(memory.Actions?.HasPending(a.npcId)??false);
        static string Pair(string a,string b)=>string.CompareOrdinal(a,b)<0?a+"_"+b:b+"_"+a;
        bool Cooling(NpcPresence a,NpcPresence b)=>cooldown.TryGetValue(Pair(a.npcId,b.npcId),out float until)&&until>Time.unscaledTime;
        Vector2 Point(NpcPresence a,NpcPresence b)=>new Vector2(b.transform.position.x+(a.transform.position.x<=b.transform.position.x?-1.05f:1.05f),b.transform.position.y);
        public void Initialize(MemoryGameController m,GameSession s,WorldDirector w){memory=m;session=s;world=w;nextDecision=Time.unscaledTime+4;}
        void Update()
        {
            ReportIntroduction();
            foreach(var c in sessions.Values.ToArray())if(!WorldReady||!Present(c.first)||(!c.player&&c.stage!="选择是否交谈"&&!Present(c.second))||(!c.player&&Time.unscaledTime-c.started>MemoryRuntimeConfig.Settings.conversationTimeout))Finish(c,false);
            if(!WorldReady||!memory.Client.CanGenerate||Time.unscaledTime<nextDecision||sessions.Values.Any(c=>!c.player))return;
            nextDecision=Time.unscaledTime+MemoryRuntimeConfig.Settings.decisionInterval;
            var actors=memory.Spawner.Actors.Where(Eligible).ToArray();
            if(player==null&&world.Player!=null&&Time.unscaledTime>=playerApproachCooldownUntil&&!(GameUI.Instance?.HasOverlay??false)&&!(session.Dialogue?.IsOpen??false)&&memory.Daily!=null)
            {
                var proactive=actors.FirstOrDefault(a=>Vector2.Distance(a.transform.position,world.Player.position)<=10f&&memory.Daily.TryGetPendingApproach(a.npcId,out _,out _));
                if(proactive!=null&&memory.Daily.TryGetPendingApproach(proactive.npcId,out string approachId,out string openingLine))
                {
                    var approachConv=new Conversation{id="approach_"+Guid.NewGuid().ToString("N"),first=proactive,stage="主动搭话",started=Time.unscaledTime};
                    sessions[approachConv.id]=approachConv;Hold(approachConv,proactive);
                    StartCoroutine(ApproachPlayer(approachConv,approachId,openingLine));
                    return;
                }
            }
            if(actors.Length<2)return;
            for(int n=0;n<actors.Length;n++)
            {
                var first=actors[(planner++)%actors.Length];
                var candidates=actors.Where(a=>a!=first&&(session.FirstDay?.GatheringActive!=true||FirstDayGathering.Related(first.npcId,a.npcId))&&!Cooling(first,a)&&MemoryGameController.CanHear(first.transform.position,a.transform.position)&&first.Movement.CanReachConversationPoint(Point(first,a))).ToArray();
                if(candidates.Length==0)continue;
                var c=new Conversation{id="npc_"+Guid.NewGuid().ToString("N"),first=first,stage="选择是否交谈",started=Time.unscaledTime};sessions[c.id]=c;Hold(c,first);StartCoroutine(Autonomous(c,candidates));break;
            }
        }
        void Hold(Conversation c,NpcPresence a){c.previous[a]=a.Movement.SimulateDecisions;held[a]=c;a.Movement.SimulateDecisions=false;a.Movement.SetInteractionHold(true);memory.Runtimes?.Conversation(a,c.id,true);}
        bool Valid(Conversation c)=>!c.cancelled&&sessions.ContainsKey(c.id)&&WorldReady&&Present(c.first)&&(c.player||Present(c.second));
        IEnumerator Autonomous(Conversation c,NpcPresence[] candidates)
        {
            bool done=false;MemoryReply decision=null;string error=null;
            var request=memory.Client.RequestBase();request.actorId=c.first.npcId;request.conversationId=c.id;request.scene=session.CurrentPlace.ToString();request.locationId=memory.Location(c.first);request.candidates=candidates.Select(a=>a.npcId).ToArray();
            while(!c.cancelled&&!memory.Client.CanGenerateFor(c.first.npcId))yield return null;
            if(c.cancelled)yield break;
            memory.Client.Generate("/api/game/intent",request,r=>{decision=r;done=true;},e=>{error=e;done=true;});
            while(!done&&!c.cancelled)yield return null;
            if(c.cancelled)yield break;
            c.second=candidates.FirstOrDefault(a=>Eligible(a)&&a.npcId==decision?.targetId);
            if(error!=null||c.second==null){Finish(c,false);yield break;}
            LastIntentReason=decision.reason;Hold(c,c.second);c.first.ConversationPartner=c.second.transform;c.second.ConversationPartner=c.first.transform;c.stage="走近";
            c.first.Movement.SetInteractionHold(false);
            if(!c.first.Movement.MoveForConversation(Point(c.first,c.second),c.second.transform.position.x>c.first.transform.position.x?1:-1)){Finish(c,false);yield break;}
            float until=Time.unscaledTime+MemoryRuntimeConfig.Settings.approachTimeout;
            while(!c.cancelled&&Present(c.first)&&Present(c.second)&&c.first.Movement.IsMoving&&Time.unscaledTime<until)yield return null;
            if(c.cancelled)yield break;
            if(!Valid(c)||Vector2.Distance(c.first.transform.position,c.second.transform.position)>1.75f){Finish(c,false);yield break;}
            c.first.Movement.SetInteractionHold(true);c.stage="交谈";memory.RecordMeeting(c.first,c.second,c.id);
            for(int turn=0;turn<MemoryRuntimeConfig.Settings.maxLines;turn++)
            {
                while(Valid(c)&&!memory.Client.CanGenerateFor(turn%2==0?c.first.npcId:c.second.npcId))yield return null;
                if(!Valid(c)){Finish(c,false);yield break;}
                var speaker=turn%2==0?c.first:c.second;var recipient=turn%2==0?c.second:c.first;done=false;MemoryReply line=null;error=null;
                request=memory.Client.RequestBase();request.actorId=speaker.npcId;request.recipientId=recipient.npcId;request.conversationId=c.id;request.scene=session.CurrentPlace.ToString();request.locationId=memory.Location(speaker);request.topic=decision.topic;request.turn=turn;request.channel="face_to_face";request.reachableLocations=SevenCharacterCatalog.Reachable(session.CurrentPlace,request.locationId);
                request.observers=memory.Listeners(speaker.transform.position,speaker.npcId,recipient.npcId);
                memory.Client.Generate("/api/game/utterance",request,r=>{line=r;done=true;},e=>{error=e;done=true;});
                while(!done&&!c.cancelled)yield return null;
                if(c.cancelled)yield break;
                if(error!=null||line==null||!Valid(c)||Vector2.Distance(speaker.transform.position,recipient.transform.position)>2){Finish(c,false);yield break;}
                // The model planned for the submitted audience. A new listener
                // changes what may be said; discard before presentation/receipt.
                if(memory.Listeners(speaker.transform.position,speaker.npcId,recipient.npcId).Except(request.observers).Any()){Finish(c,false);yield break;}
                string dialogue=line.result?.dialogue??line.text;string expression=line.result?.expression??line.expression;
                if(string.IsNullOrEmpty(dialogue)){memory.Client.CommitDecision(line,speaker.npcId,request.observers,request.locationId);break;}
                memory.ShowResult(line);memory.CommitLine(c.id,speaker.npcId,recipient.npcId,dialogue,line.proposalId,"face_to_face",expression);LastRecalledMemoryIds=line.recalledMemoryIds??Array.Empty<string>();CommittedNpcLines++;
                float visibleUntil=Time.unscaledTime+NpcSpeechBubble.ReadDuration(dialogue);
                while(!c.cancelled&&Time.unscaledTime<visibleUntil)yield return null;
                if(c.cancelled)yield break;
                if(line.endConversation)break;
            }
            Finish(c,true);
        }
        IEnumerator ApproachPlayer(Conversation c, string approachId, string openingLine)
        {
            playerApproachCooldownUntil = Time.unscaledTime + 25f;
            memory.Daily?.ConsumeApproach(c.first.npcId, approachId);
            if (world.Player == null || !Present(c.first)) { Finish(c, false); yield break; }
            c.first.ConversationPartner = world.Player;
            c.first.Movement.SetInteractionHold(false);
            float side = c.first.transform.position.x <= world.Player.position.x ? -1.25f : 1.25f;
            Vector2 target = new Vector2(world.Player.position.x + side, c.first.transform.position.y);
            if (Vector2.Distance(c.first.transform.position, world.Player.position) > 1.8f)
            {
                if (c.first.Movement.MoveForConversation(target, world.Player.position.x >= c.first.transform.position.x ? 1 : -1))
                {
                    float until = Time.unscaledTime + 6f;
                    while (!c.cancelled && Present(c.first) && world.Player != null && c.first.Movement.IsMoving &&
                           Vector2.Distance(c.first.transform.position, world.Player.position) > 1.75f && Time.unscaledTime < until)
                        yield return null;
                }
            }
            if (c.cancelled || !Present(c.first) || world.Player == null || Vector2.Distance(c.first.transform.position, world.Player.position) > 4.5f)
            {
                Finish(c, false);
                yield break;
            }
            c.first.Movement.SetInteractionHold(true);
            memory.View.ShowLine(c.first.npcId, openingLine, c.first.transform.position, false);
            memory.PublishStoryEvent("proactive_approach_" + approachId,
                SevenCharacterCatalog.Name(c.first.npcId) + "在" + GameUI.PlaceName(session.CurrentPlace) + "主动走近" + PlayerIdentity.DisplayName + "说：" + openingLine,
                new[] { c.first.npcId, "player" }, true);
            session.Story?.Notify(SevenCharacterCatalog.Name(c.first.npcId) + "走过来向你搭话 · 按 E 交谈");
            float readUntil = Time.unscaledTime + NpcSpeechBubble.ReadDuration(openingLine);
            while (!c.cancelled && player == null && Time.unscaledTime < readUntil) yield return null;
            Finish(c, true);
        }
        public void BeginPlayer(NpcPresence npc)
        {
            if(!Present(npc))return;
            if(player!=null)Finish(player,false);
            if(held.TryGetValue(npc,out var previous))Finish(previous,false);
            var c=new Conversation{id="player_"+Guid.NewGuid().ToString("N"),first=npc,player=true,stage="玩家交谈",started=Time.unscaledTime};player=c;sessions[c.id]=c;Hold(c,npc);npc.ConversationPartner=world.Player;
            memory.Client.Focus(npc.npcId);memory.View.OpenPlayer(npc.npcId);
            if (session.FirstDay?.Active ?? false)
            {
                memory.PublishStoryEvent("encounter_" + c.id, PlayerIdentity.DisplayName + "实际走近了" + SevenCharacterCatalog.Name(npc.npcId) + "，准备交谈。", new[] { "player", npc.npcId }, true, conversationId: c.id);
                c.sending = true; StartCoroutine(PlayerReply(c));
            }
        }
        public void SendPlayer(string message)
        {
            var c=player;if(c==null||c.sending||!memory.Client.CanQueuePlayerInput||string.IsNullOrWhiteSpace(message))return;
            ReportIntroduction();
            memory.Client.StopSpeech();
            string trimmed=message.Trim();
            c.playerTurns++; c.sending=true;c.started=Time.unscaledTime;memory.CommitLine(c.id,"player",c.first.npcId,trimmed,"","private_player_chat");
            memory.View?.TriggerPlayerMicroReaction(c.first.npcId,trimmed);
            StartCoroutine(PlayerReply(c));
        }
        public void SendPlayerWithAttachment(string message, PhoneSavedPhoto photo, PhoneSavedRecording recording)
        {
            var c=player;if(c==null||c.sending||!memory.Client.CanQueuePlayerInput)return;
            if(photo==null&&recording==null){SendPlayer(message);return;}
            ReportIntroduction();
            memory.Client.StopSpeech();
            string trimmed=(message??"").Trim();
            c.playerTurns++; c.sending=true; c.started=Time.unscaledTime;
            string actorId=c.first.npcId;
            string actorName=SevenCharacterCatalog.Name(actorId);
            string loc=memory.Location(c.first);

            if(photo!=null)
            {
                // Record presentation history on the player's phone photo
                if(photo.presentedToActors==null)photo.presentedToActors=Array.Empty<string>();
                if(!photo.presentedToActors.Contains(actorId))
                    photo.presentedToActors=photo.presentedToActors.Concat(new[]{actorId}).ToArray();

                string placeName=Enum.TryParse<PlaceId>(photo.place,out var pid)?GameUI.PlaceName(pid):(photo.place??"岛上");
                string when=$"第{photo.day}天{GameClock.PeriodName((TimePeriod)Mathf.Clamp(photo.period,0,3))}";
                string title=photo.isEvidence&&!string.IsNullOrEmpty(photo.evidenceTitle)?photo.evidenceTitle:(photo.title??"现场照片");
                string summary=!string.IsNullOrEmpty(photo.evidenceSummary)?photo.evidenceSummary:"一张岛上实景照片。";
                string actorsInFrame=photo.capturedActorIds!=null&&photo.capturedActorIds.Length>0
                    ? "画面中实际入镜的人物："+string.Join("、",photo.capturedActorIds.Select(SevenCharacterCatalog.Name))+"。"
                    : "";
                // 1. Authoritative verified observation fact synced BEFORE the player's utterance
                string factText=$"【当面出示实拍照片物证】{PlayerIdentity.DisplayName}向{actorName}当面递出了自己于{when}在{placeName}亲手拍下的照片「{title}」。画面实拍内容：{summary}{actorsInFrame}";
                memory.Append(new MemoryEvent
                {
                    kind="observation",
                    conversationId=c.id,
                    title="当面出示实拍照片",
                    text=factText,
                    gist=$"玩家当面出示了在{placeName}拍下的照片「{title}」。",
                    verified=true,
                    observers=new[]{actorId,"player"},
                    discloseTo=new[]{actorId,"player"},
                    location=session.CurrentPlace.ToString(),
                    locationId=loc
                });
                // 2. Render visual photo bubble locally & queue player utterance into MemoryLab
                memory.View?.ShowPlayerPhotoLine(trimmed,photo);
                string spoken=string.IsNullOrEmpty(trimmed)
                    ? $"（向{actorName}出示照片「{title}」）你看看这张我在{placeName}拍到的照片。"
                    : $"（向{actorName}出示照片「{title}」）{trimmed}";
                memory.Append(new MemoryEvent
                {
                    kind="utterance",
                    conversationId=c.id,
                    speakerId="player",
                    recipientId=actorId,
                    text=spoken,
                    proposalId="",
                    channel="private_player_chat",
                    observers=new[]{"player",actorId},
                    location=session.CurrentPlace.ToString(),
                    locationId=loc
                });
                session.Save();
                session.NotifyChanged();
                memory.View?.TriggerEvidenceMicroReaction(actorId,photo.evidenceId,photo.isEvidence);
            }
            else if(recording!=null)
            {
                if(recording.presentedToActors==null)recording.presentedToActors=Array.Empty<string>();
                if(!recording.presentedToActors.Contains(actorId))
                    recording.presentedToActors=recording.presentedToActors.Concat(new[]{actorId}).ToArray();

                string roomName=Enum.TryParse<PlaceId>(recording.roomPlace,out var rpid)?GameUI.PlaceName(rpid):(recording.roomPlace??"隔壁房间");
                string when=$"第{recording.day}天{GameClock.PeriodName((TimePeriod)Mathf.Clamp(recording.period,0,3))}";
                string title=string.IsNullOrEmpty(recording.title)?(roomName+"的隔墙交谈"):recording.title;
                string speakers=recording.actorIds!=null&&recording.actorIds.Length>0
                    ? string.Join("与",recording.actorIds.Select(SevenCharacterCatalog.Name))
                    : "房内两人";
                string excerpt=!string.IsNullOrEmpty(recording.transcript)?recording.transcript:(recording.summary??"");
                if(excerpt.Length>260)excerpt=excerpt.Substring(0,260)+"…";

                // 1. Authoritative verified observation fact synced BEFORE the player's utterance
                string recFact=$"【当面播放隔墙录音】{PlayerIdentity.DisplayName}向{actorName}当面播放了一段自己于{when}在{roomName}墙外录下的现场交谈（说话人：{speakers}）：{excerpt}";
                memory.Append(new MemoryEvent
                {
                    kind="observation",
                    conversationId=c.id,
                    title="当面播放隔墙录音",
                    text=recFact,
                    gist=$"玩家当面播放了在{roomName}门外录下的{speakers}私下交谈录音。",
                    verified=true,
                    observers=new[]{actorId,"player"},
                    discloseTo=new[]{actorId,"player"},
                    location=session.CurrentPlace.ToString(),
                    locationId=loc
                });

                // 2. Render audio evidence card bubble locally & queue player utterance
                memory.View?.ShowPlayerRecordingLine(trimmed,recording);
                string spoken=string.IsNullOrEmpty(trimmed)
                    ? $"（播放{roomName}墙外录下的录音「{title}」）这是我在门外听见的原话，能解释一下吗？"
                    : $"（播放{roomName}墙外录下的录音「{title}」）{trimmed}";
                memory.Append(new MemoryEvent
                {
                    kind="utterance",
                    conversationId=c.id,
                    speakerId="player",
                    recipientId=actorId,
                    text=spoken,
                    proposalId="",
                    channel="private_player_chat",
                    observers=new[]{"player",actorId},
                    location=session.CurrentPlace.ToString(),
                    locationId=loc
                });
                session.Save();
                session.NotifyChanged();
                memory.View?.TriggerEvidenceMicroReaction(actorId,recording.id,true);
            }
            StartCoroutine(PlayerReply(c));
        }
        IEnumerator PlayerReply(Conversation c)
        {
            while(Valid(c)&&!memory.Client.CanGenerateFor(c.first.npcId))yield return null;if(!Valid(c))yield break;
            bool done=false;MemoryReply line=null;string error=null;var request=memory.Client.RequestBase();request.actorId=c.first.npcId;request.recipientId="player";request.conversationId=c.id;request.scene=session.CurrentPlace.ToString();request.locationId=memory.Location(c.first);request.channel="private_player_chat";request.reachableLocations=SevenCharacterCatalog.Reachable(session.CurrentPlace,request.locationId);request.companionRoutes=SevenCharacterCatalog.CompanionRoutes(session.CurrentPlace,request.locationId);
            memory.Client.Generate("/api/game/utterance",request,r=>{line=r;done=true;},e=>{error=e;done=true;});
            while(!done&&!c.cancelled)yield return null;if(c.cancelled)yield break;
            while (memory.View.CinemaHidden && Valid(c)) yield return null;
            if(error==null&&line!=null&&Valid(c))
            {
                memory.ShowResult(line);
                string dialogue=line.result?.dialogue??line.text;string expression=line.result?.expression??line.expression;
                string stateEmotion=(string)line.result?.info?["emotion"]??line.result?.emotion;
                memory.View?.NotifyAuthoritativeReply(c.first.npcId,stateEmotion,expression);
                if(!string.IsNullOrEmpty(dialogue)){memory.CommitLine(c.id,c.first.npcId,"player",dialogue,line.proposalId,"private_player_chat",expression);c.npcReplies++; c.lastEvidence=session.State.memory.outbox.LastOrDefault()?.id; CommittedNpcLines++;memory.View.FollowSpeech();memory.Client.Speak(line,c.id,c.first.npcId,()=>memory.View.ReadyForSpeech);}
                else memory.Client.CommitDecision(line,c.first.npcId,new[]{c.first.npcId,"player"},request.locationId);
                LastRecalledMemoryIds=line.recalledMemoryIds??Array.Empty<string>();
            }
            else
            {
                memory.View?.ClearMicroReaction();
            }
            c.sending=false;
        }
        // Reading a resident's introduction is enough to meet them. Other
        // conversation tasks still require a player turn and an NPC response.
        public bool IntroductionReady => player != null && (player.introductionReported ||
            !player.sending && memory.View.LineFullyVisible && player.npcReplies > 0 &&
            (session.FirstDay?.Phase == FirstDayPhase.MeetIslanders || player.playerTurns > 0 && player.npcReplies > 1));
        void ReportIntroduction()
        {
            if (!IntroductionReady || player.introductionReported) return;
            player.introductionReported = true;
            session.FirstDay?.ConversationCompleted(player.first.npcId, player.id, player.lastEvidence);
            memory.TaskObserver?.RecordTalkCompleted(player.first.npcId, player.lastEvidence);
        }
        public void RequestPlayerReply(){if(player!=null&&!player.sending){memory.Client.StopSpeech();player.sending=true;StartCoroutine(PlayerReply(player));}}
        public void Cancel(string reason="玩家结束交谈"){if(player!=null)Finish(player,false,reason=="玩家结束交谈");else foreach(var c in sessions.Values.ToArray())Finish(c,false);}
        public void CancelAll(string reason="世界状态变化"){foreach(var c in sessions.Values.ToArray())Finish(c,false);}
        public void ResetTimeline(){CancelAll();cooldown.Clear();planner=0;LastIntentReason="";LastRecalledMemoryIds=Array.Empty<string>();CompletedConversations=CommittedNpcLines=0;}
        void Finish(Conversation c,bool completed,bool userClosed=false)
        {
            if(c==null||c.cancelled)return;
            if (userClosed && c == player) ReportIntroduction();
            c.cancelled=true;memory.Client?.CancelConversation(c.id);
            if(c.second!=null)cooldown[Pair(c.first.npcId,c.second.npcId)]=Time.unscaledTime+MemoryRuntimeConfig.Settings.pairCooldown;
            foreach(var old in c.previous)if(old.Key!=null&&old.Key.Movement!=null){held.Remove(old.Key);old.Key.ConversationPartner=null;old.Key.Movement.Interrupt("conversation_finished");old.Key.Movement.SetInteractionHold(false);old.Key.Movement.SimulateDecisions=old.Value;memory.Runtimes?.Conversation(old.Key,c.id,false);}
            sessions.Remove(c.id);if(completed)CompletedConversations++;
            if(player==c){player=null;memory.Client.Focus(null);memory.View.HidePlayer();}
        }
        void OnDestroy(){CancelAll();}
    }
}

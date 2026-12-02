using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Net.Http;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
namespace Seabreeze
{
    public sealed class MemoryLabClient : MonoBehaviour
    {
        GameSession session;
        HttpClient http;
        HttpClient speechHttp;
        readonly object speechHttpLock=new object();
        readonly Dictionary<string,CancellationTokenSource> requests=new Dictionary<string,CancellationTokenSource>();
        readonly HashSet<string> runtimeSyncing=new HashSet<string>();
        readonly Dictionary<string,float> runtimeRetryAt=new Dictionary<string,float>();
        int generation;
        int speechVersion;
        CancellationTokenSource speechCancellation;
        Coroutine speechRoutine;
        AudioSource speechSource;
        AudioClip speechClip;
#if UNITY_WEBGL && !UNITY_EDITOR
        int webglSpeechStreamId;
        bool webglSpeechStarted;
#endif
        string speechConversation="",speechProposal="";
        public string SpeechStatus {get;private set;}="";
#if UNITY_WEBGL && !UNITY_EDITOR
        public bool SpeechPlaying => webglSpeechStreamId>0&&webglSpeechStarted;
#else
        public bool SpeechPlaying => speechSource!=null&&speechSource.isPlaying;
#endif
        public bool SpeechBusy {get;private set;}
        readonly float[] speechSamples=new float[512];
        public float SpeechAmplitude
        {
            get
            {
                if(!SpeechPlaying)return 0;
#if UNITY_WEBGL && !UNITY_EDITOR
                return Mathf.Clamp01(WebGLPlatformBridge.PcmStreamGetRms(webglSpeechStreamId)*8f);
#else
                speechSource.GetOutputData(speechSamples,0);
                float energy=0;foreach(float sample in speechSamples)energy+=sample*sample;
                return Mathf.Clamp01(Mathf.Sqrt(energy/speechSamples.Length)*8);
#endif
            }
        }
        const int SpeechRate=24000,MaxSpeechSamples=2*1024*1024,SpeechPrebuffer=2400;
        int receivedSpeechSamples,subtitleTextCursor;bool speechStreamComplete;
        string spokenText="";float captionRate=5;
        readonly Dictionary<string,float> actorCaptionRates=new Dictionary<string,float>();
        struct SpeechCue { public int start,end;public float from,to; }
        readonly List<SpeechCue> speechCues=new List<SpeechCue>();
        public bool SpeechStreamComplete => speechStreamComplete;
        public float SpeechFirstAudioMs {get;private set;}=-1;
        public float SpeechPlaybackStartMs {get;private set;}=-1;
        public float SpeechCompleteMs {get;private set;}=-1;
        public float SpeechDuration => speechStreamComplete?(float)receivedSpeechSamples/SpeechRate:0;
        public int SpeechCaptionEnd
        {
            get
            {
                float position=SpeechPosition,ahead=Mathf.Min(position*1.04f+.12f,position+.35f);
                foreach(var cue in speechCues)
                {
                    if(ahead<cue.from)return cue.start;
                    if(ahead<cue.to)return Mathf.FloorToInt(Mathf.Lerp(cue.start,cue.end,Mathf.InverseLerp(cue.from,cue.to,ahead)));
                }
                float estimated;
                if(speechCues.Count>0){var last=speechCues[speechCues.Count-1];estimated=last.end+Mathf.Max(0,ahead-last.to)*captionRate;}
                else if(SpeechDuration>0)estimated=spokenText.Length*ahead/SpeechDuration;
                else estimated=ahead*captionRate;
                return Mathf.Clamp(Mathf.FloorToInt(estimated),0,Mathf.Max(0,spokenText.Length-(speechStreamComplete?0:1)));
            }
        }
#if UNITY_WEBGL && !UNITY_EDITOR
        public float SpeechPosition => webglSpeechStreamId>0?(float)WebGLPlatformBridge.PcmStreamGetPlayedSamples(webglSpeechStreamId)/SpeechRate:0;
#else
        public float SpeechPosition => speechSource!=null&&speechClip!=null?(float)speechSource.timeSamples/speechClip.frequency:0;
#endif

        int acknowledgedRevision;
        bool opened,opening,syncing,checking,focusing;int focusVersion;
        float nextHealth,nextOpen,retryModelAt;
        public string RunId {get;private set;}="";
        public string LastError {get;private set;}="";
        public string BackgroundError {get;private set;}="";
        public string Mode {get;private set;}="real";
        public string Model {get;private set;}="";
        public bool Reachable {get;private set;}
        public bool Configured {get;private set;}
        public int ConfigurationRevision {get;private set;}
        public event Action ConnectionChanged;
        public bool Synchronized => opened&&!opening&&!syncing&&session?.State?.memory!=null&&session.State.memory.outbox.Count==0;
        // Accept input during journal sync. PlayerReply waits until that sync completes.
        public bool CanQueuePlayerInput => opened&&!opening&&!focusing&&Reachable&&Configured&&Time.unscaledTime>=retryModelAt;
        public bool CanGenerate => LiveBinding==null&&Synchronized&&CanQueuePlayerInput;
        public bool RuntimeSynchronized(string actor)=>!runtimeSyncing.Contains(actor)&&!session.State.memory.runtimeOutbox.Any(e=>e.actorId==actor);
        public bool CanGenerateFor(string actor)=>CanGenerate&&RuntimeSynchronized(actor);
        bool HasUndeliveredSpeech(string actor)=>session.State.memory.outbox.Any(e=>e.kind=="utterance"&&(e.speakerId==actor||e.recipientId==actor));
        public string Status => !Reachable?"记忆服务未连接":!Configured?"尚未配置模型":!Synchronized?"正在同步记忆":Time.unscaledTime<retryModelAt?"模型暂时不可用，稍后重试":Mode=="simulated"?"模拟模型验收":"模型已连接";
#if UNITY_WEBGL && !UNITY_EDITOR
        bool TransportReady => true;
        void ResetSpeechHttp(HttpClient broken) { }
#else
        HttpClient EnsureHttp() => http ?? (http = new HttpClient(CloudGameSession.BusinessHandler(MemoryRuntimeConfig.Settings.serviceUrl, new HttpClientHandler { UseProxy=false,AllowAutoRedirect=false })) { Timeout=Timeout.InfiniteTimeSpan });
        bool TransportReady => EnsureHttp() != null;
        HttpClient AcquireSpeechHttp()
        {
            lock(speechHttpLock)
            {
                return speechHttp ?? (speechHttp = new HttpClient(CloudGameSession.BusinessHandler(MemoryRuntimeConfig.Settings.serviceUrl, new HttpClientHandler { UseProxy=false,AllowAutoRedirect=false })) { Timeout=Timeout.InfiniteTimeSpan });
            }
        }
        void ResetSpeechHttp(HttpClient broken)
        {
            HttpClient old=null;
            lock(speechHttpLock)
            {
                if(broken==null||ReferenceEquals(speechHttp,broken)){old=speechHttp;speechHttp=null;}
            }
            try{old?.Dispose();}catch{}
        }
#endif
        public void Initialize(GameSession owner)
        {
            session=owner;
#if !UNITY_WEBGL || UNITY_EDITOR
            EnsureHttp();
#endif
            BeginWorld();
        }
        public void BeginWorld()
        {
            StopSpeech(false);
            generation++;focusVersion++;focusing=false;LiveBinding=null;foreach(var c in requests.Values)c.Cancel();requests.Clear();
            runtimeSyncing.Clear();runtimeRetryAt.Clear();
            StopAllCoroutines();opened=opening=syncing=checking=false;
            RunId=Guid.NewGuid().ToString("N");nextHealth=nextOpen=retryModelAt=0;LastError="";BackgroundError="";acknowledgedRevision=0;
        }
        public JObject LiveBinding {get;private set;}
        public Task<Newtonsoft.Json.Linq.JObject> BeginLive()
        {
            var done=new TaskCompletionSource<Newtonsoft.Json.Linq.JObject>();
            StartCoroutine(BeginLiveRoutine(done));return done.Task;
        }
        IEnumerator BeginLiveRoutine(TaskCompletionSource<Newtonsoft.Json.Linq.JObject> done)
        {
            float deadline=Time.unscaledTime+30;
            while((!CanGenerate||session.State.memory.runtimeOutbox.Count>0||runtimeSyncing.Count>0)&&Time.unscaledTime<deadline)yield return null;
            if(!CanGenerate||session.State.memory.runtimeOutbox.Count>0||runtimeSyncing.Count>0){done.TrySetException(new Exception("角色服务尚未同步，暂时不能进入直播。"));yield break;}
            var state=session.State.memory;
            yield return Send("/api/game/live/open",RequestBase(),8,r=>{
                Accept(r,state);LiveBinding=r.binding;
                if(LiveBinding==null){done.TrySetException(new Exception("缺少直播角色绑定。"));return;}
                LiveBinding["memoryUrl"]=MemoryRuntimeConfig.Settings.serviceUrl;done.TrySetResult(LiveBinding);
            },e=>done.TrySetException(new Exception(e)));
        }
        public Task EndLive()
        {
            var done=new TaskCompletionSource<bool>();
            if(LiveBinding==null||!isActiveAndEnabled){LiveBinding=null;done.SetResult(true);return done.Task;}
            var request=RequestBase();request.roomId=(string)LiveBinding["roomId"];request.roomToken=(string)LiveBinding["roomToken"];
            StartCoroutine(Send("/api/game/live/close",request,8,r=>{Accept(r,session.State.memory);LiveBinding=null;opened=true;done.TrySetResult(true);},e=>done.TrySetException(new Exception(e))));
            return done.Task;
        }
        public MemoryRequest RequestBase()
        {
            var request = new MemoryRequest { worldId=session.State.memory.worldId,runId=RunId,requestId=Guid.NewGuid().ToString("N"),day=session.State.day,period=session.State.period,weather=session.State.weather, details = new JObject() };
            if (session.FirstDay != null) request.details["firstDay"] = session.FirstDay.Context();
            return request;
        }
        float nextLiveSnapshot;bool liveSnapshotPending;
        IEnumerator LiveSnapshot(){yield return Send("/api/game/checkpoint",RequestBase(),8,r=>Accept(r,session.State.memory),e=>LastError=e);liveSnapshotPending=false;}
        void Update()
        {
            if(session==null||session.State?.memory==null||!TransportReady)return;
            if(LiveBinding!=null&&!liveSnapshotPending&&Time.unscaledTime>=nextLiveSnapshot){nextLiveSnapshot=Time.unscaledTime+3;liveSnapshotPending=true;StartCoroutine(LiveSnapshot());}
            if(!checking&&Time.unscaledTime>=nextHealth){checking=true;nextHealth=Time.unscaledTime+3;StartCoroutine(Health());}
            if(LiveBinding==null&&Reachable&&!opened&&!opening&&Time.unscaledTime>=nextOpen){opening=true;nextOpen=Time.unscaledTime+5;StartCoroutine(Open());}
            if(LiveBinding==null&&opened&&!syncing&&session.State.memory.outbox.Count>0){syncing=true;StartCoroutine(Sync());}
            if(opened&&!opening)foreach(var actor in session.State.memory.runtimeOutbox.Select(e=>e.actorId).Distinct().ToArray())
                if(!runtimeSyncing.Contains(actor)&&!HasUndeliveredSpeech(actor)&&(!runtimeRetryAt.TryGetValue(actor,out float retry)||Time.unscaledTime>=retry))
                {runtimeSyncing.Add(actor);StartCoroutine(SyncRuntime(actor));}
        }
        IEnumerator Health()
        {
            yield return Send("/api/health",null,3,(reply)=>{
                bool changed=!Reachable||Configured!=reply.configured||ConfigurationRevision!=reply.configurationRevision;
                Reachable=reply.app=="moonlife-runtime";Configured=reply.configured;Mode=reply.mode??"real";Model=reply.model??"";
                if(ConfigurationRevision!=reply.configurationRevision){retryModelAt=0;LastError="";}
                ConfigurationRevision=reply.configurationRevision;
                if(changed)ConnectionChanged?.Invoke();
            },error=>{bool was=Reachable;Reachable=false;LastError=error;if(was){opened=false;ConnectionChanged?.Invoke();}});
            checking=false;
        }
        IEnumerator Open()
        {
            var state=session.State.memory;var request=RequestBase();request.checkpoint=state.checkpoint;
            yield return Send("/api/game/open",request,8,r=>{if(session.State.memory!=state)return;opened=true;Accept(r,state);LastError="";},e=>LastError=e);
            opening=false;
        }
        IEnumerator Sync()
        {
            var state=session.State.memory;
            var sent=state.outbox[0];
            var request=RequestBase();request.eventData=sent;
            yield return Send("/api/game/sync",request,40,r=>{if(session.State.memory!=state)return;state.outbox.Remove(sent);Accept(r,state);LastError=r.warning??"";},e=>{LastError=e;opened=false;nextOpen=Time.unscaledTime+3;});
            syncing=false;
        }
        IEnumerator SyncRuntime(string actor)
        {
            var state=session.State.memory;var request=RequestBase();request.actorId=actor;
            request.runtimeEvent=state.runtimeOutbox.Where(e=>e.actorId==actor).OrderBy(e=>e.seq).First();
            yield return Send("/api/game/runtime/sync",request,8,r=>{
                if(session.State.memory!=state||r.runId!=RunId||r.runtimeActorId!=actor)return;
                // The cursor and the checkpoint must be persisted together.
                // A delayed response cannot acknowledge records absent from the accepted snapshot.
                Accept(r,state);session.Save();runtimeRetryAt.Remove(actor);
            },e=>{BackgroundError=e;runtimeRetryAt[actor]=Time.unscaledTime+2;});
            runtimeSyncing.Remove(actor);
        }
        void Accept(MemoryReply reply,MemorySaveState state)
        {
            if(reply.runId!=RunId||session.State.memory!=state||string.IsNullOrEmpty(reply.checkpoint)||reply.seq<state.acknowledgedSeq||reply.responseRevision<acknowledgedRevision)return;
            acknowledgedRevision=reply.responseRevision;
            state.checkpoint=reply.checkpoint;state.acknowledgedSeq=Math.Max(state.acknowledgedSeq,reply.seq);state.nextSeq=Math.Max(state.nextSeq,reply.seq);
            if(!syncing&&state.outbox.Count>0&&state.outbox[0].seq<=state.acknowledgedSeq)
            {
                int reseq=state.acknowledgedSeq;
                foreach(var pending in state.outbox)if(pending!=null)pending.seq=++reseq;
                state.nextSeq=reseq;
            }
            else state.outbox.RemoveAll(e=>e.seq<=state.acknowledgedSeq);
            var actors=JObject.Parse(reply.checkpoint)["world"]?["actors"] as JObject;
            if(actors!=null)foreach(var actor in actors.Properties())
            {
                int acknowledged=(int?)actor.Value["runtime_input_seq"]??0;var cursor=state.RuntimeCursor(actor.Name);
                cursor.acknowledgedSeq=Math.Max(cursor.acknowledgedSeq,acknowledged);cursor.nextSeq=Math.Max(cursor.nextSeq,cursor.acknowledgedSeq);
                state.runtimeOutbox.RemoveAll(e=>e.actorId==actor.Name&&e.seq<=cursor.acknowledgedSeq);
            }
            session.Save();
        }
        public void Generate(string endpoint,MemoryRequest request,Action<MemoryReply> complete,Action<string> failed)
        {
            bool playerRequest=IsPlayerRequest(request);
            if(playerRequest)
            {
                LastError="";
                if(endpoint=="/api/game/utterance"&&AudioListener.volume>.01f)request.prefetchSpeech=true;
            }
            if(!CanGenerateFor(request.actorId)){if(playerRequest)LastError="模型尚未就绪，请稍候。";failed("模型尚未就绪，请稍候。");return;}
            var state=session.State.memory;
            request.walkableLocations=SevenCharacterCatalog.Walkable(session.CurrentPlace);
            if(!string.IsNullOrEmpty(request.actorId)){
                var actor=session.Memory.Spawner.Find(request.actorId);
                request.runtimeSnapshot=session.Memory.Runtimes?.Capture(actor,"decision_request");
                request.runtimeSeq=state.RuntimeCursor(request.actorId).nextSeq;
            }
            StartCoroutine(Send(endpoint,request,35,r=>{Accept(r,state);if(playerRequest)LastError="";else BackgroundError="";complete(r);},e=>
            {
                if(playerRequest)LastError=e;else BackgroundError=e;
                // A malformed/invalid turn belongs to that actor and can be
                // retried. Only a player transport/model outage should disable
                // the normal input entrance; an autonomous NPC must not lock it.
                if(playerRequest&&!IsRecoverableTurnError(e))retryModelAt=Time.unscaledTime+15;
                failed(e);
            }));
        }

        static bool IsPlayerRequest(MemoryRequest request)
        {
            return request!=null&&string.Equals(request.channel,"private_player_chat",StringComparison.Ordinal);
        }

        static bool IsRecoverableTurnError(string error)
        {
            if(string.IsNullOrEmpty(error))return false;
            return error.StartsWith("身份边界：",StringComparison.Ordinal)||error.StartsWith("同行决定：",StringComparison.Ordinal)||error.StartsWith("输出格式错误：",StringComparison.Ordinal)||
                error.StartsWith("输入格式错误：",StringComparison.Ordinal)||
                error.StartsWith("模型未返回 JSON 对象",StringComparison.Ordinal)||
                error.StartsWith("模型输出未完成",StringComparison.Ordinal)||
                error.StartsWith("本轮取消或超过等待预算",StringComparison.Ordinal)||
                error.StartsWith("台词超出本轮字数预算",StringComparison.Ordinal);
        }
        public void CancelConversation(string conversationId) {if(speechConversation==conversationId)StopSpeech();StartCoroutine(CancelAfterDelivered(conversationId));}
        IEnumerator CancelAfterDelivered(string conversation)
        {
            while(session.State.memory.outbox.Any(e=>e.conversationId==conversation))yield return null;
            if(!opened)yield break;var request=RequestBase();request.conversationId=conversation;
            yield return Send("/api/game/cancel",request,3,_=>{},_=>{});
        }
        public void Focus(string actor){StopSpeech();int version=++focusVersion;focusing=true;StartCoroutine(FocusAfterDelivered(actor,version));}
        IEnumerator FocusAfterDelivered(string actor,int version)
        {
            while(version==focusVersion&&(!opened||session.State.memory.outbox.Count>0||!RuntimeSynchronized(actor)))yield return null;
            if(version!=focusVersion)yield break;var request=RequestBase();request.actorId=actor;
            yield return Send("/api/game/focus",request,5,r=>Accept(r,session.State.memory),e=>LastError=e);
            if(version==focusVersion)focusing=false;
        }
        public void CommitDecision(MemoryReply reply,string actor,string[] observers,string location)
        {var request=RequestBase();request.proposalId=reply.proposalId;request.actorId=actor;request.observers=observers;request.locationId=location;StartCoroutine(Send("/api/game/commit",request,5,r=>Accept(r,session.State.memory),e=>LastError=e));}
        public void RespondTask(string task,bool accepted,Action<MemoryReply> completed)
        {session.Memory.Append(new MemoryEvent{kind="task_response",taskId=task,accepted=accepted,responderId="player",conversationId=session.Memory.Conversations.ActiveId});StartCoroutine(AfterSynchronized(completed));}
        public void InviteTask(string task,string actor,string text,Action<MemoryReply> completed)
        {session.Memory.Append(new MemoryEvent{kind="task_invite",taskId=task,actorId=actor,text=text,conversationId=session.Memory.Conversations.ActiveId});StartCoroutine(AfterSynchronized(completed));}
        IEnumerator AfterSynchronized(Action<MemoryReply> completed){while(!CanGenerate)yield return null;completed(new MemoryReply{ok=true});}
        public void ConfirmTaskStep(string task,string step,string performer,Newtonsoft.Json.Linq.JObject evidence)
        {session.Memory.Append(new MemoryEvent{kind="task_receipt",taskId=task,stepId=step,performerId=performer,receiptId=Guid.NewGuid().ToString("N"),succeeded=true,participants=evidence?["participants"]?.ToObject<string[]>()??Array.Empty<string>(),voluntaryConsents=evidence?["voluntary_consents"]?.ToObject<string[]>()??Array.Empty<string>(),messageEventId=(string)evidence?["message_event_id"]});}
        public void PostDaily(string endpoint,MemoryRequest request,Action<MemoryReply> complete,Action<string> failed=null,int timeoutSeconds=45,float waitReadySeconds=15f)
        {
            StartCoroutine(PostDailyRoutine(endpoint,request,complete,failed,timeoutSeconds,waitReadySeconds));
        }
        public void PostEavesdrop(PlaceId roomPlace,string locationId,string[] actorIds,Action<MemoryReply> complete,Action<string> failed=null)
        {
            var req=RequestBase();
            req.roomPlace=roomPlace.ToString();
            req.locationId=locationId??"";
            req.actorIds=actorIds??Array.Empty<string>();
            PostDaily("/api/game/eavesdrop",req,complete,failed,40,10f);
        }
        public void PostStageMeeting(PlaceId roomPlace,string hostId,string visitorId,string reason,Action<MemoryReply> complete,Action<string> failed=null)
        {
            var req=RequestBase();
            req.roomPlace=roomPlace.ToString();
            req.hostId=hostId??"";
            req.visitorId=visitorId??"";
            req.reason=reason??"";
            PostDaily("/api/game/daily/stage-meeting",req,complete,failed,15,10f);
        }
        IEnumerator PostDailyRoutine(string endpoint,MemoryRequest request,Action<MemoryReply> complete,Action<string> failed,int timeoutSeconds,float waitReadySeconds)
        {
            int version=generation;
            float waitUntil=Time.unscaledTime+Mathf.Max(0f,waitReadySeconds);
            while(!CanGenerate&&version==generation&&Time.unscaledTime<waitUntil)yield return null;
            if(version!=generation){failed?.Invoke("已切换时间线，脉冲已取消");yield break;}
            if(!CanGenerate){string msg="角色服务尚未就绪（"+Status+"），请稍候重试。";BackgroundError=msg;failed?.Invoke(msg);yield break;}
            var state=session.State.memory;
            if(request!=null){request.runId=RunId;request.day=session.State.day;request.period=session.State.period;request.weather=session.State.weather;}
            yield return Send(endpoint,request,timeoutSeconds,r=>{Accept(r,state);BackgroundError="";complete?.Invoke(r);},e=>{BackgroundError=e;failed?.Invoke(e);});
        }
        public Task<PhoneChatReply> SendPhoneChatAsync(PhoneChatRequest chatRequest,string[] metActors,CancellationToken cancellation)
        {
            var done=new TaskCompletionSource<PhoneChatReply>();
            StartCoroutine(SendPhoneChatRoutine(chatRequest,metActors,cancellation,done));
            return done.Task;
        }
        IEnumerator SendPhoneChatRoutine(PhoneChatRequest chatRequest,string[] metActors,CancellationToken cancellation,TaskCompletionSource<PhoneChatReply> done)
        {
            float waitUntil=Time.unscaledTime+15f;
            while(!CanGenerate&&!cancellation.IsCancellationRequested&&Time.unscaledTime<waitUntil)yield return null;
            if(cancellation.IsCancellationRequested){done.TrySetCanceled(cancellation);yield break;}
            if(!CanGenerate){done.TrySetException(new InvalidOperationException("角色服务尚未就绪"));yield break;}
            var state=session.State.memory;
            var request=RequestBase();
            request.requestId=chatRequest.RequestId;
            request.actorId=chatRequest.ActorId;
            request.text=chatRequest.Text;
            request.place=chatRequest.Place;
            request.playerName=PlayerIdentity.DisplayName;
            request.metActors=metActors??Array.Empty<string>();
            yield return Send("/api/game/phone/reply",request,35,r=>{
                Accept(r,state);
                var payload=r.phoneReply;
                string replyText=(string)payload?["text"];
                string replyWorld=(string)payload?["worldId"]??chatRequest.WorldId;
                string replyActor=(string)payload?["actorId"]??chatRequest.ActorId;
                string replyReq=(string)payload?["requestId"]??chatRequest.RequestId;
                done.TrySetResult(new PhoneChatReply(replyReq,replyWorld,replyActor,replyText));
            },e=>done.TrySetException(new InvalidOperationException(e)));
        }
        // Only the coordinator's private player reply path starts speech.
        public void Speak(MemoryReply line,string conversation,string actor,Func<bool> presentationReady=null)
        {
            StopSpeech();
            if(line==null||string.IsNullOrEmpty(line.proposalId)||AudioListener.volume<=.01f)return;
            spokenText=line.result?.dialogue??line.text??"";
            captionRate=actorCaptionRates.TryGetValue(actor,out float rate)?rate:5;
            speechConversation=conversation;speechProposal=line.proposalId;SpeechBusy=true;SpeechStatus="正在准备语音…";
            int version=speechVersion;
            speechRoutine=StartCoroutine(SpeakAfterDelivered(line,conversation,actor,version,presentationReady));
        }
        public void StopSpeech(bool notify=true)
        {
            string conversation=speechConversation,proposal=speechProposal;
            speechVersion++;
            try{speechCancellation?.Cancel();}catch(ObjectDisposedException){}speechCancellation=null;
            if(speechRoutine!=null){StopCoroutine(speechRoutine);speechRoutine=null;}
            if(speechSource!=null){speechSource.Stop();speechSource.clip=null;}
            if(speechClip!=null){Destroy(speechClip);speechClip=null;}
#if UNITY_WEBGL && !UNITY_EDITOR
            if(webglSpeechStreamId>0){WebGLPlatformBridge.PcmStreamClose(webglSpeechStreamId);webglSpeechStreamId=0;}
            webglSpeechStarted=false;
#endif
            speechConversation=speechProposal="";SpeechBusy=false;SpeechStatus="";
            receivedSpeechSamples=subtitleTextCursor=0;speechStreamComplete=false;speechCues.Clear();
            SpeechFirstAudioMs=SpeechPlaybackStartMs=SpeechCompleteMs=-1;
            if(notify&&opened&&!string.IsNullOrEmpty(proposal))
            {
                var request=RequestBase();request.conversationId=conversation;request.proposalId=proposal;
                StartCoroutine(Send("/api/game/speech/cancel",request,3,_=>{},_=>{}));
            }
        }
        IEnumerator SpeakAfterDelivered(MemoryReply line,string conversation,string actor,int version,Func<bool> presentationReady)
        {
            // CommitLine appends to the journal. Voice must wait for its receipt.
            float deadline=Time.realtimeSinceStartup+45;
            while(!Synchronized&&version==speechVersion&&Time.realtimeSinceStartup<deadline)yield return null;
            if(version!=speechVersion)yield break;
            if(!Synchronized){SpeechBusy=false;SpeechStatus="语音等待同步超时，继续显示文字。";yield break;}
            var request=RequestBase();request.conversationId=conversation;request.proposalId=line.proposalId;request.actorId=actor;
            var cts=new CancellationTokenSource(TimeSpan.FromSeconds(40));speechCancellation=cts;
            var packets=new ConcurrentQueue<MemorySpeechPacket>();
            var clock=System.Diagnostics.Stopwatch.StartNew();
            var task=FetchSpeechStream(request,packets,cts);
            bool started=false,paused=false;string failure=null;
            while(version==speechVersion)
            {
                while(packets.TryDequeue(out var packet))
                {
                    try
                    {
                        if(packet.type=="audio")
                        {
                            var samples=DecodeSpeechSamples(packet.audio);
                            if(samples.Length==0||receivedSpeechSamples+samples.Length>MaxSpeechSamples)throw new InvalidDataException();
#if UNITY_WEBGL && !UNITY_EDITOR
                            if(webglSpeechStreamId<=0)
                            {
                                webglSpeechStreamId=WebGLPlatformBridge.PcmStreamOpen(SpeechRate);
                                if(webglSpeechStreamId<=0)throw new InvalidDataException();
                            }
                            if(!WebGLPlatformBridge.PcmStreamPush(webglSpeechStreamId,samples,samples.Length))throw new InvalidDataException();
#else
                            if(speechClip==null)
                            {
                                speechClip=AudioClip.Create("NPC streamed dialogue",MaxSpeechSamples,1,SpeechRate,false);
                                if(speechSource==null){speechSource=gameObject.AddComponent<AudioSource>();speechSource.playOnAwake=false;speechSource.spatialBlend=0;}
                                speechSource.clip=speechClip;
                            }
                            if(!speechClip.SetData(samples,receivedSpeechSamples))throw new InvalidDataException();
#endif
                            receivedSpeechSamples+=samples.Length;
                            if(SpeechFirstAudioMs<0)SpeechFirstAudioMs=(float)clock.Elapsed.TotalMilliseconds;
                        }
                        else if(packet.type=="subtitle")
                        {
                            foreach(var word in packet.words??Array.Empty<MemorySpeechWord>())
                            {
                                if(string.IsNullOrEmpty(word.word)||float.IsNaN(word.startTime)||float.IsNaN(word.endTime)||word.startTime<0||word.endTime<word.startTime||word.endTime>180)continue;
                                int index=spokenText.IndexOf(word.word,subtitleTextCursor,StringComparison.Ordinal);
                                if(index<0)continue;
                                speechCues.Add(new SpeechCue{start=index,end=index+word.word.Length,from=word.startTime,to=word.endTime});
                                subtitleTextCursor=index+word.word.Length;
                            }
                        }
                        else if(packet.type=="done")
                        {
                            if(receivedSpeechSamples==0||packet.totalSamples!=receivedSpeechSamples)throw new InvalidDataException();
                            speechStreamComplete=true;SpeechCompleteMs=(float)clock.Elapsed.TotalMilliseconds;
                            actorCaptionRates[actor]=Mathf.Clamp(spokenText.Length/SpeechDuration,3,8);
                        }
                        else if(packet.type=="start"&&!string.IsNullOrEmpty(packet.speechWarning))Debug.LogWarning("TTS: "+packet.speechWarning);
                    }
                    catch{failure="语音数据无效，文字对话可继续。";break;}
                }
                if(failure!=null)break;
                if(task.IsCompleted)
                {
                    failure=task.IsFaulted||task.IsCanceled?"语音连接中断，文字对话可继续。":task.Result;
                    if(failure!=null)break;
                    if(!speechStreamComplete){failure="语音返回不完整，文字对话可继续。";break;}
                }
                if(!started&&receivedSpeechSamples>0&&(receivedSpeechSamples>=SpeechPrebuffer||speechStreamComplete)&&
                    (presentationReady==null||presentationReady()))
                {
#if UNITY_WEBGL && !UNITY_EDITOR
                    WebGLPlatformBridge.PcmStreamSetVolume(webglSpeechStreamId,Mathf.Clamp01(AudioListener.volume));
                    WebGLPlatformBridge.PcmStreamStart(webglSpeechStreamId);
                    webglSpeechStarted=true;
#else
                    speechSource.Play();
#endif
                    started=true;SpeechPlaybackStartMs=(float)clock.Elapsed.TotalMilliseconds;SpeechStatus="正在说话…";
                }
                if(started)
                {
#if UNITY_WEBGL && !UNITY_EDITOR
                    WebGLPlatformBridge.PcmStreamSetVolume(webglSpeechStreamId,Mathf.Clamp01(AudioListener.volume));
                    int played=WebGLPlatformBridge.PcmStreamGetPlayedSamples(webglSpeechStreamId);
                    int remaining=receivedSpeechSamples-played;
                    if(speechStreamComplete&&remaining<=0)break;
                    SpeechStatus=!speechStreamComplete&&remaining<SpeechRate/10?"语音缓冲中…":"正在说话…";
#else
                    int remaining=receivedSpeechSamples-speechSource.timeSamples;
                    if(speechStreamComplete&&(remaining<=0||(!paused&&!speechSource.isPlaying)))break;
                    // Keep the sample clock and captions frozen during a network underrun.
                    if(!paused&&!speechStreamComplete&&remaining<SpeechRate/10){speechSource.Pause();speechSource.timeSamples=Mathf.Min(speechSource.timeSamples,receivedSpeechSamples);paused=true;SpeechStatus="语音缓冲中…";}
                    if(paused&&(remaining>=SpeechPrebuffer||speechStreamComplete))
                    {speechSource.timeSamples=Mathf.Min(speechSource.timeSamples,Mathf.Max(0,receivedSpeechSamples-1));speechSource.UnPause();paused=false;SpeechStatus="正在说话…";}
#endif
                }
                yield return null;
            }
            if(version!=speechVersion)yield break;
            try{cts.Cancel();}catch(ObjectDisposedException){}
            speechCancellation=null;SpeechBusy=false;SpeechStatus=failure??"";
            if(speechSource!=null){speechSource.Stop();speechSource.clip=null;}
            if(speechClip!=null){Destroy(speechClip);speechClip=null;}
#if UNITY_WEBGL && !UNITY_EDITOR
            if(webglSpeechStreamId>0){WebGLPlatformBridge.PcmStreamClose(webglSpeechStreamId);webglSpeechStreamId=0;}
            webglSpeechStarted=false;
#endif
            speechRoutine=null;
            Debug.Log($"TTS timing: actor={actor} firstAudioMs={SpeechFirstAudioMs:F0} playbackStartMs={SpeechPlaybackStartMs:F0} completeMs={SpeechCompleteMs:F0}");
        }
        async Task<string> FetchSpeechStream(MemoryRequest input,ConcurrentQueue<MemorySpeechPacket> packets,CancellationTokenSource cts)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                bool began=false,done=false;int wire=0,records=0;string streamError=null;
                var headers=new Dictionary<string,string>{{"Content-Type","application/json"},{"X-Z-Memory","1"}};
                await WebGLPlatformBridge.OpenLineStreamAsync(
                    "POST",
                    MemoryRuntimeConfig.Settings.serviceUrl+"/api/game/speech/stream",
                    headers,
                    JsonConvert.SerializeObject(input),
                    (status,contentType)=>{
                        if(status<200||status>=300||!(contentType??"").StartsWith("application/x-ndjson",StringComparison.OrdinalIgnoreCase))
                            throw new InvalidDataException("speech_status_"+status);
                    },
                    text=>{
                        if(string.IsNullOrEmpty(text))return true;
                        cts.Token.ThrowIfCancellationRequested();
                        wire+=text.Length;
                        if(text.Length>1000000||wire>8000000||++records>4098||done)throw new InvalidDataException();
                        var packet=JsonConvert.DeserializeObject<MemorySpeechPacket>(text);
                        if(packet==null)throw new InvalidDataException();
                        if(!began)
                        {
                            if(packet.type!="start"||packet.runId!=input.runId||packet.proposalId!=input.proposalId)throw new InvalidDataException();
                            began=true;
                        }
                        else if(packet.type=="error"){streamError="语音生成失败，文字对话可继续。";return false;}
                        else if(packet.type=="done")done=true;
                        else if(packet.type!="audio"&&packet.type!="subtitle")throw new InvalidDataException();
                        packets.Enqueue(packet);
                        return !done;
                    },
                    cts.Token);
                if(streamError!=null)return streamError;
                return done?null:"语音返回不完整，文字对话可继续。";
            }
            catch(Exception error){Debug.LogWarning("TTS WebGL stream transport: "+error.GetType().Name);return cts.IsCancellationRequested?"语音已取消或等待超时。":"语音连接失败，文字对话可继续。";}
            finally{cts.Dispose();}
#else
            HttpClient client=null;
            bool healthy=false;
            try
            {
                // Reuse the dedicated speech connection across cleanly completed turns to
                // keep TLS warm; only discard and recreate it after cancellation or errors
                // because Unity/Mono may leave an aborted streaming connection unusable.
                client=AcquireSpeechHttp();
                using(var request=new HttpRequestMessage(HttpMethod.Post,MemoryRuntimeConfig.Settings.serviceUrl+"/api/game/speech/stream"))
                {
                    request.Headers.Add("X-Z-Memory","1");request.Content=new StringContent(JsonConvert.SerializeObject(input),Encoding.UTF8,"application/json");
                    using(var response=await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,cts.Token))
                    using(var stream=await response.Content.ReadAsStreamAsync())
                    using(var cancellation=cts.Token.Register(()=>stream.Dispose()))
                    using(var reader=new StreamReader(stream,Encoding.UTF8))
                    {
                        if(!response.IsSuccessStatusCode||response.Content.Headers.ContentType?.MediaType!="application/x-ndjson")return "语音请求失败，文字对话可继续。";
                        bool began=false,done=false;int wire=0,records=0;
                        string text;
                        while((text=await reader.ReadLineAsync())!=null)
                        {
                            cts.Token.ThrowIfCancellationRequested();
                            wire+=text.Length;
                            if(text.Length>1000000||wire>8000000||++records>4098||done)throw new InvalidDataException();
                            var packet=JsonConvert.DeserializeObject<MemorySpeechPacket>(text);
                            if(packet==null)throw new InvalidDataException();
                            if(!began)
                            {
                                if(packet.type!="start"||packet.runId!=input.runId||packet.proposalId!=input.proposalId)throw new InvalidDataException();
                                began=true;
                            }
                            else if(packet.type=="error")return "语音生成失败，文字对话可继续。";
                            else if(packet.type=="done")done=true;
                            else if(packet.type!="audio"&&packet.type!="subtitle")throw new InvalidDataException();
                            packets.Enqueue(packet);
                        }
                        healthy=done;
                        return done?null:"语音返回不完整，文字对话可继续。";
                    }
                }
            }
            catch(Exception error){Debug.LogWarning("TTS stream transport: "+error.GetType().Name);return cts.IsCancellationRequested?"语音已取消或等待超时。":"语音连接失败，文字对话可继续。";}
            finally
            {
                if(!healthy&&client!=null)ResetSpeechHttp(client);
                cts.Dispose();
            }
#endif
        }
        static float[] DecodeSpeechSamples(MemorySpeechAudio audio)
        {
            if(audio==null||audio.format!="pcm_s16le"||audio.sampleRate!=24000||audio.channels!=1||string.IsNullOrEmpty(audio.base64)||audio.base64.Length>5600000)throw new InvalidDataException();
            var bytes=Convert.FromBase64String(audio.base64);
            if(bytes.Length==0||bytes.Length>4*1024*1024||bytes.Length%2!=0)throw new InvalidDataException();
            var samples=new float[bytes.Length/2];
            for(int i=0;i<samples.Length;i++)samples[i]=(short)(bytes[i*2]|bytes[i*2+1]<<8)/32768f;
            return samples;
        }
        public static AudioClip DecodeSpeech(MemorySpeechAudio audio)
        {
            var samples=DecodeSpeechSamples(audio);
            var clip=AudioClip.Create("NPC dialogue",samples.Length,1,24000,false);
            if(!clip.SetData(samples,0)){Destroy(clip);throw new InvalidDataException();}
            return clip;
        }
        IEnumerator Send(string endpoint,MemoryRequest input,int seconds,Action<MemoryReply> complete,Action<string> failed)
        {
            int version=generation;string key=Guid.NewGuid().ToString("N");
#if UNITY_WEBGL && !UNITY_EDITOR
            var cts=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));requests[key]=cts;
            using(var web=new UnityWebRequest(MemoryRuntimeConfig.Settings.serviceUrl+endpoint,input==null?UnityWebRequest.kHttpVerbGET:UnityWebRequest.kHttpVerbPOST))
            {
                web.downloadHandler=new DownloadHandlerBuffer();
                web.SetRequestHeader("X-Z-Memory","1");
                if(input!=null)
                {
                    var payload=Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(input));
                    web.uploadHandler=new UploadHandlerRaw(payload){contentType="application/json"};
                    web.SetRequestHeader("Content-Type","application/json");
                }
                web.timeout=seconds;
                var op=web.SendWebRequest();
                while(!op.isDone&&version==generation&&!cts.IsCancellationRequested)yield return null;
                if(version!=generation||cts.IsCancellationRequested){web.Abort();requests.Remove(key);cts.Dispose();yield break;}
                if(web.result==UnityWebRequest.Result.ConnectionError||web.result==UnityWebRequest.Result.DataProcessingError)
                {
                    requests.Remove(key);cts.Dispose();failed("连接中断或等待超时，请稍后再试。");yield break;
                }
                var body=web.downloadHandler?.text??"";
                MemoryReply reply=null;
                if(body.Length<=8000000)try{reply=JsonConvert.DeserializeObject<MemoryReply>(body);}catch{ }
                if(reply==null)failed("记忆服务返回格式无效。");
                else if(web.responseCode<200||web.responseCode>=300||!reply.ok)failed(string.IsNullOrEmpty(reply.error)?"记忆服务暂时不可用。":reply.error);
                else complete(reply);
            }
            requests.Remove(key);cts.Dispose();
#else
            var cts=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));requests[key]=cts;
            using(var request=new HttpRequestMessage(input==null?HttpMethod.Get:HttpMethod.Post,MemoryRuntimeConfig.Settings.serviceUrl+endpoint))
            {
                request.Headers.Add("X-Z-Memory","1");
                if(input!=null)request.Content=new StringContent(JsonConvert.SerializeObject(input),Encoding.UTF8,"application/json");
                Task<HttpResponseMessage> task=null;
                try{task=EnsureHttp().SendAsync(request,cts.Token);}catch{ }
                if(task==null){requests.Remove(key);cts.Dispose();if(version==generation)failed("无法连接记忆服务。");yield break;}
                while(!task.IsCompleted&&version==generation)yield return null;
                if(version!=generation){cts.Cancel();requests.Remove(key);cts.Dispose();yield break;}
                if(task.IsCanceled||task.IsFaulted){requests.Remove(key);cts.Dispose();failed("连接中断或等待超时，请稍后再试。");yield break;}
                using(var response=task.Result)
                {
                    var read=response.Content.ReadAsStringAsync();while(!read.IsCompleted&&version==generation)yield return null;
                    if(version==generation)
                    {
                        MemoryReply reply=null;
                        if(!read.IsFaulted&&!read.IsCanceled&&read.Result.Length<=8000000)try{reply=JsonConvert.DeserializeObject<MemoryReply>(read.Result);}catch{ }
                        if(reply==null)failed("记忆服务返回格式无效。");
                        else if(!response.IsSuccessStatusCode||!reply.ok)failed(string.IsNullOrEmpty(reply.error)?"记忆服务暂时不可用。":reply.error);
                        else complete(reply);
                    }
                }
            }
            requests.Remove(key);cts.Dispose();
#endif
        }
        void OnDestroy(){StopSpeech(false);generation++;foreach(var c in requests.Values)c.Cancel();requests.Clear();http?.Dispose();ResetSpeechHttp(null);}
    }
}

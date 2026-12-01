import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {buildAgentRequest, normalizeAgentInput} from '../server/shared/worker/agent-director.js';
import {CharacterBridge} from '../server/character-bridge.mjs';
import {Z_PERSONA} from '../server/shared/worker/z-persona.js';
import {ArtifactStore, Providers} from '../server/providers.mjs';
import {LiveSession} from '../server/session.mjs';
import {AudienceDirector} from '../server/shared/ui/audience-director.js';

test('session inspect prompt is slimmed while farewell keeps full Z_PERSONA', () => {
  const baseCtrl = {phase:'live',version:1,closeReason:null,extensionUsed:0,extensionActive:false,extensionScope:'',remainingMs:300000,elapsedMs:10000};
  const inspect = buildAgentRequest(normalizeAgentInput({
    requestId:crypto.randomUUID(),kind:'session',eventId:'e1',message:'',
    context:{mode:'inspect',sessionControl:baseCtrl,publicEvents:[],message:{id:'m1',text:'今天天气不错'}},
  }));
  const farewell = buildAgentRequest(normalizeAgentInput({
    requestId:crypto.randomUUID(),kind:'session',eventId:'e2',message:'',
    context:{mode:'farewell',sessionControl:{...baseCtrl,phase:'farewell'},publicEvents:[],message:null},
  }));
  assert.ok(inspect.system.length < 3000, `inspect system too large: ${inspect.system.length}`);
  assert.ok(farewell.system.includes('# Z\n') && farewell.system.includes('月亮岛'));
  assert.ok(farewell.system.length < Z_PERSONA.length + 25000);
});

test('repair request does not duplicate Z_PERSONA into input reviewContext', () => {
  const revCtx = {revision:1,publicEvents:[],sessionEvents:[],waiting_messages:[],candidate:{id:'c1',role:'host',speakerId:'Z',text:'我去过海边。',intent:'speak',replyTo:[],evidenceIds:[]}};
  const req = buildAgentRequest(normalizeAgentInput({
    requestId:crypto.randomUUID(),kind:'repair',eventId:'c1',message:'修复一句',
    context:{reviewContext:revCtx,issue:{issue:'unsupported_fact',span:'我去过海边',reason:'无证据'},alreadySpoken:[]},
  }));
  assert.ok(req.system.includes('# Z\n') && req.system.includes('月亮岛'));
  assert.equal(req.input.reviewContext.personaExpanded, false);
  assert.ok(!JSON.stringify(req.input).includes(Z_PERSONA.slice(0, 120)));
});

test('CharacterBridge.wrap deduplicates Z_PERSONA on host turns and strips duplicated profile on audience turns', () => {
  const bridge = new CharacterBridge({memoryUrl:'http://127.0.0.1:4330',worldId:'w',runId:'r',roomId:'rm',roomToken:'tk'});
  const hostEnv = {system:Z_PERSONA + '\n主持说明', input:{}};
  bridge.wrap(hostEnv, {prompt:Z_PERSONA, infoSchema:{}, context:{environment:{day:1,period:0}}, publicEventIds:[]}, 'host');
  assert.equal(hostEnv.system.split(Z_PERSONA).length - 1, 1);

  const audEnv = {system:'观众说明', input:{public_world:'DUP_WORLD', npcs:[{npc_id:'linxu', profile:'DUP_PROFILE', display_name:'留洋'}]}};
  bridge.wrap(audEnv, {prompt:'FULL_PROMPT_WITH_PROFILE', infoSchema:{}, context:{environment:{day:1,period:0}}, publicEventIds:[]}, 'audience');
  assert.equal(audEnv.input.public_world, undefined);
  assert.equal(audEnv.input.npcs[0].profile, undefined);
  assert.equal(audEnv.input.npcs[0].display_name, '留洋');
});

test('AudienceDirector pauses new generation while canGenerate returns false', async () => {
  let calls = 0, blocked = true, now = 0;
  const d = new AudienceDirector({
    now: () => now,
    canGenerate: () => !blocked,
    request: async () => { calls++; return {status:'skip',items:[]}; },
    publish: () => {},
    config: {intervalMs:1, generationDeadlineMs:5000, maxConcurrent:1, maxPoolSize:1},
  });
  d.record({id:'p1',type:'player.message',text:'你好',speakerRole:'player',speakerId:'player'});
  now += 10; d.tick(); await new Promise(r => setImmediate(r));
  assert.equal(calls, 0);
  blocked = false;
  now += 10; d.tick(); await new Promise(r => setImmediate(r));
  assert.equal(calls, 1);
});

test('daily live uses pcm-stream modality when TTS is enabled and available', async (t) => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'z-daily-pcm-'));
  const pcmEvent = JSON.stringify({type:'start',format:'pcm',sampleRate:24000}) + '\n' +
    JSON.stringify({type:'audio',index:0,data:Buffer.alloc(4800).toString('base64')}) + '\n' +
    JSON.stringify({type:'sentence',sentence:{words:[{word:'你好',startTime:0,endTime:0.1}]}}) + '\n' +
    JSON.stringify({type:'done'}) + '\n';
  const providers = new Providers({VOLC_TTS_API_KEY:'fixture-tts'}, {
    fetch: async () => new Response(pcmEvent, {headers:{'Content-Type':'application/x-ndjson'}}),
  });
  providers.synthesizeStream = async () => new Response(pcmEvent, {headers:{'Content-Type':'application/x-ndjson'}});
  const s = new LiveSession({
    root: path.join(root, 'sessions'),
    providers,
    capabilities: {audioEnabled: true},
    artifacts: new ArtifactStore(path.join(root, 'artifacts')),
    songRoot: fileURLToPath(new URL('../server/assets/songs', import.meta.url)),
  });
  await s.initialize();
  clearInterval(s.engine._timer);
  t.after(() => { s.close(); fs.rmSync(root, {recursive:true, force:true}); });
  s.control({protocolVersion:1,sessionId:s.id,epoch:s.epoch,action:'resume'});
  s.engine._say('你好', 'warm', 'none', {source:'deepseek'});
  await new Promise(r => setImmediate(r));
  const cmd = [...s.commands.values()].find(c => c.type === 'host.present');
  assert.ok(cmd);
  assert.equal(cmd.payload.modality, 'pcm-stream');
  assert.ok(cmd.payload.audioStreamId);
});

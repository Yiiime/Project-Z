#!/usr/bin/env node
import {execFileSync} from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {uploadDirectoryToTos} from './tos-uploader.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const unityDir = path.resolve(here, '../..');
const repoRoot = path.resolve(unityDir, '..');

function loadEnvFile(filePath) {
  if (!fs.existsSync(filePath)) return;
  for (const rawLine of fs.readFileSync(filePath, 'utf8').split(/\r?\n/)) {
    const line = rawLine.trim();
    if (!line || line.startsWith('#')) continue;
    const eq = line.indexOf('=');
    if (eq <= 0) continue;
    const key = line.slice(0, eq).trim();
    let val = line.slice(eq + 1).trim();
    if ((val.startsWith('"') && val.endsWith('"')) || (val.startsWith("'") && val.endsWith("'"))) {
      val = val.slice(1, -1);
    }
    if (!process.env[key]) process.env[key] = val;
  }
}

loadEnvFile(path.join(os.homedir(), '.config/project-z/web-deploy.env'));
loadEnvFile(path.join(here, '.env'));

const args = new Set(process.argv.slice(2));
const dryRun = args.has('--dry-run');
const skipBuild = args.has('--skip-build');
const skipTos = args.has('--skip-tos');
const skipDeploy = args.has('--skip-deploy');
const keepReleases = Number(process.env.WEB_KEEP_RELEASES || 3);

const unityApp = process.env.UNITY_EDITOR_PATH || '/Applications/Unity/Hub/Editor/6000.3.27f1/Unity.app/Contents/MacOS/Unity';
const webglModuleCandidates = [
  path.resolve(path.dirname(unityApp), '../PlaybackEngines/WebGLSupport'),
  path.resolve(path.dirname(unityApp), '../../../PlaybackEngines/WebGLSupport'),
];
const buildOutput = path.resolve(process.env.WEBGL_BUILD_OUTPUT || path.join(unityDir, 'Builds/WebGL'));
const cdnBaseUrl = (process.env.CDN_BASE_URL || '').trim().replace(/\/+$/, '');
const tosPrefix = (process.env.TOS_PREFIX || 'project-z-web').replace(/^\/+|\/+$/g, '');
const sshHost = process.env.WEB_SSH_HOST || 'openclaw';
const remoteRoot = process.env.WEB_REMOTE_ROOT || '/opt/project-z-web';
const publicUrl = (process.env.WEB_PUBLIC_URL || 'https://litingyi.com/z/').replace(/\/+$/, '') + '/';

function run(cmd, cmdArgs, options = {}) {
  console.log(`$ ${cmd} ${cmdArgs.join(' ')}`);
  return execFileSync(cmd, cmdArgs, {stdio: 'inherit', ...options});
}

function getShortSha() {
  try {
    return execFileSync('git', ['-C', repoRoot, 'rev-parse', '--short=12', 'HEAD'], {encoding: 'utf8'}).trim();
  } catch {
    return 'local-' + Date.now();
  }
}

function copyStreamingVideos(targetDir) {
  const srcVideoDir = path.join(unityDir, 'Assets/Seabreeze/Resources/FirstDay/Video');
  if (!fs.existsSync(srcVideoDir)) return 0;
  const outVideoDir = path.join(targetDir, 'Videos');
  fs.mkdirSync(outVideoDir, {recursive: true});
  let copied = 0;
  for (const name of fs.readdirSync(srcVideoDir)) {
    if (!name.toLowerCase().endsWith('.mp4')) continue;
    fs.copyFileSync(path.join(srcVideoDir, name), path.join(outVideoDir, name));
    copied++;
  }
  return copied;
}

async function main() {
  const sha = getShortSha();
  console.log(`==> Project-Z WebGL 发布开始 (commit=${sha}, dryRun=${dryRun})`);

  if (!skipBuild) {
    if (!fs.existsSync(unityApp)) {
      throw new Error(`未找到 Unity 6000.3.27f1: ${unityApp}`);
    }
    if (!webglModuleCandidates.some(dir => fs.existsSync(dir))) {
      throw new Error(`Unity 6000.3.27f1 尚未安装 WebGL Build Support 模块 (checked: ${webglModuleCandidates.join(', ')})，请先在 Unity Hub 勾选安装。`);
    }
    const buildEnv = {
      ...process.env,
      WEBGL_BUILD_OUTPUT: buildOutput,
      WEBGL_CDN_BASE_URL: cdnBaseUrl ? `${cdnBaseUrl}/${tosPrefix}` : '',
      WEBGL_COMMIT_SHA: sha,
    };
    const logFile = path.join(unityDir, 'Logs/webgl-build.log');
    fs.mkdirSync(path.dirname(logFile), {recursive: true});
    if (dryRun) {
      console.log(`[dry-run] 将调用 Unity WebGLBuilder.BuildRelease -> ${buildOutput}`);
    } else {
      run(unityApp, [
        '-batchmode',
        '-nographics',
        '-quit',
        '-projectPath', unityDir,
        '-buildTarget', 'WebGL',
        '-executeMethod', 'Seabreeze.Editor.WebGLBuilder.BuildRelease',
        '-logFile', logFile,
      ], {env: buildEnv});
    }
  }

  if (!dryRun && !fs.existsSync(path.join(buildOutput, 'index.html'))) {
    throw new Error(`构建输出目录缺少 index.html: ${buildOutput}`);
  }

  if (!dryRun) {
    const videoCount = copyStreamingVideos(buildOutput);
    console.log(`==> 已同步 ${videoCount} 个过场流媒体视频至 ${path.join(buildOutput, 'Videos')}`);
    const meta = {
      commit: sha,
      builtAt: new Date().toISOString(),
      cdnBaseUrl: cdnBaseUrl ? `${cdnBaseUrl}/${tosPrefix}` : '',
      publicUrl,
    };
    fs.writeFileSync(path.join(buildOutput, 'build-meta.json'), JSON.stringify(meta, null, 2) + '\n');
  }

  if (!skipTos && cdnBaseUrl) {
    console.log(`==> 上传大体积 WebGL 产物至火山 TOS (bucket=${process.env.TOS_BUCKET || '<unset>'}, prefix=${tosPrefix})`);
    const tosResult = await uploadDirectoryToTos({
      directory: buildOutput,
      prefix: tosPrefix,
      bucket: process.env.TOS_BUCKET,
      region: process.env.TOS_REGION || 'cn-beijing',
      endpoint: process.env.TOS_ENDPOINT,
      accessKeyId: process.env.TOS_ACCESS_KEY_ID,
      secretAccessKey: process.env.TOS_SECRET_ACCESS_KEY,
      dryRun,
      filter: rel =>
        rel.startsWith('Build/') ||
        rel.startsWith('Videos/') ||
        rel.startsWith('StreamingAssets/') ||
        rel.startsWith('ServerData/'),
    });
    console.log(`==> 火山 TOS 同步完成: uploaded=${tosResult.uploaded}, skipped=${tosResult.skipped}`);
  } else if (!skipTos) {
    console.log('==> 未配置 CDN_BASE_URL，跳过火山 TOS 上传（所有静态文件将直接随入口壳发布至 openclaw）。');
  }

  if (!skipDeploy) {
    const releaseDir = `${remoteRoot}/releases/${sha}`;
    const rsyncArgs = ['-avz', '--delete'];
    if (cdnBaseUrl) {
      // Heavy compressed payloads live on Volcengine TOS + CDN; keep openclaw disk footprint tiny.
      rsyncArgs.push('--exclude=Build/*.br', '--exclude=Build/*.gz', '--exclude=Videos/', '--exclude=StreamingAssets/', '--exclude=ServerData/');
    }
    rsyncArgs.push(`${buildOutput}/`, `${sshHost}:${releaseDir}/`);

    if (dryRun) {
      console.log(`[dry-run] ssh ${sshHost} "mkdir -p ${releaseDir}"`);
      console.log(`[dry-run] rsync ${rsyncArgs.join(' ')}`);
      console.log(`[dry-run] 原子切换 ${remoteRoot}/current -> ${releaseDir} 并保留最近 ${keepReleases} 个版本`);
    } else {
      run('ssh', [sshHost, `mkdir -p ${remoteRoot}/releases && mkdir -p ${releaseDir}`]);
      run('rsync', rsyncArgs);
      const activateCmd = [
        `ln -sfn ${releaseDir} ${remoteRoot}/current`,
        `cd ${remoteRoot}/releases && ls -1dt */ 2>/dev/null | tail -n +${keepReleases + 1} | xargs -r rm -rf`,
      ].join(' && ');
      run('ssh', [sshHost, activateCmd]);

      console.log(`==> 校验线上入口: ${publicUrl}build-meta.json`);
      const res = await fetch(`${publicUrl}build-meta.json`, {signal: AbortSignal.timeout(8000)});
      if (!res.ok) throw new Error(`线上验收失败: HTTP ${res.status}`);
      const liveMeta = await res.json();
      if (liveMeta.commit !== sha) throw new Error(`线上版本不匹配: expected=${sha}, got=${liveMeta.commit}`);
      console.log(`✓ WebGL 新版本已生效: ${publicUrl} (commit=${sha})`);
    }
  }
}

main().catch(err => {
  console.error('✗ WebGL 发布失败:', err.message);
  process.exit(1);
});

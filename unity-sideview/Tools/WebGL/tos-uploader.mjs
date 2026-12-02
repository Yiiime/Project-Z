import fs from 'node:fs';
import path from 'node:path';

export function metadataForWebGLFile(relativePath) {
  const lower = relativePath.toLowerCase();
  const isImmutable = /^build\/.+(\.br|\.gz)$/.test(lower) || lower.endsWith('.bundle') || /\.[a-f0-9]{16,}\./.test(lower);
  const cacheControl = isImmutable
    ? 'public, max-age=31536000, immutable'
    : (lower.endsWith('.json') || lower.endsWith('.hash'))
      ? 'no-cache'
      : 'public, max-age=3600';

  if (lower.endsWith('.wasm.br')) return {contentType: 'application/wasm', contentEncoding: 'br', cacheControl};
  if (lower.endsWith('.js.br')) return {contentType: 'application/javascript; charset=utf-8', contentEncoding: 'br', cacheControl};
  if (lower.endsWith('.data.br')) return {contentType: 'application/octet-stream', contentEncoding: 'br', cacheControl};
  if (lower.endsWith('.symbols.json.br')) return {contentType: 'application/json; charset=utf-8', contentEncoding: 'br', cacheControl};
  if (lower.endsWith('.wasm.gz')) return {contentType: 'application/wasm', contentEncoding: 'gzip', cacheControl};
  if (lower.endsWith('.js.gz')) return {contentType: 'application/javascript; charset=utf-8', contentEncoding: 'gzip', cacheControl};
  if (lower.endsWith('.data.gz')) return {contentType: 'application/octet-stream', contentEncoding: 'gzip', cacheControl};
  if (lower.endsWith('.wasm')) return {contentType: 'application/wasm', cacheControl};
  if (lower.endsWith('.js')) return {contentType: 'application/javascript; charset=utf-8', cacheControl};
  if (lower.endsWith('.mp4')) return {contentType: 'video/mp4', cacheControl: 'public, max-age=86400'};
  if (lower.endsWith('.json')) return {contentType: 'application/json; charset=utf-8', cacheControl};
  if (lower.endsWith('.css')) return {contentType: 'text/css; charset=utf-8', cacheControl};
  if (lower.endsWith('.png')) return {contentType: 'image/png', cacheControl};
  if (lower.endsWith('.webp')) return {contentType: 'image/webp', cacheControl};
  if (lower.endsWith('.svg')) return {contentType: 'image/svg+xml', cacheControl};
  return {contentType: 'application/octet-stream', cacheControl};
}

export async function uploadDirectoryToTos({
  directory,
  prefix = '',
  bucket,
  region = 'cn-beijing',
  endpoint,
  accessKeyId,
  secretAccessKey,
  dryRun = false,
  filter = () => true,
}) {
  const files = [];
  function walk(dir) {
    if (!fs.existsSync(dir)) return;
    for (const entry of fs.readdirSync(dir, {withFileTypes: true})) {
      const full = path.join(dir, entry.name);
      if (entry.isDirectory()) walk(full);
      else {
        const rel = path.relative(directory, full).split(path.sep).join('/');
        if (filter(rel)) files.push({full, rel});
      }
    }
  }
  walk(directory);

  if (!files.length) return {uploaded: 0, skipped: 0, files: []};

  let client = null;
  if (!dryRun) {
    let TosClient;
    try {
      ({TosClient} = await import('@volcengine/tos-sdk'));
    } catch {
      throw new Error('缺少 @volcengine/tos-sdk，请先在 unity-sideview/Tools/WebGL 目录运行 npm install。');
    }
    if (!bucket || !accessKeyId || !secretAccessKey) {
      throw new Error('缺少 TOS_BUCKET / TOS_ACCESS_KEY_ID / TOS_SECRET_ACCESS_KEY 环境变量。');
    }
    client = new TosClient({
      accessKeyId,
      accessKeySecret: secretAccessKey,
      region,
      endpoint: endpoint || `tos-${region}.volces.com`,
    });
  }

  let uploaded = 0;
  let skipped = 0;
  const cleanPrefix = prefix.replace(/^\/+|\/+$/g, '');
  const summary = [];

  for (const item of files) {
    const key = cleanPrefix ? `${cleanPrefix}/${item.rel}` : item.rel;
    const meta = metadataForWebGLFile(item.rel);
    const size = fs.statSync(item.full).size;

    if (dryRun) {
      summary.push({key, size, ...meta, action: 'dry-run'});
      uploaded++;
      continue;
    }

    // Immutable hashed build artifacts can safely skip re-upload if size matches.
    if (meta.cacheControl.includes('immutable')) {
      try {
        const head = await client.headObject({bucket, key});
        const remoteLen = Number(head?.data?.['content-length'] ?? head?.headers?.['content-length'] ?? -1);
        if (remoteLen === size) {
          skipped++;
          summary.push({key, size, ...meta, action: 'skipped'});
          continue;
        }
      } catch {
        // Object does not exist yet.
      }
    }

    console.log(`  ↑ TOS [${(size / (1024 * 1024)).toFixed(2)} MB] ${key} (${meta.contentType}${meta.contentEncoding ? ', ' + meta.contentEncoding : ''})`);
    if (size >= 20 * 1024 * 1024) {
      await client.uploadFile({
        bucket,
        key,
        file: item.full,
        partSize: 10 * 1024 * 1024,
        taskNum: 4,
        contentType: meta.contentType,
        contentEncoding: meta.contentEncoding,
        cacheControl: meta.cacheControl,
      });
    } else {
      await client.putObjectFromFile({
        bucket,
        key,
        filePath: item.full,
        contentType: meta.contentType,
        contentEncoding: meta.contentEncoding,
        cacheControl: meta.cacheControl,
      });
    }
    uploaded++;
    summary.push({key, size, ...meta, action: 'uploaded'});
  }

  return {uploaded, skipped, files: summary};
}

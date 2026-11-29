import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { createHash, randomBytes } from 'node:crypto';
import { mkdir, mkdtemp, writeFile } from 'node:fs/promises';
import http from 'node:http';
import net from 'node:net';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { once } from 'node:events';

const project = fileURLToPath(new URL('../', import.meta.url));
const dist = path.join(project, 'dist');
const work = await mkdtemp(path.join(dist, 'test-'));
const seed = path.join(work, 'seed');
await mkdir(seed);
const engine = path.join(dist, 'MiniDownload', 'aria2-1.37.0-win-64bit-build1', 'aria2c.exe');
const compiler = path.join(process.env.WINDIR, 'Microsoft.NET', 'Framework64', 'v4.0.30319', 'csc.exe');
const driver = path.join(work, 'Transfers.exe');
const compiled = spawnSync(compiler, ['/nologo', '/codepage:65001', '/r:System.Web.Extensions.dll',
  '/r:System.Net.Http.dll', '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll', '/main:Transfers', '/out:' + driver,
  ...['Engine.cs', 'Downloads.cs', 'Thunder.cs', 'MainWindow.cs', 'Program.cs'].map(name => path.join(project, 'src', name)),
  ...['Transfers.cs', 'WindowSmoke.cs'].map(name => path.join(project, 'test', name))], { cwd: project, stdio: 'inherit' });
assert.equal(compiled.status, 0);

function encode(value) {
  if (typeof value === 'number') return Buffer.from('i' + value + 'e');
  if (Buffer.isBuffer(value) || typeof value === 'string') {
    const bytes = Buffer.from(value);
    return Buffer.concat([Buffer.from(bytes.length + ':'), bytes]);
  }
  const fields = Object.keys(value).sort().flatMap(key => [encode(key), encode(value[key])]);
  return Buffer.concat([Buffer.from('d'), ...fields, Buffer.from('e')]);
}

const probe = net.createServer().listen(0, '127.0.0.1');
await once(probe, 'listening');
const peerPort = probe.address().port;
await new Promise(resolve => probe.close(resolve));
const peers = Buffer.from([127, 0, 0, 1, peerPort >> 8, peerPort & 255]);
const direct = randomBytes(5 * 1024 * 1024);
const payload = randomBytes(2 * 1024 * 1024);
await writeFile(path.join(seed, 'direct.bin'), direct);
await writeFile(path.join(seed, 'fixture.bin'), payload);
let usedRange = false;
const server = http.createServer((req, res) => {
  const uri = new URL(req.url, 'http://127.0.0.1');
  if (uri.pathname === '/announce') {
    res.end(encode({ interval: 1, peers: Number(uri.searchParams.get('port')) === peerPort ? Buffer.alloc(0) : peers }));
    return;
  }
  if (uri.pathname !== '/direct.bin') { res.writeHead(404).end(); return; }
  const range = req.headers.range?.match(/^bytes=(\d+)-(\d*)$/);
  let offset = range ? Number(range[1]) : 0;
  const end = range?.[2] ? Number(range[2]) + 1 : direct.length;
  if (range && offset > 0) usedRange = true;
  res.setHeader('Accept-Ranges', 'bytes');
  res.setHeader('Content-Length', end - offset);
  if (range) res.setHeader('Content-Range', 'bytes ' + offset + '-' + (end - 1) + '/' + direct.length);
  res.writeHead(range ? 206 : 200);
  const ticker = setInterval(() => {
    const next = Math.min(offset + 64 * 1024, end);
    res.write(direct.subarray(offset, next));
    offset = next;
    if (offset === end) { clearInterval(ticker); res.end(); }
  }, 45);
  res.on('close', () => clearInterval(ticker));
});
server.listen(0, '127.0.0.1');
await once(server, 'listening');
const base = 'http://127.0.0.1:' + server.address().port;
const announce = base + '/announce';
const sha1 = bytes => createHash('sha1').update(bytes).digest();
const pieces = [];
for (let i = 0; i < payload.length; i += 16384) pieces.push(sha1(payload.subarray(i, i + 16384)));
const info = { length: payload.length, name: 'fixture.bin', 'piece length': 16384, pieces: Buffer.concat(pieces) };
const torrent = path.join(work, 'fixture.torrent');
await writeFile(torrent, encode({ announce, info }));
const hash = sha1(encode(info)).toString('hex');
const magnet = 'magnet:?xt=urn:btih:' + hash + '&tr=' + encodeURIComponent(announce);
const seeder = spawn(engine, ['--no-conf', '--enable-dht=false', '--enable-dht6=false',
  '--bt-enable-lpd=false', '--seed-ratio=0', '--seed-time=10', '--check-integrity=true', '--max-upload-limit=512K',
  '--stop-with-process=' + process.pid, '--listen-port=' + peerPort, '--dir=' + seed, torrent],
  { cwd: work, stdio: 'ignore', windowsHide: true });
try {
  const run = spawn(driver, [engine, work, base + '/direct.bin', magnet], { stdio: 'inherit', windowsHide: true });
  const [code] = await once(run, 'exit');
  assert.equal(code, 0);
  assert.ok(usedRange, 'Server received a non-zero byte range after resume');
} finally {
  seeder.kill();
  server.closeAllConnections();
  server.close();
}

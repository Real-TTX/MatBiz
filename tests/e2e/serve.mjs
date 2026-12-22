// The whole end-to-end run on one command: starts MatBiz natively (dotnet run, never a container on this machine) on a free port with a
// database of its own on the PostgreSQL of MATBIZ_TEST_DB, waits for /api/health, makes the demo data (--demo), runs run.mjs (and with
// --shots <folder> also shots.mjs), then ends the whole process tree (taskkill /T /F on Windows: ending the parent alone leaves dotnet
// running), drops the database and removes the data folder.
//
//   MATBIZ_TEST_DB="Host=…;Port=…;Username=postgres;Password=…" node tests/e2e/serve.mjs [--shots docs/images]
//
// MATBIZ_E2E_CONFIGURATION=Release runs the build that is already there (CI: dotnet build -c Release before); otherwise dotnet run builds Debug.
import { spawn, spawnSync } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import pg from 'pg';
import { artifacts, here } from './lib.mjs';

const repo = path.resolve(here, '..', '..');
const project = path.join(repo, 'src', 'MatBiz');
const shotsAt = process.argv.indexOf('--shots');
const shotsFolder = shotsAt > 0 ? path.resolve(process.argv[shotsAt + 1] || path.join(repo, 'docs', 'images')) : null;

const connection = process.env.MATBIZ_TEST_DB;
if (!connection) {
  console.error('MATBIZ_TEST_DB is not set: a PostgreSQL that is not Docker Desktop on this machine.\n'
    + 'Start one with scripts/test-db.sh up (or test-db.ps1), then set the line of scripts/test-db.sh env.');
  process.exit(2);
}

const server = parseConnection(connection);
const database = 'mbz_e2e_' + crypto.randomBytes(5).toString('hex');
const data = fs.mkdtempSync(path.join(os.tmpdir(), 'mbz-e2e-'));
const port = await freePort();
const base = `http://127.0.0.1:${port}`;
const configuration = process.env.MATBIZ_E2E_CONFIGURATION ? ['-c', process.env.MATBIZ_E2E_CONFIGURATION, '--no-build'] : [];
const env = appEnvironment();
fs.mkdirSync(artifacts, { recursive: true });
const log = fs.createWriteStream(path.join(artifacts, 'serve.log'));

let app = null;
let code = 1;
let stopping = false;
process.on('SIGINT', () => { stopping = true; cleanUp().finally(() => process.exit(130)); });

try {
  console.log(`MatBiz on ${base}, database ${database} on ${server.host}:${server.port}, data ${data}`);
  app = spawn('dotnet', ['run', '--project', project, '--no-launch-profile', ...configuration], {
    cwd: repo, env, stdio: ['ignore', 'pipe', 'pipe'], detached: process.platform !== 'win32',
  });
  app.stdout.pipe(log, { end: false });
  app.stderr.pipe(log, { end: false });
  const exited = new Promise(resolve => app.once('exit', c => resolve(c)));

  if (!await healthy(exited)) {
    throw new Error(`MatBiz did not answer ${base}/api/health (log: ${path.join(artifacts, 'serve.log')})`);
  }
  console.log('MatBiz answers; demo data ...');

  const demo = await runChild('dotnet', ['run', '--project', project, '--no-launch-profile', '--no-build', ...configuration.filter(a => a !== '--no-build'), '--', '--demo'], { cwd: repo, env, pipeTo: log });
  if (demo !== 0) {
    throw new Error(`dotnet MatBiz.dll --demo ended with ${demo} (log: ${path.join(artifacts, 'serve.log')})`);
  }
  console.log('demo data made');

  code = await runChild(process.execPath, [path.join(here, 'run.mjs'), base], { cwd: repo });
  if (shotsFolder) {
    const shots = await runChild(process.execPath, [path.join(here, 'shots.mjs'), base, shotsFolder], { cwd: repo });
    code = code || shots;
  }
} catch (e) {
  console.error(e.message || e);
  code = 1;
} finally {
  if (!stopping) {
    await cleanUp();
  }
}

process.exit(code);

// ------------------------------------------------------------------------------------------------------------------------------- helpers

async function cleanUp() {
  if (app?.pid && app.exitCode === null) {
    await endTree(app);
  }
  if (app?.pid) {
    const gone = await fetch(base + '/api/health').then(() => false, () => true);
    console.log(gone ? `process tree ${app.pid} ended, ${base} answers no more` : `WARNING: ${base} still answers after the end of ${app.pid}`);
    if (!gone) { code = 1; }
  }

  try {
    const client = new pg.Client({ host: server.host, port: server.port, user: server.user, password: server.password, database: 'postgres' });
    await client.connect();
    await client.query(`DROP DATABASE IF EXISTS "${database}" WITH (FORCE)`);
    const left = await client.query('SELECT 1 FROM pg_database WHERE datname = $1', [database]);
    await client.end();
    console.log(left.rowCount === 0 ? `database ${database} dropped` : `WARNING: database ${database} is still there`);
  } catch (e) {
    console.error(`WARNING: database ${database} not dropped: ${e.message}`);
    code = 1;
  }

  for (let attempt = 0; attempt < 10 && fs.existsSync(data); attempt++) {
    try {
      fs.rmSync(data, { recursive: true, force: true });
    } catch {
      await new Promise(r => setTimeout(r, 500));
    }
  }
  console.log(fs.existsSync(data) ? `WARNING: ${data} is still there` : 'data folder removed');
  log.end();
}

/** Ends a process and everything it started. */
async function endTree(child) {
  const exited = new Promise(resolve => child.once('exit', resolve));
  if (process.platform === 'win32') {
    spawnSync('taskkill', ['/PID', String(child.pid), '/T', '/F'], { stdio: 'ignore' });
  } else {
    try { process.kill(-child.pid, 'SIGTERM'); } catch { /* gone already */ }
    const timer = setTimeout(() => { try { process.kill(-child.pid, 'SIGKILL'); } catch { /* gone */ } }, 10000);
    await exited;
    clearTimeout(timer);
  }
  await Promise.race([exited, new Promise(r => setTimeout(r, 10000))]);
}

/** Polls /api/health until it answers 200 (at most 5 minutes: the first run builds). */
async function healthy(exited) {
  let done = false;
  exited.then(() => { done = true; });
  for (let i = 0; i < 300 && !done; i++) {
    try {
      const r = await fetch(base + '/api/health');
      if (r.status === 200) {
        return true;
      }
    } catch { /* not yet */ }
    await new Promise(r => setTimeout(r, 1000));
  }
  return false;
}

function runChild(command, args, { cwd, env: childEnv = process.env, pipeTo = null }) {
  return new Promise(resolve => {
    const child = spawn(command, args, { cwd, env: childEnv, stdio: pipeTo ? ['ignore', 'pipe', 'pipe'] : 'inherit' });
    if (pipeTo) {
      child.stdout.pipe(pipeTo, { end: false });
      child.stderr.pipe(pipeTo, { end: false });
    }
    child.once('exit', c => resolve(c ?? 1));
    child.once('error', () => resolve(1));
  });
}

/** The environment of the app: its database, data folder, port, Development with the sample module; no platform variables. */
function appEnvironment() {
  const result = {};
  for (const [name, value] of Object.entries(process.env)) {
    if (!/^(MAT_|MATIDENTITY_|MATSMTP_|MATBIZ__)/i.test(name)) {
      result[name] = value;
    }
  }
  return {
    ...result,
    ASPNETCORE_ENVIRONMENT: 'Development',
    ASPNETCORE_URLS: base,
    MATBIZ_DATA: data,
    MATBIZ__Database__Host: server.host,
    MATBIZ__Database__Port: String(server.port),
    MATBIZ__Database__Database: database,
    MATBIZ__Database__Username: server.user,
    MATBIZ__Database__Password: server.password,
    MATBIZ__Modules__Sample: 'true',
    // no build servers that outlive the run (they would be dotnet processes left behind)
    MSBUILDDISABLENODEREUSE: '1',
    DOTNET_CLI_USE_MSBUILD_SERVER: '0',
    UseSharedCompilation: 'false',
  };
}

/** Host, port, user and password of a connection string such as Host=…;Port=…;Username=…;Password=… */
function parseConnection(text) {
  const parts = Object.fromEntries(text.split(';').filter(p => p.includes('=')).map(p => {
    const i = p.indexOf('=');
    return [p.slice(0, i).trim().toLowerCase().replace(/\s+/g, ''), p.slice(i + 1).trim()];
  }));
  return {
    host: parts.host || parts.server || 'localhost',
    port: Number(parts.port || 5432),
    user: parts.username || parts.userid || parts.user || 'postgres',
    password: parts.password || '',
  };
}

function freePort() {
  return new Promise((resolve, reject) => {
    const probe = net.createServer();
    probe.once('error', reject);
    probe.listen(0, '127.0.0.1', () => {
      const { port: p } = probe.address();
      probe.close(() => resolve(p));
    });
  });
}

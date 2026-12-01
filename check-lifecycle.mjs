import assert from "node:assert/strict";
import { spawn, execFileSync } from "node:child_process";
import { once } from "node:events";
import { mkdtemp, writeFile, rm } from "node:fs/promises";
import { tmpdir } from "node:os";
import { join } from "node:path";
import { createInterface } from "node:readline";
import { fileURLToPath } from "node:url";

const executable = fileURLToPath(new URL("./details-window.exe", import.meta.url));
const directory = await mkdtemp(join(tmpdir(), "relay-lifetime-"));
const children = new Set();
const pause = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

function run(command, args) {
  const child = spawn(command, args, { stdio: ["pipe", "pipe", "pipe"], windowsHide: true });
  children.add(child);
  child.stdin.on("error", () => {});
  child.stderr.resume();
  child.once("exit", () => children.delete(child));
  return child;
}

async function expectExit(child, timeout = 4000) {
  if (child.exitCode !== null || child.signalCode !== null) return;
  let timer;
  try {
    await Promise.race([
      once(child, "exit"),
      new Promise((_, reject) => { timer = setTimeout(() => reject(new Error(`Process ${child.pid} did not exit`)), timeout); }),
    ]);
  } finally { clearTimeout(timer); }
}

async function ready(child, expected = "ready") {
  const output = createInterface({ input: child.stdout });
  let timer;
  try {
    await new Promise((resolve, reject) => {
      timer = setTimeout(() => reject(new Error(`Process ${child.pid} did not become ready`)), 9000);
      output.on("line", (line) => { if (line === expected) resolve(); });
      output.once("close", () => reject(new Error("Output closed before readiness")));
      child.once("error", reject);
    });
  } finally { clearTimeout(timer); output.close(); child.stdout.resume(); }
}

async function panel(parentId = process.pid, profile = "") {
  const child = run(executable, ["light", profile, "test", "--controlled", String(parentId)]);
  await ready(child);
  return child;
}

function pids(parentId) {
  const output = execFileSync("powershell.exe", ["-NoProfile", "-Command",
    `Get-CimInstance Win32_Process -Filter 'ParentProcessId = ${parentId}' | Select-Object -ExpandProperty ProcessId`],
  { encoding: "utf8", windowsHide: true });
  return output.trim().split(/\s+/).filter(Boolean).map(Number);
}

function alive(pid) {
  try { process.kill(pid, 0); return true; } catch { return false; }
}

try {
  const hidden = await panel();
  hidden.stdin.end();
  await expectExit(hidden);
  console.log("PASS: cached hidden window exits on input EOF");

  const profile = join(directory, "profile");
  await import("node:fs/promises").then(({ mkdir }) => mkdir(profile));
  await writeFile(join(profile, "panel.json"), JSON.stringify({ tab: 1, cacheUi: true, opacity: 86 }));
  const web = await panel(process.pid, profile);
  const lease = setInterval(() => web.stdin.write('{"type":"lease"}\n'), 1000);
  web.stdin.write(JSON.stringify({ type: "trigger", togglePin: true, anchor: { left: -5000, top: -5000 } }) + "\n");
  let webChildren = [];
  try {
    for (let count = 0; count < 12 && !webChildren.length; count++) {
      await pause(250);
      webChildren = pids(web.pid);
    }
    assert.ok(webChildren.length, "Usage tab must actually start WebView2");
    web.stdin.end();
    clearInterval(lease);
    await expectExit(web);
    const deadline = Date.now() + 4000;
    while (webChildren.some(alive) && Date.now() < deadline) await pause(100);
    assert.ok(webChildren.every((pid) => !alive(pid)), "WebView2 descendants survived panel shutdown");
    console.log("PASS: pinned usage window and WebView2 exit on input EOF");
  } finally { clearInterval(lease); }

  const parent = run(process.execPath, ["-e", "setInterval(()=>{},1000)"]);
  const orphan = await panel(parent.pid);
  parent.kill();
  await expectExit(parent);
  await expectExit(orphan);
  console.log("PASS: parent death closes window even with input pipe still open");

  const expired = await panel();
  await expectExit(expired, 13000);
  console.log("PASS: expired renderer lease closes cached window");

  const backendUrl = new URL("./backend.mjs", import.meta.url).href;
  const runner = `
    import { registerHooks } from 'node:module';
    import { createInterface } from 'node:readline';
    const stub = 'data:text/javascript,' + encodeURIComponent('export async function readGateway(){return {}}; export function supplierInventory(){return []}; export async function querySupplier(){return {}}; export async function usageCommand(){return {}}');
    registerHooks({resolve(specifier,context,next){return specifier==='./suppliers.mjs'||specifier==='./usage-data.mjs'?{url:stub,shortCircuit:true}:next(specifier,context)}});
    const lines=createInterface({input:process.stdin});
    const api=(await import(${JSON.stringify(backendUrl)})).default();
    await api.openDetails({anchor:{left:-5000,top:-5000},catalog:[]});
    console.log('backend-ready');
    for await(const line of lines){}
  `;
  const backend = run(process.execPath, ["--input-type=module", "-e", runner]);
  await ready(backend, "backend-ready");
  const helpers = pids(backend.pid);
  assert.ok(helpers.length, "Backend should start the real helper executable");
  backend.stdin.end();
  await expectExit(backend);
  const end = Date.now() + 4000;
  while (helpers.some(alive) && Date.now() < end) await pause(100);
  assert.ok(helpers.every((pid) => !alive(pid)), "Backend EOF left a cached helper running");
  console.log("PASS: backend runner input closure releases all helper pipes and exits");
} finally {
  for (const child of children) child.kill();
  await Promise.all([...children].map((child) => expectExit(child).catch(() => {})));
  // WebView2 may release its profile files shortly after its process exits.
  await rm(directory, { recursive: true, force: true, maxRetries: 10, retryDelay: 150 });
}

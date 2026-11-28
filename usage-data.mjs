import { readFile } from "node:fs/promises";
import { homedir } from "node:os";
import { join } from "node:path";
import { readGateway } from "./suppliers.mjs";

const stateDir = process.env.CODEX_PLUS_STATE_DIR || join(homedir(), ".codex-session-delete");
const fields = ["calls", "errors", "inputTokens", "outputTokens", "cachedTokens", "reasoningTokens",
  "durationMs", "timedCalls", "tokenMeteredCalls"];
const counters = () => Object.fromEntries(fields.map((name) => [name, 0]));
function accumulate(target, row) {
  for (const field of fields) target[field] += Number(row[field]) || 0;
}

function dates(range, ending) {
  const count = { today: 1, "7d": 7, "30d": 30 }[range];
  if (!count) return [];
  const last = new Date(`${ending}T12:00:00Z`);
  return Array.from({ length: count }, (_, index) => {
    const date = new Date(last);
    date.setUTCDate(date.getUTCDate() - (count - 1 - index));
    return date.toISOString().slice(0, 10);
  });
}

function priceFor(provider, model) {
  const key = String(model ?? "").replace(/\s*\[[\d.]+[kmg]\]\s*$/i, "").toLowerCase();
  const match = Object.entries(provider?.modelPrices || {}).find(([name]) =>
    name.replace(/\s*\[[\d.]+[kmg]\]\s*$/i, "").toLowerCase() === key);
  return match?.[1] ?? provider?.price;
}

function addCost(costs, price, counts) {
  if (!price || !(price.input || price.cachedInput || price.output)) return;
  const amount = (Math.max(0, counts.inputTokens - counts.cachedTokens) * (price.input || 0)
    + counts.cachedTokens * (price.cachedInput || 0) + counts.outputTokens * (price.output || 0)) / 1e6;
  const currency = price.currency || "USD";
  const existing = costs.find((entry) => entry.currency === currency);
  if (existing) existing.amount += amount;
  else costs.push({ currency, amount });
}

export function summarize(store, gateway, range, ending) {
  const days = store.days || {};
  const keys = Object.keys(days).filter((key) => key <= ending).sort();
  const selected = range === "all" ? keys : dates(range, ending);
  const summary = { status: "ok", totals: counters(), days: [], costs: [], dailyRoutes: [] };
  if (keys.length) summary.observedDateRange = { first: keys[0], last: keys.at(-1) };
  const groups = { byAgent: new Map(), byProvider: new Map(), byModel: new Map() };
  const providers = new Map(gateway.providers?.map((entry) => [entry.relay?.id, entry]));
  for (const date of selected) {
    const day = { date, ...counters() };
    for (const row of days[date] || []) {
      const price = priceFor(providers.get(row.providerId), row.model);
      accumulate(day, row);
      accumulate(summary.totals, row);
      addCost(summary.costs, price, row);
      summary.dailyRoutes.push({ date, ...row });
      for (const [category, key, label] of [
        ["byAgent", row.agent, row.agent], ["byProvider", row.providerId, row.provider],
        ["byModel", row.model, row.model],
      ]) {
        const map = groups[category];
        if (!map.has(key)) map.set(key, { key, label, ...counters(), costs: [] });
        const group = map.get(key);
        accumulate(group, row);
        addCost(group.costs, price, row);
      }
    }
    summary.days.push(day);
  }
  for (const [name, map] of Object.entries(groups))
    summary[name] = [...map.values()].sort((a, b) => b.calls - a.calls);
  if (range === "today") summary.hours = Array.from({ length: 24 }, (_, hour) =>
    ({ hour, ...counters(), ...store.hourly?.[ending]?.[hour] }));
  return summary;
}

function dayNow() {
  const parts = new Intl.DateTimeFormat("en-CA", { year: "numeric", month: "2-digit", day: "2-digit" })
    .formatToParts(new Date());
  const values = Object.fromEntries(parts.map(({ type, value }) => [type, value]));
  return `${values.year}-${values.month}-${values.day}`;
}

async function readUsage() {
  try {
    return JSON.parse(await readFile(join(stateDir, "gateway-usage.json"), "utf8"));
  } catch (error) {
    if (error.code === "ENOENT") return {};
    throw error;
  }
}

let logText = "";
let parsedLogs = [];
async function readLogs() {
  const content = await readFile(join(stateDir, "request-log.jsonl"), "utf8").catch((error) => {
    if (error.code === "ENOENT") return "";
    throw error;
  });
  if (content !== logText) {
    const incremental = content.startsWith(logText) && (!logText || logText.endsWith("\n"));
    const next = incremental ? parsedLogs.slice() : [];
    for (const line of content.slice(incremental ? logText.length : 0).split(/\r?\n/)) {
      if (!line) continue;
      try { next.push(JSON.parse(line)); } catch { /* A writer may not have finished the last record. */ }
    }
    parsedLogs = next;
    logText = content;
  }
  return parsedLogs;
}

async function runningRequests() {
  try {
    const response = await fetch("http://127.0.0.1:57321/proxy-status", {
      method: "POST", body: "{}", signal: AbortSignal.timeout(900),
    });
    if (!response.ok) return [];
    return (await response.json()).requests || [];
  } catch {
    return [];
  }
}

export async function usageCommand(command, args = {}, billing = []) {
  switch (command) {
    case "load_gateway_usage": {
      const range = ["today", "7d", "30d", "all"].includes(args.range) ? args.range : "30d";
      return summarize(await readUsage(), await readGateway(), range, dayNow());
    }
    case "load_gateway_balances":
      return { status: "ok", balances: billing };
    case "load_gateway": {
      const gateway = await readGateway();
      return {
        status: "ok",
        gateway: { providers: [] },
        groups: (gateway.groups || []).map(({ id, name }) => ({ id, name })),
        agents: [],
        pool: gateway.providers.map(({ relay }) => ({ id: relay.id, name: relay.name })),
      };
    }
    case "load_request_logs": {
      const [finished, live, gateway] = await Promise.all([readLogs(), runningRequests(), readGateway()]);
      const providers = new Map(gateway.providers.map((provider) => [provider.relay.id, provider]));
      const ids = new Map(gateway.providers.map(({ relay }) => [relay.name, relay.id]));
      const merged = new Map(live.map((row) => [row.id, {
        ...row, state: "running", timestampMs: row.startedAtMs, relayId: ids.get(row.relayName),
        upstreamModel: row.upstreamModel || "", model: row.model || "", path: "/v1/responses",
      }]));
      for (const row of finished) merged.set(row.id, row);
      const rows = [...merged.values()].filter((row) =>
        (!args.sinceMs || row.startedAtMs >= args.sinceMs) &&
        (!args.agent || row.agent === args.agent) &&
        (!args.relayId || row.relayId === args.relayId) &&
        (!args.relayUnknown || !row.relayId) &&
        (!args.model || row.model === args.model || row.upstreamModel === args.model));
      rows.sort((a, b) => b.startedAtMs - a.startedAtMs);
      const limit = Math.max(1, Math.min(300, Number(args.limit) || 300));
      const entries = rows.slice(0, limit).map((row) => {
        const costs = [];
        if (row.usage) addCost(costs, priceFor(providers.get(row.relayId), row.upstreamModel || row.model),
          { ...counters(), ...row.usage });
        return { ...row, cost: costs[0] };
      });
      return { status: "ok", entries, more: rows.length > limit, oldestMs: rows.at(-1)?.startedAtMs };
    }
    default: throw new Error("Unsupported read-only command");
  }
}

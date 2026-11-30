import { spawn } from "node:child_process";
import { createInterface } from "node:readline";
import { fileURLToPath } from "node:url";
import { readGateway, querySupplier, supplierInventory } from "./suppliers.mjs";
import { usageCommand } from "./usage-data.mjs";
import { readFile } from "node:fs/promises";

export default ({ dataDir } = {}) => {
  let panel;
  let inventory = [];
  let anchor = null;
  const version = readFile(new URL("./codexpp.json", import.meta.url), "utf8").then((text) => JSON.parse(text).version);

  function send(child, message) {
    if (!child.stdin.destroyed && child.exitCode === null) child.stdin.write(`${JSON.stringify(message)}\n`);
  }

  async function sync(child, catalog, current) {
    if (panel?.child !== child) return;
    const revision = ++panel.revision;
    const next = supplierInventory(await readGateway().catch(() => ({})), Array.isArray(catalog) ? catalog : []);
    const signature = JSON.stringify(next);
    if (panel?.child !== child || panel.revision !== revision) return;
    if (panel.signature !== signature) {
      inventory = next;
      panel.signature = signature;
      send(child, { type: "inventory", suppliers: inventory });
    }
    updateCurrent(child, current);
  }

  function updateCurrent(child, current) {
    if (panel?.child !== child) return;
    const match = inventory.find(({ name }) => name === current?.name) ??
      inventory.find(({ id }) => id === current?.id);
    const id = match?.id || "";
    if (panel.current === id) return;
    panel.current = id;
    send(child, { type: "current", supplierId: id });
  }

  async function reply(child, line) {
    let message;
    try { message = JSON.parse(line); } catch { return; }
    if (message?.type === "usage" && Number.isSafeInteger(message.id) && panel?.child === child) {
      let payload;
      try { payload = { id: message.id, result: await usageCommand(message.command, message.args || {}, message.billing) }; }
      catch { payload = { id: message.id, error: "\u65e0\u6cd5\u8bfb\u53d6\u672c\u673a\u7528\u91cf\u6570\u636e\u3002" }; }
      if (panel?.child === child) send(child, { type: "usageResult", resultJson: JSON.stringify(payload) });
      return;
    }
    if (message.type !== "query" || !Number.isSafeInteger(message.request)) return;
    if (panel?.child !== child) return;
    const selected = inventory.find((entry) => entry.queryable && entry.id === message.id && entry.site === message.site);
    const result = selected
      ? await querySupplier(await readGateway().catch(() => ({})), message)
        .catch(() => ({ kind: selected.kind, state: "unavailable" }))
      : { kind: "unknown", state: "unavailable" };
    if (panel?.child === child) send(child, { type: "billing", request: message.request, result });
  }

  return {
    async loadProviderCatalog() {
      return usageCommand("load_gateway");
    },

    async updateCatalog({ catalog, current } = {}) {
      if (!panel || panel.child.exitCode !== null || panel.child.killed) return false;
      await sync(panel.child, catalog, current);
      return true;
    },

    updateCurrent({ current } = {}) {
      if (panel) updateCurrent(panel.child, current);
      return Boolean(panel);
    },

    setAnchorHover({ hovered, anchor: bounds, viewport } = {}) {
      if (hovered === true && bounds && viewport) anchor = { bounds, viewport };
      if (panel) send(panel.child, { type: "anchorHover", hovered: hovered === true, ...(anchor || {}) });
      return Boolean(panel);
    },

    async openDetails({ dark, catalog, current, version: requestedVersion } = {}) {
      if (process.platform !== "win32") throw new Error("This panel requires Windows.");
      if (panel && panel.child.exitCode === null && !panel.child.killed) {
        const existing = panel;
        await existing.ready;
        await sync(existing.child, catalog, current);
        send(existing.child, { type: "activate" });
        return true;
      }

      const panelVersion = requestedVersion || await version;
      const executable = fileURLToPath(new URL(`./details-window-v${panelVersion}.exe`, import.meta.url));
      const child = spawn(executable, [dark === true ? "dark" : "light", dataDir || "", panelVersion], {
        stdio: ["pipe", "pipe", "pipe"],
      });
      child.stdin.on("error", () => {});
      child.stderr.resume();
      const output = createInterface({ input: child.stdout });
      const ready = new Promise((resolve, reject) => {
        const timeout = setTimeout(() => {
          child.kill();
          reject(new Error("Details window did not open."));
        }, 7000);
        child.once("error", (error) => {
          clearTimeout(timeout);
          reject(error);
        });
        child.once("exit", () => {
          clearTimeout(timeout);
          reject(new Error("Details window exited during startup."));
        });
        output.on("line", (line) => {
          if (line !== "ready") return;
          clearTimeout(timeout);
          resolve();
        });
      });
      panel = { child, ready, revision: 0 };
      output.on("line", (line) => { if (line !== "ready") void reply(child, line); });
      child.once("close", () => {
        output.close();
        if (panel?.child === child) panel = undefined;
      });
      await ready;
      if (anchor) send(child, { type: "anchorHover", hovered: true, ...anchor });
      await sync(child, catalog, current);
      return true;
    },
  };
};

codexPlus.extension((ctx) => {
  const id = "codexpp-relay-station";
  const title = "\u4e2d\u8f6c\u7ad9";
  const errorHoldMs = 15_000;
  const labels = {
    requesting: "\u53d1\u9001\u8bf7\u6c42\u4e2d",
    waiting: "\u7b49\u5f85\u56de\u5305\u4e2d",
    generating: "\u6a21\u578b\u751f\u6210\u4e2d",
  };
  const style = document.createElement("style");
  style.setAttribute("data-codex-plus-ext", id);
  style.textContent = `
    #${id}{display:flex;align-items:center;justify-content:flex-start;gap:6px;
      flex:0 1 auto;max-width:100%;min-width:0;height:26px;padding:0 8px;box-sizing:border-box;overflow:hidden;
      border:0;border-radius:5px;background:transparent;cursor:pointer;pointer-events:auto;
      color:#111;font:500 12px/1.4 system-ui,sans-serif;font-variant-numeric:tabular-nums;
      -webkit-app-region:no-drag;user-select:none}
    #${id}[data-placement="menu"]{margin-inline-start:6px}
    :has(> #${id}[data-placement="menu"]) > [role="menubar"]{flex-shrink:0}
    :root[data-theme="dark"] #${id}{color:#f0f0f0}
    #${id}:hover{background:color-mix(in srgb,currentColor 7%,transparent)}
    #${id}:focus-visible{outline:2px solid currentColor;outline-offset:-2px}
    #${id} [data-copy]{display:flex;min-width:0;white-space:nowrap}
    #${id} [data-label]{overflow:hidden;text-overflow:ellipsis;min-width:0}
    #${id} [data-clock]{flex:none;white-space:pre}
    #${id} [data-dot]{flex:none;width:7px;height:7px;border-radius:50%}
    #${id}[data-phase="idle"] [data-dot]{background:#8b8f96}
    #${id}[data-phase="requesting"] [data-dot]{background:#2563eb}
    #${id}[data-phase="waiting"] [data-dot]{background:#e7a600}
    #${id}[data-phase="generating"] [data-dot]{background:#16a34a}
    #${id}[data-phase="error"] [data-dot]{background:#dc2626}
  `;

  const button = document.createElement("button");
  button.id = id;
  button.type = "button";
  button.setAttribute("data-codex-plus-ext", id);
  button.setAttribute("aria-haspopup", "dialog");
  const dot = document.createElement("span");
  dot.dataset.dot = "";
  dot.setAttribute("aria-hidden", "true");
  const copy = document.createElement("span");
  copy.dataset.copy = "";
  const label = document.createElement("span");
  label.dataset.label = "";
  const clock = document.createElement("span");
  clock.dataset.clock = "";
  copy.append(label, clock);
  button.append(dot, copy);
  ctx.listen(button, "click", () => {
    const dark = document.documentElement.dataset.theme === "dark";
    void syncDetails(true, dark).catch(() => {
      if (active) ctx.toast("\u65e0\u6cd5\u6253\u5f00\u4e2d\u8f6c\u7ad9\u60ac\u6d6e\u7a97");
    });
  });

  let slotHost;
  let active = true;
  let detailsOpen = false;
  let detailsProvider = "";
  let detailsModelProviders = new Map();
  let thread = "";
  let model = "";
  let providerHint = "";
  let catalogModel = "";
  let catalogProvider = "";
  let gatewayProviders = new Map();
  let request;
  const progress = new Map();
  let recent = [];
  let closedAt = 0;
  let inFlight = false;
  let catalogAt = 0;
  let providersAt = -Infinity;
  let logsAt = -Infinity;
  let logsInFlight = false;

  function mount() {
    const menu = document.querySelector(
      '[data-app-shell-frame][data-app-shell-application-menu-bar="true"] > div > [role="menubar"]',
    );
    const host = menu?.parentElement || slotHost;
    if (!host?.isConnected) return;
    const placement = menu ? "menu" : "slot";
    if (button.dataset.placement !== placement) button.dataset.placement = placement;
    if (menu) {
      if (menu.nextElementSibling !== button) menu.after(button);
    } else if (button.parentElement !== host) {
      host.append(button);
    }
  }

  ctx.registerSlot({
    slot: "titlebar",
    render({ container }) {
      slotHost = container;
      mount();
      return () => {
        if (slotHost === container) slotHost = null;
        if (button.parentElement === container) button.remove();
      };
    },
  });
  ctx.onScan(mount);

  const normalizeThread = (value) => String(value || "").replace(/^local:/, "").trim();
  const text = (value) => String(value || "").replace(/\s+/g, " ").trim();
  const sameThread = (item) => thread && normalizeThread(item?.threadId) === thread;

  async function syncDetails(open, dark = false) {
    const catalog = await ctx.call("/model-catalog/public", {}, { timeout: 2500 });
    if (!active) return;
    if (!Array.isArray(catalog?.models)) throw new Error("Model catalog unavailable");
    const models = catalog.models.map((id) => {
      const entry = catalog.modelMetadata?.[id];
      return { id, providerId: entry?.codex_plus_group_id, providerName: entry?.codex_plus_group };
    });
    detailsModelProviders = new Map(models.map(({ id, providerId }) => [id, providerId]));
    detailsOpen = await ctx.backend.call(open ? "openDetails" : "updateCatalog", { dark, catalog: models, current: currentSupplier() });
  }

  function currentSupplier() {
    const selectedModel = text(request?.model) || model;
    const slash = selectedModel.indexOf("/");
    return { id: detailsModelProviders.get(selectedModel) || (slash > 0 ? selectedModel.slice(0, slash) : ""),
      name: text(request?.relayName) };
  }

  function updateDetailsProvider() {
    if (!detailsOpen) return;
    const current = currentSupplier();
    const signature = JSON.stringify(current);
    if (signature === detailsProvider) return;
    detailsProvider = signature;
    void ctx.backend.call("updateCurrent", { current }).catch(() => {});
  }

  function setView(phase, value, suffix = "") {
    if (button.dataset.phase !== phase) button.dataset.phase = phase;
    if (label.textContent === value && clock.textContent === suffix) return;
    label.textContent = value;
    clock.textContent = suffix;
    button.title = `${value}${suffix}`;
    button.setAttribute("aria-label", `${title} \u00b7 ${button.title}`);
  }

  function updateProgress(live) {
    const ids = new Set(live.map((item) => item.id));
    for (const id of progress.keys()) {
      if (!ids.has(id)) progress.delete(id);
    }
    const now = Date.now();
    for (const item of live) {
      const previous = progress.get(item.id);
      const attempt = Number(item.attempts) || 0;
      const relay = text(item.relayName);
      const switchedAttempt = previous && previous.attempt !== attempt;
      // The live route gets its relay name immediately before the proxy sends upstream.
      // The older waiting flag can first appear after response headers or during a local queue.
      const explicit = Number(item.upstreamStartedAtMs) || 0;
      const routed = relay && (!previous || relay !== previous.relay);
      const waiting = item.phase === "waiting" && attempt > 0 && Boolean(relay);
      let sentAt = switchedAttempt ? 0 : previous?.sentAt || 0;
      sentAt = explicit || sentAt || (routed || waiting ? now : 0);
      progress.set(item.id, { attempt, relay, sentAt });
    }
  }

  function show() {
    const now = Date.now();
    if (request && sameThread(request)) {
      const firstToken = Number(request.firstTokenMs);
      const sentAt = progress.get(request.id)?.sentAt;
      const phase = request.phase === "generating" ? "generating" : sentAt ? "waiting" : "requesting";
      const fullModel = text(request.model || request.upstreamModel || model);
      const slash = fullModel.indexOf("/");
      const provider = text(request.relayName) || (slash > 0 ? fullModel.slice(0, slash) : "") ||
        providerHint || "\u672a\u77e5\u4f9b\u5e94\u5546";
      const modelName = text(request.upstreamModel) || (slash > 0 ? fullModel.slice(slash + 1) : fullModel);
      const started = Number(request.startedAtMs) || now;
      const phaseStart = phase === "generating" ? started + (firstToken > 0 ? firstToken : 0) : sentAt || now;
      const elapsed = Math.max(0, Math.floor((now - phaseStart) / 1000));
      const suffix = phase === "requesting" ? "" : ` \u00b7 ${elapsed}s`;
      setView(phase, `${labels[phase]}>>>${provider}/${modelName || "\u672a\u77e5\u6a21\u578b"}`, suffix);
      return;
    }
    const completed = recent.find(sameThread);
    if (completed?.success === false && now - closedAt < errorHoldMs) {
      const detail = text(completed.error || completed.attemptDetails?.at(-1)?.error ||
        completed.retryReasons?.at(-1) || (completed.statusCode ? `HTTP ${completed.statusCode}` : ""));
      setView("error", (detail || "\u8bf7\u6c42\u5931\u8d25").slice(0, 500));
      return;
    }
    const slash = model.indexOf("/");
    const providerId = slash > 0 ? model.slice(0, slash) : "";
    const provider = gatewayProviders.get(providerId) || providerHint || providerId || catalogProvider ||
      "\u672a\u77e5\u4f9b\u5e94\u5546";
    const modelName = slash > 0 ? model.slice(slash + 1) : model;
    setView("idle", model ? `${provider}/${modelName}` : "\u672a\u9009\u62e9\u6a21\u578b");
  }

  function readSelection() {
    const currentThread = normalizeThread(ctx.currentSessionId());
    if (currentThread !== thread) {
      thread = currentThread;
      request = null;
      progress.clear();
      recent = [];
      closedAt = 0;
      logsAt = -Infinity;
    }
    const selection = [...document.querySelectorAll("[data-codex-composer-root] [data-model-selection-label]")]
      .find((node) => node.getClientRects().length && !node.closest("[aria-hidden='true']"));
    model = text(selection?.dataset.modelSelectionLabel) || catalogModel;
    providerHint = text(selection?.textContent).match(/[\uFF08(]([^\uFF09)]+)[\uFF09)]\s*$/)?.[1] || "";
  }

  async function pollLogs(currentThread) {
    if (logsInFlight || Date.now() - logsAt < 950) return;
    logsAt = Date.now();
    logsInFlight = true;
    try {
      const logs = await ctx.call("/request-log/recent", { limit: 25 }, { timeout: 2200 });
      if (!active || normalizeThread(ctx.currentSessionId()) !== currentThread || !Array.isArray(logs?.entries)) return;
      const entries = logs.entries.filter((entry) => sameThread(entry) && entry.state !== "running" &&
        entry.state !== "cancelled" && entry.state !== "canceled");
      const completedAt = (entry) => Number(entry.timestampMs) ||
        (Number(entry.startedAtMs || 0) + Number(entry.durationMs || 0));
      entries.sort((a, b) => completedAt(b) - completedAt(a));
      closedAt = entries[0] ? completedAt(entries[0]) : 0;
      recent = entries;
      show();
    } catch {
      // Keep the previous completed request until the next successful read.
    } finally {
      logsInFlight = false;
    }
  }

  async function poll() {
    if (document.hidden || inFlight) return;
    inFlight = true;
    readSelection();
    const polledThread = thread;
    try {
      if ((!model || (!providerHint && !model.includes("/"))) && Date.now() - catalogAt > 5000) {
        catalogAt = Date.now();
        void ctx.call("/model-catalog/public", {}, { timeout: 2000 }).then((catalog) => {
          if (!active) return;
          catalogModel = text(catalog?.model || catalog?.default_model);
          catalogProvider = text(catalog?.provider_name || catalog?.model_provider);
        }).catch(() => {});
      }
      if (model.includes("/") && Date.now() - providersAt >= 30_000) {
        providersAt = Date.now();
        void ctx.call("/provider-prices/public", {}, { timeout: 2000 }).then(({ providers }) => {
          if (!active || !Array.isArray(providers)) return;
          gatewayProviders = new Map(providers.map(({ id, name }) => [id, name]));
          show();
        }).catch(() => {});
      }
      if (!polledThread) return;
      void pollLogs(polledThread);
      const live = await ctx.call("/proxy-status", {}, { timeout: 2200 }).catch(() => null);
      if (!active || normalizeThread(ctx.currentSessionId()) !== polledThread) return;
      const all = live?.requests;
      if (Array.isArray(all)) {
        const matching = all.filter(sameThread).sort((a, b) => b.startedAtMs - a.startedAtMs);
        updateProgress(matching);
        request = matching[0];
      }
    } finally {
      inFlight = false;
      if (active) {
        readSelection();
        show();
        updateDetailsProvider();
      }
    }
  }

  ctx.effect(() => {
    document.head.append(style);
    show();
    mount();
    void poll();
    return () => {
      active = false;
      button.remove();
      style.remove();
    };
  });
  ctx.setInterval(poll, 150);
  ctx.setInterval(() => {
    if (detailsOpen) void syncDetails(false).catch(() => {});
  }, 10_000);
});

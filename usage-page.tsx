import { createRoot } from "react-dom/client";
import { useEffect, useState } from "react";
import { UsageView } from "./src/GatewayUsage";
import { RequestLogScreen } from "./src/RequestLogScreen";
import { onOpenRequestLog, type RequestLogFocus } from "./src/UsageTabs";
import "./src/GatewayPage.css";
import "./src/ManagementPages.css";
import "./src/styles.css";
import "./src/cursor-ui.css";
import "./src/cx-pages-gateway.css";
import "./usage-panel.css";

const host = (window as any).chrome.webview;
const pending = new Map<number, { resolve: (x: unknown) => void; reject: (x: unknown) => void }>();
let sequence = 0;
(window as any).__TAURI_INTERNALS__ = {
  invoke(command: string, args: unknown) {
    const id = ++sequence;
    return new Promise((resolve, reject) => {
      pending.set(id, { resolve, reject });
      host.postMessage({ id, command, args });
      setTimeout(() => {
        if (pending.delete(id)) reject(new Error("Request timed out"));
      }, 10000);
    });
  },
};
host.addEventListener("message", ({ data }: MessageEvent) => {
  const request = pending.get(data?.id);
  if (!request) return;
  pending.delete(data.id);
  if (data.error) request.reject(new Error(data.error));
  else request.resolve(data.result);
});

function App() {
  const [tab, setTab] = useState(location.hash === "#requests" ? "requests" : "usage");
  const [focus, setFocus] = useState<RequestLogFocus>({});
  useEffect(() => {
    const navigate = () => { setTab(location.hash === "#requests" ? "requests" : "usage"); };
    window.addEventListener("hashchange", navigate);
    const unsubscribe = onOpenRequestLog((next) => {
      setFocus(next);
      host.postMessage({ command: "show_requests" });
    });
    const theme = ({ data }: MessageEvent) => {
      if (data?.type === "theme") {
        document.documentElement.classList.toggle("light", !data.dark);
        document.documentElement.classList.toggle("dark", data.dark);
      }
    };
    host.addEventListener("message", theme);
    return () => {
      window.removeEventListener("hashchange", navigate);
      host.removeEventListener("message", theme);
      unsubscribe();
    };
  }, []);
  return <div className="shell relay-shell">
    <div className="relay-usage-toolbar"><div data-topbar-actions /></div>
    {tab === "requests"
      ? <div className="screen request-log-screen"><RequestLogScreen initialFocus={focus} /></div>
      : <UsageView payload={null} busy={null} run={async () => false} notify={async () => {}} />}
  </div>;
}

createRoot(document.getElementById("app")!).render(<App />);

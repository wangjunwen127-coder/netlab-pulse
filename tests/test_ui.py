"""Local-only WebView host regression test. Run with py -3.12 -X utf8 netlab-ui-test.py"""
from contextlib import contextmanager
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import sys
import threading
from urllib.parse import urlparse

from playwright.sync_api import sync_playwright, Error

ROOT = Path(__file__).resolve().parents[1]
SOURCE = ROOT / "index.html"
DEST = Path(os.environ["TEMP"]) / "netlab-tests"
SIZES = [(1080, 736), (800, 580), (420, 780)]
TABS = ("home", "nodes", "logs", "settings")
BRIDGE = r"""(() => {
  const listeners = new Set(), calls = [];
  const host = {
    postMessage: (msg) => calls.push(structuredClone(msg)),
    addEventListener: (name, fn) => {if (name === 'message') listeners.add(fn)},
    removeEventListener: (name, fn) => {if (name === 'message') listeners.delete(fn)}
  };
  if (!window.chrome) window.chrome = {};
  Object.defineProperty(window.chrome, 'webview', {value: host, configurable: true});
  window.__testHost = {calls, send(data) {
    for (const fn of listeners) fn({data});
    return listeners.size;
  }};
})()"""

class LocalApp(BaseHTTPRequestHandler):
    def do_GET(self):
        path = urlparse(self.path).path
        if path in ("/", "/index.html"):
            payload = SOURCE.read_bytes()
            self.send_response(200)
            self.send_header("Content-Type", "text/html; charset=utf-8")
            self.send_header("Content-Length", str(len(payload)))
            self.send_header("Cache-Control", "no-store")
            self.end_headers()
            self.wfile.write(payload)
        elif path == "/Aurora.png":
            self.send_response(200)
            self.send_header("Content-Type","image/png")
            self.end_headers()
            self.wfile.write((ROOT/"Aurora.png").read_bytes())
        elif path == "/favicon.ico":
            self.send_response(204)
            self.end_headers()
        else:
            self.send_error(404)
    def log_message(self, fmt, *args):
        pass

@contextmanager
def serve():
    with ThreadingHTTPServer(("127.0.0.1", 0), LocalApp) as server:
        thread = threading.Thread(target=server.serve_forever, daemon=True)
        thread.start()
        try:
            yield "http://127.0.0.1:%d/" % server.server_port
        finally:
            server.shutdown()
            thread.join()

def mocked(lang, online):
    names = ["🇭🇰 Hong Kong • 香港高速游戏 / " + "UltraLongNodeName" * 7 + " 01",
             "🇯🇵 Tokyo 東京 • Sakura8", "新加坡 Singapore • North", "Node <b>text</b> & \"test\""]
    names.extend("TW / 低延迟节点 %02d" % i for i in range(5, 20))
    nodes = [dict(name=name, delay=[43, 62, 0, 319][i % 4],
                  type=["Vless", "Trojan", "Shadowsocks"][i % 3],
                  udp=(i != 3), alive=(i != 2)) for i, name in enumerate(names)]
    return {
        "kind": "state",
        "state": dict(online=online, mode="tun" if online else "",
                      version="v1.19.34" if online else "", node=names[0] if online else "",
                      nodes=nodes if online else [], group="URLTest", fixed="",
                      warp="off" if online else "unknown", accelerators=[],
                      uploadTotal=1010101, downloadTotal=50505050),
        "prefs": dict(style=0, pal=4, lang=lang, auto=True, motion=True, mode=""),
        "logs": ["12-19 21:55:51 Tray started",
                 "12-19 21:55:55 node -> " + names[0],
                 "12-19 21:56:11 Checked 19 nodes, 中文日志，<strong>text</strong>"]
    }

LAYOUT = """() => {
  const issues = [], w=innerWidth, h=innerHeight;
  const root=document.documentElement;
  if (root.scrollWidth>w+1 || root.scrollHeight>h+1) issues.push('document '+root.scrollWidth+'x'+root.scrollHeight);
  for (const el of document.querySelectorAll('#nav, #nav [role=tab],section:not([hidden]), #nodeList, #search, main')) {
    const r=el.getBoundingClientRect();
    if (r.width<1 || r.height<1) continue;
    const key=el.id || el.tagName+' '+el.textContent.trim().slice(0,22);
    if(r.left<-2 || r.right>w+2) issues.push(key+' extends horizontally '+Math.round(r.left)+'..'+Math.round(r.right));
    if(el.closest('#nav') && (r.top<-2 || r.bottom>h+2)) issues.push(key+' off-screen');
    if(el.scrollWidth>el.clientWidth+2 && el.clientWidth>0) issues.push(key+' horizontal overflow '+(el.scrollWidth-el.clientWidth));
  }
  return issues;
}"""

def run_case(browser, url, lang, width, height, failed, report):
    tag = "%s-%dx%d" % (lang, width, height)
    print("Testing", tag, flush=True)
    context = browser.new_context(viewport=dict(width=width, height=height), locale="zh-CN" if lang=="zh" else "en-US",
                                  service_workers="block")
    page = context.new_page()
    page.set_default_timeout(2200)
    errors = []
    def problem(message):
        errors.append(message)
        print("  FAIL", tag, message, flush=True)
    def route(request):
        if request.request.url.startswith(url):
            request.continue_()
        else:
            problem("Blocked nonlocal request to " + str(urlparse(request.request.url).hostname))
            request.abort()
    context.route("**/*", route)
    page.on("pageerror", lambda exc: problem("JS: " + str(exc)))
    page.on("console", lambda msg: problem("console: " + msg.text) if msg.type=="error" else None)
    page.add_init_script(BRIDGE)
    tabs = page.locator('#nav [role="tab"]')
    def inject(online):
        count = page.evaluate("d => window.__testHost.send(d)", mocked(lang, online))
        if not count:
            problem("No message listener")
        page.wait_for_timeout(160)
    def snapshot(label):
        page.wait_for_timeout(390)
        for issue in page.evaluate(LAYOUT):
            problem(label+" — "+issue)
        page.screenshot(path=str(DEST / (tag+"-"+label+".png")))
    def check_tab(index, action):
        page.wait_for_timeout(100)
        result = page.evaluate("""ids => ({
          selected: [...document.querySelectorAll('#nav [role=tab]')].map((e,i) => e.getAttribute('aria-selected')==='true'?i:-1).filter(i=>i>=0),
          shown: ids.filter(id=>{const el=document.getElementById(id);return el && !el.hidden && el.getClientRects().length>0})
        })""", list(TABS))
        if result != {"selected":[index], "shown":[TABS[index]]}:
            problem("%s expected %s, got %s" % (action, TABS[index], result))
    def click_tab(i):
        tabs.nth(i).click()
        check_tab(i,"click")
    try:
        page.goto(url+"index.html",wait_until="load")
        if tabs.count()!=4:
            problem("Expected four tabs, found %s" % tabs.count())
            snapshot("startup")
            return
        inject(True)
        check_tab(0,"initial")
        def feed(d,u):
            page.evaluate("([down,up])=>window.__testHost.send({kind:'trace',down,up})",[d,u])
            page.wait_for_timeout(155)
        for pair in [(10000,1200),(6600,25000),(23200,5440),(290,0),(32768,4096)]:
            feed(*pair)
        if page.locator("#down").inner_text()!="32.0" or page.locator("#up").inner_text()!="4.00":
            problem("Invalid Signal Trace readings")
        snapshot("home")
        page.locator("#expand").click()
        page.locator("#traceModal [data-period='30']").click()
        if page.evaluate("window.__testHost.calls.at(-1).value")!="30":
            problem("Trace period selection failed")
        page.locator("#chart").hover()
        page.wait_for_timeout(180)
        if not page.locator("#cursorReadout").is_visible():
            problem("No trace crosshair details")
        snapshot("trace")
        page.keyboard.press("Escape")
        page.wait_for_timeout(120)
        if not page.locator("#dashboard canvas").is_visible():
            problem("Failed to restore dashboard after zoom")
        page.evaluate("window.__testHost.send({kind:'traceGap'})")
        if page.locator("#down").inner_text()!="—":
            problem("Stale traffic after stream failure")
        feed(0,0)
        if page.locator("#down").inner_text()!="0":
            problem("No zero-rate after reconnect")
        tabs.first.focus()
        page.keyboard.press("ArrowRight")
        check_tab(1,"ArrowRight")
        if not page.locator("#nodes").is_visible():
            click_tab(1)
        snapshot("nodes")
        search, node_list = page.locator("#search"), page.locator("#nodeList")
        def verify_filter(query, contains, excludes):
            search.fill(query)
            page.wait_for_timeout(300)
            visible = node_list.inner_text().lower()
            if any(v.lower() not in visible for v in contains) or any(v.lower() in visible for v in excludes):
                problem("Unexpected node results for %r, first 100 chars %s" % (query, visible[:100]))
        verify_filter("sAkUrA8",["Sakura8"],["Singapore","UltraLongNodeName"])
        verify_filter("zzzzz_nonexistent",[],["Sakura8","Singapore"])
        verify_filter("",["Sakura8","Singapore"],[])
        if node_list.locator("b").all_text_contents().count("text"):
            problem("Node HTML is being interpreted")
        page.locator("#nodeList .select").nth(1).click()
        page.locator("#modalButtons button").last.click()
        if page.evaluate("window.__testHost.calls.at(-1).value") != mocked(lang,True)["state"]["nodes"][1]["name"]:
            problem("Pin action did not preserve Unicode node name")
        page.locator("#nodeList .node-delay").nth(1).click()
        if page.evaluate("window.__testHost.calls.at(-1).action") != "test":
            problem("Missing delay action")
        for i in (2,3):
            click_tab(i)
            snapshot(TABS[i])
        page.locator("#palettes button").nth(2).click()
        page.locator("#styles button").nth(1).click()
        page.locator("#setLanguage").click()
        page.locator("#motion").click()
        page.locator("#auto").click()
        if page.evaluate("window.__testHost.calls.slice(-5).map(x=>x.action)") != ["pal","style","lang","motion","auto"]:
            problem("Settings bridge messages")
        a,b = tabs.nth(3).bounding_box(), tabs.nth(0).bounding_box()
        if a and b:
            x,y = a["x"]+a["width"]/2, a["y"]+a["height"]/2
            page.mouse.move(x, y)
            page.mouse.down()
            page.mouse.move(b["x"]+b["width"]/2,b["y"]+b["height"]/2,steps=17)
            page.mouse.up()
            page.wait_for_timeout(240)
            check_tab(0,"drag settings to home")
        else:
            problem("Cannot locate tabs for drag")
        if not page.locator("#home").is_visible():
            click_tab(0)
        page.locator("#mode").click()
        page.locator("#modalButtons button").last.click()
        if page.evaluate("window.__testHost.calls.at(-1).value") != "proxy":
            problem("Manual mode did not send proxy request")
        page.locator("#restart").click()
        page.locator("#modalButtons button").first.click()
        if page.evaluate("window.__testHost.calls.at(-1).action") == "restart":
            problem("Restart fired when cancelled")
        page.locator("#details").click()
        page.keyboard.press("Escape")
        inject(False)
        snapshot("offline")
        if "UltraLongNodeName" in page.locator("#home").inner_text():
            problem("Offline view retains active node")
        click_tab(1)
        snapshot("offline-nodes")
        if "Sakura8" in node_list.inner_text():
            problem("Offline list retains stale node")
        inject(True)
        if "Sakura8" not in node_list.inner_text():
            problem("List did not recover")
    except Exception as exc:
        problem("%s: %s" % (type(exc).__name__,exc))
        try:
            page.screenshot(path=str(DEST/(tag+"-failure.png")))
        except Error:
            pass
    finally:
        try:
            calls=page.evaluate("window.__testHost.calls.map(x=>x.action)")
        except Error:
            calls=[]
        context.close()
        report[tag] = dict(errors=errors,actions=calls)
        if errors:
            failed.append(tag)

def main():
    DEST.mkdir(parents=True, exist_ok=True)
    if not SOURCE.is_file():
        sys.exit("Waiting for " + str(SOURCE))
    failed, report = [], {}
    with serve() as url, sync_playwright() as pw:
        browser=pw.chromium.launch(channel="msedge",headless=True,args=["--disable-background-networking"])
        try:
            for width,height in SIZES:
                for lang in ("zh","en"):
                    run_case(browser,url,lang,width,height,failed,report)
        finally:
            browser.close()
    (DEST/"report.json").write_text(json.dumps(report,indent=2,ensure_ascii=False),encoding="utf-8")
    print("Screenshots and report:",DEST)
    print("Failed: %d / %d" % (len(failed),len(report)))
    return int(bool(failed))

if __name__=="__main__":
    sys.exit(main())

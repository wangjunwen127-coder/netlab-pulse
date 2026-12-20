using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.InteropServices;
using System.Reflection;
using System.Web.Script.Serialization;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
[assembly:System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8")]
[assembly:AssemblyTitle("Roblox 加速器 · Signal Trace")]
[assembly:AssemblyProduct("NetLab Roblox 加速器 · 预览版 v0.2.1")]
[assembly:AssemblyVersion("0.2.1.0")]
[assembly:AssemblyFileVersion("0.2.1.0")]
[assembly:AssemblyInformationalVersion("0.2.1-preview")]

internal sealed class Preferences
{
    public string lang { get; set; }
    public int style { get; set; }
    public int pal { get; set; }
    public bool auto { get; set; }
    public bool motion { get; set; }
    public int range { get; set; }
    public string mode { get; set; }
    public Preferences() { lang = "zh"; style = 0; pal = 4; auto = !Program.Bundled; motion = true; mode = ""; }
    public void Validate() {
        if (range!=15 && range!=30 && range!=60) range=15;
        if (lang != "en") lang = "zh";
        if (pal < 0 || pal > 5) pal = 4;
        if (style < 0 || style > 3) style = 0;
        if (auto || (mode != "tun" && mode != "proxy")) mode = "";
    }
}
internal static class Program
{
    internal static readonly string Bin = AppDomain.CurrentDomain.BaseDirectory;
    internal static readonly string PrivateCore=Path.Combine(Bin,"core","mihomo.exe");
    internal static readonly bool Bundled=Directory.Exists(Path.Combine(Bin,"core"));
    internal static string Root = Bundled ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NetLab","Personal") : ResolveRoot();
    // Only the portable folder, the current user's NetLab profile or the
    // original project can be used. No path comes from the web view or a link file.
    static string ResolveRoot() {
        var userCore=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NetLab","Core");
        foreach(var folder in new[] {Bin,@"D:\netlab",userCore}) {
            if(ValidProfile(folder)) return folder;
        }
        return userCore;
    }
    static bool ValidProfile(string folder) {
        if(!Directory.Exists(folder)) return false;
        try {
            if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0) return false;
            foreach(string name in new[]{"mihomo.exe","config-tun2.yaml","config-proxy.yaml"}) {
                var path=Path.Combine(folder,name);
                if(!File.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) return false;
            }
            return true;
        } catch(IOException) {return false;} catch(UnauthorizedAccessException){return false;}
    }
    internal static string Config {get{return Path.Combine(Root, "theme.json");}}
    internal static string LogFile {get{return Path.Combine(Root, "tray.log");}}
    internal static bool HasCore { get { return Bundled?File.Exists(PrivateCore):ValidProfile(Root); } }
    internal static bool IsLocalData(string path) {
        return !File.Exists(path) || (File.GetAttributes(path)&FileAttributes.ReparsePoint)==0;
    }
    internal static readonly string ShowEvent = @"Local\NetLab.Roblox.Show.2"+(Bundled?".Full":"");
    internal static bool Verify, Resume, ShowTrace;
    internal static string Page;
    internal static readonly JavaScriptSerializer Json = new JavaScriptSerializer {MaxJsonLength=8388608};
    static readonly object fileLock = new object();
    internal static string[] Tail(string file) {
        try {
            if(!IsLocalData(file)) return new string[0];
            using(var f = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) {
                bool split = f.Length > 65536;
                if (split) f.Seek(-65536, SeekOrigin.End);
                using(var sr = new StreamReader(f, Encoding.UTF8)) {
                    if (split) sr.ReadLine();
                    var lines = sr.ReadToEnd().Split(new[]{'\n','\r'}, StringSplitOptions.RemoveEmptyEntries);
                    return lines.Skip(Math.Max(0, lines.Length-160)).ToArray();
                }
            }
        } catch { return new string[0]; }
    }
    internal static void Log(string text) {
        try {
            lock(fileLock) {
                var file = Verify ? Path.Combine(Root,"verify.log") : LogFile;
                if(!IsLocalData(file)) return;
                if (File.Exists(file) && new FileInfo(file).Length > 512*1024)
                    File.WriteAllLines(file, Tail(file), Encoding.UTF8);
                File.AppendAllText(file, DateTime.Now.ToString("MM-dd HH:mm:ss ") + text.Replace('\n',' ').Replace('\r',' ') + Environment.NewLine, Encoding.UTF8);
            }
        } catch (IOException) {} catch (UnauthorizedAccessException) {}
    }
    internal static Preferences Load() {
        try {
            if(!IsLocalData(Config)) throw new IOException("Invalid preference file");
            if(!File.Exists(Config)){var fresh=new Preferences();fresh.Validate();return fresh;}
            var p = Json.Deserialize<Preferences>(File.ReadAllText(Config, Encoding.UTF8));
            p.Validate(); return p;
        } catch (Exception ex) { Log("Settings: " + ex.Message); var p=new Preferences();p.Validate();return p; }
    }
    internal static void Save(Preferences prefs) {
        if (Verify) return;
        if(!IsLocalData(Config)) throw new IOException("Invalid preference file");
        prefs.Validate();
        string tmp = Config+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(tmp,Json.Serialize(prefs),Encoding.UTF8);
            if (File.Exists(Config)) File.Replace(tmp,Config,null);
            else File.Move(tmp,Config);
        } finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    [STAThread]
    static int Main(string[] args) {
        Verify = args.Contains("--verify");
        Resume = Bundled && !Verify && args.Contains("--resume");
        ShowTrace = Bundled && !Verify && args.Contains("--show-trace");
        Page = (args.FirstOrDefault(x=>x.StartsWith("--page=")) ?? "--page=home").Substring(7);
        bool boot = args.Contains("--boot");
        try {
            if(Bundled && Verify)Root=Path.Combine(Bin,"preview-check");
            if(Bundled && boot)return 2;
            if(!HasCore && boot) return 2;
            if(!HasCore||Bundled) Directory.CreateDirectory(Root);
            if (boot) {
                if(!IsLocalData(Path.Combine(Root,"boot.log"))) return 3;
                var eng = new Engine(Root,s=> {
                    try { File.AppendAllText(Path.Combine(Root,"boot.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + s + Environment.NewLine,Encoding.UTF8); }
                    catch (IOException) { Log(s); }
                });
                eng.PreferredMode = Load().mode;
                eng.Boot(); return 0;
            }
            bool first;
            using (var mutex = new Mutex(true, Verify ? @"Local\NetLab.Roblox.Verify.2" : @"Local\NetLab.Roblox.Tray.2"+(Bundled?".Full":""), out first)) {
                if (!first) {
                    if (!Verify && !args.Contains("--tray")) {
                        using(var signal = EventWaitHandle.OpenExisting(ShowEvent)) signal.Set();
                    }
                    return 0;
                }
                using(var installed = !Verify && File.Exists(Path.Combine(Bin,"NetLab-Preview.txt")) ?
                    new Mutex(false,@"Local\NetLab.Roblox.Installed.01") : null) {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.ThreadException += (o,e) => Log("UI error: "+e.Exception);
                using (var window = new ConsoleWindow()) {
                    window.Start(!args.Contains("--tray") || Verify);
                    Application.Run();
                }
                GC.KeepAlive(mutex);
                }
            }
            return Environment.ExitCode;
        } catch (Exception ex) {
            Log(ex.ToString());
            if (!Verify && !boot) MessageBox.Show(ex.Message, "Roblox · NetLab", MessageBoxButtons.OK,MessageBoxIcon.Error);
            return 1;
        }
    }
}

internal sealed class ConsoleWindow : Form
{
    const string Origin = "https://netlab.invalid/";
    readonly Engine engine = new Engine(Program.Root,Program.Log,Program.Bundled?Program.PrivateCore:null);
    readonly Preferences prefs = Program.Load();
    readonly NotifyIcon tray = new NotifyIcon();
    readonly ContextMenuStrip menu = new ContextMenuStrip();
    readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
    readonly System.Windows.Forms.Timer wake = new System.Windows.Forms.Timer();
    readonly EventWaitHandle showSignal = new EventWaitHandle(false,EventResetMode.AutoReset,Program.Verify ? Program.ShowEvent+".test" : Program.ShowEvent);
    readonly Icon ok = LoadIcon("ok"), bad = LoadIcon("bad"), wait = LoadIcon("wait");
    Dictionary<string,object> state = new Dictionary<string,object>();
    WebView2 web;
    bool exiting, ready, busy, initialized, userAction, legacy;
    string pendingPage = Program.Page;
    DateTime lastGuard = DateTime.MinValue;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr FindWindow(string cls,string title);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr window,out int pid);
    // The former tray keeps its main window alive even when it is hidden.
    // Don't let two controllers write system settings in the same session.
    static bool LegacyTray() {
        IntPtr old=FindWindow(null,"Roblox Console");
        int pid;
        if(old==IntPtr.Zero || GetWindowThreadProcessId(old,out pid)==0) return false;
        try {
            using(var process=System.Diagnostics.Process.GetProcessById(pid))
                return string.Equals(process.ProcessName,"powershell",StringComparison.OrdinalIgnoreCase);
        } catch(ArgumentException) { return false; }
    }
    string LegacyNote() {
        return T("请从旧版托盘菜单退出以接管网络设置","Exit the old tray to manage network settings");
    }
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd,int msg,IntPtr wp, IntPtr lp);
    static Icon LoadIcon(string name) {
        try { return new Icon(Path.Combine(Program.Bin,"icon-"+name+".ico"),SystemInformation.SmallIconSize); }
        catch { return (Icon)SystemIcons.Application.Clone(); }
    }
    string T(string zh,string en) { return prefs.lang=="en" ? en : zh; }
    string Get(string key) { object v; return state.TryGetValue(key,out v) ? Convert.ToString(v) : ""; }
    bool Online { get { return Get("online")=="True"; } }
    public ConsoleWindow() {
        Text="Roblox 加速器 · NetLab 预览版 v0.2.1";
        FormBorderStyle=FormBorderStyle.None;
        BackColor=Color.FromArgb(11,13,27);
        Icon=ok;
        AutoScaleMode=AutoScaleMode.None;
        StartPosition=FormStartPosition.Manual;
        var area=Screen.FromPoint(Cursor.Position).WorkingArea;
        MaximizedBounds=area;
        float dpi;
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) dpi=g.DpiX/96f;
        Size=new Size(Math.Min(area.Width,(int)(1080*dpi)),Math.Min(area.Height,(int)(736*dpi)));
        Location=new Point(area.Left+(area.Width-Width)/2,area.Top+(area.Height-Height)/2);
        MinimumSize=new Size(Math.Min(Width,(int)(760*dpi)),Math.Min(Height,(int)(540*dpi)));
        int rounded=2;
        try { DwmSetWindowAttribute(Handle,33,ref rounded,4); } catch (DllNotFoundException) {}
        tray.Icon=wait;
        tray.Text="Roblox · NetLab";
        tray.ContextMenuStrip=menu;
        tray.DoubleClick+=(s,e)=>Present("");
        menu.Opening+=(s,e)=>BuildMenu();
        BuildMenu();
        FormClosing+=(s,e)=>{
            if (!exiting && e.CloseReason==CloseReason.UserClosing) { e.Cancel=true; Hide(); }
        };
        VisibleChanged+=(s,e)=>{tick.Interval=Visible && WindowState!=FormWindowState.Minimized ? 3000 : 8000; TrackTraffic();};
        Resize+=(s,e)=>{
            tick.Interval=Visible && WindowState!=FormWindowState.Minimized ? 3000 : 8000;
            TrackTraffic();
            Send(new{kind="window",max=WindowState==FormWindowState.Maximized});
        };
        tick.Tick+=(s,e)=>Run("refresh","");
        wake.Interval=350;
        wake.Tick+=(s,e)=>{ if(showSignal.WaitOne(0)) Present(""); };
    }
    protected override CreateParams CreateParams {
        get { var p=base.CreateParams; p.Style |= 0x20000; return p; }
    }
    void BuildMenu() {
        while(menu.Items.Count>0) menu.Items[0].Dispose();
        menu.Items.Add(Online ? "Roblox  ·  "+Get("mode").ToUpperInvariant()+"  ·  "+Get("node").Replace("&","&&") : T("Roblox · 未连接","Roblox · Offline")).Enabled=false;
        menu.Items.Add(T("打开加速器","Show window"),null,(s,e)=>Present("home"));
        menu.Items.Add(T("切换节点","Switch node"),null,(s,e)=>Present("nodes"));
        menu.Items.Add(T("运行日志","Activity log"),null,(s,e)=>Present("logs"));
        menu.Items.Add(T("外观与设置","Appearance & settings"),null,(s,e)=>Present("settings"));
        menu.Items.Add(new ToolStripSeparator());
        var co=new ToolStripMenuItem(T("自动共存","Auto coexistence")) {Checked=prefs.auto,Enabled=!busy && !legacy};
        co.Click+=(s,e)=>Run("auto",prefs.auto?"0":"1");
        menu.Items.Add(co);
        menu.Items.Add(T("重启代理","Restart proxy"),null,(s,e)=>{ Present("home"); if(ready) Send(new{kind="restartPrompt"}); else restartPending=true; }).Enabled=!busy && !legacy;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Program.Bundled?T("退出并停止独立内核","Exit and stop bundled core"):T("退出托盘（内核继续运行）","Exit tray, keep core running"),null,(s,e)=>Quit());
    }
    void Quit() {
        if (userAction) { Present(""); Toast(T("操作正在进行，请稍后退出。","Wait for the current action to finish."),true); return; }
        exiting=true; watching=false; tick.Stop(); wake.Stop();
        tray.Visible=false;
        Program.Log("NetLab · tray exit");
        Application.ExitThread();
    }
    protected override void Dispose(bool disposing) {
        if(disposing) {
            watching=false; if(Program.Bundled)engine.Shutdown();
            tick.Dispose(); wake.Dispose(); showSignal.Dispose();
            tray.Dispose(); menu.Dispose(); ok.Dispose(); bad.Dispose(); wait.Dispose();
        }
        base.Dispose(disposing);
    }
    internal void Start(bool show) {
        legacy=!Program.Verify && !Program.Bundled && LegacyTray();
        tray.Visible=!Program.Verify && !legacy;
        Program.Log("NetLab · C# tray start");
        if(show) Present("");
        if(!Program.Verify) { tick.Interval=show?3000:8000; tick.Start(); wake.Start(); }
        Run("refresh","");
    }
    async void Present(string page) {
        if(page!="") pendingPage=page;
        if(!Visible) Show();
        if(WindowState==FormWindowState.Minimized) WindowState=FormWindowState.Normal;
        Activate();
        if (ready) { SendPage(); Run("refresh",""); return; }
        if (web!=null) return;
        try {
            web=new WebView2 { Dock=DockStyle.Fill, DefaultBackgroundColor=BackColor };
            Controls.Add(web);
            string profile=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NetLab",Program.Verify?"Check":Program.Bundled?"WebView2Full":"WebView2");
            var env=await CoreWebView2Environment.CreateAsync(null,profile);
            if(exiting) return;
            await web.EnsureCoreWebView2Async(env);
            var core=web.CoreWebView2;
            core.Settings.AreDefaultContextMenusEnabled=false;
            core.Settings.AreDevToolsEnabled=false;
            core.Settings.AreBrowserAcceleratorKeysEnabled=false;
            core.Settings.AreHostObjectsAllowed=false;
            core.Settings.IsStatusBarEnabled=false;
            core.Settings.IsZoomControlEnabled=false;
            core.Settings.IsPinchZoomEnabled=false;
            core.Settings.IsGeneralAutofillEnabled=false;
            core.Settings.IsPasswordAutosaveEnabled=false;
            core.NavigationStarting+=(s,e)=>{ if (e.Uri!=Origin) e.Cancel=true; };
            core.NewWindowRequested+=(s,e)=>e.Handled=true;
            core.PermissionRequested+=(s,e)=>e.State=CoreWebView2PermissionState.Deny;
            core.DownloadStarting+=(s,e)=>e.Cancel=true;
            core.AddWebResourceRequestedFilter("*",CoreWebView2WebResourceContext.All);
            core.WebResourceRequested+=(s,e)=>{
                string url=e.Request.Uri;
                string file=url==Origin?"index.html":url==Origin+"Aurora.png"?"Aurora.png":"";
                var data=file==""?null:Assembly.GetExecutingAssembly().GetManifestResourceStream(file);
                string mime=file=="index.html"?"text/html; charset=utf-8":"image/png";
                e.Response=env.CreateWebResourceResponse(data,data==null?404:200,data==null?"Missing":"OK","Content-Type: "+mime+"\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
            };
            core.WebMessageReceived+=(s,e)=>{
                if(e.Source!=Origin) return;
                try {
                    var m=Program.Json.Deserialize<Dictionary<string,object>>(e.WebMessageAsJson);
                    string cmd=Convert.ToString(m["action"]), val=m.ContainsKey("value")?Convert.ToString(m["value"]):"";
                    if(val.Length>(cmd=="copy"?65536:cmd=="paste"?1200000:cmd=="subscribe"?4096:2048)) {Toast(T("内容过长","Content too long"),true);return;}
                    HandleCommand(cmd,val);
                } catch(Exception ex) { Program.Log("Bridge: "+ex.Message); Toast(ex.Message,true); }
            };
            core.ProcessFailed+=(s,e)=>{
                if(exiting || web==null) return;
                if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited) {ready=false;core.Reload();}
                if(e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited) {
                    ready=false; web.Dispose(); web=null; Hide(); Program.Log("WebView2 stopped. Reopen from tray.");
                }
            };
            core.Navigate(Origin);
        } catch (Exception ex) {
            Program.Log(ex.ToString());
            if(Program.Verify) {Environment.ExitCode=1;Quit();return;}
            if(web!=null) web.Dispose(); web=null;
            MessageBox.Show(this,T("界面加载失败。请检查 Microsoft Edge WebView2 运行时。\n","Check Microsoft Edge WebView2 Runtime.\n")+ex.Message,Text);
            Hide();
        }
    }
    void Send(object message) {
        if (!ready || web==null || web.IsDisposed || exiting) return;
        try { web.CoreWebView2.PostWebMessageAsJson(Program.Json.Serialize(message)); }
        catch (Exception ex) { Program.Log("Send: "+ex.Message); }
    }
    void SendPage() {
        if(!ready || pendingPage=="") return;
        Send(new{kind="page",page=pendingPage}); pendingPage="";
        if(Program.ShowTrace) { Program.ShowTrace=false; Send(new{kind="openTrace"}); }
    }
    void Sync() {
        TrackTraffic();
        if (ready) Send(new{kind="state",state=state,prefs=prefs,logs=Program.Tail(Program.LogFile),boot=Program.Tail(Path.Combine(Program.Root,"boot.log")),busy=userAction,unbound=!Program.HasCore});
    }
    volatile bool watching;
    bool streaming;
    async void TrackTraffic() {
        watching=!exiting && ready && Visible && WindowState!=FormWindowState.Minimized && Online;
        if (!watching || streaming) return;
        streaming=true;
        try {
            await Task.Run(()=>engine.Trace(()=>watching,(down,up)=>{
                if(watching) BeginInvoke((Action)(()=>{if(watching)Send(new{kind="trace",down=down,up=up});}));
            }));
        } catch(Exception) {
            if(watching) Send(new{kind="traceGap"});
        } finally {streaming=false;}
    }
    void Toast(string message,bool error) {
        Send(new{kind="toast",text=message,error=error});
        if(error && !Visible && !Program.Verify) tray.ShowBalloonTip(3500,Text,message,ToolTipIcon.Warning);
    }
    bool restartPending;
    void HandleCommand(string cmd,string v) {
        if(cmd=="ready") {
            ready=true; Sync(); SendPage();
            if(restartPending) {Send(new{kind="restartPrompt"});restartPending=false;}
            if(Program.Verify) CaptureViews();
            return;
        }
        if(cmd=="error") { Program.Log("Web: "+v); return; }
        if(Program.Verify) return;
        switch(cmd) {
            case "hide": if(legacy) WindowState=FormWindowState.Minimized; else Hide(); return;
            case "min": WindowState=FormWindowState.Minimized; return;
            case "max":
                MaximizedBounds=Screen.FromControl(this).WorkingArea;
                WindowState=WindowState==FormWindowState.Maximized?FormWindowState.Normal:FormWindowState.Maximized; return;
            case "drag":
                if(WindowState==FormWindowState.Normal) { ReleaseCapture(); SendMessage(Handle,0xA1,new IntPtr(2),IntPtr.Zero); }
                return;
            case "feedback":
                const string feedbackUrl="https://github.com/wangjunwen127-coder/netlab-feedback/issues/new/choose";
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(feedbackUrl){UseShellExecute=true}); }
                catch { try { Clipboard.SetText(feedbackUrl); Toast(T("浏览器无法打开，已复制反馈链接","Link copied. Open it in a browser."),false); } catch { Toast(feedbackUrl,true); } }
                return;
            case "copy":
                try {Clipboard.SetText(v); Toast(T("已复制","Copied"),false);}
                catch { Toast(T("剪贴板暂不可用","Clipboard unavailable"),true); }
                return;
            case "style": case "pal": case "motion": case "lang": case "range":
                int i;
                if(cmd=="range" && int.TryParse(v,out i)) prefs.range=i;
                if(cmd=="lang") prefs.lang=v;
                if(cmd=="motion") prefs.motion=v=="1";
                if(cmd=="style" && int.TryParse(v,out i)) prefs.style=i;
                if(cmd=="pal" && int.TryParse(v,out i)) prefs.pal=i;
                Save(); Sync(); return;
            case "providerFile":
                if(!Program.Bundled || userAction)return;
                using(var chooser=new OpenFileDialog {Title=T("导入节点文件","Import node file"),Filter="Nodes|*.yaml;*.yml;*.txt;*.json;*.conf|All|*.*",CheckFileExists=true}){
                    if(chooser.ShowDialog(this)==DialogResult.OK){
                        try{using(var input=chooser.OpenFile())Run("paste",Engine.ReadProvider(input));}
                        catch(Exception){Toast(T("无法读取文件，请使用 4 MB 内的 UTF-8 文件","Choose a UTF-8 file up to 4 MB"),true);}
                    }
                }
                return;
            case "subscribe": case "paste": case "removeSource": case "renew": case "deactivate":
            case "refresh": case "mode": case "node": case "auto": case "restart": case "test": case "website":
                Run(cmd,v);return;
        }
    }
    void Save() {
        try { Program.Save(prefs); }
        catch(Exception ex) { Program.Log("Settings: "+ex.Message); Toast(T("无法保存偏好设置","Couldn't save settings"),true); }
    }
    async void Run(string cmd,string val) {
        if(exiting) return;
        if(!Program.HasCore) {
            state=new Dictionary<string,object>{{"online",false},{"warning",T("缺少 NetLab 内核或配置","Missing NetLab core or configuration")}};
            initialized=true;tray.Icon=bad; Sync(); return;
        }
        if(legacy) {
            if(!LegacyTray()) {
                legacy=false;
                tray.Visible=true;
                Program.Log("Legacy tray closed. NetLab is now active.");
                Toast(T("新版托盘已接管","NetLab tray is active"),false);
            } else if(cmd=="mode" || cmd=="restart" || cmd=="auto" || cmd=="node") {
                Toast(LegacyNote(),true); return;
            }
        }
        if (busy) {
            if (cmd=="refresh") return;
            if(userAction) {Toast(T("请等待上一个操作完成","An action is already running."),true);return;}
            userAction=true; Send(new{kind="busy",value=true});
            while(busy && !exiting) await Task.Delay(70);
            if(exiting) return;
        }
        busy=true;
        bool action=cmd!="refresh";
        if(action) { userAction=true; Send(new{kind="busy",value=true}); }
        try {
            bool auto=prefs.auto;
            string mode=prefs.mode;
            if(cmd=="auto") {
                auto=val=="1";
                mode=auto?"":Get("mode");
                prefs.auto=auto; prefs.mode=mode; Save();
                Program.Log("Auto coexistence "+(auto?"on":"off"));
            }
            if(cmd=="mode" && val!="tun" && val!="proxy") throw new ArgumentException("Mode");
            int imported=0;
            bool importing=cmd=="subscribe"||cmd=="paste"||cmd=="removeSource"||cmd=="renew";
            int delay=0;
            string code="";
            bool guard=!legacy && !Program.Verify && (cmd=="auto" || (!action && (DateTime.UtcNow-lastGuard).TotalSeconds>=8));
            if(guard) lastGuard=DateTime.UtcNow;
            var result=await Task.Run(()=>{
                engine.PreferredMode=mode;
                if(Program.Verify && Program.Bundled && !initialized)engine.Boot();
                if(Program.Resume && !initialized && (mode=="tun"||mode=="proxy")) {
                    Program.Resume=false;
                    engine.Boot();
                    engine.SwitchMode(mode);
                }
                if(importing) imported=engine.Import(cmd,val);
                if(cmd=="deactivate")engine.Deactivate();
                if(cmd=="restart") engine.Restart();
                if(cmd=="node") engine.SelectNode(val);
                if(cmd=="test") delay=engine.TestDelay(val);
                if(cmd=="website") code=engine.CheckRoblox();
                if(cmd=="mode") { engine.SwitchMode(val); auto=false; engine.PreferredMode=val; }
                return engine.Poll(auto,guard);
            });
            if(exiting) return;
            state=result;
            if(legacy) state["warning"]=LegacyNote();
            state["sample"]=DateTime.UtcNow.Ticks.ToString();
            if(importing) {
                Send(new{kind="imported"});
                Toast(cmd=="removeSource"?T("来源已移除","Source removed"):T("已加载 "+imported+" 个节点",imported+" nodes loaded"),false);
            }
            if(cmd=="deactivate") {prefs.auto=false;prefs.mode="";Save();Toast(T("加速已停止","Acceleration stopped"),false);}
            if(cmd=="website") Send(new{kind="website",code=code});
            if(cmd=="mode") { prefs.auto=false; prefs.mode=val; Save(); }
            initialized=true;
            if(cmd=="test") {
                Send(new{kind="delay",name=val,delay=delay});
                Toast(delay>0?T("节点探测  ","Node probe  ")+delay+" ms":T("探测超时","Probe timed out"),delay<=0);
            } else if (cmd=="node") Toast(val==""?T("已恢复自动选点","Automatic selection restored"):T("已更新节点","Node updated"),false);
            else if (cmd=="restart") Toast(T("代理已重新启动","Proxy restarted"),false);
            else if (cmd=="mode") Toast(T("已切换模式，自动共存已关闭","Mode changed. Auto coexistence is off."),false);
            tray.Icon=!Online?bad:Get("mode")=="tun"?ok:wait;
            string label=Online?"Roblox · "+Get("mode").ToUpperInvariant()+" · "+Get("node"):T("Roblox · 未连接","Roblox · Offline");
            tray.Text=label.Substring(0,Math.Min(62,label.Length));
        } catch(Exception ex) {
            initialized=true;
            if(cmd=="subscribe"||cmd=="paste"||cmd=="removeSource"||cmd=="renew") {
                Program.Log("Source update failed");
                Toast(ex is IOException?ex.Message:T("导入失败，请检查节点内容或订阅地址","Import failed. Check the source."),true);
                Send(new{kind="importError",text=ex is IOException?ex.Message:T("无法读取来源，请检查内容或地址","Check the subscription or node data.")});return;
            }
            Program.Log(cmd+" · "+ex.Message);
            if(!action) {state=new Dictionary<string,object>{{"online",false},{"warning",ex.Message}};tray.Icon=bad;}
            if(action) Toast(ex.Message,true);
        } finally {
            busy=false; if(action) userAction=false; Sync();
        }
    }
    async void CaptureViews() {
        try {
            for(int i=0;i<200 && !initialized;i++) await Task.Delay(100);
            if(!initialized) throw new TimeoutException("No poll");
            string folder=Path.Combine(Program.Root,"previews");
            Directory.CreateDirectory(folder);
            // Sample real counters before the screenshot, without running the guard.
            for(int i=0;i<15 && Online;i++) {
                await Task.Delay(1050);
                Run("refresh","");
                while(busy) await Task.Delay(60);
            }
            foreach(string page in new[]{"home","nodes","settings","logs"}) {
                Send(new{kind="page",page=page});
                await Task.Delay(950);
                string ok=await web.ExecuteScriptAsync("document.querySelector('[aria-selected=true]').dataset.page + ':' + document.querySelector('#art').naturalWidth");
                Program.Log("Capture "+ok);
                if(!ok.StartsWith("\""+page+":") || ok.EndsWith(":0\"")) throw new Exception("View did not load");
                using(var file=File.Create(Path.Combine(folder,page+".png")))
                    await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
                if(page=="home" && Online) {
                    Program.Log("Signal Trace samples: "+await web.ExecuteScriptAsync("samples.length"));
                    await web.ExecuteScriptAsync("document.getElementById('expand').click()");
                    await Task.Delay(700);
                    using(var file=File.Create(Path.Combine(folder,"trace.png")))
                        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
                    await web.ExecuteScriptAsync("document.getElementById('traceModal').close()");
                }
                if(page=="nodes" && Program.Bundled) {
                    await web.ExecuteScriptAsync("document.getElementById('addSource').click()");
                    await Task.Delay(600);
                    using(var file=File.Create(Path.Combine(folder,"import.png")))
                        await web.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,file);
                    await web.ExecuteScriptAsync("document.getElementById('imports').close()");
                }
            }
        } catch(Exception ex) { Program.Log(ex.ToString()); Environment.ExitCode=1; }
        Quit();
    }
}


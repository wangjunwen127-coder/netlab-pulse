using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using Microsoft.Win32;
using Map = System.Collections.Generic.Dictionary<string, object>;
using TimeoutException = System.TimeoutException;

// All public operations are synchronous. The tray serializes them on a worker.
public sealed partial class Engine
{

    const string InternetSettings = @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";
    const string GroupPath = "/proxies/PROXY";
    readonly string root;
    readonly Action<string> log;
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8388608, RecursionLimit = 32 };
    readonly string warpCli = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Cloudflare\Cloudflare WARP\warp-cli.exe");
    DateTime nextRecovery, nextScan;
    bool? guardedAuto;
    string warp = "unknown";
    string[] accelerators = new string[0];

    // The host persists this only for an explicitly selected manual mode.
    public string PreferredMode { get; set; }
    public Engine(string root, Action<string> log) : this(root,log,null) {}

    static object Value(Map data, string key)
    {
        object item;
        return data != null && data.TryGetValue(key, out item) ? item : null;
    }
    static string Str(Map data, string key) { return Value(data, key) as string ?? ""; }
    static object[] Items(Map data, string key) { return Value(data, key) as object[] ?? new object[0]; }

    Map Request(string path, string method = "GET", object body = null, int timeout = 3000)
    {
        var request = (HttpWebRequest)WebRequest.Create(Api + path);
        request.Proxy = null;
        if(standalone)request.Headers["Authorization"]="Bearer "+token;
        request.AllowAutoRedirect = false;
        request.Method = method;
        request.Timeout = request.ReadWriteTimeout = timeout;
        if (body != null)
        {
            var bytes = Encoding.UTF8.GetBytes(json.Serialize(body));
            request.ContentType = "application/json";
            request.ContentLength = bytes.Length;
            using (var stream = request.GetRequestStream()) stream.Write(bytes, 0, bytes.Length);
        }
        try
        {
            using (var response = (HttpWebResponse)request.GetResponse())
            {
                if ((int)response.StatusCode >= 300) throw new IOException("Mihomo API 重定向被拒绝");
                if (method != "GET") return null;
                using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
                {
                    if (response.ContentLength > json.MaxJsonLength) throw new IOException("Mihomo 响应过大");
                    var data = json.DeserializeObject(reader.ReadToEnd()) as Map;
                    if (data == null) throw new IOException("Mihomo 响应格式无效");
                    return data;
                }
            }
        }
        catch (WebException e)
        {
            using (var response = e.Response as HttpWebResponse)
            {
                if (response == null) throw;
                if (path.StartsWith("/proxies/") && path.Contains("/delay?") &&
                    (response.StatusCode == HttpStatusCode.GatewayTimeout || response.StatusCode == HttpStatusCode.ServiceUnavailable)) return new Map();
                throw new IOException("Mihomo API " + method + " HTTP " + (int)response.StatusCode);
            }
        }
    }

    static string Mode(Map config)
    {
        object enabled = Value(Value(config, "tun") as Map, "enable");
        if (!(enabled is bool)) throw new IOException("无法确认当前 TUN 状态");
        return (bool)enabled ? "tun" : "proxy";
    }

    void FillNodes(Map result)
    {
        var proxies = Value(Request("/proxies"), "proxies") as Map;
        var group = Value(proxies, "PROXY") as Map;
        if (group == null) throw new IOException("请检查当前配置中的 PROXY 组");
        result["node"] = Str(group, "now");
        result["group"] = Str(group, "type");
        result["fixed"] = Str(group, "fixed");
        var nodes = new List<Map>();
        foreach (var name in Items(group, "all").OfType<string>())
        {
            var info = Value(proxies, name) as Map;
            var lastSample = Items(info, "history").LastOrDefault() as Map;
            var item = new Map {
                { "name", name }, { "type", Str(info, "type") }, { "udp", Value(info, "udp") },
                { "delay", Convert.ToInt32(Value(lastSample, "delay")) }
            };
            if (Value(info, "alive") is bool) item["alive"] = info["alive"];
            nodes.Add(item);
        }
        result["nodes"] = nodes.ToArray();
    }

    // /traffic sends one newline-delimited JSON sample per second. This reader
    // runs independently of controls and never issues commands to the core.
    public void Trace(Func<bool> watching, Action<long,long> sample)
    {
        if (Owner() == 0) return;
        var client = (HttpWebRequest)WebRequest.Create(Api+"/traffic");
        client.Proxy = null;
        if(standalone)client.Headers["Authorization"]="Bearer "+token;
        client.AllowAutoRedirect = false;
        client.Timeout = client.ReadWriteTimeout = 4200;
        client.ConnectionGroupName = "NetLab.Trace";
        client.KeepAlive = false;
        var decoder = new JavaScriptSerializer { MaxJsonLength=4096 };
        using (var response = (HttpWebResponse)client.GetResponse())
        using (var reader = new StreamReader(response.GetResponseStream(),Encoding.UTF8)) {
            if (response.StatusCode != HttpStatusCode.OK) return;
            while(watching()) {
                var line=new StringBuilder(128);
                int c;
                while((c=reader.Read())>=0 && c!='\n') {
                    if(line.Length>=4096) throw new IOException("Invalid traffic sample");
                    line.Append((char)c);
                }
                if(c<0 || !watching()) break;
                var data=decoder.DeserializeObject(line.ToString()) as Map;
                if(data==null || !data.ContainsKey("down") || !data.ContainsKey("up")) continue;
                long d=Convert.ToInt64(data["down"]),u=Convert.ToInt64(data["up"]);
                if(d>=0 && u>=0) sample(d,u);
            }
        }
    }

    void FillCounters(Map result, int pid)
    {
        // Only aggregate counters cross the native/WebView boundary.
        var counters = Request("/connections");
        result["downloadTotal"] = Value(counters, "downloadTotal");
        result["uploadTotal"] = Value(counters, "uploadTotal");
        long memory = Convert.ToInt64(Value(counters, "memory"));
        if (memory <= 0)
            using (var core = Process.GetProcessById(pid)) memory = core.WorkingSet64;
        result["memory"] = memory;
    }

    public Map Poll(bool auto, bool guard)
    {
        var result = new Map {
            { "online", false }, { "version", "" }, { "mode", "" }, { "node", "" },
            { "nodes", new Map[0] }, { "group", "" }, { "fixed", "" }
        };
        var warnings = new List<string>();
        // A faster read-only UI refresh must never consume the guard's turn.
        bool scan = guard
            ? guardedAuto != auto || DateTime.UtcNow >= nextScan
            : nextScan == DateTime.MinValue;
        bool detected = false;
        if (scan)
        {
            if (guard) guardedAuto = auto;
            nextScan = DateTime.UtcNow.AddSeconds(24);
            warp = WarpStatus();
            try { accelerators = ScanAccelerators(); detected = true; }
            catch (Exception e) { warnings.Add("加速器检测失败 · " + e.Message); }
        }
        result["accelerators"] = accelerators;
        try
        {
            Prepare();
            int pid = Owner();
            if(standalone && pid!=0 && child==null)StartPrivate();
            if (pid == 0 && guard && DateTime.UtcNow >= nextRecovery)
            {
                nextRecovery = DateTime.UtcNow.AddSeconds(90);
                log(standalone?"正在启动独立 Mihomo 内核":"Mihomo API 未启动，检查 MihomoRun");
                Boot();
                pid = Owner();
            }
            if (pid == 0) throw new IOException(standalone?"独立内核未启动，请检查端口和节点配置":"本地控制器未启动，请检查 MihomoRun 任务");
            var version = Str(Request("/version"), "version");
            if (version.Length == 0) throw new IOException("未识别 Mihomo 版本");
            result["online"] = true;
            result["version"] = version;
            var mode = Mode(Request("/configs"));
            result["mode"] = mode;
            if (guard && scan && (!standalone || engaged))
            {
                var wanted = auto && detected ? (accelerators.Length > 0 ? "proxy" : "tun") : mode;
                try
                {
                    if (wanted != mode)
                    {
                        SwitchMode(wanted);
                        result["mode"] = wanted;
                    }
                    else if (mode == "tun" && warp == "on") DisconnectWarp();
                }
                catch (Exception e)
                {
                    warnings.Add(e.Message);
                    log("冲突保护 · " + e.Message);
                    result["mode"] = Mode(Request("/configs"));
                }
            }
            if(standalone)engaged=Str(result,"mode")=="tun"||OwnsProxy();
            try { FillNodes(result); }
            catch (Exception e) { warnings.Add("读取节点失败 · " + e.Message); }
            try { FillCounters(result, pid); }
            catch (Exception e) { warnings.Add("读取流量失败 · " + e.Message); }
        }
        catch (Exception e) { warnings.Add(e.Message); }
        result["warp"] = warp;
        if (warnings.Count > 0) result["warning"] = string.Join(" / ", warnings);
        Snapshot(result);
        return result;
    }

    Map VerifiedGroup(string name)
    {
        if (Owner() == 0) throw new IOException("Mihomo 未运行");
        var group = Request(GroupPath);
        if (name == null || (name.Length != 0 && !Items(group, "all").Contains(name)))
            throw new ArgumentException("节点不在当前 PROXY 组中，请刷新列表");
        return group;
    }

    // An empty string explicitly clears URLTest/Fallback's fixed selection.
    public void SelectNode(string name)
    {
        var group = VerifiedGroup(name);
        bool hasFixed = group.ContainsKey("fixed");
        if (name.Length == 0)
        {
            if (!hasFixed) throw new InvalidOperationException("当前分组不支持自动选择");
            Request(GroupPath, "DELETE");
        }
        else Request(GroupPath, "PUT", new { name });
        var actual = Request(GroupPath);
        if (Str(actual, hasFixed ? "fixed" : "now") != name)
            throw new IOException("未能确认节点选择，请刷新列表");
        log(name.Length == 0 ? "已恢复自动选点" : "已固定节点 · " + name.Replace('\r', ' ').Replace('\n', ' '));
    }

    public int TestDelay(string name)
    {
        var group = VerifiedGroup(name);
        if (name == "" || name == "." || name == "..") throw new ArgumentException("请选择节点");
        Uri target;
        if (!Uri.TryCreate(Str(group, "testUrl"), UriKind.Absolute, out target) ||
            (target.Scheme != "https" && target.Scheme != "http"))
            throw new IOException("当前分组未设置有效的测速地址");
        string path = "/proxies/" + Uri.EscapeDataString(name) + "/delay?timeout=5000&url=" + Uri.EscapeDataString(target.AbsoluteUri);
        try { return Convert.ToInt32(Value(Request(path, timeout: 6500), "delay")); }
        catch (WebException e) { if (e.Status == WebExceptionStatus.Timeout) return 0; throw; }
    }

    // Optional, user-initiated website check. No login, cookies or redirects.
    public string CheckRoblox()
    {
        int pid = Owner();
        if (pid == 0 || Owner(localPort) != pid)
            throw new IOException("本地 Mihomo 代理未就绪，请检查端口 7890");
        var request = (HttpWebRequest)WebRequest.Create("https://www.roblox.com/");
        request.Proxy = new WebProxy("http://" + ProxyAddress, false);
        request.AllowAutoRedirect = false;
        request.KeepAlive = false;
        request.Timeout = request.ReadWriteTimeout = 6000;
        try
        {
            using (var response = (HttpWebResponse)request.GetResponse())
                return ((int)response.StatusCode).ToString();
        }
        catch (WebException e)
        {
            using (var response = e.Response as HttpWebResponse)
            {
                if (response != null) return ((int)response.StatusCode).ToString();
                if (e.Status == WebExceptionStatus.Timeout) throw new TimeoutException("Roblox 官网连接超时（6 秒）");
                throw new IOException("Roblox 官网检测失败 · " + e.Status, e);
            }
        }
    }

    string[] ScanAccelerators()
    {
        var matches = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        foreach (var p in Process.GetProcesses())
        using (p)
        {
            try
            {
                if (Regex.IsMatch(p.ProcessName, "^(uu|uubooster|uuhelper|uugame|uuacc|leigod|leigodacc|leishen|lsacc|xunyou|xyacc|xyhelper|qiyou|qyacc|biubiu|bbacc|dolphinacc|tencentacc|txacc|hebi|gudai|feimao)$", options))
                    matches.Add("proc:" + p.ProcessName);
            }
            catch (InvalidOperationException) { } // exited while enumerating
        }
        foreach (var service in ServiceController.GetServices())
        using (service)
        {
            if (service.Status == ServiceControllerStatus.Running &&
                Regex.IsMatch(service.ServiceName + " " + service.DisplayName, "uuacc|leigod|xunyou|qiyou|biubiu|加速器|网易UU|雷神|迅游|奇游|海豚", options))
                matches.Add("svc:" + service.ServiceName);
        }
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            if (nic.OperationalStatus == OperationalStatus.Up &&
                Regex.IsMatch(nic.Description, "Accelerat|加速|Leigod|Xunyou|Qiyou|Biubiu|Dolphin", options))
                matches.Add("nic:" + nic.Name);
        return matches.ToArray();
    }

    static string Run(string executable, string arguments)
    {
        var info = new ProcessStartInfo(executable, arguments) {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        using (var process = Process.Start(info))
        {
            var stdout = process.StandardOutput.ReadToEndAsync();
            process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(4500))
            {
                if (!process.HasExited) process.Kill(); // only our own command helper
                throw new TimeoutException(Path.GetFileName(executable) + " 超时");
            }
            if (process.ExitCode != 0)
                throw new IOException(Path.GetFileName(executable) + " 失败 (" + process.ExitCode + ")");
            return stdout.Result;
        }
    }

    string WarpStatus()
    {
        if (!File.Exists(warpCli)) return "unknown";
        try
        {
            string status = Run(warpCli, "status");
            if (Regex.IsMatch(status, @"(?im)^\s*Status update:\s*Connected\b")) return "on";
            if (Regex.IsMatch(status, @"(?im)^\s*Status update:\s*Disconnected\b")) return "off";
        }
        catch (Exception) { } // WARP may be installed with the service disabled.
        return "unknown";
    }

    void DisconnectWarp()
    {
        Run(warpCli, "disconnect");
        for (int i = 0; i < 4; ++i)
        {
            Thread.Sleep(350);
            warp = WarpStatus();
            if (warp == "off") { log("已断开 WARP，避免与 TUN 冲突"); return; }
        }
        throw new IOException("请先断开 WARP，再切换到 TUN");
    }

    [DllImport("wininet.dll", SetLastError = true)]
    static extern bool InternetSetOption(IntPtr handle, int option, IntPtr buffer, int length);

    static void NotifyProxyChange()
    {
        if (!InternetSetOption(IntPtr.Zero, 39, IntPtr.Zero, 0) ||
            !InternetSetOption(IntPtr.Zero, 37, IntPtr.Zero, 0))
            throw new IOException("系统代理刷新失败，请检查 Windows 网络设置");
    }

    static void SetOrRemove(RegistryKey key, string name, object value)
    {
        if (value == null) key.DeleteValue(name, false);
        else key.SetValue(name, value);
    }

    void Reload(string mode)
    {
        if(standalone){ApplyPrivate(sources,mode=="tun");return;}
        var path = Path.Combine(root, mode == "tun" ? "config-tun2.yaml" : "config-proxy.yaml");
        if (!File.Exists(path)) throw new FileNotFoundException("找不到 " + Path.GetFileName(path));
        Request("/configs?force=true", "PUT", new { path }, 12000);
        var config = Request("/configs");
        if (Mode(config) != mode || (mode == "proxy" && Convert.ToInt32(Value(config, "mixed-port")) != localPort))
            throw new IOException("内核未启用目标模式，请检查 " + Path.GetFileName(path));
    }

    public void SwitchMode(string mode)
    {
        if(standalone && (sources==null||sources.Count==0))throw new IOException("请先导入节点或订阅");
        if(standalone && mode=="tun" && !Administrator)throw new IOException("TUN 需要管理员权限，请先退出托盘再以管理员身份打开。");
        if (mode != "tun" && mode != "proxy") throw new ArgumentException("无效的运行模式");
        int pid = Owner();
        if (pid == 0) throw new IOException("Mihomo 未运行");
        var config = Request("/configs");
        var before = Mode(config);
        if (before == "proxy" && mode == "proxy" && Convert.ToInt32(Value(config, "mixed-port")) != localPort)
            throw new IOException("端口代理未监听 7890，请检查当前配置");
        using (var key = Registry.CurrentUser.OpenSubKey(InternetSettings, true))
        {
            if (key == null) throw new IOException("无法打开当前用户的代理设置");
            object enabled = key.GetValue("ProxyEnable"), server = key.GetValue("ProxyServer");
            bool active = Convert.ToInt32(enabled) != 0;
            if (active && !object.Equals(server, ProxyAddress))
                throw new IOException("Windows 正在使用其他代理，请先关闭它");
            bool attemptedReload = false, changedProxy = false, changedWarp = false;
            try
            {
                if (mode == "tun" && (warp = WarpStatus()) == "on")
                {
                    changedWarp = true;
                    DisconnectWarp();
                }
                if (mode != before)
                {
                    attemptedReload = true;
                    Reload(mode);
                }
                if (mode == "proxy" && Owner(localPort) != pid)
                    throw new IOException("本地代理端口 7890 未就绪");
                if (active != (mode == "proxy"))
                {
                    if(standalone && mode=="proxy")SaveOriginal(key);
                    changedProxy = true;
                    if (mode == "proxy") key.SetValue("ProxyServer", ProxyAddress, RegistryValueKind.String);
                    key.SetValue("ProxyEnable", mode == "proxy" ? 1 : 0, RegistryValueKind.DWord);
                    NotifyProxyChange();
                }
                if(standalone){engaged=true;if(mode=="tun"&&File.Exists(ProxyBackup)){
                    var original=json.Deserialize<Map>(File.ReadAllText(ProxyBackup));
                    SetOrRemove(key,"ProxyServer",Value(original,"server"));
                    File.Delete(ProxyBackup);
                }}
                log("已切换至 " + (mode == "tun" ? "TUN" : "端口代理 " + ProxyAddress));
            }
            catch (Exception failure)
            {
                var errors = new List<string>();
                if (attemptedReload)
                {
                    try { if (Mode(Request("/configs")) != before) Reload(before); }
                    catch (Exception e) { errors.Add(e.Message); }
                }
                if (changedProxy)
                {
                    try
                    {
                        SetOrRemove(key, "ProxyServer", server);
                        SetOrRemove(key, "ProxyEnable", enabled);
                        NotifyProxyChange();
                    }
                    catch (Exception e) { errors.Add(e.Message); }
                }
                if (changedWarp)
                {
                    try { Run(warpCli, "connect"); warp = WarpStatus(); }
                    catch (Exception e) { errors.Add(e.Message); }
                }
                if (errors.Count > 0) throw new IOException(failure.Message + "，还原时请检查网络设置 · " + string.Join(" / ", errors), failure);
                throw;
            }
        }
    }

    // Check the image of the actual IPv4 listener before sending control commands.
    // A different client on port 9090 must not receive local paths or be restarted.
    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(byte[] table, ref int bytes, bool sorted, int family, int tableClass, int reserved);
    [DllImport("kernel32.dll")]
    static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr handle, int flags, StringBuilder path, ref int size);
    [DllImport("kernel32.dll")]
    static extern bool CloseHandle(IntPtr handle);

    bool IsOurCore(int pid)
    {
        IntPtr handle = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
        if (handle == IntPtr.Zero) return false;
        try
        {
            int size = 32768;
            var path = new StringBuilder(size);
            return QueryFullProcessImageName(handle, 0, path, ref size) &&
                string.Equals(path.ToString(), binary, StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseHandle(handle); }
    }

    int Owner(int port = 0)
    {
        if(port==0)port=apiPort;
        int bytes = 4096;
        for (int attempt = 0; attempt < 3; ++attempt)
        {
            var table = new byte[bytes];
            uint status = GetExtendedTcpTable(table, ref bytes, false, 2, 3, 0); // AF_INET, TCP_TABLE_OWNER_PID_LISTENER
            if (status == 122) continue;
            if (status != 0) break;
            // MIB_TCPROW_OWNER_PID is six DWORDs, with address and port in network order.
            for (int i = 4; i + 24 <= bytes && i < 4 + 24 * BitConverter.ToInt32(table, 0); i += 24)
            {
                int address = BitConverter.ToInt32(table, i + 4);
                if (address != 0x0100007F && address != 0) continue;
                if (table[i + 8] * 256 + table[i + 9] != port) continue;
                int pid = BitConverter.ToInt32(table, i + 20);
                if (IsOurCore(pid)) return pid;
                throw new IOException("端口 " + port + " 由其他程序使用，已停止控制");
            }
            return 0;
        }
        throw new IOException("无法确认端口 " + port + " 的进程");
    }

    bool IsRunning()
    {
        bool found = false;
        foreach (var p in Process.GetProcessesByName("mihomo"))
            using (p) if (IsOurCore(p.Id)) found = true;
        return found;
    }

    void WaitForCore(int previousPid)
    {
        var timer = Stopwatch.StartNew();
        while (timer.Elapsed < TimeSpan.FromSeconds(18))
        {
            int current = Owner();
            if (current > 0 && current != previousPid)
            {
                try { Mode(Request("/configs")); return; }
                catch (WebException) { }
            }
            Thread.Sleep(450);
        }
        throw new TimeoutException("Mihomo 启动超时，请检查 MihomoRun 任务和 mihomo.log");
    }

    public void Boot()
    {
        if(standalone){
            bool resume=engaged;
            StartPrivate();
            if(resume && PreferredMode=="tun" && !engaged)SwitchMode("tun");
            return;
        }
        if (Owner() == 0)
        {
            if (!IsRunning())
            {
                try { Run(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), "/Run /TN MihomoRun"); }
                catch (Exception e) { throw new IOException("请检查 MihomoRun 任务和启动权限 · " + e.Message, e); }
            }
            WaitForCore(0);
        }
        var mode = Mode(Request("/configs"));
        if (PreferredMode == "tun" || PreferredMode == "proxy") SwitchMode(PreferredMode);
        else if (mode == "tun" && (warp = WarpStatus()) == "on") DisconnectWarp();
        log("Mihomo API 就绪");
    }

    public void Restart()
    {
        if(standalone){
            bool was=engaged;
            string restore=was&&Owner()!=0?Mode(Request("/configs")):"proxy";
            Shutdown(); StartPrivate();
            if(was)SwitchMode(restore);
            return;
        }
        int old = Owner();
        if (old == 0) { Boot(); return; }
        var mode = Mode(Request("/configs"));
        log("正在重启 Mihomo");
        Request("/restart", "POST", new Map());
        try { WaitForCore(old); }
        catch (TimeoutException)
        {
            if (Owner() != 0 || IsRunning()) throw;
            Boot();
        }
        if (Mode(Request("/configs")) != mode) SwitchMode(mode);
        log("Mihomo 已重新启动");
    }
}


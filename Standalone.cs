using System;
using System.IO;
using System.Net;
using System.Text;
using System.Linq;
using System.Diagnostics;
using System.Threading;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Collections.Generic;
using Microsoft.Win32;
using Map = System.Collections.Generic.Dictionary<string,object>;

public sealed partial class Engine
{
    public sealed class Source {
        public string id { get; set; }
        public int number { get; set; }
        public int count { get; set; }
        public bool migrated { get; set; }
        public string link { get; set; }
        public string date { get; set; }
        public string Name { get { return "S"+number; } }
    }
    readonly string binary;
    readonly bool standalone;
    readonly int localPort;
    readonly int apiPort;
    string token;
    Process child;
    List<Source> sources;
    bool engaged;
    string ProxyAddress { get { return "127.0.0.1:"+localPort; } }
    string Api { get { return "http://127.0.0.1:"+apiPort; } }
    string IndexFile { get { return Path.Combine(root,"sources.json"); } }
    string SecretFile { get { return Path.Combine(root,"controller.key"); } }
    string SessionFile { get { return Path.Combine(root,"session.json"); } }
    string ProxyBackup { get { return Path.Combine(root,"proxy-backup.json"); } }
    string Store(Source s) { return Path.Combine(root,"provider-"+s.id+".txt"); }
    public static bool Administrator {
        get { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
    }
    public Engine(string data, Action<string> output, string core) {
        root=Path.GetFullPath(data);
        log=output??delegate{};
        standalone=!string.IsNullOrEmpty(core);
        binary=standalone?Path.GetFullPath(core):Path.Combine(root,"mihomo.exe");
        localPort=7890;apiPort=9090;
        if(standalone) {
            var occupied=System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners();
            var record=Path.Combine(root,"ports.txt");
            int port=0;
            if(File.Exists(record))int.TryParse(File.ReadAllText(record),out port);
            if(port==7890 && File.Exists(Path.Combine(root,"v01-network.json")))return;
            if(port<38471||port>38871||!IsRunning()) {
                port=Enumerable.Range(0,201).Select(i=>38471+2*i).First(p=>!occupied.Any(a=>a.Port==p||a.Port==p+1));
            }
            localPort=port;apiPort=port+1;
        }
    }
    static void Atomic(string path,string value) {
        if(File.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new IOException("不支持链接文件");
        string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(tmp,value,new UTF8Encoding(false));
            if(File.Exists(path)) File.Replace(tmp,path,null); else File.Move(tmp,path);
        } finally { if(File.Exists(tmp)) File.Delete(tmp); }
    }
    void Prepare() {
        if(!standalone||sources!=null) return;
        Directory.CreateDirectory(root);
        if((File.GetAttributes(root)&FileAttributes.ReparsePoint)!=0) throw new IOException("数据目录不可用");
        if(!File.Exists(SecretFile))Atomic(SecretFile,Guid.NewGuid().ToString("N")+Guid.NewGuid().ToString("N"));
        token=File.ReadAllText(SecretFile).Trim();
        if(!System.Text.RegularExpressions.Regex.IsMatch(token,"^[a-f0-9]{64}$")) throw new IOException("控制器密钥损坏");
        var data=File.Exists(IndexFile)?json.Deserialize<List<Source>>(File.ReadAllText(IndexFile,Encoding.UTF8)):new List<Source>();
        if(data==null || data.Count>100 || data.Any(s=>s==null||s.id==null||s.number<1||!System.Text.RegularExpressions.Regex.IsMatch(s.id,"^[a-f0-9]{32}$")||!File.Exists(Store(s))))
            throw new IOException("来源索引与本地缓存不一致，未覆盖文件");
        if(data.Count(s=>s.migrated)>1)throw new IOException("迁移来源重复");
        sources=data;
    }

    // Provider data is only consumed by Mihomo's file provider. Never apply a
    // subscription as the application's controller, routing or DNS configuration.
    string ConfigText(List<Source> items,bool tun) {
        var providers=new Map();
        var original=items.FirstOrDefault(s=>s.migrated);
        foreach(var s in items.Where(s=>!s.migrated)) {
            providers[s.Name]=new Map {
                {"type","file"},{"path","./provider-"+s.id+".txt"},
                {"override",new Map{{"additional-prefix",s.Name+" · "}}}
            };
        }
        var group=new Map{{"name","PROXY"}};
        if(items.Count==0) {
            group["type"]="select";group["proxies"]=new[]{"REJECT"};
        } else {
            group["type"]="url-test";
            if(providers.Count>0)group["use"]=items.Where(x=>!x.migrated).Select(x=>x.Name).ToArray();
            group["interval"]=300;group["tolerance"]=40;
            group["url"]="https://www.gstatic.com/generate_204";
        }
        var config=new Map{
            {"mixed-port",localPort},{"bind-address","127.0.0.1"},{"allow-lan",false},
            {"external-controller","127.0.0.1:"+apiPort},{"secret",token},
            {"mode","rule"},{"ipv6",false},{"log-level","warning"},
            {"proxy-providers",providers},{"proxy-groups",new[]{group}},
            {"rules",new[]{"IP-CIDR,127.0.0.0/8,DIRECT,no-resolve","MATCH,PROXY"}},
            {"profile",new Map{{"store-selected",true}}},
            {"tun",new Map{{"enable",tun},{"stack","gvisor"},{"device","NetLab02"},{"auto-route",true},{"auto-detect-interface",true},{"dns-hijack",new[]{"any:53"}}}},
            {"dns",new Map{{"enable",tun},{"enhanced-mode","fake-ip"},{"fake-ip-range","198.18.0.1/16"},{"nameserver",new[]{"1.1.1.1","8.8.8.8"}}}}
        };
        // Local v0.1 migration only. Subscriptions cannot opt into this path.
        if(original!=null) {
            var old=json.Deserialize<Map>(File.ReadAllText(Path.Combine(root,"v01-network.json")));
            var catalog=json.Deserialize<Map>(File.ReadAllText(Store(original)));
            config["proxies"]=catalog["proxies"];
            foreach(string key in new[]{"ipv6","unified-delay","tcp-concurrent","rules"})
                if(old.ContainsKey(key))config[key]=old[key];
            var selected=(Map)old["selection"];
            foreach(string key in new[]{"proxies","url","interval","tolerance","lazy"})
                if(selected.ContainsKey(key))group[key]=selected[key];
            if(tun) {
                config["dns"]=old["dns"];
                var device=(Map)config["tun"];
                var previous=(Map)old["tun"];
                foreach(string key in new[]{"stack","auto-route","auto-detect-interface","dns-hijack","mtu"})
                    if(previous.ContainsKey(key))device[key]=previous[key];
            }
        }
        return json.Serialize(config);
    }
    void StartPrivate() {
        Prepare();
        if(Owner()!=0) {
            var cfg=Request("/configs");
            if(Convert.ToInt32(Value(cfg,"mixed-port"))!=localPort)throw new IOException("内核端口不匹配");
            if(child==null)child=Process.GetProcessById(Owner());
            engaged=Mode(cfg)=="tun"||OwnsProxy();
            return;
        }
        if(Owner(localPort)!=0)throw new IOException("代理端口已被占用");
        if(child!=null&&!child.HasExited)throw new IOException("内核正在启动，请稍后重试");
        if(!File.Exists(binary))throw new FileNotFoundException("缺少随附的 Mihomo 内核");
        Atomic(Path.Combine(root,"ports.txt"),localPort.ToString());
        Atomic(SessionFile,ConfigText(sources,false));
        var start=new ProcessStartInfo(binary,"-d \""+root.TrimEnd('\\')+"\" -f \""+SessionFile+"\""){
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=Path.GetDirectoryName(binary)
        };
        if(child!=null) child.Dispose();
        child=Process.Start(start);
        for(int i=0;i<100;i++){
            if(child.HasExited)throw new IOException("内核未能启动，请检查端口和节点文件");
            if(Owner()==child.Id&&Owner(localPort)==child.Id){
                if(Mode(Request("/configs"))!="proxy")throw new IOException("内核初始模式异常");
                engaged=OwnsProxy();return;
            }
            Thread.Sleep(100);
        }
        throw new TimeoutException("启动内核超时");
    }
    void ApplyPrivate(List<Source> list,bool tun) {
        if(tun&&!Administrator)throw new IOException("TUN 需管理员权限。请退出托盘后以管理员身份打开程序，或选择端口代理。");
        if(Owner()==0)throw new IOException("内核未启动");
        string body=ConfigText(list,tun);
        Request("/configs?force=true","PUT",new{payload=body},15000);
        var current=Request("/configs");
        if(Mode(current)!=(tun?"tun":"proxy") || Owner(localPort)!=Owner()) throw new IOException("内核未能应用目标模式");
    }
    static string Protect(string url) {
        return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(url),null,DataProtectionScope.CurrentUser));
    }
    static string Unprotect(string text) {
        return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text),null,DataProtectionScope.CurrentUser));
    }
    const int Limit=4*1024*1024;
    public static string ReadProvider(Stream input) {
        using(var ms=new MemoryStream()) {
            byte[] buf=new byte[16384];int n;
            while((n=input.Read(buf,0,buf.Length))>0) {
                if(ms.Length+n>Limit)throw new IOException("节点文件不能超过 4 MB");
                ms.Write(buf,0,n);
            }
            return new UTF8Encoding(false,true).GetString(ms.ToArray()).TrimStart('\uFEFF').Trim();
        }
    }
    static string Download(string url) {
        Uri uri;
        if(url==null||url.Length>4096||!Uri.TryCreate(url,UriKind.Absolute,out uri))throw new IOException("订阅地址无效");
        for(int i=0;i<4;i++){
            if(uri.Scheme!="https"||uri.UserInfo!=""||uri.IsLoopback||uri.HostNameType==UriHostNameType.Unknown)
                throw new IOException("请使用可信的 HTTPS 订阅链接");
            var req=(HttpWebRequest)WebRequest.Create(uri);
            req.AllowAutoRedirect=false;req.UserAgent="mihomo/1.19.34";req.Proxy=null;
            req.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
            req.Timeout=req.ReadWriteTimeout=15000;
            try{
                using(var resp=(HttpWebResponse)req.GetResponse()){
                    if((int)resp.StatusCode>=300 && (int)resp.StatusCode<400){
                        var redirect=resp.Headers["Location"];
                        if(string.IsNullOrEmpty(redirect)||!Uri.TryCreate(uri,redirect,out uri))break;
                        continue;
                    }
                    if((int)resp.StatusCode!=200||resp.ContentLength>Limit)throw new IOException("订阅响应无效或超过 4 MB");
                    using(var stream=resp.GetResponseStream())return ReadProvider(stream);
                }
            } catch(WebException e){
                using(var resp=e.Response as HttpWebResponse){
                    throw new IOException(resp==null?"无法下载订阅，请检查网络和证书":"订阅请求失败，HTTP "+(int)resp.StatusCode);
                }
            }
        }
        throw new IOException("订阅重定向过多或目标无效");
    }

    public int Import(string action,string input) {
        return ImportSource(action,input,Download);
    }
    internal int ImportSource(string action,string input,Func<string,string> download) {
        if(!standalone) throw new InvalidOperationException("请使用 v0.2 独立安装版管理来源");
        Prepare();
        if(Owner()==0)StartPrivate();
        var prior=sources.FirstOrDefault(s=>s.id==input);
        bool remove=action=="removeSource",update=action=="renew";
        if((remove||update)&&prior==null) throw new IOException("来源不存在，请刷新");
        if(!remove&&!update&&sources.Count>=100)throw new IOException("最多支持 100 个来源");
        var next=new List<Source>(sources);
        if(remove||update)next.Remove(prior);
        if(remove&&next.Count==0&&engaged)throw new IOException("请先停止加速，再移除最后一个来源");
        Source item=null;
        string pendingContent=null;
        if(!remove) {
            string uri=action=="subscribe"?input.Trim():update?Unprotect(prior.link):null;
            string content=pendingContent=uri!=null?download(uri):input.Trim().TrimStart('\uFEFF');
            if(content.Length==0 || Encoding.UTF8.GetByteCount(content)>Limit||content.StartsWith("<")||content.Contains("\0"))
                throw new IOException("请输入有效的节点内容，最大 4 MB");
            item=new Source{
                id=Guid.NewGuid().ToString("N"),number=update?prior.number:Enumerable.Range(1,101).First(i=>!sources.Any(s=>s.number==i)),
                link=uri==null?null:Protect(uri),date=DateTime.Now.ToString("yyyy-MM-dd HH:mm")
            };
            next.Add(item);next.Sort((a,b)=>a.number.CompareTo(b.number));
        }
        bool tun=Mode(Request("/configs"))=="tun";
        string pin=sources.Count>0?Str(Request(GroupPath),"fixed"):"";
        if(item!=null)Atomic(Store(item),pendingContent);
        try {
            ApplyPrivate(next,tun);
            if(item!=null) {
                var provider=Request("/providers/proxies/"+item.Name);
                item.count=Items(provider,"proxies").OfType<Map>().Count(n=>Str(n,"name").StartsWith(item.Name+" · ",StringComparison.Ordinal));
                if(item.count<1) throw new IOException("没有可用的节点");
            }
            if(pin.Length!=0 && Items(Request(GroupPath),"all").Contains(pin))Request(GroupPath,"PUT",new{name=pin});
            Atomic(IndexFile,json.Serialize(next));
        } catch(Exception) {
            try {
                ApplyPrivate(sources,tun);
                if(pin.Length!=0)Request(GroupPath,"PUT",new{name=pin});
            } catch { throw new IOException("应用失败，原来源已保留。请重启内核。"); }
            finally { if(item!=null)File.Delete(Store(item)); }
            throw new IOException("来源无效或内核拒绝加载，已恢复原节点。请检查链接、格式和节点名称。");
        }
        sources=next;
        if(remove||update) {
            try{File.Delete(Store(prior));}catch(IOException){log("旧来源缓存清理失败");}
        }
        log(remove?"已移除 "+prior.Name:"已更新 "+item.Name+" · "+item.count+" 个节点");
        return item==null?0:item.count;
    }
    bool OwnsProxy() {
        using(var key=Registry.CurrentUser.OpenSubKey(InternetSettings))
            return key!=null&&Convert.ToInt32(key.GetValue("ProxyEnable"))!=0 && object.Equals(key.GetValue("ProxyServer"),ProxyAddress);
    }
    void SaveOriginal(RegistryKey key) {
        if(!standalone||OwnsProxy())return;
        Atomic(ProxyBackup,json.Serialize(new{server=key.GetValue("ProxyServer"),enabled=key.GetValue("ProxyEnable")}));
    }
    void ReleaseProxy(){
        if(!standalone||!File.Exists(ProxyBackup))return;
        if(OwnsProxy()){
            var old=json.Deserialize<Map>(File.ReadAllText(ProxyBackup));
            using(var key=Registry.CurrentUser.OpenSubKey(InternetSettings,true)){
                SetOrRemove(key,"ProxyEnable",Value(old,"enabled"));
                SetOrRemove(key,"ProxyServer",Value(old,"server"));
                NotifyProxyChange();
            }
        }
        File.Delete(ProxyBackup);
    }
    public void Deactivate() {
        if(!standalone)return;
        if(Owner()!=0 && Mode(Request("/configs"))=="tun") ApplyPrivate(sources,false);
        ReleaseProxy();engaged=false;
        log("已停止加速");
    }
    public void Shutdown(){
        if(!standalone)return;
        try{ReleaseProxy();}catch(Exception){log("请检查系统代理是否已还原");}
        if(child!=null){
            try{if(!child.HasExited&&IsOurCore(child.Id)){child.Kill();child.WaitForExit(4000);}}
            catch(Exception){log("请检查内核是否退出");}
            finally {child.Dispose();child=null;}
        }
        engaged=false;
    }
    void Snapshot(Map result) {
        if(!standalone)return;
        result["standalone"]=true;
        result["port"]=localPort;
        result["active"]=engaged && object.Equals(result["online"],true);
        result["administrator"]=Administrator;
        result["sources"]=(sources??new List<Source>()).Select(s=>new {id=s.id,label=s.Name,count=s.count,remote=!string.IsNullOrEmpty(s.link),date=s.date}).ToArray();
        if(sources==null||sources.Count==0) {
            result["nodes"]=new Map[0]; result["node"]="";result["group"]="";
        }
    }
}

using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
class StandaloneTest {
 static void Assert(bool ok,string error){if(!ok)throw new Exception(error);}
 static int Main(string[] args) {
  string data=Path.Combine(Path.GetTempPath(),"NetLabQA-"+Guid.NewGuid().ToString("N"));
  string core=Path.GetFullPath("vendor/mihomo.exe");
  var e=new Engine(data,Console.WriteLine,core);
  try{
   Console.WriteLine(data);
   var info=e.Poll(false,true);
   Assert((bool)info["online"] && !(bool)info["active"] && ((Array)info["nodes"]).Length==0,"initial");
   Console.WriteLine("first launch OK");
   string yaml="mixed-port: 1301\nexternal-controller: 0.0.0.0:1345\nproxies:\n  - { name: 示例节点, type: socks5, server: 127.0.0.1, port: 12349, udp: true }\n";
   string raw="ss://YWVzLTI1Ni1nY206bWV0YUAxMjcuMC4wLjE6NDQz#home";
   string url="https://example.invalid/qa?token=test-only";
   Assert(e.ImportSource("subscribe",url,u=>raw)==1,"subscription");
   Assert(!File.ReadAllText(Path.Combine(data,"sources.json")).Contains(url),"url stored in plaintext");
   var src=((Array)e.Poll(false,false)["sources"]).GetValue(0);
   string sourceId=(string)src.GetType().GetProperty("id").GetValue(src,null);
   Assert(e.ImportSource("renew",sourceId,u=>u==url?raw+"\n"+raw.Replace("#home","#office"):"")==2,"subscription update");
   src=((Array)e.Poll(false,false)["sources"]).GetValue(0);
   sourceId=(string)src.GetType().GetProperty("id").GetValue(src,null);
   try{e.ImportSource("renew",sourceId,u=>"invalid response");throw new Exception("invalid update");}catch(IOException){}
   Assert(((Array)e.Poll(false,false)["nodes"]).Length==2,"preserve previous subscription");
   e.Import("removeSource",sourceId);
   Assert(e.Import("paste",yaml)==1,"YAML");
   Assert(e.Import("paste",raw)==1,"URI");
   Assert(e.Import("paste",Convert.ToBase64String(Encoding.UTF8.GetBytes(raw)))==1,"Base64");
   Assert(e.Import("paste",raw+"\n"+raw.Replace("#home","#office"))==2,"multiple");
   try{e.Import("paste","this is not a valid node");throw new Exception("invalid content accepted");}catch(IOException){Console.WriteLine("invalid rollback OK");}
   try{e.Import("subscribe","http://invalid.example");throw new Exception("insecure link accepted");}catch(IOException){}
   info=e.Poll(false,false);
   var list=(Dictionary<string,object>[])info["nodes"];
   Console.WriteLine("current count="+list.Length);
   Assert(list.Length==5,"node count");
   e.SelectNode((string)list[0]["name"]);e.SelectNode("");
   e.Restart();
   Assert(((Array)e.Poll(false,false)["nodes"]).Length==5,"restart");
   var entries=(Array)e.Poll(false,false)["sources"];
   foreach(object item in entries)e.Import("removeSource",(string)item.GetType().GetProperty("id").GetValue(item,null));
   Assert(((Array)e.Poll(false,false)["nodes"]).Length==0,"remove");
   Console.WriteLine("PASS");
   return 0;
  } catch(Exception err){Console.WriteLine(err);return 1;}
  finally {e.Shutdown();}
 }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

internal sealed class Install
{
    public readonly string Root;
    readonly string offline;
    readonly JavaScriptSerializer json = new JavaScriptSerializer();
    const string EngineName = "Public.Release.X3.3.0-HOTFIX-1.zip";
    const string EngineUrl = "https://github.com/shinyflvre/Mate-Engine/releases/download/Public-Release-X3.3.0/" + EngineName;
    const string EngineHash = "BE7F41F0882DBA35AFE46D508D20D6D73BC188DC5884D7A5287CF956287A360C";
    const string ModelName = "qwen2.5-coder-7b-instruct-q4_k_m.gguf";
    const string ModelUrl = "https://huggingface.co/Qwen/Qwen2.5-Coder-7B-Instruct-GGUF/resolve/13fb94bfda8c8cf22497dc57b78f391a9acb426a/" + ModelName;
    const string ChatHash = "509287F78CB4D4CF6B3843734733B914B2C158E43E22A7F4BF5E963800894D3C";
    const string PackageVersion = "0.1.2-study.1";
    const string PreviousEngineHash = "4DDE9ADC27AE4EFE2FEE8945F62ED0A69AB6451B51F48A92449AEFA6481C2662";
    const string PreviewEngineHash = "48BA0EFE088D54B1667C5864D42030B470CF9C2F3D5209DB108F38FFC46372A0";
    const string ResetCleanHash = "53B49171C2141A162DDBB5CEA8ECA61B280DDF956851F7B467D316D0128108DC";
    const string ResetUpgradeHash = "35582D6326747ADD495DCD51323D3ABC552A62FF4F5DD0DC2F134A3DB60731F9";
    const string PreviousChatHash = "C87BEA708B0F73C1CF9FCB10F207153519886B62EA810D3B4C81174AD4AECA64";
    // Keep the runtime path stable: existing profiles point to this avatar.
    string Runtime { get { return Path.Combine(Root, "runtime-0.1.0"); }}
    string Profile { get { return Path.Combine(Root, "profile"); }}
    string Player { get { return Path.Combine(Runtime, "MateEngineX.exe"); }}
    string Avatar { get { return Path.Combine(Runtime, "Amadeus", "Kurisu.vrm"); }}
    string Model { get { return Path.Combine(Root, "models", ModelName); }}
    bool Installed { get { return File.Exists(Player) && File.Exists(Avatar) && File.Exists(Path.Combine(Runtime,"ready")); }}
    public bool Ready { get { return Installed && File.ReadAllText(Path.Combine(Runtime,"ready")).Trim() == PackageVersion; }}
    public bool ChatReady { get { return File.Exists(Model) && File.Exists(Path.Combine(Profile,"local-model.json")); }}
    public Install(string root, string offlineDirectory) {Root=root; offline=offlineDirectory;}

    static void Write(string path, string value) {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllText(tmp, value, new UTF8Encoding(false));
        if(File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
    }

    static bool MatchesHash(string path, string expected) {
        if (!File.Exists(path)) return false;
        using(var input = File.OpenRead(path))
        using(var hash = SHA256.Create()) {
            var value = BitConverter.ToString(hash.ComputeHash(input)).Replace("-","");
            return value.Equals(expected,StringComparison.OrdinalIgnoreCase);
        }
    }
    static void Verify(string path, string expected) {
        if(!MatchesHash(path,expected))
            throw new InvalidDataException("文件校验失败，请重新下载 " + Path.GetFileName(path));
    }

    string Fetch(string name, string url, string hash, string label, Action<string,int> report) {
        string adjacent = Path.Combine(offline, name);
        string cache = Path.Combine(Root, "downloads");
        Directory.CreateDirectory(cache);
        bool external = File.Exists(adjacent);
        string file = external ? adjacent : Path.Combine(cache,name);
        if (!File.Exists(file)) {
            string partial = file + ".part";
            report(label, 0);
            long offset = File.Exists(partial) ? new FileInfo(partial).Length : 0;
            HttpWebResponse response;
            try { response = Download(url, offset); }
            catch(WebException error) {
                var http = error.Response as HttpWebResponse;
                if(http == null || http.StatusCode != HttpStatusCode.RequestedRangeNotSatisfiable || offset == 0) throw;
                http.Dispose(); offset=0; response=Download(url,0);
            }
            using(response)
            using(var src = response.GetResponseStream())
            using(var dst = new FileStream(partial,response.StatusCode==HttpStatusCode.PartialContent ? FileMode.Append : FileMode.Create,FileAccess.Write,FileShare.None)) {
                long count=dst.Position, total=response.ContentLength>0 ? count+response.ContentLength : -1;
                var buffer=new byte[128*1024]; int last=-2, read;
                while((read=src.Read(buffer,0,buffer.Length))>0) {
                    dst.Write(buffer,0,read); count+=read;
                    int percent=total>0 ? (int)(count*100/total) : -1;
                    if(percent!=last) {report(label+(percent<0 ? "" : " · "+percent+"%"),percent);last=percent;}
                }
            }
            report("正在校验下载文件…",-1);
            try { Verify(partial,hash); } catch(InvalidDataException) { File.Delete(partial); throw; }
            File.Move(partial,file);
        } else {
            report("正在校验 "+name+"…",-1);
            try { Verify(file,hash); } catch (InvalidDataException) { if(!external) File.Delete(file); throw; }
        }
        return file;
    }

    static HttpWebResponse Download(string url,long offset) {
        var request = (HttpWebRequest)WebRequest.Create(url);
        request.UserAgent="Amadeus-Desktop-Pet/0.1.1"; request.Timeout=45000; request.ReadWriteTimeout=90000;
        if(offset>0) request.AddRange(offset);
        return (HttpWebResponse)request.GetResponse();
    }

    public void Prepare(Action<string,int> report) {
        Directory.CreateDirectory(Root);
        if (!Ready) {
            bool upgrade=Installed;
            if (upgrade && PetIsRunning())
                throw new InvalidOperationException("请先从任务栏退出正在运行的红莉栖，再点启动完成更新。");
            const string managedPath="MateEngineX_Data/Managed";
            string currentManaged=Path.Combine(Runtime,managedPath);
            string installedAssembly=Path.Combine(currentManaged,"Assembly-CSharp.dll");
            bool wired=upgrade && (MatchesHash(installedAssembly,ResetCleanHash) || MatchesHash(installedAssembly,ResetUpgradeHash));
            bool patchInstalled=upgrade && (wired || MatchesHash(installedAssembly,PreviousEngineHash) || MatchesHash(installedAssembly,PreviewEngineHash))
                && MatchesHash(Path.Combine(currentManaged,"undream.llmunity.Runtime.dll"),PreviousChatHash);
            var archive=patchInstalled ? null : Fetch(EngineName,EngineUrl,EngineHash,"首次准备：从 Mate Engine 官方下载（约 831 MB）",report);
            report(upgrade ? "正在更新红莉栖和互动模块…" : "正在解压引擎、安装红莉栖…",-1);
            string stage=Path.Combine(Root, "staging-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try {
                string managed=Path.Combine(stage,managedPath);
                if (patchInstalled) {
                    Directory.CreateDirectory(managed);
                    foreach(var name in new[]{"Assembly-CSharp.dll","undream.llmunity.Runtime.dll"})
                        File.Copy(Path.Combine(currentManaged,name),Path.Combine(managed,name));
                } else if (upgrade) {
                    Directory.CreateDirectory(managed);
                    using(var zip=ZipFile.OpenRead(archive)) {
                        foreach(var name in new[]{"Assembly-CSharp.dll","undream.llmunity.Runtime.dll"})
                            zip.GetEntry(managedPath+"/"+name).ExtractToFile(Path.Combine(managed,name));
                    }
                } else ZipFile.ExtractToDirectory(archive,stage);
                string pack=Path.Combine(stage,"Amadeus"); Directory.CreateDirectory(pack);
                using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Amadeus.Payload"))
                using(var zip=new ZipArchive(stream,ZipArchiveMode.Read)) {
                    foreach(var entry in zip.Entries) {
                        if(entry.FullName != Path.GetFileName(entry.FullName) || entry.FullName=="." || entry.FullName=="..")
                            throw new InvalidDataException("安装包中的文件名无效。");
                        entry.ExtractToFile(Path.Combine(pack,entry.FullName));
                    }
                }
                string extension=Path.Combine(managed,"AmadeusDesk.dll");
                File.Copy(Path.Combine(pack,"AmadeusDesk.dll"),extension);
                string assembly=Path.Combine(managed,"Assembly-CSharp.dll");
                string chat=Path.Combine(managed,"undream.llmunity.Runtime.dll");
                if(wired && patchInstalled) File.Copy(assembly,assembly+".new");
                else if(patchInstalled) Wire(pack,currentManaged,assembly,extension,assembly+".new","--reset-only");
                else {
                    Wire(pack,upgrade ? currentManaged : managed,assembly,extension,assembly+".new");
                    Wire(pack,chat,chat+".new",extension);
                    File.Replace(chat+".new",chat,null);
                }
                File.Replace(assembly+".new",assembly,null);
                File.WriteAllText(Path.Combine(stage,"ready"),PackageVersion);
                if (!upgrade) WriteManager(stage,ChatReady);
                if (upgrade) {
                    RestorePreviouslyResetAvatar();
                    CommitUpgrade(stage,managedPath);
                }
                else if(!Directory.Exists(Runtime)) Directory.Move(stage,Runtime);
                else {
                    string previous=Path.Combine(Root,"previous-"+Guid.NewGuid().ToString("N"));
                    Directory.Move(Runtime,previous);
                    try {Directory.Move(stage,Runtime);} catch {Directory.Move(previous,Runtime);throw;}
                }
            } finally { if(Directory.Exists(stage))Directory.Delete(stage,true); }
        }
        Directory.CreateDirectory(Profile);
        string payload=Path.Combine(Runtime,"Amadeus");
        foreach(string name in new[]{"DrPepper.png","Amadeus.txt"}) {
            string target=Path.Combine(Profile,name);
            if(!File.Exists(target)) File.Copy(Path.Combine(payload,name),target);
        }
        string settings=Path.Combine(Profile,"settings.json");
        if(!File.Exists(settings)) {
            var defaults=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(Path.Combine(payload,"defaults.json")));
            defaults["selectedModelPath"]=Avatar;
            Write(settings,json.Serialize(defaults));
        }
    }

    void RestorePreviouslyResetAvatar() {
        string path=Path.Combine(Profile,"settings.json");
        if(!File.Exists(path)) return;
        var saved=json.Deserialize<Dictionary<string,object>>(File.ReadAllText(path));
        object selected;
        if(saved!=null && (!saved.TryGetValue("selectedModelPath",out selected) || String.IsNullOrEmpty(selected as string))) {
            saved["selectedModelPath"]=Avatar;
            saved["enableRandomAvatar"]=false;
            saved["enableWindowSitting"]=true;
            Write(path,json.Serialize(saved));
        }
    }

    void CommitUpgrade(string stage,string managedPath) {
        // Only launcher-owned files change. Publish the version marker last.
        var paths=Directory.GetFiles(Path.Combine(stage,"Amadeus")).Select(f=>Path.Combine("Amadeus",Path.GetFileName(f)))
            .Concat(new[]{"Assembly-CSharp.dll","undream.llmunity.Runtime.dll","AmadeusDesk.dll"}.Select(n=>Path.Combine(managedPath,n)))
            .Concat(new[]{"ready"}).ToList();
        var applied=new List<string>();
        var backups=Path.Combine(stage,"backup");
        try {
            foreach(var name in paths) {
                var next=Path.Combine(stage,name);
                var target=Path.Combine(Runtime,name);
                var backup=Path.Combine(backups,name);
                Directory.CreateDirectory(Path.GetDirectoryName(backup));
                if(File.Exists(target)) File.Replace(next,target,backup);
                else File.Move(next,target);
                applied.Add(name);
            }
        } catch {
            for(int i=applied.Count-1;i>=0;i--) {
                var target=Path.Combine(Runtime,applied[i]);
                var backup=Path.Combine(backups,applied[i]);
                if(File.Exists(backup)) File.Replace(backup,target,null);
                else File.Delete(target);
            }
            throw;
        }
    }

    static void Wire(string pack,params string[] args) {
        var start=new ProcessStartInfo(Path.Combine(pack,"WireAmadeus.exe"),String.Join(" ",args.Select(Quote))) {
            UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=pack,RedirectStandardError=true
        };
        using(var child=Process.Start(start)) {
            string error=child.StandardError.ReadToEnd(); child.WaitForExit();
            if(child.ExitCode!=0) throw new InvalidDataException("安装互动模块失败。"+error);
        }
    }
    static string Quote(string path) { return "\""+path+"\""; }

    void WriteManager(string dir,bool enabled) {
        string target=Path.Combine(dir,"MateEngineX_Data","StreamingAssets","LLMManager.json");
        var entries=new List<object>();
        if(enabled) entries.Add(new {label="Amadeus local chat",filename=Model,path=Model,lora=false,chatTemplate="chatml",
            url="",embeddingOnly=false,embeddingLength=3584,includeInBuild=true,contextLength=32768});
        Write(target,json.Serialize(new {downloadOnStart=false,modelEntries=entries,debugMode=0,fullLlamaLib=true}));
    }

    public void EnableChat(Action<string,int> report) {
        Directory.CreateDirectory(Path.GetDirectoryName(Model));
        if(!File.Exists(Model)) {
            string source=Fetch(ModelName,ModelUrl,ChatHash,"正在下载本地聊天模型（约 4.68 GB）",report);
            if(Path.GetDirectoryName(source).Equals(Path.Combine(Root,"downloads"),StringComparison.OrdinalIgnoreCase))
                File.Move(source,Model);
            else File.Copy(source,Model);
        }
        WriteManager(Runtime,true);
        Write(Path.Combine(Profile,"local-model.json"),json.Serialize(new {file=Model,template="chatml"}));
    }

    bool PetIsRunning() {
        foreach(var p in Process.GetProcessesByName("MateEngineX")) {
            using(p) {
                try { if(String.Equals(p.MainModule.FileName,Player,StringComparison.OrdinalIgnoreCase)) return true; }
                catch(System.ComponentModel.Win32Exception) {} catch(InvalidOperationException) {}
            }
        }
        return false;
    }

    public void StartPet() {
        if (PetIsRunning()) return;
        Process.Start(new ProcessStartInfo(Player,"--datadir "+Quote(Profile)+" -logFile "+Quote(Path.Combine(Root,"player.log"))) {
            UseShellExecute=false,WorkingDirectory=Runtime
        });
    }
}

using System;
using System.IO;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using LLMUnity;
using UnityEngine;

public static class PetChatProfile
{
    const string DefaultPrompt = "你是 Amadeus 牧濑红莉栖。用简短自然的中文，与桌面另一端的来访者交谈。";
    public static readonly bool IsProbe = Array.IndexOf(Environment.GetCommandLineArgs(),"--amadeus-test") >= 0;
    public static string DirectoryPath {
        get {
            var args = Environment.GetCommandLineArgs();
            for (int i=1;i+1<args.Length;i++)
                if (args[i]=="--datadir") return Path.GetFullPath(args[i+1]);
            return Path.GetFullPath(Path.Combine(Application.dataPath,"..","..","profile"));
        }
    }
    public static string PromptPath() {
        string path=Path.Combine(DirectoryPath,"Amadeus.txt");
        if (!File.Exists(path)) { Directory.CreateDirectory(DirectoryPath); File.WriteAllText(path,DefaultPrompt); }
        return path;
    }
    public static void ConfigureModel(LLM llm) {
        if(llm.remote) return;
        var path=Path.Combine(DirectoryPath,"local-model.json");
        if(!File.Exists(path)) return;
        var config=JObject.Parse(File.ReadAllText(path));
        var file=Path.GetFullPath(Path.Combine(DirectoryPath,(string)config["file"]));
        if(!File.Exists(file)) { Debug.LogWarning("[Amadeus] Preferred local model unavailable.");return; }
        llm.model=file; llm.chatTemplate=(string)config["template"];
        Debug.Log("[Amadeus] Local model "+Path.GetFileName(file));
    }
    public static void ConfigureCharacter(LLMCharacter c) {
        if(c.remote) return;
        c.playerName="user";c.AIName="assistant";c.saveCache=false;
        c.save=IsProbe ? "" : Path.Combine(DirectoryPath,"Amadeus-history");
        c.numPredict=180;
    }
    public static void Apply(LLMCharacter c,string value) {
        if(!c) return;
        var prompt=string.IsNullOrWhiteSpace(value) ? DefaultPrompt : value.Trim();
        if(c.chat==null) { c.prompt=prompt;return; }
        if(c.chat.Count==0 || c.chat[0].role!="system")
            c.chat.Insert(0,new ChatMessage{role="system",content=prompt});
        for(int i=c.chat.Count-1;i>0;i--) if(c.chat[i].role=="system") c.chat.RemoveAt(i);
        if(c.prompt!=prompt || c.chat[0].content!=prompt) c.SetPrompt(prompt,false);
    }
    public static void BeforeSend(LLMCharacter c) {
        if(c) Apply(c,File.ReadAllText(PromptPath()));
    }
    public static List<ChatMessage> ConversationForModel(List<ChatMessage> history) { return history; }
}

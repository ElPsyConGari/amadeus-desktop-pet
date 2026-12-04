using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class ChatWire
{
    static bool IsCall(Instruction i,string name) { return i!=null && (i.OpCode==OpCodes.Call || i.OpCode==OpCodes.Callvirt) && ((MethodReference)i.Operand).Name==name; }
    public static void LinkModel(string[] args)
    {
            using(var chat=AssemblyDefinition.ReadAssembly(args[0]))
            using(var ui=AssemblyDefinition.ReadAssembly(args[2])) {
                var win=chat.MainModule.GetType("LLMUnity.LibraryLoader").NestedTypes.Single(t=>t.Name=="Win32");
                var load=win.Methods.Single(m=>m.Name=="LoadLibrary").PInvokeInfo;
                if(load.EntryPoint!="LoadLibrary" || !load.IsCharSetAnsi)throw new InvalidDataException("Unexpected Windows chat library loader");
                load.EntryPoint="LoadLibraryW";load.IsCharSetUnicode=true;load.IsNoMangle=true;
                var mod=chat.MainModule;var profile=ui.MainModule.GetType("PetChatProfile");
                var llm=mod.GetType("LLMUnity.LLM");var awake=llm.Methods.Single(m=>m.Name=="Awake");
                var startup=awake.Body.GetILProcessor();var first=awake.Body.Instructions[0];
                startup.InsertBefore(first,startup.Create(OpCodes.Ldarg_0));
                startup.InsertBefore(first,startup.Create(OpCodes.Call,mod.ImportReference(profile.Methods.Single(m=>m.Name=="ConfigureModel"))));
                var start=mod.GetType("LLMUnity.LLMCharacter").Methods.Single(m=>m.Name=="Start");
                var filename=start.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="ZomeAI_prompt.txt");
                var combine=filename.Next;
                if(!IsCall(filename.Previous,"get_persistentDataPath") || !IsCall(combine,"Combine"))throw new InvalidDataException("Character prompt path changed.");
                var body=start.Body.GetILProcessor();
                body.Remove(filename.Previous);body.Remove(filename);
                combine.Operand=mod.ImportReference(profile.Methods.Single(m=>m.Name=="PromptPath"));
                var character=mod.GetType("LLMUnity.LLMCharacter");
                var wake=character.Methods.Single(m=>m.Name=="Awake");var ci=wake.Body.GetILProcessor();var begin=wake.Body.Instructions[0];
                ci.InsertBefore(begin,ci.Create(OpCodes.Ldarg_0));
                ci.InsertBefore(begin,ci.Create(OpCodes.Call,mod.ImportReference(profile.Methods.Single(m=>m.Name=="ConfigureCharacter"))));
                var request=character.NestedTypes.Single(t=>t.Name.Contains("<PromptWithQuery>")).Methods.Single(m=>m.Name=="MoveNext");
                var compute=request.Body.Instructions.Single(i=>IsCall(i,"ComputePrompt"));
                var history=request.Body.Instructions.Last(i=>i.Offset<compute.Offset && i.OpCode==OpCodes.Ldfld && ((FieldReference)i.Operand).Name=="chat");
                request.Body.GetILProcessor().InsertAfter(history,Instruction.Create(OpCodes.Call,mod.ImportReference(profile.Methods.Single(m=>m.Name=="ConversationForModel"))));
                chat.Write(args[1]);
            }
    }
    public static void FixChatInput(ModuleDefinition mod,AssemblyDefinition extension)
    {
        var chat=mod.GetType("LLMUnitySamples.ChatBot");
        var input=chat.Fields.Single(f=>f.Name=="inputBubble");
        var bubble=mod.GetType("LLMUnitySamples.InputBubble");
        var layout=extension.MainModule.GetType("PetChatLayout");
        var profile=extension.MainModule.GetType("PetChatProfile");
        var binder=mod.GetType("AISystemPromptBinder");
        var path=binder.Methods.Single(m=>m.Name=="GetFixedPromptPath");
        path.Body.Instructions.Clear();var pb=path.Body.GetILProcessor();
        pb.Append(pb.Create(OpCodes.Call,mod.ImportReference(profile.Methods.Single(m=>m.Name=="PromptPath"))));pb.Append(pb.Create(OpCodes.Ret));
        var save=binder.Methods.Single(m=>m.Name=="ApplyToLLM");
        var reset=save.Body.Instructions.Single(i=>IsCall(i,"SetPrompt"));
        if(reset.Previous.OpCode!=OpCodes.Ldc_I4_1)throw new InvalidDataException("Unexpected system prompt binder.");
        reset.Previous.OpCode=OpCodes.Nop;reset.OpCode=OpCodes.Call;reset.Operand=mod.ImportReference(profile.Methods.Single(m=>m.Name=="Apply"));
        var setReady=mod.ImportReference(layout.Methods.Single(m=>m.Name=="SetReady"));
        var allow=chat.Methods.Single(m=>m.Name=="AllowInput");var at=allow.Body.Instructions[0];var il=allow.Body.GetILProcessor();
        // Model completion can happen while the user is composing a draft or using another window.
        var refocus=allow.Body.Instructions.Single(i=>IsCall(i,"ReActivateInputField"));
        refocus.Previous.OpCode=OpCodes.Ldc_I4_1;refocus.Previous.Operand=null;
        refocus.OpCode=OpCodes.Call;refocus.Operand=setReady;
        il.InsertBefore(at,il.Create(OpCodes.Ldarg_0));il.InsertBefore(at,il.Create(OpCodes.Ldfld,input));
        il.InsertBefore(at,il.Create(OpCodes.Ldc_I4_1));il.InsertBefore(at,il.Create(OpCodes.Callvirt,bubble.Methods.Single(m=>m.Name=="setInteractable")));
        var submit=chat.Methods.Single(m=>m.Name=="onInputFieldSubmit");
        var sendIL=submit.Body.GetILProcessor();var sendStart=submit.Body.Instructions[0];
        sendIL.InsertBefore(sendStart,sendIL.Create(OpCodes.Ldarg_0));sendIL.InsertBefore(sendStart,sendIL.Create(OpCodes.Ldarg_1));
        sendIL.InsertBefore(sendStart,sendIL.Create(OpCodes.Call,mod.ImportReference(layout.Methods.Single(m=>m.Name=="CanSubmit"))));
        sendIL.InsertBefore(sendStart,sendIL.Create(OpCodes.Brtrue,sendStart));sendIL.InsertBefore(sendStart,sendIL.Create(OpCodes.Ret));
        var accepted=submit.Body.Instructions.Single(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="blockInput").Next;
        sendIL.InsertBefore(accepted,sendIL.Create(OpCodes.Ldarg_0));sendIL.InsertBefore(accepted,sendIL.Create(OpCodes.Ldc_I4_0));
        sendIL.InsertBefore(accepted,sendIL.Create(OpCodes.Call,setReady));
        // The generated caret already lives under the new field. The original Find-by-name could return null.
        var fix=bubble.Methods.Single(m=>m.Name=="FixCaretSorting");
        var caret=fix.Body.Instructions.Single(i=>IsCall(i,"Find")).Next.Next;var caretIL=fix.Body.GetILProcessor();
        var originalCaret=fix.Body.Instructions[0];
        caretIL.InsertBefore(originalCaret,caretIL.Create(OpCodes.Ldarg_0));
        caretIL.InsertBefore(originalCaret,caretIL.Create(OpCodes.Ldfld,bubble.Fields.Single(f=>f.Name=="inputField")));
        caretIL.InsertBefore(originalCaret,caretIL.Create(OpCodes.Call,mod.ImportReference(layout.Methods.Single(m=>m.Name=="UsesInlineCaret"))));
        caretIL.InsertBefore(originalCaret,caretIL.Create(OpCodes.Brfalse,originalCaret));caretIL.InsertBefore(originalCaret,caretIL.Create(OpCodes.Ret));
        caretIL.InsertBefore(caret,caretIL.Create(OpCodes.Ldloc_0));caretIL.InsertBefore(caret,caretIL.Create(OpCodes.Brtrue,caret));
        caretIL.InsertBefore(caret,caretIL.Create(OpCodes.Ret));
        // The original unfocused-Update branch disabled the field again immediately after trying to focus it.
        // Let Unity own subsequent clicks and IME focus. Warm-up and completed replies already call AllowInput.
        var update=chat.Methods.Single(m=>m.Name=="Update");
        var refresh=update.Body.Instructions.Single(i=>IsCall(i,"RefreshAvatarIfChanged"));
        var done=(Instruction)update.Body.Instructions.Single(i=>IsCall(i,"inputFocused")).Next.Operand;
        update.Body.GetILProcessor().InsertAfter(refresh,Instruction.Create(OpCodes.Br,done));
        var open=new MethodDefinition("OnEnable",MethodAttributes.Private|MethodAttributes.HideBySig,mod.TypeSystem.Void);
        chat.Methods.Add(open);var body=open.Body.GetILProcessor();var ret=Instruction.Create(OpCodes.Ret);
        body.Append(body.Create(OpCodes.Ldarg_0));body.Append(body.Create(OpCodes.Ldfld,chat.Fields.Single(f=>f.Name=="warmUpDone")));
        body.Append(body.Create(OpCodes.Brfalse,ret));body.Append(body.Create(OpCodes.Ldarg_0));
        body.Append(body.Create(OpCodes.Ldfld,chat.Fields.Single(f=>f.Name=="blockInput")));body.Append(body.Create(OpCodes.Brtrue,ret));
        body.Append(body.Create(OpCodes.Ldarg_0));body.Append(body.Create(OpCodes.Call,allow));body.Append(ret);
        var start=chat.Methods.Single(m=>m.Name=="Start");start.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldstr && (string)i.Operand=="Loading...").Operand="正在加载本地聊天…";
        var first=start.Body.Instructions[0];var setup=start.Body.GetILProcessor();
        setup.InsertBefore(first,setup.Create(OpCodes.Ldarg_0));setup.InsertBefore(first,setup.Create(OpCodes.Call,mod.ImportReference(extension.MainModule.GetType("PetChatLayout").Methods.Single(m=>m.Name=="Attach"))));
        setup.InsertBefore(first,setup.Create(OpCodes.Ldarg_0));setup.InsertBefore(first,setup.Create(OpCodes.Ldstr,"输入消息，按回车发送"));
        setup.InsertBefore(first,setup.Create(OpCodes.Stfld,chat.Fields.Single(f=>f.Name=="inputPlaceholder")));
    }

}

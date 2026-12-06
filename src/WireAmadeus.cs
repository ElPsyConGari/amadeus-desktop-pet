using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

class WireAmadeus
{
    static void LinkDefaultAvatar(ModuleDefinition mod,AssemblyDefinition helper) {
        var reset=mod.GetType("VRMLoader").Methods.Single(m=>m.Name=="ResetModel");
        var choose=helper.MainModule.GetType("QuietArrival").Methods.Single(m=>m.Name=="ResetToKurisu");
        LinkBundledLibrary(mod,helper);
        if(reset.Body.Instructions.Any(i=>(i.Operand as MethodReference)?.FullName==choose.FullName))return;
        var il=reset.Body.GetILProcessor();var original=reset.Body.Instructions[0];
        il.InsertBefore(original,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(original,il.Create(OpCodes.Call,mod.ImportReference(choose)));
        il.InsertBefore(original,il.Create(OpCodes.Brfalse,original));
        il.InsertBefore(original,il.Create(OpCodes.Ret));
    }
    static void LinkBundledLibrary(ModuleDefinition mod,AssemblyDefinition helper) {
        var library=mod.GetType("AvatarLibraryMenu");
        var refresh=library.Methods.Single(m=>m.Name=="RefreshUI");
        var render=helper.MainModule.GetType("QuietArrival").Methods.Single(m=>m.Name=="ShowBundledLibrary");
        var callback=new MethodReference(".ctor",mod.TypeSystem.Void,mod.ImportReference(render.Parameters[2].ParameterType)){HasThis=true};
        callback.Parameters.Add(new ParameterDefinition(mod.TypeSystem.Object));
        callback.Parameters.Add(new ParameterDefinition(mod.TypeSystem.IntPtr));
        var il=refresh.Body.GetILProcessor();
        var first=refresh.Body.Instructions[0];
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldfld,library.Fields.Single(f=>f.Name=="avatarEntries")));
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldftn,library.Methods.Single(m=>m.Name=="SetupAvatarItem")));
        il.InsertBefore(first,il.Create(OpCodes.Newobj,callback));
        il.InsertBefore(first,il.Create(OpCodes.Call,mod.ImportReference(render)));
        il.InsertBefore(first,il.Create(OpCodes.Brfalse,first));
        il.InsertBefore(first,il.Create(OpCodes.Ret));
    }
    static void LinkEdgePeek(ModuleDefinition mod,AssemblyDefinition helper){
        var handler=mod.GetType("AvatarHideHandler");
        var update=handler.Methods.Single(m=>m.Name=="Update");
        var first=update.Body.Instructions[0];var il=update.Body.GetILProcessor();
        var owns=helper.MainModule.GetType("ChibiEdgePeek").Methods.Single(m=>m.Name=="OwnsNative");
        il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(first,il.Create(OpCodes.Ldfld,handler.Fields.Single(f=>f.Name=="animator")));
        il.InsertBefore(first,il.Create(OpCodes.Call,mod.ImportReference(owns)));
        il.InsertBefore(first,il.Create(OpCodes.Brfalse,first));
        il.InsertBefore(first,il.Create(OpCodes.Ret));
    }
    static void LinkStroll(ModuleDefinition mod,AssemblyDefinition helper) {
        var mover=mod.GetType("AvatarLocomotionController");
        var update=mover.Methods.Single(m=>m.Name=="Update");
        var resume=update.Body.Instructions.Single(i=>i.OpCode==OpCodes.Call && ((MethodReference)i.Operand).Name=="ResolveBoundsRenderersSmart").Next;
        var pause=helper.MainModule.GetType("AmadeusCompanion").Methods.Single(m=>m.Name=="PauseNativeStroll");
        var il=update.Body.GetILProcessor();var done=il.Create(OpCodes.Ret);
        il.InsertBefore(resume,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(resume,il.Create(OpCodes.Call,mod.ImportReference(pause)));
        il.InsertBefore(resume,il.Create(OpCodes.Brfalse,resume));
        il.InsertBefore(resume,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(resume,il.Create(OpCodes.Ldfld,mover.Fields.Single(f=>f.Name=="_walking")));
        il.InsertBefore(resume,il.Create(OpCodes.Brfalse,done));
        il.InsertBefore(resume,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(resume,il.Create(OpCodes.Call,mover.Methods.Single(m=>m.Name=="StopWalking")));
        il.InsertBefore(resume,done);
    }
    static void LinkRestOcclusion(ModuleDefinition mod,AssemblyDefinition helper) {
        var windows=mod.GetType("AvatarWindowHandler");
        var sync=windows.Methods.Single(m=>m.Name=="UpdateOccluderQuadsFrameSync");
        var limit=sync.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldfld && ((FieldReference)i.Operand).Name=="maxOtherQuads");
        var actor=windows.Fields.Single(f=>f.Name=="animator");
        var filter=helper.MainModule.GetType("AmadeusCompanion").Methods.Single(m=>m.Name=="BackgroundOccluderLimit");
        var il=sync.Body.GetILProcessor();var next=limit.Next;
        il.InsertBefore(next,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(next,il.Create(OpCodes.Ldfld,actor));
        il.InsertBefore(next,il.Create(OpCodes.Call,mod.ImportReference(filter)));
    }
    static void LinkLimbInput(ModuleDefinition mod,AssemblyDefinition helper) {
        var hands=mod.GetType("HandHolder");
        var owner=hands.Fields.Single(f=>f.Name=="avatarAnimator");
        var limbs=helper.MainModule.GetType("ChibiLimbControl");
        var skip=mod.ImportReference(limbs.Methods.Single(m=>m.Name=="OwnsNativeHands"));
        foreach(var method in hands.Methods.Where(m=>m.Name=="Update" || m.Name=="OnAnimatorIK")) {
            var il=method.Body.GetILProcessor();var first=method.Body.Instructions[0];
            il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first,il.Create(OpCodes.Ldfld,owner));
            il.InsertBefore(first,il.Create(OpCodes.Call,skip));
            il.InsertBefore(first,il.Create(OpCodes.Brfalse,first));
            il.InsertBefore(first,il.Create(OpCodes.Ret));
        }
        var close=mod.GetType("AvatarBigScreenTouchHandler");
        var touch=close.Methods.Single(m=>m.Name=="Update");
        var held=touch.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="GetMouseButton");
        var guard=touch.Body.GetILProcessor();
        guard.InsertBefore(held,guard.Create(OpCodes.Ldarg_0));
        guard.InsertBefore(held,guard.Create(OpCodes.Ldfld,close.Fields.Single(f=>f.Name=="avatarAnimator")));
        held.Operand=mod.ImportReference(limbs.Methods.Single(m=>m.Name=="NativeHairHeld"));
        var setAnimation=mod.ImportReference(limbs.Methods.Single(m=>m.Name=="NativeHairAnimation"));
        foreach(var set in touch.Body.Instructions.Where(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="SetBool")) {
            set.OpCode=OpCodes.Call;set.Operand=setAnimation;
        }
    }
    static void LinkFraming(ModuleDefinition mod, AssemblyDefinition helper) {
        var framing=helper.MainModule.GetType("ChibiFraming");
        var scale=mod.GetType("AvatarScaleController");
        var wheel=scale.Methods.Single(m=>m.Name=="Update");
        var il=wheel.Body.GetILProcessor();
        var first=wheel.Body.Instructions[0];
        foreach(var name in new[]{"avatarSizeSlider","minSize","maxSize","targetSize"}){
            il.InsertBefore(first,il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(first,il.Create(name=="avatarSizeSlider" ? OpCodes.Ldfld : OpCodes.Ldflda,scale.Fields.Single(f=>f.Name==name)));
        }
        il.InsertBefore(first,il.Create(OpCodes.Call,mod.ImportReference(framing.Methods.Single(m=>m.Name=="RefreshRange"))));
        var read=wheel.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="get_mouseScrollDelta");
        read.Operand=mod.ImportReference(framing.Methods.Single(m=>m.Name=="ScrollDelta"));

        var big=mod.GetType("AvatarBigScreenHandler");
        var activate=big.Methods.Single(m=>m.Name=="ActivateBigScreen");
        var save=activate.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="SaveCameraState");
        il=activate.Body.GetILProcessor();
        il.InsertBefore(save,il.Create(OpCodes.Dup));
        il.InsertBefore(save,il.Create(OpCodes.Call,mod.ImportReference(framing.Methods.Single(m=>m.Name=="BeginPortrait"))));
        var glide=big.NestedTypes.Single(t=>t.Name.StartsWith("<GlideAvatarDesktop>"));
        var fade=big.NestedTypes.Single(t=>t.Name.StartsWith("<FadeCameraY>"));
        var moving=glide.Methods.Single(m=>m.Name=="MoveNext");
        var native=moving.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="MoveWindow");
        il=moving.Body.GetILProcessor();
        foreach(var branch in moving.Body.Instructions.Where(i=>i.OpCode==OpCodes.Brfalse_S))branch.OpCode=OpCodes.Brfalse;
        il.InsertBefore(native,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(native,il.Create(OpCodes.Ldfld,glide.Fields.Single(f=>f.Name=="<>4__this")));
        native.Operand=mod.ImportReference(framing.Methods.Single(m=>m.Name=="MovePortrait"));
        foreach(var method in new[]{moving,fade.Methods.Single(m=>m.Name=="MoveNext"),big.Methods.Single(m=>m.Name=="UpdateBigScreenCamera")}){
            foreach(var get in method.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldfld && i.Operand is FieldReference)){
                var field=(FieldReference)get.Operand;
                if(field.DeclaringType.Name!=big.Name)continue;
                string name=field.Name=="TargetZoom" ? "Zoom" : field.Name=="YOffset" ? "Offset" : field.Name=="FadeYOffset" ? "Fade" : null;
                if(name==null)continue;
                get.OpCode=OpCodes.Call;get.Operand=mod.ImportReference(framing.Methods.Single(m=>m.Name==name));
            }
        }
    }
    static void LinkCover(ModuleDefinition mod, AssemblyDefinition helper) {
        var handler = mod.GetType("PetVoiceReactionHandler");
        var permitted = handler.Methods.Single(m => m.Name == "IsRegionAllowedByGender");
        var skip = helper.MainModule.GetType("QuietArrival").Methods.Single(m => m.Name == "SuppressCover");
        var il = permitted.Body.GetILProcessor();
        var original = permitted.Body.Instructions[0];
        il.InsertBefore(original, il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(original, il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(original, il.Create(OpCodes.Call, mod.ImportReference(skip)));
        il.InsertBefore(original, il.Create(OpCodes.Brfalse, original));
        il.InsertBefore(original, il.Create(OpCodes.Ldc_I4_0));
        il.InsertBefore(original, il.Create(OpCodes.Ret));
    }

    static void LinkArrival(ModuleDefinition mod, AssemblyDefinition helper) {
        var loader=mod.GetType("VRMLoader");
        var quiet=helper.MainModule.GetType("QuietArrival");
        var assign=loader.Methods.Single(m=>m.Name=="AssignAnimatorController");
        var setter=assign.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="set_runtimeAnimatorController");
        setter.OpCode=OpCodes.Call;
        setter.Operand=mod.ImportReference(quiet.Methods.Single(m=>m.Name=="Assign"));
        // This delayed native coroutine rebinds again after the loader's
        // synchronous finalization, resetting every layer to its entry.
        var rebind=mod.GetType("AvatarRebindHandler").Methods.Single(m=>m.Name=="RebindTree");
        var reset=rebind.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="Rebind");
        var evaluate=rebind.Body.Instructions.SkipWhile(i=>i!=reset).First(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="Update");
        var rebindIl=rebind.Body.GetILProcessor();
        var actor=Instruction.Create(reset.Previous.OpCode);
        rebindIl.InsertAfter(evaluate,actor);
        rebindIl.InsertAfter(actor,Instruction.Create(OpCodes.Call,mod.ImportReference(quiet.Methods.Single(m=>m.Name=="AfterRebind"))));

        var load=loader.Methods.Single(m=>m.Name=="LoadVRM");
        var top=load.Body.Instructions[0];
        var il=load.Body.GetILProcessor();
        il.InsertBefore(top,il.Create(OpCodes.Ldarg_0));
        il.InsertBefore(top,il.Create(OpCodes.Ldarg_1));
        il.InsertBefore(top,il.Create(OpCodes.Call,mod.ImportReference(quiet.Methods.Single(m=>m.Name=="BeginLoad"))));
        var state=loader.NestedTypes.Single(t=>t.Name.StartsWith("<LoadVRM>d__",StringComparison.Ordinal));
        var owner=state.Fields.Single(f=>f.Name=="<>4__this");
        var move=state.Methods.Single(m=>m.Name=="MoveNext");
        var complete=mod.ImportReference(quiet.Methods.Single(m=>m.Name=="FinishLoad"));
        var results=move.Body.Instructions.Where(i=>i.Operand is MethodReference && 
            (((MethodReference)i.Operand).Name=="SetResult" || ((MethodReference)i.Operand).Name=="SetException") &&
            ((MethodReference)i.Operand).DeclaringType.Name=="AsyncVoidMethodBuilder").ToArray();
        if(results.Length!=2) throw new InvalidDataException("Expected success and failure exits for LoadVRM");
        il=move.Body.GetILProcessor();
        foreach(var end in results) {
            il.InsertBefore(end,il.Create(OpCodes.Ldarg_0));
            il.InsertBefore(end,il.Create(OpCodes.Ldfld,owner));
            il.InsertBefore(end,il.Create(OpCodes.Call,complete));
        }
    }
    static void Main(string[] args) {
        try { Link(args); }
        catch(Exception ex) {
            for(var e=ex;e!=null;e=e.InnerException) {
                Console.Error.WriteLine(e.GetType().FullName);
                try { Console.Error.WriteLine(e.Message); } catch { }
            }
            Environment.ExitCode=1;
        }
    }
    static void Link(string[] args) {
        if(args.Length==3){ChatWire.LinkModel(args);return;}
        var resolver=new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetFullPath(args[0]));
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2])));
        var opts=new ReaderParameters{AssemblyResolver=resolver,InMemory=true};
        using(var engine=AssemblyDefinition.ReadAssembly(args[1],opts))
        using(var helper=AssemblyDefinition.ReadAssembly(args[2],opts)) {
            var mod=engine.MainModule;
            LinkDefaultAvatar(mod,helper);
            if(args.Length==5 && args[4]=="--reset-only"){
                engine.Write(args[3]);return;
            }
            LinkFraming(mod,helper);
            LinkEdgePeek(mod,helper);
            LinkStroll(mod,helper);
            LinkRestOcclusion(mod,helper);
            LinkLimbInput(mod,helper);
            LinkArrival(mod,helper);
            LinkCover(mod,helper);
            var selector=mod.GetType("Xamin.CircleSelector");
            var build=selector.Methods.Single(m=>m.Name=="BuildButtons");
            var count=build.Body.Instructions.First(i=>i.OpCode==OpCodes.Stfld && ((FieldReference)i.Operand).Name=="buttonCount");
            if(count.Previous.OpCode!=OpCodes.Ldloc_0 || !build.Body.Variables[1].VariableType.FullName.Contains("List`1<UnityEngine.GameObject>"))
                throw new InvalidDataException("Unexpected radial button list");
            var append=build.Body.GetILProcessor();
            count.Previous.OpCode=OpCodes.Ldarg_0;
            append.InsertBefore(count,append.Create(OpCodes.Ldloc_1));
            append.InsertBefore(count,append.Create(OpCodes.Call,mod.ImportReference(helper.MainModule.GetType("ChibiLighting").Methods.Single(m=>m.Name=="AddSegment"))));
            append.InsertBefore(count,append.Create(OpCodes.Dup));
            append.InsertBefore(count,append.Create(OpCodes.Stloc_0));
            var limit=build.Body.Instructions.Single(i=>i.OpCode==OpCodes.Ldc_I4_S && (sbyte)i.Operand==11);
            limit.Operand=(sbyte)14;
            var circleInput=selector.Methods.Single(m=>m.Name=="CheckForInput");
            var guard=circleInput.Body.GetILProcessor();var normal=circleInput.Body.Instructions[0];
            var blocks=helper.MainModule.GetType("ChibiLighting").Methods.Single(m=>m.Name=="BlocksCircle");
            guard.InsertBefore(normal,guard.Create(OpCodes.Ldarg_0));
            guard.InsertBefore(normal,guard.Create(OpCodes.Call,mod.ImportReference(blocks)));
            guard.InsertBefore(normal,guard.Create(OpCodes.Brfalse,normal));
            guard.InsertBefore(normal,guard.Create(OpCodes.Ret));
            var tracking=mod.GetType("AvatarMouseTracking");
            var routine=tracking.Methods.Single(m=>m.Name=="LateUpdate");
            var before=routine.Body.Instructions[0];var il=routine.Body.GetILProcessor();
            foreach(var name in new[]{"animator","mainCam","enableMouseTracking","headBlend","eyeBlend"}) {
                il.InsertBefore(before,il.Create(OpCodes.Ldarg_0));
                il.InsertBefore(before,il.Create(OpCodes.Ldfld,tracking.Fields.Single(f=>f.Name==name)));
            }
            var update=helper.MainModule.GetType("AmadeusCompanion").Methods.Single(m=>m.Name=="TryUpdate");
            il.InsertBefore(before,il.Create(OpCodes.Call,mod.ImportReference(update)));
            il.InsertBefore(before,il.Create(OpCodes.Brfalse,before));
            il.InsertBefore(before,il.Create(OpCodes.Ret));
            ChatWire.FixChatInput(mod,helper);
            var facial=mod.GetType("UniversalBlendshapes");
            var face=facial.Methods.Single(m=>m.Name=="LateUpdate");
            var write=face.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="SetWeight");
            var compose=helper.MainModule.GetType("AmadeusCompanion").Methods.Single(m=>m.Name=="BlendNativeFace");
            var faceIl=face.Body.GetILProcessor();faceIl.InsertBefore(write,faceIl.Create(OpCodes.Ldarg_0));
            faceIl.InsertBefore(write,faceIl.Create(OpCodes.Ldfld,facial.Fields.Single(f=>f.Name=="vrm1")));
            write.OpCode=OpCodes.Call;write.Operand=mod.ImportReference(compose);
            var drag=mod.GetType("AvatarAnimatorController").Methods.Single(m=>m.Name=="Update");
            var down=drag.Body.Instructions.Single(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="GetMouseButtonDown");
            drag.Body.GetILProcessor().InsertBefore(down,Instruction.Create(OpCodes.Ldarg_0));
            down.OpCode=OpCodes.Call;down.Operand=mod.ImportReference(helper.MainModule.GetType("AmadeusCompanion").Methods.Single(m=>m.Name=="BeginNativeDrag"));
            engine.Write(args[3]);
        }
    }
}

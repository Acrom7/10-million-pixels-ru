using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using Mono.Cecil;
using Mono.Cecil.Cil;

class Patch {
    static ModuleDefinition game;
    static TypeDefinition russian;
    static MethodReference Hook(string name) {
        return game.ImportReference(russian.Methods.Single(m=>m.Name==name));
    }
    static MethodDefinition Find(string type,string method) {
        return game.GetType(type).Methods.Single(m=>m.Name==method);
    }
    static void Entry(string type,string method,string name) {
        var m=Find(type,method);
        var gen=m.Body.GetILProcessor();
        var start=m.Body.Instructions.First();
        gen.InsertBefore(start,gen.Create(OpCodes.Ldarg_0));
        if(name=="PlaceIcons") gen.InsertBefore(start,gen.Create(OpCodes.Ldarg_1));
        gen.InsertBefore(start,gen.Create(OpCodes.Call,Hook(name)));
        if(name=="PlaceIcons") {
            gen.InsertBefore(start,gen.Create(OpCodes.Brfalse,start));
            gen.InsertBefore(start,gen.Create(OpCodes.Ret));
        }
    }
    static void ExitHook(string type,string method,string name) {
        var m=Find(type,method);
        var gen=m.Body.GetILProcessor();
        foreach(var ret in m.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ret).ToArray()) {
            ret.OpCode=OpCodes.Call;
            ret.Operand=Hook(name);
            gen.InsertAfter(ret,gen.Create(OpCodes.Ret));
        }
    }
    public static void Apply(string input, string runtime, string output) {
        var resolver=new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(Path.GetDirectoryName(input));
        resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(runtime)));
        var rp=new ReaderParameters {AssemblyResolver=resolver, InMemory=true};
        using (game=ModuleDefinition.ReadModule(input,rp))
        using (var mod=ModuleDefinition.ReadModule(runtime,rp)) {
            russian=mod.GetType("PixelsRU.Russian");
            Entry("SettingsManager","Awake","Init");
            Entry("StatsDialogueLocalization","ChangeIconOffset","PlaceIcons");
            ExitHook("SettingsManager","SetLanguage","Remember");
            ExitHook("SettingsManager","SetLanguageFromCorner","Remember");
            ExitHook("Merging","GetMergeBallName","Translate");
            var tokens = new HashSet<string>(Installer.ReadText("tokens").Split(new[]{'\n'},StringSplitOptions.RemoveEmptyEntries));
            var owners=new HashSet<string>{"UpgradeManager","PointsManager","StatsDialogue","StatsBallRecallDialogue","GoldenUpgradeManager","GoldenPixelCollectedScreen","PopupManager","SaveSlotMenu"};
            foreach(var type in game.Types.Where(t=>owners.Contains(t.Name))) {
                foreach(var m in type.Methods.Where(m=>m.HasBody)) {
                    var il=m.Body.GetILProcessor();
                    var found=m.Body.Instructions.Where(i=>i.OpCode==OpCodes.Ldstr && (tokens.Contains(Convert.ToBase64String(Installer.Digest(System.Text.Encoding.UTF8.GetBytes((string)i.Operand)))) || (m.Name=="UpdateActiveCooldown" && (string)i.Operand=="("))).ToArray();
                    if(found.Length==0) continue;
                    // Keep branch targets valid if the added calls extend a short jump.
                    foreach(var ins in m.Body.Instructions) {
                        if(ins.OpCode.OperandType!=OperandType.ShortInlineBrTarget) continue;
                        var field=typeof(OpCodes).GetFields().Single(f=>f.FieldType==typeof(OpCode) && ((OpCode)f.GetValue(null)).Name==ins.OpCode.Name.Substring(0,ins.OpCode.Name.Length-2));
                        ins.OpCode=(OpCode)field.GetValue(null);
                    }
                    foreach(var ins in found) {
                        il.InsertAfter(ins,il.Create(OpCodes.Call,Hook("Translate")));
                    }
                }
            }
            game.Write(output);
        }
    }
}

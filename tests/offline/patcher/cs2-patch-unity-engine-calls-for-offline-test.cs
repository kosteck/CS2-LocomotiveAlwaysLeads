// Works only on copies in the scratch folder. Unity's engine calls do not exist outside the game, so each one
// is redirected to a same-named method in EngineStubs.dll, or made to throw its own name if there is none.
using System;
using System.IO;
using System.Linq;
using Colossal.Mono.Cecil;
using Colossal.Mono.Cecil.Cil;

static class Patcher
{
    static int Main(string[] args)
    {
        string dir = args[0];
        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(dir);
        var stubs = AssemblyDefinition.ReadAssembly(Path.Combine(dir, "EngineStubs.dll"), new ReaderParameters { AssemblyResolver = resolver }).MainModule.GetType("EngineStubs");
        foreach (string name in args.Skip(1))
        {
            // "File.dll!Type" instead empties Type.OnCreate: for game systems that are only needed by name or order.
            string[] parts = name.Split('!');
            string path = Path.Combine(dir, parts[0]);
            var asm = AssemblyDefinition.ReadAssembly(new MemoryStream(File.ReadAllBytes(path)), new ReaderParameters { AssemblyResolver = resolver });
            if (parts.Length == 2)
            {
                foreach (string typeName in parts[1].Split(','))
                {
                    var onCreate = asm.MainModule.GetType(typeName).Methods.Single(m => m.Name == "OnCreate");
                    onCreate.Body = new MethodBody(onCreate);
                    onCreate.Body.GetILProcessor().Emit(OpCodes.Ret);
                    Console.WriteLine(parts[0] + ": emptied " + typeName + ".OnCreate");
                }
                asm.Write(path);
                continue;
            }
            int total = 0, mapped = 0;
            foreach (var type in asm.MainModule.GetTypes())
                foreach (var method in type.Methods.Where(m => m.IsInternalCall))
                {
                    total++;
                    method.IsInternalCall = false;
                    method.ImplAttributes = MethodImplAttributes.IL | MethodImplAttributes.Managed;
                    method.Body = new MethodBody(method);
                    var il = method.Body.GetILProcessor();
                    var stub = stubs.Methods.FirstOrDefault(s => s.Name == type.Name + "_" + method.Name && s.Parameters.Count == method.Parameters.Count + (method.HasThis ? 1 : 0));
                    if (stub == null)
                    {
                        il.Emit(OpCodes.Ldstr, type.FullName + "::" + method.Name + "/" + method.Parameters.Count);
                        il.Emit(OpCodes.Newobj, asm.MainModule.ImportReference(typeof(NotSupportedException).GetConstructor(new[] { typeof(string) })));
                        il.Emit(OpCodes.Throw);
                        continue;
                    }
                    mapped++;
                    for (int i = 0; i < stub.Parameters.Count; i++)
                        il.Emit(OpCodes.Ldarg, i - (method.HasThis ? 1 : 0) < 0 ? method.Body.ThisParameter : method.Parameters[i - (method.HasThis ? 1 : 0)]);
                    il.Emit(OpCodes.Call, asm.MainModule.ImportReference(stub));
                    il.Emit(OpCodes.Ret);
                }
            asm.Write(path);
            Console.WriteLine(name + ": engine calls " + total + ", provided " + mapped);
        }
        return 0;
    }
}

using System;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Patches BepInEx's Il2CppInterop.Runtime.dll so that
// InjectorHelpers.FindClassInit() first tries the exported il2cpp API
// functions that ARE Class::Init (il2cpp_class_init / the thin wrapper
// il2cpp_runtime_class_init), and only then falls back to the original
// byte-signature scan (Windows) and the (dangerous) mono substitutes.
// This fixes the Linux segfault:
//   "Class::Init signatures have been exhausted, using a substitute!"
// where the clang-built GameAssembly.so doesn't match the MSVC-shaped
// bundled signatures and a wrong-semantics substitute gets called.

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length < 2)
        {
            Console.Error.WriteLine("Usage: Il2CppInteropPatcher <input.dll> <output.dll>");
            return 2;
        }

        var input = args[0];
        var output = args[1];

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(System.IO.Path.GetDirectoryName(input)!);
        var parameters = new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = false };
        using var assembly = AssemblyDefinition.ReadAssembly(input, parameters);

        var injectorHelpers = assembly.MainModule.Types
            .FirstOrDefault(t => t.FullName == "Il2CppInterop.Runtime.Injection.InjectorHelpers");
        if (injectorHelpers == null)
        {
            Console.Error.WriteLine("InjectorHelpers type not found");
            return 1;
        }

        var findClassInit = injectorHelpers.Methods.FirstOrDefault(m => m.Name == "FindClassInit");
        if (findClassInit == null)
        {
            Console.Error.WriteLine("FindClassInit method not found");
            return 1;
        }

        var tryGetExport = injectorHelpers.Methods.FirstOrDefault(m => m.Name == "TryGetIl2CppExport");
        if (tryGetExport == null)
        {
            Console.Error.WriteLine("TryGetIl2CppExport method not found");
            return 1;
        }

        // reuse the existing generic Marshal.GetDelegateForFunctionPointer<d_ClassInit> reference
        var marshalCall = findClassInit.Body.Instructions
            .FirstOrDefault(i => i.OpCode == OpCodes.Call &&
                                  i.Operand is GenericInstanceMethod gim &&
                                  gim.Name == "GetDelegateForFunctionPointer");
        if (marshalCall == null)
        {
            Console.Error.WriteLine("GetDelegateForFunctionPointer call not found in body");
            return 1;
        }

        var marshalRef = (GenericInstanceMethod)marshalCall.Operand;

        // local for the out IntPtr
        var intPtrType = findClassInit.Module.TypeSystem.IntPtr;
        var local = new VariableDefinition(intPtrType);
        findClassInit.Body.Variables.Add(local);
        findClassInit.Body.InitLocals = true;

        var il = findClassInit.Body.GetILProcessor();
        var firstOriginal = findClassInit.Body.Instructions[0];

        Instruction firstBlockStart = null;
        foreach (var exportName in new[] { "il2cpp_runtime_class_init", "il2cpp_class_init" })
        {
            // Inserted in reverse order so the class_init check falls through
            // to the runtime_class_init check, which falls through to the
            // original signature scan.
            //   if (!TryGetIl2CppExport(name, out var addr)) goto next;
            //   return Marshal.GetDelegateForFunctionPointer<d_ClassInit>(addr);
            var ldstr = il.Create(OpCodes.Ldstr, exportName);
            var ldloca = il.Create(OpCodes.Ldloca_S, local);
            var callTry = il.Create(OpCodes.Call, tryGetExport);
            // branch target: the next block if there is one, else original code
            var branch = il.Create(OpCodes.Brfalse_S, firstBlockStart ?? firstOriginal);
            var ldloc = il.Create(OpCodes.Ldloc, local);
            var callMarshal = il.Create(OpCodes.Call, marshalRef);
            var ret = il.Create(OpCodes.Ret);

            var anchor = firstBlockStart ?? firstOriginal;
            il.InsertBefore(anchor, ldstr);
            il.InsertBefore(anchor, ldloca);
            il.InsertBefore(anchor, callTry);
            il.InsertBefore(anchor, branch);
            il.InsertBefore(anchor, ldloc);
            il.InsertBefore(anchor, callMarshal);
            il.InsertBefore(anchor, ret);

            firstBlockStart = ldstr;
        }

        assembly.Write(output);
        Console.WriteLine($"Patched FindClassInit written to {output}");
        return 0;
    }
}

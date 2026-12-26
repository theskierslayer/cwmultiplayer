using System;
using System.Reflection;
using HarmonyLib;

/// <summary>
/// Attaches every probe hook to a given copy of the game code, outside the game.
/// Run from a folder holding the probe, BepInEx core files and that game's Managed files.
/// </summary>
public static class HookCheck
{
    public static int Main()
    {
        // Unity's cut-down System libraries carry a version desktop Mono does not know, so use the local ones.
        AppDomain.CurrentDomain.AssemblyResolve += (sender, args) =>
        {
            string name = new AssemblyName(args.Name).Name;
            return name == "System" ? typeof(Uri).Assembly
                : name == "System.Core" ? typeof(System.Linq.Enumerable).Assembly : null;
        };
        return Run();
    }

    private static int Run()
    {
        Console.WriteLine("game code id " + typeof(Vessel).Module.ModuleVersionId);
        int failed = CWMultiplayer.Probe.Hooks.Install(new Harmony("hookcheck"), Console.WriteLine, Console.WriteLine);
        // Force every probe method to compile, which fails if it uses a field or method this copy lacks.
        foreach (Type type in typeof(CWMultiplayer.Probe.Hooks).Assembly.GetTypes())
        {
            foreach (MethodInfo m in type.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Static
                | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                if (m.GetMethodBody() == null || m.ContainsGenericParameters)
                {
                    continue; // Nothing to compile: Windows calls, delegates and unfilled generics.
                }
                try
                {
                    System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle);
                    m.MethodHandle.GetFunctionPointer();
                }
                catch (Exception e)
                {
                    failed++;
                    Console.WriteLine("cannot compile " + type.Name + "." + m.Name + ": " + e.Message);
                }
            }
        }
        Console.WriteLine(failed == 0 ? "ALL OK" : failed + " FAILED");
        return failed;
    }
}

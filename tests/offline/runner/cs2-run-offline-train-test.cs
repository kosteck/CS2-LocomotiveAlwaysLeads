using System;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;

static class Runner
{
    static int Main(string[] args)
    {
        string dir = args[0];
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = Path.Combine(dir, name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        var test = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(dir, "CS2LocomotiveOfflineTest.dll"));
        try
        {
            return (int)test.GetType("TrainDepartureOfflineTest", true).GetMethod("Run").Invoke(null, null);
        }
        catch (TargetInvocationException e) { Console.WriteLine("RUNNER EXCEPTION " + e.InnerException); return 2; }
    }
}

// SPDX-License-Identifier: Apache-2.0
// Host-side adaptation of LemonLoader's Il2CppInterop.ExecuteInterop pipeline.
using AsmResolver.DotNet;
using AsmResolver.DotNet.Serialized;
using Il2CppInterop.Generator;
using Il2CppInterop.Common;
using Il2CppInterop.Generator.Runners;
using Microsoft.Extensions.Logging;

if (args.Length is < 4 or > 5)
{
    Console.Error.WriteLine("Usage: InteropGenerator <dumped DLL directory> <Unity DLL directory> <libil2cpp.so> <new output directory> [--no-unstrip]");
    return 2;
}
try
{
    var input = Path.GetFullPath(args[0]);
    var unity = Path.GetFullPath(args[1]);
    var binary = Path.GetFullPath(args[2]);
    var output = Path.GetFullPath(args[3]);
    if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
        throw new IOException("Output directory must be new or empty.");
    Directory.CreateDirectory(output);
    var resolver = new InteropResolver();
    var assemblies = Directory.GetFiles(input, "*.dll").Select(path =>
    {
        var module = ModuleDefinition.FromFile(path, new ModuleReaderParameters { ModuleResolver = resolver });
        // Il2CppDumper can omit Param rows for unnamed parameters. The bundled
        // generator dereferences Parameter.Definition; normalize only absent rows.
        foreach (var type in module.GetAllTypes())
            foreach (var method in type.Methods)
                foreach (var parameter in method.Parameters)
                    parameter.GetOrCreateDefinition();
        resolver.Add(module);
        return module.Assembly!;
    }).ToList();
    var opts = new GeneratorOptions
    {
        GameAssemblyPath = binary,
        Source = assemblies,
        OutputDir = output,
        UnityBaseLibsDir = args.Length == 5 && args[4] == "--no-unstrip" ? null : unity,
        Parallel = false,
        Il2CppPrefixMode = GeneratorOptions.PrefixMode.OptOut,
    };
    var trusted = (string?)AppDomain.CurrentDomain.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
    AppDomain.CurrentDomain.SetData("TRUSTED_PLATFORM_ASSEMBLIES", trusted + Path.PathSeparator +
        string.Join(Path.PathSeparator, Directory.GetFiles(unity, "*.dll")));
    Il2CppInteropGenerator.Create(opts).AddLogger(new ConsoleLogger()).AddInteropAssemblyGenerator().Run();
    if (args.Length == 4)
    {
        var sceneModule = ModuleDefinition.FromFile(Path.Combine(output, "UnityEngine.CoreModule.dll"));
        var scene = sceneModule.GetAllTypes().Single(t => t.FullName == "UnityEngine.SceneManagement.Scene");
        foreach (var name in new[] { "get_buildIndex", "get_name" })
        {
            var method = scene.Methods.SingleOrDefault(m => m.Name == name);
            if (method?.CilMethodBody == null || method.CilMethodBody.Instructions.Any(i => i.OpCode.Code == AsmResolver.PE.DotNet.Cil.CilCode.Throw))
                throw new InvalidDataException("Required Unity scene API was not restored: " + name);
        }
        Console.WriteLine("VERIFIED required Unity scene callbacks");
    }
    Console.WriteLine($"GENERATED {Directory.GetFiles(output, "*.dll").Length} assemblies in {output}");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception);
    return 1;
}

sealed class ConsoleLogger : ILogger
{
    public IDisposable BeginScope<TState>(TState state) => NoopScope.Instance;
    public bool IsEnabled(LogLevel level) => level >= LogLevel.Information;
    public void Log<TState>(LogLevel level, EventId id, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(level)) Console.WriteLine($"[{level}] {formatter(state, exception)}");
    }
}

sealed class NoopScope : IDisposable
{
    public static readonly NoopScope Instance = new();
    public void Dispose() { }
}

sealed class InteropResolver : INetModuleResolver
{
    private readonly Dictionary<string, ModuleDefinition> cache = new(StringComparer.Ordinal);
    public void Add(ModuleDefinition module) => cache[module.Name!] = module;
    public ModuleDefinition? Resolve(string name) => cache.GetValueOrDefault(name);
}


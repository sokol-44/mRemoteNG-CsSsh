using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using System.Text;

namespace mRemoteNG.Plugins.CsSsh;

internal static class PluginDependencyResolver
{
    private static readonly object Sync = new();
    private static bool _installed;
    private static string? _pluginDir;
    private static string? _logPath;
    private static int _managedHits;
    private static int _managedMisses;
    private static int _nativeHits;
    private static int _nativeMisses;

    public static void Install()
    {
        if (_installed)
            return;

        lock (Sync)
        {
            if (_installed)
                return;

            string assemblyPath = typeof(PluginDependencyResolver).Assembly.Location;
            _pluginDir = Path.GetDirectoryName(assemblyPath);
            string baseDir = AppContext.BaseDirectory;
            _logPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "mRemoteNG",
                "CsSshPlugin.log");

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_logPath)!);
                File.AppendAllText(_logPath, $"\n=== CsSsh plugin resolver install {DateTime.Now:O} ===\n");
                Log($"assembly={assemblyPath}");
                Log($"pluginDir={_pluginDir}");
                Log($"appBase={baseDir}");
                Log($"arch={RuntimeInformation.ProcessArchitecture}");
                Log($"tfm={RuntimeInformation.FrameworkDescription}");
            }
            catch
            {
                // best effort
            }

            string disableFlag = Path.Combine(_pluginDir ?? baseDir, "CsSsh", "_noresolver.flag");
            string disableFlag2 = Path.Combine(_pluginDir ?? baseDir, "_noresolver.flag");
            if (File.Exists(disableFlag) || File.Exists(disableFlag2))
            {
                Log($"resolver DISABLED by flag (A/B test). checked={disableFlag} | {disableFlag2}");
                _installed = true;
                DumpRelevantLoadedAssemblies("install-noresolver");
                return;
            }

            AssemblyLoadContext.Default.Resolving += OnResolving;
            AssemblyLoadContext.Default.ResolvingUnmanagedDll += OnResolvingUnmanagedDll;
            _installed = true;
            Log("resolver installed");

            DumpRelevantLoadedAssemblies("install");
        }
    }

    public static void DumpSummary(string reason)
    {
        Log($"summary reason={reason} managedHits={_managedHits} managedMisses={_managedMisses} nativeHits={_nativeHits} nativeMisses={_nativeMisses}");
        DumpRelevantLoadedAssemblies(reason);
    }

    private static Assembly? OnResolving(AssemblyLoadContext context, AssemblyName assemblyName)
    {
        if (_pluginDir is null || string.IsNullOrEmpty(assemblyName.Name))
            return null;

        string fileName = assemblyName.Name + ".dll";
        foreach (string candidate in ProbeManaged(fileName))
        {
            bool exists = File.Exists(candidate);
            Log($"managed probe name={assemblyName.FullName} exists={exists} path={candidate}");
            if (exists)
            {
                try
                {
                    Assembly loaded = context.LoadFromAssemblyPath(candidate);
                    _managedHits++;
                    Log($"managed HIT name={assemblyName.Name} loaded={loaded.Location}");
                    return loaded;
                }
                catch (Exception ex)
                {
                    Log($"managed ERROR name={assemblyName.Name} path={candidate} ex={ex.GetType().Name}: {ex.Message}");
                }
            }
        }

        _managedMisses++;
        Log($"managed MISS name={assemblyName.FullName}");
        return null;
    }

    private static nint OnResolvingUnmanagedDll(Assembly assembly, string unmanagedDllName)
    {
        if (_pluginDir is null)
            return nint.Zero;

        foreach (string candidate in ProbeNative(unmanagedDllName))
        {
            bool exists = File.Exists(candidate);
            Log($"native probe dll={unmanagedDllName} exists={exists} path={candidate}");
            if (!exists)
                continue;

            if (NativeLibrary.TryLoad(candidate, out nint handle))
            {
                _nativeHits++;
                Log($"native HIT dll={unmanagedDllName} handle=0x{handle.ToInt64():X} path={candidate}");
                return handle;
            }

            Log($"native TryLoad failed dll={unmanagedDllName} path={candidate}");
        }

        _nativeMisses++;
        Log($"native MISS dll={unmanagedDllName} requestingAssembly={assembly.GetName().Name}");
        return nint.Zero;
    }

    private static IEnumerable<string> ProbeManaged(string fileName)
    {
        string baseDir = _pluginDir!;
        yield return Path.Combine(baseDir, fileName);
        yield return Path.Combine(baseDir, "CsSsh", fileName);
        string parent = Path.GetDirectoryName(baseDir) ?? baseDir;
        yield return Path.Combine(parent, "CsSsh", fileName);
    }

    private static IEnumerable<string> ProbeNative(string unmanagedDllName)
    {
        string baseDir = _pluginDir!;
        string file = unmanagedDllName;
        if (!file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            file += ".dll";

        string rid = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "win-x64",
            Architecture.Arm64 => "win-arm64",
            Architecture.X86 => "win-x86",
            _ => "win-x64"
        };

        foreach (string root in new[] { baseDir, Path.Combine(baseDir, "CsSsh"), Path.Combine(Path.GetDirectoryName(baseDir) ?? baseDir, "CsSsh") })
        {
            yield return Path.Combine(root, file);
            yield return Path.Combine(root, "runtimes", rid, "native", file);
            yield return Path.Combine(root, "runtimes", rid, "native", unmanagedDllName);
            yield return Path.Combine(root, "runtimes", "win", "native", file);
        }
    }

    private static void DumpRelevantLoadedAssemblies(string reason)
    {
        try
        {
            string[] interesting = ["Avalonia", "SkiaSharp", "HarfBuzz", "XtermSharp", "mRp.CsSsh", "SSH.NET", "Renci", "System.Drawing.Common"];
            var sb = new StringBuilder();
            sb.AppendLine($"--- loaded assemblies ({reason}) ---");
            foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies().OrderBy(a => a.GetName().Name))
            {
                string? name = a.GetName().Name;
                if (name is null) continue;
                if (!interesting.Any(i => name.Contains(i, StringComparison.OrdinalIgnoreCase)))
                    continue;
                string location;
                try { location = a.IsDynamic ? "<dynamic>" : a.Location; } catch { location = "<error>"; }
                sb.AppendLine($"asm name={name} ver={a.GetName().Version} loc={location}");
            }
            Log(sb.ToString().TrimEnd());
        }
        catch (Exception ex)
        {
            Log($"assembly dump error: {ex.Message}");
        }
    }

    internal static void Log(string message)
    {
        try
        {
            if (_logPath is null) return;
            File.AppendAllText(_logPath, $"{DateTime.Now:HH:mm:ss.fff} {message}\n");
        }
        catch
        {
            // never throw from resolver/logging
        }
    }
}

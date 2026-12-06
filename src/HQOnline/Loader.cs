// Loads HQ Online without BepInEx.
//
// The game build strips mscorlib/System/System.Core, so BepInEx, Harmony and MonoMod cannot run
// (they need Module.GetPEKind, RuntimeMethodHandle.GetFunctionPointer, MethodBase.GetMethodBody...).
// Unity Doorstop (winhttp.dll) still works: doorstop_config.ini points target_assembly at this DLL,
// and Doorstop calls Doorstop.Entrypoint.Start() right after Mono starts, before Unity has loaded
// any game code. From there we wait for Assembly-CSharp, then for the first scene, and only then
// create the plugin's GameObject.
//
// Everything here is compiled against the game's own stripped libraries, so any API that the
// build removed fails at compile time instead of at runtime.
using System;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Doorstop
{
    public static class Entrypoint
    {
        // Runs inside Doorstop. Nothing from UnityEngine may be touched here or in OnAssemblyLoad:
        // the engine is not up yet, and JIT-compiling a method that names a Unity type would load
        // UnityEngine.CoreModule too early.
        public static void Start()
        {
            try
            {
                HQOnline.Boot.Begin();
                HQOnline.Boot.Log(loadedField != null ? "assembly-load hook: field" : "assembly-load hook: scan");
                AppDomain.CurrentDomain.AssemblyResolve += HQOnline.Boot.Resolve;
                AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            }
            catch (Exception e) { HQOnline.Boot.Log("doorstop entry failed: " + e); }
        }

        // The build strips AssemblyLoadEventArgs.LoadedAssembly's getter but keeps its backing field.
        static readonly FieldInfo loadedField = typeof(AssemblyLoadEventArgs).GetField("<LoadedAssembly>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);

        static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            var asm = loadedField != null ? loadedField.GetValue(args) as Assembly : null;
            if (asm != null ? asm.GetName().Name != "Assembly-CSharp" : !CSharpLoaded()) return;
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            HQOnline.Boot.Log("Assembly-CSharp loaded; waiting for the first scene");
            try { HQOnline.Boot.Arm(); }
            catch (Exception e) { HQOnline.Boot.Log("arm failed: " + e); }
        }

        static bool CSharpLoaded()
        {
            foreach (var a in AppDomain.CurrentDomain.GetAssemblies()) if (a.GetName().Name == "Assembly-CSharp") return true;
            return false;
        }
    }
}

namespace HQOnline
{
    public static class Boot
    {
        public const string Version = "0.11.0";
        static readonly object gate = new object();
        public static string Dir;
        static string logPath;
        static string managedDir;

        // Plain file logging, safe to call before Unity is up. Output: <game>/HQOnline/hq-online.log
        public static void Begin()
        {
            Dir = Path.GetDirectoryName(typeof(Boot).Assembly.Location);
            logPath = Path.Combine(Dir, "hq-online.log");
            File.WriteAllText(logPath, "", new UTF8Encoding(false));
            var game = Path.GetDirectoryName(Dir);
            var env = Environment.GetEnvironmentVariable("DOORSTOP_MANAGED_FOLDER_DIR");
            managedDir = !string.IsNullOrEmpty(env) ? env : Path.Combine(Path.Combine(game, "Hellish Quart_Data"), "Managed");
            Log("HQ Online " + Version + " (unofficial fan mod; Hellish Quart belongs to Kubold, who do not support this mod) loader started from " + Dir + "; managed=" + managedDir);
        }

        public static readonly System.Collections.Generic.List<string> Recent = new System.Collections.Generic.List<string>();   // for the overlay

        public static void Log(string s)
        {
            lock (Recent) { Recent.Add(DateTime.Now.ToString("HH:mm:ss") + " " + s); if (Recent.Count > 10) Recent.RemoveAt(0); }
            // Written by a background thread: opening and closing the file on the game's main
            // thread (up to 0.7.0) could stall a frame, more so with a virus scanner watching.
            lock (gate)
            {
                pending.Append(DateTime.Now.ToString("HH:mm:ss.fff")).Append(' ').Append(s).Append(Environment.NewLine);
                if (writer == null)
                {
                    writer = new System.Threading.Thread(WriteLoop) { IsBackground = true, Name = "HQOnline log" };
                    writer.Start();
                }
                System.Threading.Monitor.Pulse(gate);
            }
        }

        static readonly StringBuilder pending = new StringBuilder();
        static System.Threading.Thread writer;

        static void WriteLoop()
        {
            while (true)
            {
                lock (gate) { if (pending.Length == 0) System.Threading.Monitor.Wait(gate, 500); }
                System.Threading.Thread.Sleep(100);   // gather what comes together into one write
                Flush();
            }
        }

        public static void Flush()
        {
            string chunk;
            lock (gate) { if (pending.Length == 0) return; chunk = pending.ToString(); pending.Length = 0; }
            lock (fileGate)
            {
                try { File.AppendAllText(logPath, chunk, new UTF8Encoding(false)); }
                catch { }
            }
        }
        static readonly object fileGate = new object();

        // Fallback only: Mono normally finds the game's assemblies because Unity has already loaded them.
        public static Assembly Resolve(object sender, ResolveEventArgs args)
        {
            try
            {
                var name = new AssemblyName(args.Name).Name;
                foreach (var a in AppDomain.CurrentDomain.GetAssemblies())
                    if (a.GetName().Name == name) return a;
                var p = Path.Combine(managedDir, name + ".dll");
                if (File.Exists(p)) { Log("resolve " + name + " from Managed"); return Assembly.LoadFrom(p); }
            }
            catch (Exception e) { Log("resolve " + args.Name + " failed: " + e.Message); }
            return null;
        }

        // Called once Assembly-CSharp is loading. Unity types are named only in Attach, which is
        // first JIT-compiled here, after the engine has loaded its own assemblies. The try/catch
        // keeps Mono from inlining this into OnAssemblyLoad (the build strips [MethodImpl(NoInlining)]).
        public static void Arm()
        {
            try { Attach.Arm(); }
            catch (Exception e) { Log("arm failed: " + e); }
        }
    }

    static class Attach
    {
        internal static void Arm()
        {
            SceneManager.sceneLoaded += OnFirstScene;
        }

        static void OnFirstScene(Scene s, LoadSceneMode m)
        {
            SceneManager.sceneLoaded -= OnFirstScene;
            try
            {
                if (Plugin.Inst != null) return;
                var go = new GameObject("HQOnline");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.AddComponent<Plugin>();
                Boot.Log("plugin attached in scene " + s.name);
            }
            catch (Exception e) { Boot.Log("attach failed: " + e); }
        }
    }
}

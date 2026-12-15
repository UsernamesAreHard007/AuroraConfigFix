using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;
using System.Xml;
using AuroraPatch;
using HarmonyLib;

namespace AuroraStartupFixMod
{
    // AuroraPatch derives Patch.Name from GetType().Name and Patch.Folder from
    // <AuroraDir>\Patches\<Name>, so this class name must match the deploy folder.
    //
    // WHY THIS EXISTS
    // Aurora 3.3.x's entry point (class l5, method a) does this before it creates the main window:
    //     culture = en-GB
    //     l4.ad  += 1          (a startup counter; code in the Naval Organization window only works when it is 25)
    //     l4.d(true)           (sets l4.u, a "started normally" flag; handlers in windows bj and g9 do nothing without it)
    //     EnableVisualStyles / SetCompatibleTextRenderingDefault(false)
    //     l4.h()               (reads AuroraConfig.xml: every theme colour)
    //     Application.Run(new l3())
    // AuroraPatch never calls that entry point. It builds the main window (l3) itself and shows it, so all of
    // the above is skipped: the theme colours silently stay at their defaults (custom icons still load, since
    // they are loaded elsewhere). This patch performs the skipped steps, in Aurora's own order, before the
    // window is created. (AuroraPatch already does the visual-styles and culture steps itself.)
    public class AuroraStartupFix : AuroraPatch.Patch
    {
        public override string Description =>
            "Runs the start-up steps from Aurora's own Main that AuroraPatch skips (loads AuroraConfig.xml " +
            "theme colours, and sets the start-up flags the game checks), so the game looks and behaves the " +
            "same under AuroraPatch as when launched directly.";

        public override System.Collections.Generic.IEnumerable<string> Dependencies =>
            new System.Collections.Generic.List<string>();

        protected override void Loaded(Harmony harmony)
        {
            StartupReplica.Run(AuroraAssembly, AuroraExecutablePath, harmony, LogInfo, LogWarning, LogError);
        }
    }

    public static class StartupReplica
    {
        private const string ConfigFileName = "AuroraConfig.xml";
        private const int StartupCounterBeforeMain = 23;     // l4.ad's initial value in this build

        private static readonly BindingFlags AnyStatic =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        /// <summary>
        /// Performs Aurora's skipped start-up steps. Everything is looked up by reflection, and every step reports
        /// what it did, so a changed Aurora build produces a clear message instead of a silent failure.
        /// </summary>
        public static void Run(Assembly aurora, string auroraExePath, Harmony harmony,
                               Action<string> info, Action<string> warn, Action<string> error)
        {
            Type config = aurora.GetType("l4");
            if (config == null)
            {
                error("[AuroraStartupFix] Could not find Aurora's configuration class (l4). The obfuscated names have " +
                      "probably changed in this Aurora build, so nothing was done.");
                return;
            }

            // Make sure l4's static initialiser has run NOW. Otherwise it would run later (first touch) and could reset
            // the values we set below.
            RuntimeHelpers.RunClassConstructor(config.TypeHandle);

            // 1) Culture, exactly as Main does (AuroraPatch already sets the process-wide default; this also covers
            //    the thread we are running on).
            var enGb = new CultureInfo("en-GB");
            CultureInfo.DefaultThreadCurrentCulture = enGb;
            CultureInfo.DefaultThreadCurrentUICulture = enGb;
            Thread.CurrentThread.CurrentCulture = enGb;
            Thread.CurrentThread.CurrentUICulture = enGb;

            // 2) l4.ad += 1. After this, the main window's constructor adds the last 1 and the counter reaches 25.
            FieldInfo counter = config.GetField("ad", AnyStatic);
            if (counter == null || counter.FieldType != typeof(int))
            {
                warn("[AuroraStartupFix] Could not find the start-up counter (l4.ad); skipped. Some Naval Organization " +
                     "buttons may not respond.");
            }
            else
            {
                int before = (int)counter.GetValue(null);
                if (before == StartupCounterBeforeMain)
                {
                    counter.SetValue(null, before + 1);
                    info("[AuroraStartupFix] Start-up counter " + before + " -> " + (before + 1) + " (Aurora's Main would do this).");
                }
                else
                {
                    warn("[AuroraStartupFix] Start-up counter was " + before + ", not the expected " + StartupCounterBeforeMain +
                         "; left alone (another patch may already have adjusted it).");
                }
            }

            // 3) l4.d(true): the "started normally" flag.
            MethodInfo setFlag = config.GetMethod("d", AnyStatic, null, new[] { typeof(bool) }, null);
            if (setFlag == null)
            {
                warn("[AuroraStartupFix] Could not find l4.d(bool); skipped. Some window handlers may not respond.");
            }
            else
            {
                setFlag.Invoke(null, new object[] { true });
                info("[AuroraStartupFix] Start-up flag set (l4.d(true)).");
            }

            // 4) l4.h(): load AuroraConfig.xml (all theme colours).
            MethodInfo loadConfig = config.GetMethod("h", AnyStatic, null, Type.EmptyTypes, null);
            if (loadConfig == null)
            {
                error("[AuroraStartupFix] Could not find the config loader l4.h(). The theme was NOT loaded.");
                return;
            }
            LoadConfig(config, loadConfig, auroraExePath, harmony, info, warn, error);
        }

        // ---------------------------------------------------------------- config load

        private static string _redirectTo;

        private static void LoadConfig(Type config, MethodInfo loadConfig, string auroraExePath, Harmony harmony,
                                       Action<string> info, Action<string> warn, Action<string> error)
        {
            // l4.h() reads Application.StartupPath + "AuroraConfig.xml". That is the folder of the program that was
            // started (AuroraPatch.exe). Normally it is the Aurora folder too. If AuroraPatch was started from
            // somewhere else (it accepts an Aurora.exe path), redirect StartupPath to the Aurora folder, but only for
            // the duration of this single call.
            string auroraDir = Path.GetDirectoryName(auroraExePath);
            string startup = Application.StartupPath;
            string inStartup = Path.Combine(startup, ConfigFileName);
            string inAurora = auroraDir == null ? null : Path.Combine(auroraDir, ConfigFileName);

            MethodInfo startupGetter = AccessTools.PropertyGetter(typeof(Application), nameof(Application.StartupPath));
            MethodInfo postfix = typeof(StartupReplica).GetMethod(nameof(StartupPathPostfix), BindingFlags.Static | BindingFlags.NonPublic);
            bool redirected = false;
            string source = inStartup;

            if (!File.Exists(inStartup) && inAurora != null && File.Exists(inAurora) && startupGetter != null)
            {
                _redirectTo = auroraDir;
                harmony.Patch(startupGetter, postfix: new HarmonyMethod(postfix));
                redirected = true;
                source = inAurora;
                info("[AuroraStartupFix] " + ConfigFileName + " is not in AuroraPatch's folder (" + startup +
                     "); reading it from the Aurora folder instead.");
            }
            else if (!File.Exists(inStartup))
            {
                warn("[AuroraStartupFix] " + ConfigFileName + " was not found in " + startup +
                     (inAurora != null && inAurora != inStartup ? " or " + auroraDir : "") +
                     ". Aurora will use its built-in default colours.");
            }

            try
            {
                loadConfig.Invoke(null, null);
            }
            catch (Exception e)
            {
                error("[AuroraStartupFix] Aurora's config loader threw: " + (e.InnerException ?? e));
                return;
            }
            finally
            {
                if (redirected)
                {
                    harmony.Unpatch(startupGetter, postfix);
                    _redirectTo = null;
                }
            }

            ReportBackground(config, source, info, warn);
        }

        private static void StartupPathPostfix(ref string __result)
        {
            if (_redirectTo != null) __result = _redirectTo;
        }

        /// <summary>One line in the log that proves whether the theme really was applied: the Background colour Aurora
        /// now holds versus the one in the XML file.</summary>
        private static void ReportBackground(Type config, string xmlPath, Action<string> info, Action<string> warn)
        {
            try
            {
                var doc = new XmlDocument();
                doc.Load(xmlPath);
                XmlNode node = doc.SelectSingleNode("//Colours/Background");
                if (node == null) { info("[AuroraStartupFix] AuroraConfig.xml loaded (no Background entry to compare)."); return; }
                int r = int.Parse(node.Attributes["R"].Value), g = int.Parse(node.Attributes["G"].Value), b = int.Parse(node.Attributes["B"].Value);

                var live = (System.Drawing.Color?)config.GetField("fq", AnyStatic)?.GetValue(null);
                if (live == null)
                {
                    info("[AuroraStartupFix] AuroraConfig.xml loaded from " + xmlPath + " (Background " + r + "," + g + "," + b + ").");
                    return;
                }
                bool same = live.Value.R == r && live.Value.G == g && live.Value.B == b;
                string msg = "[AuroraStartupFix] Theme loaded from " + xmlPath + ": Background in the file is " + r + "," + g + "," + b +
                             "; Aurora is now using " + live.Value.R + "," + live.Value.G + "," + live.Value.B + (same ? " (match)." : " (MISMATCH).");
                if (same) info(msg); else warn(msg);
            }
            catch (Exception e)
            {
                warn("[AuroraStartupFix] Could not verify the loaded theme: " + e.Message);
            }
        }
    }
}

// Where everything is, and the two things that also work without a window: setting the game up and starting it.
//   UN3Launcher.exe --prepare --game=<disc.iso>   builds the game, says "progress 0.4 Text" as it goes
//   UN3Launcher.exe --play --game <disc.iso>      starts the game directly and waits for it
//   UN3Launcher.exe --menu --game <disc.iso>      this launcher's own window, at the ONLINE page
// Used by RecompLauncher (recomplauncher.json). No windows classes in here, so that they are not loaded for nothing.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Un3
{
    // What the build says, as a part of the whole and a line for the player.
    class Progress
    {
        public double Part; public string Text = "Reading the disc...", Last = "";
        public void Says(string t)
        {
            if (t.Trim().Length > 0) Last = t.Trim();
            Match m = Regex.Match(t, @"\[(\d)/6\]"), c = Regex.Match(t, @"^\s*(\d+)/(\d+)\s*$|^building (\d+)/(\d+) objects");
            if (m.Success)
            {
                int at = int.Parse(m.Groups[1].Value);
                Text = at == 1 ? "Reading the disc..." : at < 5 ? "Translating the game..." : at == 5 ? "Preparing the graphics programs..." : "Building the game: this is the long part."; Part = Math.Max(Part, at * 0.012);
            }
            else if (c.Success && c.Groups[1].Success) { double done = double.Parse(c.Groups[1].Value), all = double.Parse(c.Groups[2].Value); Part = 0.08 + 0.87 * done / Math.Max(1, all); Text = "Building the game: " + done + " of " + all + " parts."; }
            else if (t.StartsWith("linking")) { Part = 0.96; Text = "Putting the parts together..."; }
            else if (t.StartsWith("built")) { Part = 0.98; Text = "Starting it once as a test..."; }
        }
    }

    static class Native
    {
        public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        // RecompLauncher's folder for everything the game writes; without it things are where they always were
        public static readonly string Data = Folder(Environment.GetEnvironmentVariable("RECOMPLAUNCHER_DATA"));
        static string Folder(string d) { return string.IsNullOrEmpty(d) ? null : d.TrimEnd('\\', '/'); }
        static string Place(string own, string usual) { return Data == null ? Path.Combine(Root, usual) : Path.Combine(Data, own); }

        public static string Card { get { return Place("memcard.ps2", @"games\un3\memcard.ps2"); } }
        public static string Backups { get { return Place("save-backups", @"games\un3\save-backups"); } }
        public static string Log { get { return Place(@"logs\last_run.log", @"games\un3\last_run.log"); } }
        public static string InstallLog { get { return Place(@"logs\install.log", @"games\un3\install.log"); } }
        public static string Ini { get { return Place("game_settings.ini", "game_settings.ini"); } }
        public static string Own { get { return Place("launcher.ini", @"launcher\launcher.ini"); } }
        public static string Exe { get { return Path.Combine(Root, @"build\native-un3\ps2run.exe"); } }
        static string Stamp { get { return Path.Combine(Root, @"build\native-un3\prepared.txt"); } }

        const string Settings = "; Settings of the game. Change them in the launcher. Values are read at startup.\r\n\r\n[recomp]\r\nresolution = 1280x720\r\nscreen_mode = Windowed\r\naspect = 4:3\r\nfps = 30\r\nretime = Off\r\nrenderer = WebGPU\r\ngsdx_api = Auto\r\ntexture_filter = Bilinear\r\naniso = Off\r\nvsync = On\r\n";

        // The folders and the settings file. An update must not bring a settings file: it would replace the player's.
        public static void Ensure()
        {
            foreach (string f in new[] { Card, Log, Ini }) Directory.CreateDirectory(Path.GetDirectoryName(f));
            if (!File.Exists(Ini)) File.WriteAllText(Ini, Settings);
        }

        // null when it is the right disc, otherwise what is wrong
        public static string Wrong(string iso)
        {
            try
            {
                using (FileStream f = new FileStream(iso, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    byte[] d = new byte[2048]; f.Position = 16 * 2048;
                    if (f.Read(d, 0, 2048) != 2048 || Encoding.ASCII.GetString(d, 1, 5) != "CD001") return "That file is not a PlayStation 2 disc image (.iso).";
                    int size = Math.Min(BitConverter.ToInt32(d, 166), 1 << 20); f.Position = (long)BitConverter.ToUInt32(d, 158) * 2048;
                    byte[] dir = new byte[size]; int have = 0, k; while (have < size && (k = f.Read(dir, have, size - have)) > 0) have += k;
                    string names = Encoding.ASCII.GetString(dir);
                    if (names.Contains("SLUS_217.27")) return null;
                    Match m = Regex.Match(names, @"S[LC][A-Z]{2}_\d{3}\.\d{2}");
                    return m.Success ? "That is another disc (" + m.Value.Replace("_", "-").Replace(".", "") + "). It must be the US Ultimate Ninja 3, SLUS-21727." : "That disc image is not Ultimate Ninja 3 for PlayStation 2.";
                }
            }
            catch (Exception e) { return "The disc image could not be read: " + e.Message; }
        }

        // ---- building ----

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool GetPhysicallyInstalledSystemMemory(out long kilobytes);

        // null when the game can be built here, otherwise why not
        public static string Hindrance()
        {
            if (Root.Any(c => c > 126) || Root.Length > 90) return "Move this folder to a short path without accents first, for example C:\\UN3.";
            try { if (new DriveInfo(Path.GetPathRoot(Root)).AvailableFreeSpace < 4L << 30) return "There is not enough space: about 4 GB must be free on this drive."; } catch { }
            if (!File.Exists(Path.Combine(Root, @"toolchain\zig\zig.exe"))) return "The build tools are missing: toolchain\\zig. Unpack the whole kit again.";
            return null;
        }

        public static ProcessStartInfo Builder(string iso)
        {
            string python = Path.Combine(Root, @"toolchain\python\python.exe"); if (!File.Exists(python)) python = "python.exe";
            long memory = 0; try { if (!GetPhysicallyInstalledSystemMemory(out memory)) memory = 0; } catch { }
            if (memory <= 0) memory = 8L << 20;
            int jobs = (int)Math.Max(2, Math.Min(Environment.ProcessorCount - 2, memory / (3L << 19)));   // about 1.5 GB for each
            ProcessStartInfo i = new ProcessStartInfo(python, "-I -u -X utf8 scripts\\port_win.py un3 \"" + iso + "\" --no-explore --jobs " + jobs) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Root, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8 };
            if (Data != null) foreach (string k in new[] { "ZIG_GLOBAL_CACHE_DIR", "ZIG_LOCAL_CACHE_DIR" }) i.EnvironmentVariables[k] = Path.Combine(Data, @"cache\zig");   // not in the user's own folders
            return i;
        }

        // The same as long as nothing that the game is built from has changed.
        static string BuiltFrom(string iso)
        {
            using (SHA256 all = SHA256.Create())
            {
                StringBuilder s = new StringBuilder("disc " + new FileInfo(iso).Length + "\n");
                List<string> files = new List<string> { Path.Combine(Root, @"games\un3\entries.txt") };
                foreach (string d in new[] { "host", "runtime", "menu", "scripts", "steam", @"third_party\GekkoNet", @"toolchain\bin" })
                    if (Directory.Exists(Path.Combine(Root, d))) files.AddRange(Directory.GetFiles(Path.Combine(Root, d), "*", SearchOption.AllDirectories).Where(f => !f.Contains("__pycache__")));
                files.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (string f in files) if (File.Exists(f)) s.Append(f.Substring(Root.Length)).Append(' ').Append(BitConverter.ToString(all.ComputeHash(File.ReadAllBytes(f)))).Append('\n');
                return BitConverter.ToString(all.ComputeHash(Encoding.UTF8.GetBytes(s.ToString()))).Replace("-", "").ToLowerInvariant();
            }
        }
        // Gone before a build starts and written after it worked, so a build that was cut short never looks finished.
        public static void Unfinished() { File.Delete(Stamp); }
        public static void Finished(string iso) { File.WriteAllText(Stamp, BuiltFrom(iso) + "\n"); }
        static bool Current(string iso) { return File.Exists(Exe) && File.Exists(Stamp) && File.ReadAllText(Stamp).Trim() == BuiltFrom(iso); }

        static int Prepare(string iso)
        {
            TextWriter o = TextWriter.Synchronized(new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true });
            try
            {
                string bad = iso == null ? "No disc image was given." : Wrong(iso);
                if (bad != null) { o.WriteLine("wrong-input game " + bad); return 2; }
                Ensure();
                if (Current(iso)) { o.WriteLine("progress 1 Already built"); return 0; }
                bad = Hindrance(); if (bad != null) { o.WriteLine(bad); return 3; }
                Unfinished();
                Progress p = new Progress(); string said = ""; object one = new object();
                o.WriteLine("progress 0 " + p.Text);
                using (StreamWriter log = new StreamWriter(InstallLog, false) { AutoFlush = true })
                using (Process b = new Process { StartInfo = Builder(iso) })
                {
                    DataReceivedEventHandler line = (x, e) =>
                    {
                        if (e.Data == null) return;
                        lock (one)
                        {
                            log.WriteLine(e.Data); o.WriteLine(e.Data); p.Says(e.Data);
                            string now = "progress " + p.Part.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) + " " + p.Text;
                            if (now != said) o.WriteLine(said = now);
                        }
                    };
                    b.OutputDataReceived += line; b.ErrorDataReceived += line;
                    b.Start(); b.BeginOutputReadLine(); b.BeginErrorReadLine(); b.WaitForExit();
                    if (b.ExitCode != 0 || !File.Exists(Exe)) { o.WriteLine("The game could not be built: " + p.Last); return 1; }
                }
                Finished(iso);
                o.WriteLine("progress 1 Ready"); return 0;
            }
            catch (Exception e) { o.WriteLine("The setup did not work: " + e.Message); return 1; }
        }

        // ---- starting ----

        // under cmd, so the log goes to a file and the game lives on when the launcher's window is closed
        public static ProcessStartInfo Game(string iso)
        {
            bool couch = Environment.GetEnvironmentVariable("RECOMPLAUNCHER_MODE") == "bigpicture";
            ProcessStartInfo i = new ProcessStartInfo("cmd.exe", "/d /s /c \"\"" + Exe + "\" games\\un3\\disc\\SLUS_217.27 --disc \"" + iso + "\" --ntsc --window " + (couch ? "--fullscreen " : "") + "--memcard \"" + Card + "\" > \"" + Log + "\" 2>&1\"") { WorkingDirectory = Root, UseShellExecute = false, CreateNoWindow = true };
            foreach (string k in i.EnvironmentVariables.Keys.Cast<string>().Where(k => k.StartsWith("PS2_", StringComparison.OrdinalIgnoreCase)).ToList()) i.EnvironmentVariables.Remove(k);
            i.EnvironmentVariables["PS2_NO_RETIME"] = "1"; i.EnvironmentVariables["PS2_GS_BACKEND"] = "gsdx"; i.EnvironmentVariables["PS2_GS_BACKEND_BIN"] = Path.Combine(Root, @"build\native-un3\gsdx\pcsx2-gsrunner.exe");
            if (Data != null) i.EnvironmentVariables["PS2_SETTINGS"] = Ini;
            return i;
        }

        static int Play(string iso)
        {
            if (!File.Exists(Exe)) return 20;
            if (iso == null || Wrong(iso) != null) return 21;
            try { Ensure(); File.Delete(Log); using (Process p = Process.Start(Game(iso))) { p.WaitForExit(); return p.ExitCode; } } catch { return 22; }
        }

        [STAThread]
        static int Main(string[] args)
        {
            string iso = null;
            for (int i = 0; i < args.Length; ++i) if (args[i].StartsWith("--game=")) iso = args[i].Substring(7); else if (args[i] == "--game" && i + 1 < args.Length) iso = args[++i];
            if (args.Contains("--menu")) return Launcher.Show(args, iso);   // counts more than --play: it is a choice of the player
            if (args.Contains("--prepare")) return Prepare(iso);
            if (args.Contains("--play")) return Play(iso);
            return Launcher.Show(args, null);
        }
    }
}

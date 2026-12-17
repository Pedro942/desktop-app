using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DesktopApp
{
    /// <summary>Local voice dictation that replaces Wispr Flow: hold Ctrl + Alt to talk, the speech is
    /// transcribed on this PC by whisper.cpp (French/English, fully offline) and typed into the focused
    /// field. The engine (a small open-source binary) and a model are downloaded once, into %AppData%.</summary>
    internal static class VoiceEngine
    {
        // Open-source whisper.cpp Windows CPU build (contains Release\whisper-cli.exe + its DLLs).
        const string BinUrl = "https://github.com/ggml-org/whisper.cpp/releases/download/v1.9.2/whisper-bin-x64.zip";
        const string ModelBaseUrl = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

        // ---- Win32 ----
        [DllImport("winmm.dll", CharSet = CharSet.Auto)]
        static extern int mciSendString(string command, StringBuilder ret, int retLen, IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        static extern uint SendInput(uint n, INPUT[] inputs, int cb);

        const int WH_KEYBOARD_LL = 13;
        const int WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;
        const uint VK_LCONTROL = 0xA2, VK_RCONTROL = 0xA3, VK_LMENU = 0xA4;
        const uint INPUT_KEYBOARD = 1, KEYEVENTF_KEYUP = 0x2, KEYEVENTF_UNICODE = 0x4;

        [StructLayout(LayoutKind.Sequential)]
        struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        struct MOUSEINPUT { public int dx, dy; public uint mouseData, dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public IntPtr dwExtraInfo; }
        [StructLayout(LayoutKind.Sequential)]
        struct HARDWAREINPUT { public uint uMsg; public ushort wParamL, wParamH; }
        [StructLayout(LayoutKind.Explicit)]
        struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct INPUT { public uint type; public InputUnion U; }

        // ---- state ----
        static IntPtr hook;
        static HookProc proc;
        static bool lctrl, rctrl, lmenu, recording, busy;
        static DateTime recStart;
        static readonly object gate = new object();

        /// <summary>Raised with a short status string ("J'écoute…", "", …) for the page to show. The page
        /// is responsible for marshaling to the UI thread.</summary>
        public static Action<string> OnStatus;

        static void SetStatus(string s) { Action<string> h = OnStatus; if (h != null) { try { h(s); } catch { } } }

        /// <summary>Raised when the recording or pause state changes, so the floating bar can refresh.</summary>
        public static Action OnState;
        /// <summary>Raised when a transcription is added to or cleared from the history.</summary>
        public static Action OnHistory;

        static void RaiseState() { Action h = OnState; if (h != null) { try { h(); } catch { } } }
        static void RaiseHistory() { Action h = OnHistory; if (h != null) { try { h(); } catch { } } }

        /// <summary>True while the microphone is capturing (the push-to-talk combo is held).</summary>
        public static bool IsRecording { get { return recording; } }

        static bool transcribing;
        /// <summary>True while whisper is turning the last clip into text.</summary>
        public static bool Transcribing { get { return transcribing; } }

        static bool paused;
        /// <summary>When paused, holding the combo does nothing; the hook stays attached so resuming is instant.</summary>
        public static bool Paused
        {
            get { return paused; }
            set { paused = value; SetStatus(value ? "En pause" : ""); RaiseState(); }
        }

        static readonly List<string> hist = new List<string>();
        /// <summary>The recent transcriptions, oldest first (most recent last).</summary>
        public static string[] History() { lock (gate) { return hist.ToArray(); } }
        public static void ClearHistory() { lock (gate) { hist.Clear(); } RaiseHistory(); }
        static void AddHistory(string t)
        {
            if (string.IsNullOrEmpty(t)) return;
            lock (gate) { hist.Add(t); while (hist.Count > 30) hist.RemoveAt(0); }
            RaiseHistory();
        }

        // ---------------------------------------------------------------- paths & install state

        static string Root { get { return Path.Combine(AppConfig.Dir, "voice"); } }
        static string BinDir { get { return Path.Combine(Root, "bin"); } }
        static string ModelsDir { get { return Path.Combine(Root, "models"); } }

        public static string Model
        {
            get { AppConfig c = Services.Config; string m = (c != null) ? c.VoiceModel : null; return string.IsNullOrEmpty(m) ? "base" : m; }
        }

        public static string Language
        {
            get { AppConfig c = Services.Config; string l = (c != null) ? c.VoiceLanguage : null; return string.IsNullOrEmpty(l) ? "auto" : l; }
        }

        static string FindCli(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return null;
                string[] a = Directory.GetFiles(dir, "whisper-cli.exe", SearchOption.AllDirectories);
                if (a.Length == 0) a = Directory.GetFiles(dir, "main.exe", SearchOption.AllDirectories);
                return a.Length > 0 ? a[0] : null;
            }
            catch { return null; }
        }

        public static string Cli()
        {
            AppConfig c = Services.Config;
            if (c != null && !string.IsNullOrEmpty(c.VoiceCliPath) && File.Exists(c.VoiceCliPath)) return c.VoiceCliPath;
            string found = FindCli(BinDir);
            if (found != null && c != null && !Services.ReadOnly) { c.VoiceCliPath = found; }
            return found;
        }

        public static string ModelFile(string model)
        {
            if (string.IsNullOrEmpty(model)) model = Model;
            return Path.Combine(ModelsDir, "ggml-" + model + ".bin");
        }

        public static bool ModelReady(string model)
        {
            try { string p = ModelFile(model); return File.Exists(p) && new FileInfo(p).Length > 1000000; }
            catch { return false; }
        }

        public static bool EngineReady { get { string cli = Cli(); return !string.IsNullOrEmpty(cli) && File.Exists(cli); } }

        public static bool Installed { get { return EngineReady && ModelReady(Model); } }

        public static long ModelMb(string model)
        {
            string m = (model ?? "").ToLowerInvariant();
            if (m == "small") return 466; if (m == "medium") return 1536; if (m == "tiny") return 75; return 142; // base
        }

        // ---------------------------------------------------------------- install (download)

        public static bool Install(string model, Action<double, string> prog, out string err)
        {
            err = null;
            if (Services.ReadOnly) { err = Loc.S("lecture seule"); return false; }
            try
            {
                Directory.CreateDirectory(Root);
                Directory.CreateDirectory(ModelsDir);

                string cli = FindCli(BinDir);
                if (cli == null)
                {
                    if (prog != null) prog(0.02, Loc.S("Téléchargement du moteur…"));
                    string zip = Path.Combine(Root, "whisper-bin-x64.zip");
                    if (!Download(BinUrl, zip, 0.02, 0.16, prog, Loc.S("Moteur"), out err)) return false;
                    if (prog != null) prog(0.20, Loc.S("Décompression du moteur…"));
                    try { if (Directory.Exists(BinDir)) Directory.Delete(BinDir, true); } catch { }
                    Directory.CreateDirectory(BinDir);
                    System.IO.Compression.ZipFile.ExtractToDirectory(zip, BinDir);
                    try { File.Delete(zip); } catch { }
                    cli = FindCli(BinDir);
                    if (cli == null) { err = Loc.S("whisper-cli introuvable après extraction"); return false; }
                }

                string mp = ModelFile(model);
                if (!ModelReady(model))
                {
                    if (prog != null) prog(0.24, Loc.F("Téléchargement du modèle {0}…", model));
                    if (!Download(ModelBaseUrl + "ggml-" + model + ".bin", mp, 0.24, 0.74, prog, Loc.F("Modèle {0}", model), out err)) return false;
                }

                AppConfig c = Services.Config;
                if (c != null) { c.VoiceCliPath = cli; c.VoiceModel = model; Services.Save(); }
                if (prog != null) prog(1.0, Loc.S("Moteur vocal installé."));
                return true;
            }
            catch (Exception ex) { err = ex.Message; try { Log.Write("Voix (installation) : " + ex.Message); } catch { } return false; }
        }

        static bool Download(string url, string dest, double baseFrac, double span, Action<double, string> prog, string label, out string err)
        {
            err = null;
            try
            {
                try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072 | (SecurityProtocolType)768; } catch { }
                var req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "DesktopApp";
                req.Timeout = 30000;
                req.ReadWriteTimeout = 120000;
                req.AllowAutoRedirect = true;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var s = resp.GetResponseStream())
                using (var fs = File.Create(dest))
                {
                    long total = resp.ContentLength;
                    byte[] buf = new byte[81920];
                    long done = 0; int r;
                    DateTime last = DateTime.MinValue;
                    while ((r = s.Read(buf, 0, buf.Length)) > 0)
                    {
                        fs.Write(buf, 0, r);
                        done += r;
                        if (prog != null && (DateTime.Now - last).TotalMilliseconds > 200)
                        {
                            last = DateTime.Now;
                            double f = total > 0 ? (double)done / total : 0;
                            string msg = label + " : " + Human(done) + (total > 0 ? " / " + Human(total) : "");
                            prog(baseFrac + span * f, msg);
                        }
                    }
                }
                return true;
            }
            catch (Exception ex) { err = ex.Message; try { File.Delete(dest); } catch { } return false; }
        }

        static string Human(long bytes)
        {
            if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024.0 / 1024 / 1024).ToString("0.0") + (Loc.Lang == "fr" ? " Go" : " GB");
            if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024).ToString("0") + (Loc.Lang == "fr" ? " Mo" : " MB");
            if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + (Loc.Lang == "fr" ? " Ko" : " KB");
            return bytes + (Loc.Lang == "fr" ? " o" : " B");
        }

        public static void Remove()
        {
            if (Services.ReadOnly) return;
            Disable();
            try { if (Directory.Exists(Root)) Directory.Delete(Root, true); } catch { }
            AppConfig c = Services.Config;
            if (c != null) { c.VoiceCliPath = null; c.VoiceEnabled = false; Services.Save(); }
        }

        // ---------------------------------------------------------------- the push-to-talk hook

        public static bool Running { get { return hook != IntPtr.Zero; } }

        public static void Enable()
        {
            if (hook != IntPtr.Zero) return;
            proc = KeyProc; // keep the delegate alive
            hook = Native.SetWindowsHookEx(WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) { try { Log.Write("Crochet clavier (voix) indisponible : " + Marshal.GetLastWin32Error()); } catch { } }
        }

        public static void Disable()
        {
            try { if (recording) AbortRecord(); } catch { }
            if (hook != IntPtr.Zero) { try { Native.UnhookWindowsHookEx(hook); } catch { } hook = IntPtr.Zero; }
            lctrl = rctrl = lmenu = recording = false;
            SetStatus("");
            RaiseState();
        }

        /// <summary>Called once at start-up: turn the hook on if dictation is enabled and installed.</summary>
        public static void StartupAttach()
        {
            try { AppConfig c = Services.Config; if (c != null && c.VoiceEnabled && Installed) Enable(); } catch { }
        }

        static IntPtr KeyProc(int code, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (code >= 0)
                {
                    int msg = wParam.ToInt32();
                    bool down = (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN);
                    bool up = (msg == WM_KEYUP || msg == WM_SYSKEYUP);
                    if (down || up)
                    {
                        var kb = (KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(KBDLLHOOKSTRUCT));
                        uint vk = kb.vkCode;
                        if (vk == VK_LCONTROL) lctrl = down;
                        else if (vk == VK_RCONTROL) rctrl = down;
                        else if (vk == VK_LMENU) lmenu = down; // left Alt only — avoids AltGr (right Alt) on FR keyboards
                        bool combo = (lctrl || rctrl) && lmenu;
                        if (combo && !recording) OnComboDown();
                        else if (!combo && recording) OnComboUp();
                    }
                }
            }
            catch { }
            return Native.CallNextHookEx(hook, code, wParam, lParam);
        }

        static void OnComboDown()
        {
            AppConfig c = Services.Config;
            if (c == null || !c.VoiceEnabled || paused) return;
            lock (gate) { if (busy || recording) return; if (!Installed) return; recording = true; recStart = DateTime.Now; }
            try { StartMci(); SetStatus(Loc.S("🎤 J'écoute…")); RaiseState(); }
            catch { recording = false; SetStatus(""); RaiseState(); }
        }

        static void OnComboUp()
        {
            if (!recording) return;
            recording = false;
            RaiseState();
            DateTime start = recStart;
            // Stop + save the clip on THIS thread (the one that opened the MCI device in OnComboDown).
            // MCI waveaudio devices are thread-affine: saving from another thread returns error 263
            // (invalid device name), so no WAV was ever written. Only the slow transcription goes to
            // a background thread, with the finished WAV path.
            string wav = StopMci();
            double ms = (DateTime.Now - start).TotalMilliseconds;
            if (wav == null || ms < 350) { SetStatus(""); return; }
            lock (gate) { busy = true; }
            var t = new Thread(delegate() { FinishRecord(wav); });
            t.IsBackground = true;
            t.Start();
        }

        static void FinishRecord(string wav)
        {
            try
            {
                SetStatus("Transcription…");
                transcribing = true; RaiseState();
                string text = Transcribe(wav);
                transcribing = false; RaiseState();
                SetStatus("");
                if (!string.IsNullOrEmpty(text)) { AddHistory(text); Thread.Sleep(120); Inject(text); }
            }
            catch (Exception ex) { try { Log.Write("Voix : " + ex.Message); } catch { } transcribing = false; SetStatus(""); }
            finally { lock (gate) { busy = false; } }
        }

        // ---------------------------------------------------------------- mic capture (MCI, 16 kHz mono)

        static string WavPath() { return Path.Combine(Path.GetTempPath(), "dapp_voice.wav"); }
        static void Mci(string cmd) { try { mciSendString(cmd, null, 0, IntPtr.Zero); } catch { } }

        static void StartMci()
        {
            Mci("close dappvoice");
            Mci("open new type waveaudio alias dappvoice");
            Mci("set dappvoice time format ms bitspersample 16 channels 1 samplespersec 16000 alignment 2 bytespersec 32000");
            Mci("record dappvoice");
        }

        static string StopMci()
        {
            try
            {
                string wav = WavPath();
                try { File.Delete(wav); } catch { }
                Mci("stop dappvoice");
                var sb = new StringBuilder(512);
                int rc = mciSendString("save dappvoice \"" + wav + "\"", sb, sb.Capacity, IntPtr.Zero);
                Mci("close dappvoice");
                if (rc != 0) { try { Log.Write("MCI save rc=" + rc); } catch { } return null; }
                return File.Exists(wav) ? wav : null;
            }
            catch { Mci("close dappvoice"); return null; }
        }

        static void AbortRecord() { Mci("stop dappvoice"); Mci("close dappvoice"); }

        // ---------------------------------------------------------------- whisper

        /// <summary>The model file to transcribe with: the configured one if present, else any installed ggml-*.bin.</summary>
        static string ModelToUse()
        {
            try
            {
                string exact = ModelFile(Model);
                if (File.Exists(exact)) return exact;
                if (Directory.Exists(ModelsDir))
                {
                    string[] a = Directory.GetFiles(ModelsDir, "ggml-*.bin");
                    for (int i = 0; i < a.Length; i++) { try { if (new FileInfo(a[i]).Length > 1000000) return a[i]; } catch { } }
                }
            }
            catch { }
            return null;
        }

        static string Transcribe(string wav)
        {
            try
            {
                string cli = Cli();
                string model = ModelToUse();
                if (string.IsNullOrEmpty(cli) || !File.Exists(cli) || model == null)
                {
                    try { Log.Write("Transcription : moteur/modèle manquant (cli=" + (cli != null) + ")"); } catch { }
                    return null;
                }
                string outBase = Path.Combine(Path.GetTempPath(), "dapp_voice_out");
                try { File.Delete(outBase + ".txt"); } catch { }
                int threads = Environment.ProcessorCount; if (threads < 1) threads = 4; if (threads > 8) threads = 8;
                var psi = new ProcessStartInfo(cli);
                psi.Arguments = "-m \"" + model + "\" -f \"" + wav + "\" -l " + Language + " -nt -t " + threads + " -otxt -of \"" + outBase + "\"";
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.WorkingDirectory = Path.GetDirectoryName(cli);
                using (var p = Process.Start(psi))
                {
                    // Drain stderr on its own thread: whisper.cpp prints several KB there and a single-thread
                    // ReadToEnd of both streams can deadlock once a pipe buffer fills.
                    string err = "";
                    var te = new Thread(delegate() { try { err = p.StandardError.ReadToEnd(); } catch { } });
                    te.IsBackground = true; te.Start();
                    string so = p.StandardOutput.ReadToEnd();
                    te.Join(3000);
                    bool exited = p.WaitForExit(90000);
                    int exit = -1; try { if (exited) exit = p.ExitCode; } catch { }
                    string txt = null;
                    try { if (File.Exists(outBase + ".txt")) txt = File.ReadAllText(outBase + ".txt", Encoding.UTF8); } catch { }
                    if (string.IsNullOrEmpty(txt)) txt = so;
                    string cleaned = Clean(txt);
                    if (string.IsNullOrEmpty(cleaned))
                    {
                        string tail = err == null ? "" : err.Replace("\r", " ").Replace("\n", " ");
                        if (tail.Length > 300) tail = tail.Substring(tail.Length - 300);
                        try { Log.Write("Transcription vide (exit=" + exit + ") " + tail); } catch { }
                    }
                    return cleaned;
                }
            }
            catch (Exception ex) { try { Log.Write("Transcription : " + ex.Message); } catch { } return null; }
        }

        static string Clean(string t)
        {
            if (t == null) return null;
            t = t.Replace("\r", " ").Trim();
            if (t.Length > 1 && t.StartsWith("[") && t.EndsWith("]")) return ""; // [BLANK_AUDIO], [MUSIC]…
            if (t.Length > 1 && t.StartsWith("(") && t.EndsWith(")")) return "";
            var sb = new StringBuilder();
            bool sp = false;
            foreach (char ch in t)
            {
                if (ch == '\n') { sb.Append('\n'); sp = false; }
                else if (char.IsWhiteSpace(ch)) { if (!sp) { sb.Append(' '); sp = true; } }
                else { sb.Append(ch); sp = false; }
            }
            return sb.ToString().Trim();
        }

        // ---------------------------------------------------------------- type the text into the focused field

        static void Inject(string text)
        {
            try
            {
                foreach (char ch in text)
                {
                    if (ch == '\n') SendVk(0x0D);
                    else SendUnicode(ch);
                }
            }
            catch (Exception ex) { try { Log.Write("Injection : " + ex.Message); } catch { } }
        }

        static void SendUnicode(char c)
        {
            var ins = new INPUT[2];
            ins[0].type = INPUT_KEYBOARD; ins[0].U.ki.wScan = c; ins[0].U.ki.dwFlags = KEYEVENTF_UNICODE;
            ins[1].type = INPUT_KEYBOARD; ins[1].U.ki.wScan = c; ins[1].U.ki.dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP;
            SendInput(2, ins, Marshal.SizeOf(typeof(INPUT)));
        }

        static void SendVk(ushort vk)
        {
            var ins = new INPUT[2];
            ins[0].type = INPUT_KEYBOARD; ins[0].U.ki.wVk = vk;
            ins[1].type = INPUT_KEYBOARD; ins[1].U.ki.wVk = vk; ins[1].U.ki.dwFlags = KEYEVENTF_KEYUP;
            SendInput(2, ins, Marshal.SizeOf(typeof(INPUT)));
        }
    }
}

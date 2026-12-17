using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Devices.Enumeration;
using Windows.Devices.Lights;
using Windows.Foundation;
using LedColor = Windows.UI.Color;
using Screen = System.Windows.Forms.Screen;

namespace DesktopApp
{
    internal static class ScreenLighting
    {
        internal sealed class Snapshot
        {
            public string Message;
            public bool Active;
            public LedColor[] Preview;
        }
        public static volatile Snapshot State = new Snapshot { Message = "Désactivé" };
        static Thread worker;
        static readonly ManualResetEvent stopping = new ManualResetEvent(false);
        static volatile string selected;

        public static void Configure()
        {
            if (Services.ReadOnly || Services.Config == null) return;
            selected = Services.Config.LightingDisplay;
            if (!Services.Config.ScreenLighting) { Stop(); return; }
            if (worker != null && worker.IsAlive) return;
            State = new Snapshot { Message = "Recherche des éclairages…" };
            stopping.Reset();
            worker = new Thread(Run) { IsBackground = true, Name = "Éclairage de l’écran" };
            worker.SetApartmentState(ApartmentState.MTA);
            worker.Start();
        }

        public static void Stop()
        {
            stopping.Set();
            if (worker != null && worker.Join(900)) worker = null;
            State = new Snapshot { Message = "Désactivé" };
        }

        // Bound each WinRT wait, even if a USB device disappears mid-request.
        static T Resolve<T>(IAsyncOperation<T> operation)
        {
            try
            {
                var timer = Stopwatch.StartNew();
                while (operation.Status == AsyncStatus.Started)
                {
                    if (stopping.WaitOne(10) || timer.ElapsedMilliseconds > 2500)
                    {
                        operation.Cancel();
                        throw new TimeoutException("Réponse du périphérique trop lente");
                    }
                }
                return operation.GetResults();
            }
            finally { if (operation.Status != AsyncStatus.Started) operation.Close(); }
        }

        sealed class Device : IDisposable
        {
            public readonly string Name;
            readonly LampArray lamp;
            readonly int[] ids;
            readonly double[] xs, ys;
            readonly LedColor[] next, sent;
            bool needRefresh = true;
            public int Writes;
            public int Count { get { return ids.Length; } }
            public bool Connected { get { return lamp.IsConnected; } }
            public bool Ready { get { return Connected && lamp.IsAvailable; } }

            public Device(string name, LampArray array)
            {
                lamp = array;
                Name = name;
                ids = Enumerable.Range(0, lamp.LampCount).ToArray();
                xs = new double[Count]; ys = new double[Count];
                sent = new LedColor[Count]; next = new LedColor[Count];
                var pos = ids.Select(i => lamp.GetLampInfo(i).Position).ToArray();
                double left = pos.Min(p => p.X), width = pos.Max(p => p.X) - left;
                double front = pos.Min(p => p.Z), depth = pos.Max(p => p.Z) - front;
                bool ring = name.IndexOf("Yeti GX", StringComparison.OrdinalIgnoreCase) >= 0 && Count == 13;
                if (ring) { front = pos.Take(12).Min(p => p.Z); depth = pos.Take(12).Max(p => p.Z) - front; }
                for (int i = 0; i < Count; ++i)
                {
                    xs[i] = width > 0.0001 ? (pos[i].X - left) / width : -1;
                    ys[i] = -1;
                    if (ring)
                    {
                        if (i == 12) xs[i] = -1; // G logo, whole scene
                        else if (depth > 0.0001) ys[i] = (pos[i].Z - front) / depth;
                    }
                    else if (lamp.LampArrayKind == LampArrayKind.Mouse) xs[i] = 0.8 + 0.2 * Math.Max(0, xs[i]);
                    else if (lamp.LampArrayKind == LampArrayKind.Keyboard) ys[i] = -1;
                    else if (lamp.LampArrayKind == LampArrayKind.Microphone) xs[i] = -1;
                }
            }

            public bool Send(ScreenPalette palette)
            {
                if (!Ready) { needRefresh = true; return false; }
                bool changed = needRefresh;
                for (int i = 0; i < Count; i++)
                {
                    LedColor c = next[i] = palette.At(xs[i], ys[i]);
                    if (Math.Abs(c.R - sent[i].R) >= 2 || Math.Abs(c.G - sent[i].G) >= 2 || Math.Abs(c.B - sent[i].B) >= 2) changed = true;
                }
                if (changed)
                {
                    lamp.SetColorsForIndices(next, ids);
                    Array.Copy(next, sent, Count);
                    needRefresh = false;
                    Writes++;
                }
                return true;
            }

            public void Invalidate() { needRefresh = true; }
            public void Dispose()
            {
                // LampArray has no Close method. Release only this worker's activation.
                try { if (Marshal.IsComObject(lamp)) Marshal.ReleaseComObject(lamp); } catch { }
            }
        }

        static void Scan(Dictionary<string, Device> devices)
        {
            var found = Resolve(DeviceInformation.FindAllAsync(LampArray.GetDeviceSelector()));
            var present = new HashSet<string>(found.Select(d => d.Id), StringComparer.OrdinalIgnoreCase);
            foreach (string key in devices.Keys.ToArray())
            {
                if (present.Contains(key) && devices[key].Connected) continue;
                devices[key].Dispose();
                devices.Remove(key);
            }
            foreach (var info in found)
            {
                if (stopping.WaitOne(0) || devices.ContainsKey(info.Id)) continue;
                try
                {
                    var lamp = Resolve(LampArray.FromIdAsync(info.Id));
                    if (lamp == null || !lamp.IsConnected || lamp.LampCount < 1) continue;
                    switch (lamp.LampArrayKind)
                    {
                        case LampArrayKind.Mouse:
                        case LampArrayKind.Keyboard:
                        case LampArrayKind.Headset:
                        case LampArrayKind.Microphone:
                        case LampArrayKind.Speaker:
                        case LampArrayKind.Wearable:
                        case LampArrayKind.Peripheral:
                            devices[info.Id] = new Device(info.Name, lamp);
                            break;
                    }
                }
                catch (Exception ex) { if (!stopping.WaitOne(0)) Log.Write("Éclairage · " + info.Name + " · " + ex.Message); }
            }
        }

        static void Run()
        {
            while (!stopping.WaitOne(0))
            {
                try { Loop(); }
                catch (Exception ex)
                {
                    if (stopping.WaitOne(0)) break;
                    State = new Snapshot { Message = "Éclairage indisponible · nouvelle tentative dans 10 s" };
                    Log.Write("Éclairage · " + ex.GetType().Name + " · " + ex.Message);
                    stopping.WaitOne(10000);
                }
            }
        }

        static void Loop()
        {
            var devices = new Dictionary<string, Device>(StringComparer.OrdinalIgnoreCase);
            var timer = Stopwatch.StartNew();
            long scanAt = 0, displayAt = 0, reportAt = 0, checkAt = 0;
            string previous = null, display = null;
            Screen screen = null;
            try
            {
                using (var palette = new ScreenPalette())
                while (!stopping.WaitOne(0))
                {
                    long start = timer.ElapsedMilliseconds;
                    if (start >= scanAt)
                    {
                        Scan(devices);
                        scanAt = start + 4500;
                    }
                    if (start >= displayAt || selected != display)
                    {
                        display = selected;
                        screen = string.IsNullOrEmpty(display) ? Screen.PrimaryScreen :
                            Screen.AllScreens.FirstOrDefault(s => s.DeviceName == display);
                        displayAt = start + 2000;
                    }
                    if (stopping.WaitOne(0)) break;
                    bool available = devices.Values.Any(d => d.Ready);
                    bool sampled = available && screen != null && palette.Sample(screen.Bounds);
                    int active = 0;
                    foreach (var kv in devices)
                    {
                        if (!sampled) { kv.Value.Invalidate(); continue; }
                        try { if (kv.Value.Send(palette)) active++; }
                        catch (Exception)
                        {
                            kv.Value.Invalidate();
                            scanAt = Math.Min(scanAt, start + 1000);
                        }
                    }
                    if (start >= reportAt)
                    {
                        string message;
                        if (screen == null) message = "Écran débranché · en attente de son retour";
                        else if (devices.Count == 0) message = "Aucun éclairage compatible connecté";
                        else if (!available) message = "En attente de priorité dans Éclairage dynamique de Windows";
                        else if (!sampled) message = "Écran indisponible · reprise automatique";
                        else message = string.Join("  ·  ", devices.Values.Select(d =>
                            d.Name + (d.Ready && d.Writes > 0 ? " (" + d.Count + ")" : " " + Loc.S("en attente"))));
                        State = new Snapshot {
                            Message = message, Active = active > 0,
                            Preview = sampled ? Enumerable.Range(0, 5).Select(i => palette.At(i / 4.0, -1)).ToArray() : null
                        };
                        if (message != previous)
                        {
                            Log.Write("Éclairage · " + message + " · sorties actives " + active);
                            previous = message;
                            checkAt = start + 8000;
                        }
                        if (active > 0 && start >= checkAt)
                        {
                            Log.Write("Éclairage · mises à jour RGB acceptées · " +
                                string.Join(" · ", devices.Values.Select(d => d.Name + " " + d.Writes)));
                            checkAt = long.MaxValue;
                        }
                        reportAt = start + 400;
                    }
                    int interval = sampled ? 80 : 650;
                    if (stopping.WaitOne((int)Math.Max(1L, interval - (timer.ElapsedMilliseconds - start)))) break;
                }
            }
            finally { foreach (var device in devices.Values) device.Dispose(); }
        }
    }
}

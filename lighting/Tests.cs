// Standalone test harness. Does not touch desktop layout or saved settings.
using System;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace DesktopApp
{
    internal static class Services
    {
        public static bool ReadOnly = false;
        public static ConfigData Config = new ConfigData();
        internal class ConfigData { public bool ScreenLighting = true; public string LightingDisplay = null; }
    }
    internal static class Log { public static void Write(string m) { Console.WriteLine(m); } }
    internal class LightingTests
    {
        static void Assert(bool condition, string name)
        {
            if (!condition) throw new Exception(name);
            Console.WriteLine("OK " + name);
        }
        static void Main(string[] args)
        {
            using (var p = new ScreenPalette())
            {
                var data = new byte[ScreenPalette.W * ScreenPalette.H * 4];
                for (int i = 0; i < data.Length; i += 4)
                {
                    int x = (i / 4) % ScreenPalette.W;
                    data[i + (x < 32 ? 2 : x < 48 ? 1 : 0)] = 255;
                }
                p.Update(data);
                Assert(p.At(0,-1).R == 255 && p.At(0,-1).B == 0, "red on left");
                Assert(p.At(.5,-1).G == 255, "green in center");
                Assert(p.At(1,-1).B == 255 && p.At(1,-1).R == 0, "blue on right");
                Assert(p.At(-1,-1).G == 51, "whole-screen mix");
                Array.Clear(data,0,data.Length);
                p.Update(data);
                Assert(p.At(0,0).R < 255 && p.At(0,0).R > 0, "smooth transition");
                for (int i = 0; i < 18; i++) p.Update(data);
                Assert(p.At(-1,-1).R == 0, "fade to black");
                if (Array.IndexOf(args, "--live") < 0) return;
                var clock = Stopwatch.StartNew();
                foreach (var s in Screen.AllScreens)
                {
                    for (int i = 0; i < 10; i++) if (!p.Sample(s.Bounds)) throw new Exception("display unavailable");
                    Console.WriteLine("OK sampling " + s.DeviceName);
                }
                Console.WriteLine("Sampling: " + clock.ElapsedMilliseconds / (10.0 * Screen.AllScreens.Length) + " ms/frame");
            }
            ScreenLighting.Configure();
            Thread.Sleep(1500);
            Console.WriteLine(ScreenLighting.State.Message);
            ScreenLighting.Stop();
            Assert(!ScreenLighting.State.Active, "stop");
            ScreenLighting.Configure();
            Thread.Sleep(1700);
            Console.WriteLine(ScreenLighting.State.Message);
            ScreenLighting.Stop();
            Assert(!ScreenLighting.State.Active, "restart and stop");
        }
    }
}

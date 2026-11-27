using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Sidecar
{
    public static class Program
    {
        public static void Main()
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            string logPath = Path.Combine(dir, "MyControllerCompanion.log");
            void Log(string s)
            {
                var line = DateTime.Now.ToString("HH:mm:ss.fff") + " " + s;
                try { File.AppendAllText(logPath, line + Environment.NewLine, Encoding.UTF8); } catch { }
                try { Console.WriteLine(line); } catch { }
            }

            try { Console.Title = "MyControllerCompanion sidecar"; } catch { }

            Log("=== MyControllerCompanion sidecar start, xinput=" + XInputLib.TryLoad() + " ===");
            var profile = Ini.Read(dir, Log);
            Log("cfg: mode=" + profile.MatchMode + " front=" + profile.ProcessName
                + " title=" + (profile.WindowTitle ?? "") + " noinject=" + profile.NoInject
                + " roles=" + StickRoles.Of(profile.Map, true) + "/" + StickRoles.Of(profile.Map, false)
                + " gameExe=" + (profile.GameExe ?? "")
                + " deadzone=" + profile.Map.Deadzone + " relMouse=" + profile.Map.RelativeMouse
                + " speed=" + profile.Map.MouseSpeed + " moveKeys=" + profile.Map.MoveKeys);
            Log("btn: " + string.Join(" ", Array.ConvertAll(Mapping.ButtonNames, b => b + "=" + profile.Map.GetButton(b))));

            var engine = new MapperEngine();
            engine.Profiles.Add(profile);
            engine.Log += Log;
            engine.Start();

            string gameExe = (profile.GameExe ?? "").Trim().Trim('"');
            if (gameExe.Length == 0)
            {
                Log("未配置 GameExe -> 常驻运行（在 ini 里填 GameExe 即可跟随游戏退出）");
                while (true) Thread.Sleep(60000);
            }

            string exeName = Path.GetFileNameWithoutExtension(gameExe);
            Log("监控游戏进程: " + exeName + "（游戏退出后本程序自动退出）");

            bool seen = false;
            while (true)
            {
                bool running;
                try { running = Process.GetProcessesByName(exeName).Length > 0; }
                catch { running = false; }

                if (running)
                {
                    if (!seen) { seen = true; Log("game detected: " + exeName); }
                }
                else if (seen)
                {
                    Log("game exited -> quit");
                    engine.Stop();
                    Thread.Sleep(1200);   // 留点时间让人看清控制台最后的字
                    return;
                }
                Thread.Sleep(1000);
            }
        }
    }
}

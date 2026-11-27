using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MyControllerCompanion.Core;

namespace MyControllerCompanion.Tray
{
    public static partial class Program
    {
        private static void Mode_selftest(string[] args)
        {
            var dir = args[1];
            try
            {
                Directory.CreateDirectory(dir);
                var log = new StringBuilder();
                var store = Environment.GetEnvironmentVariable("MYCONTROLLERCOMPANION_STORE") ?? ProfilesStore.DefaultFile();
                var list = ProfilesStore.Load(store);
                log.AppendLine("store=" + store + " profiles=" + list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    var v = new MapVisual();
                    v.SetProfile(list[i].Name, list[i].Map, false);
                    using (var bmp = v.RenderImage(760, 820))
                    {
                        var file = Path.Combine(dir, "map_" + i + ".png");
                        bmp.Save(file, System.Drawing.Imaging.ImageFormat.Png);
                        log.AppendLine(file + "  " + list[i].Name);
                    }
                }
                File.WriteAllText(Path.Combine(dir, "selftest.log"), log.ToString(), Encoding.UTF8);
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(Path.Combine(dir, "selftest-error.txt"), ex.ToString(), Encoding.UTF8); } catch { }
            }
        }

        private static void Mode_defaults_dump(string[] args)
        {
            var defaults = new List<Profile>
            {
                new Profile { Name = "桌面", MatchMode = "Desktop", Map = MainForm.DefaultDesktopMap() },
                new Profile { Name = "全屏默认应用", MatchMode = "Fullscreen", NoInject = true, Map = MainForm.DefaultFullscreenMap() }
            };
            ProfilesStore.Save(args[1], defaults);
            Console.WriteLine("defaults-dump=" + args[1] + " profiles=" + defaults.Count);
        }

        private static void Mode_map_probe(string[] args)
        {
            string dir = args[1];
            Directory.CreateDirectory(dir);
            var log = new StringBuilder();
            MapVisual.Trace = s => log.AppendLine(s);
            void Shot(string name, Mapping map)
            {
                log.AppendLine("== " + name);
                var v = new MapVisual();
                v.SetProfile(name, map, false);
                using (var bmp = v.RenderImage(760, 820))
                    bmp.Save(Path.Combine(dir, name + ".png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            Shot("dpad-merge-arrows", new Mapping { DpadMove = true, MoveKeys = "arrows" });
            Shot("dpad-merge-wasd", new Mapping { DpadMove = true, MoveKeys = "wasd" });
            Shot("menu-key", new Mapping { Back = "Menu" });
            Shot("pass-action", new Mapping { A = "Pass", B = "Space", X = "None" });
            Shot("dpad-separate", new Mapping
            {
                DpadMove = false,
                DUp = "Up", DDown = "Down", DLeft = "Left", DRight = "Right"
            });
            File.WriteAllText(Path.Combine(dir, "links.txt"), log.ToString(), Encoding.UTF8);
        }

        private static void Mode_profile_map_test(string[] args)
        {
            string result = ProfileMappingTests.Run();
            Console.WriteLine(result);
        }
    }
}

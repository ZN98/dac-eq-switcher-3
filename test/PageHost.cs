using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DacEqSwitcher.Tests
{
    /// Runs the app with a simulated DAC behind a page in an ordinary browser (ui.py). Every line that comes in is a command
    /// of the page, or starts with ! and is for the test itself; every line that goes out is a message to the page.
    sealed class PageHost : IUiHost
    {
        readonly TestApp test;
        readonly UiBridge bridge;
        string[] files = new string[0];

        PageHost(Loop loop, bool dx5)
        {
            test = new TestApp(loop, true, dx5);
            Fill();
            test.App.Refresh();
            bridge = test.App.Connect(this);
            test.App.Notifications.Notice += (title, text) => Post(Json.Write(new Obj { ["notice"] = title }));
        }

        public static void Run(Loop loop, bool dx5)
        {
            var host = new PageHost(loop, dx5);
            new Thread(() =>
            {
                string line;
                while ((line = Console.In.ReadLine()) != null)
                {
                    string command = line;
                    loop.Post(_ => host.Take(command), null);
                }
                loop.Stop();
            }) { IsBackground = true }.Start();
            host.Post("{\"ready\":true}");
            loop.Forever();
            host.bridge.Dispose();
            host.test.App.Dispose();
            host.test.Folder.Dispose();
        }

        /// A few EQs and rules to start with.
        void Fill()
        {
            Action<string, double, EqFilter[]> add = (name, preamp, filters) =>
            {
                var eq = new Eq { Preamp = preamp };
                eq.Tabs.Add(new EqTab { Filters = filters.ToList() });
                test.App.Profiles.Save(name, eq);
            };
            Func<string, double, double, double, EqFilter> f = (type, fc, gain, q) => new EqFilter { Type = type, Fc = fc, Gain = gain, Q = q };
            add("Headphones", -4.5, new[] { f("LS", 105, 5, .7), f("PK", 210, -2.4, 1), f("PK", 2900, -3.2, 1.6), f("PK", 5600, 3, 2.4), f("HS", 10000, -2, .7) });
            add("Night", 0, new[] { f("LS", 120, -6, .7), f("PK", 3000, -1.5, 1) });
            add("Speakers", -2, new[] { f("PK", 62, -5, 3), f("LS", 90, 2, .7), f("HS", 9000, 1.5, .7) });
            var night = test.Rule("Quiet at night", "time", new List<object> { "22:00", "07:00" }, "vol", -45, "bright", 0);
            night.On = false;
            test.App.Rules.Replace(new List<Rule>
            {
                test.Rule("Counter-Strike 2", "run", "cs2.exe", "outs", 2, "vol", -30, "gain", 1, "eq", "Headphones"),
                test.Rule("Headphones", "out", 2.0, "eq", "Headphones"), test.Rule("Speakers", "out", 1.0, "eq", "Speakers"), night,
            });
        }

        void Take(string line)
        {
            if (!line.StartsWith("!")) { bridge.Receive(line); return; }
            var words = line.Substring(1).Split(new[] { ' ' }, 2);
            string rest = words.Length > 1 ? words[1] : "";
            switch (words[0])
            {
                case "files": files = rest.Split('|').Where(n => n != "").ToArray(); break;
                case "turn": var n2 = rest.Split(' '); test.Sim.TurnedOutputTo(int.Parse(n2[0]), uint.Parse(n2[1])); break;
                case "set": var n3 = rest.Split(' '); test.Sim.TurnedTo(Convert.ToInt32(n3[0], 16), uint.Parse(n3[1])); break;
                case "modern": test.Sim.Modern = true; test.App.Dac.WindowOpen = true; break;
                case "press": var n4 = rest.Split(' '); test.Keyboard.Press(int.Parse(n4[0]), int.Parse(n4[1])); break;
                case "music": test.Audio.Music.Playing = rest == "on"; break;
                case "peq": SimDac.SetFilter(test.Sim.Peqs[int.Parse(rest)], 0, 0, 1, 700, 6, 1, true); test.App.Dac.WindowOpen = true; break;
                case "keeps": test.Sim.KeepsPeqs = rest == "on"; break;
                case "slow": test.Sim.SlowMs = int.Parse(rest); break;
                case "clip": test.Sim.Play(true); break;
                case "problem": test.Sim.Problem = (DacProblem)Enum.Parse(typeof(DacProblem), rest); test.App.Dac.Look(); break;
                case "plug": test.Sim.Unplugged = rest == "out"; test.App.Dac.Look(); break;
                case "running": test.Around.True.Clear(); if (rest != "") test.Around.True.Add(rest); test.App.RunRules(); break;
                case "idle": new Waiting(test.App, () => Post("{\"idle\":true}")); break;
                case "ask":
                    Post(Json.Write(new Obj
                    {
                        ["test"] = new Obj
                        {
                            ["active"] = test.Active, ["mistakes"] = string.Join(", ", test.Sim.Mistakes.Concat(test.Dx5?.Mistakes ?? new List<string>())), ["names"] = test.App.Eqs.Names(),
                            ["rules"] = test.App.Settings.Rules.Select(r => r.ToJson()).ToList(), ["mic"] = test.Audio.Muted || test.Sim.MicMuted == 1, ["live"] = test.App.Rules.Live.Count,
                            ["micVol"] = test.Audio.Volume, ["resets"] = test.Sim.Resets, ["opened"] = test.Audio.Music.Opened, ["peq"] = test.Sim.Peq, ["route"] = (int)(test.Sim.OutputFrame(2) >> 6),
                            ["peqs"] = test.Sim.Peqs.Select(w => (object)PeqText.Of(w)).ToList(), ["snapshots"] = test.App.Settings.Snapshots.Select(s => (object)s.Name).ToList(),
                            ["dx5"] = test.Dx5 == null ? null : Enumerable.Range(0, 52).Select(i => (object)(double)test.Dx5[i]).ToList(), ["volume"] = test.Sim.Decibels(4), ["output"] = (int)test.Sim.OutputFrame(2),
                        },
                    }));
                    break;
            }
        }

        /// Says when the app has sent everything to the DAC and the page has heard of it.
        sealed class Waiting
        {
            const int LookMs = 20;
            readonly App app;
            readonly Action done;
            readonly Later look;
            int quiet;

            public Waiting(App app, Action done)
            {
                this.app = app;
                this.done = done;
                look = new Later(Look);
                Look();
            }

            void Look()
            {
                quiet = app.Dac.Idle ? quiet + 1 : 0;
                if (quiet < 3) { look.Start(LookMs); return; }
                look.Dispose();
                done();
            }
        }

        // ------------------------------------------------------------- IUiHost --
        public void Post(string json) { lock (Console.Out) { Console.Out.WriteLine(json); Console.Out.Flush(); } }
        public string[] OpenFiles(string filter, bool several) => files;
        public string SaveFile(string name, string filter) => files.FirstOrDefault();
    }
}

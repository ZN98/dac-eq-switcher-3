using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace DacEqSwitcher
{
    /// What the interface needs from the window it is in.
    interface IUiHost
    {
        void Post(string json);

        /// Ask for files. Empty if cancelled.
        string[] OpenFiles(string filter, bool several);
        string SaveFile(string name, string filter);
    }

    /// Connects the interface (web page) with the app. The page gets the whole state whenever something changed,
    /// and sends commands: { do: name, id: number for the answer, ... }.
    sealed class UiBridge : IDisposable
    {
        const int StateDelayMs = 15;       // changes that come together are sent together
        const string EqFiles = "EQ files|*.txt;*.cfg;*.csv;*.peace;*.wav;*.flac;*.ogg;*.oga;*.opus;*.aif;*.aiff;*.aifc;*.w64;*.rf64;*.caf;*.mp3;*.au;*.snd|All files|*.*";
        const string FilterFiles = "EQ files|*.txt;*.cfg;*.peace|All files|*.*", Presets = "Equalizer APO preset|*.txt", Programs = "Programs|*.exe", Backups = "Backups|*.zip";

        readonly App app;
        readonly IUiHost host;
        readonly Later send;
        bool sending, awake = true, showsSpectrum;
        string sent;                       // the state the page has

        public UiBridge(App app, IUiHost host)
        {
            this.app = app;
            this.host = host;
            send = new Later(SendState);
            app.Changed += OnChanged;
            app.PeqRefused += TellPeqRefused;
            app.Dac.LevelsRead += SendLevels;
            app.Listener.Heard += SendSpectrum;
        }

        /// Whether the page can be seen. Otherwise it gets nothing, and what it missed afterwards.
        public bool Awake
        {
            set
            {
                if (awake == value) return;
                awake = value;
                Hear();
                if (!value) app.StopListening();
                OnChanged();
            }
        }

        void OnChanged()
        {
            if (sending || !awake) return;
            sending = true;
            send.Start(StateDelayMs);
        }

        void SendState()
        {
            sending = false;
            Hear();   // another DAC may have been connected
            string state = Json.Write(State());
            if (state == sent) return;
            sent = state;
            host.Post(state);
        }

        /// The spectrum is only made while the page shows it.
        void Hear() => app.Listener.Model = awake && showsSpectrum ? app.ModelName : null;

        void SendSpectrum(int[] heights) => host.Post("{\"t\":\"spectrum\",\"v\":[" + string.Join(",", heights) + "]}");

        void SendLevels(Levels levels)
        {
            if (awake) host.Post(Json.Write(new Obj { ["t"] = "levels", ["left"] = levels.Left, ["right"] = levels.Right, ["clips"] = new List<object> { levels.LeftClips, levels.RightClips } }));
        }

        void TellPeqRefused() => host.Post(Json.Write(new Obj { ["t"] = "problem", ["text"] = "Could not save the change to the DAC" }));

        Obj State()
        {
            var dac = app.Dac;
            var settings = app.Settings;
            var values = new Obj();
            foreach (var v in dac.State.All) values[v.Key] = v.Value;
            return new Obj
            {
                ["t"] = "state",
                ["dac"] = new Obj
                {
                    ["name"] = app.ModelName, ["kind"] = dac.Model?.Kind ?? "dx1", ["scenes"] = dac.Model?.Scenes ?? 3, ["settings"] = dac.Model?.Describe()?.ToList(), ["choices"] = Choices(dac.Model ?? new Dx1()),
                    ["on"] = dac.Known, ["paused"] = dac.Paused, ["scene"] = dac.Scene, ["firmware"] = settings.Firmware, ["newFirmware"] = app.NewFirmware,
                },
                ["v"] = values,
                ["micMute"] = app.MicMuted, ["micVol"] = app.MicVolume,
                ["eq"] = app.Eq, ["setBy"] = app.EqSetBy, ["eqOn"] = app.EqOn, ["localPeq"] = app.UsesPeq, ["hasPeq"] = app.HasPeq, ["eqVersion"] = app.EqVersion, ["eqs"] = app.Eqs.Names(),
                ["snapshots"] = settings.Snapshots.Select(s => (object)s.Name).ToList(), ["snapshot"] = app.CurrentSnapshot,
                ["snapshotEqs"] = settings.Snapshots.Select(s => (object)s.Eq).ToList(),
                ["peqs"] = app.UsesPeq ? dac.Peqs?.Select(p => (object)p.ToJson()).ToList() : null, ["peqAt"] = app.PeqAt, ["peqVersion"] = app.PeqVersion, ["peqReadOnly"] = !app.MayEditPeqs,
                ["rules"] = settings.Rules.Select(r => r.ToJson()).ToList(),
                ["live"] = (app.Paused ? new List<Rule>() : app.LiveRules).Select(r => settings.Rules.IndexOf(r)).ToList(),
                ["lost"] = settings.Rules.Select(r => r.Do.Where(a => app.Overridden(r, a.Type)).Select(a => a.Type).ToList()).ToList(),
                ["hotkeys"] = settings.Hotkeys.Select(HotkeyState).ToList(),
                ["toldFixed"] = settings.ToldFixed, ["apo"] = app.ApoState.ToString(),
                ["set"] = new Obj { ["start"] = Startup.On, ["notify"] = settings.Notify, ["updates"] = settings.CheckUpdates, ["repair"] = settings.RepairApo },
                ["tray"] = settings.TrayMenu.Select(e => { var o = e.ToJson(); o["name"] = e.Title(app); return o; }).ToList(),
                ["notices"] = Notices.All.Select(a => new Obj { ["key"] = a.Key, ["name"] = a.Value, ["on"] = settings.NotifyAbout.Contains(a.Key) }).ToList(),
                ["rate"] = app.SampleRate, ["bits"] = app.BitDepth, ["formats"] = app.Formats.Select(f => (object)new List<object> { f.Rate, f.Bits }).ToList(),
                ["version"] = Updater.Name(Updater.Current),
                ["update"] = app.Updater.Available == null ? null : Updater.Name(app.Updater.Available),
            };
        }

        static Obj Choices(DacModel model)
        {
            var all = new Obj();
            foreach (var key in new[] { "outs", "input", "filter", "gain", "bright", "peq" }.Where(k => k != "peq" || model.Kind == "dx1")) all[key] = model.Choices(key).Select(c => new List<object> { c.Key, c.Value }).ToList();
            return all;
        }

        Obj HotkeyState(Hotkey hotkey)
        {
            var state = hotkey.ToJson();
            state["names"] = Keys.Names(hotkey.Modifiers, hotkey.Key);
            state["refused"] = app.Hotkeys.Refused(hotkey);
            return state;
        }

        /// A command from the page.
        public async void Receive(string json)
        {
            Obj command = null;
            var answer = new Obj();
            try
            {
                command = (Obj)Json.Parse(json);
                answer["is"] = await Do(command);
            }
            catch (Exception ex)
            {
                Log.Write("Command " + command?.Str("do") + ": " + ex);
                answer["error"] = ex is IOException || ex is UnauthorizedAccessException ? ex.Message : Failed(command?.Str("do")) + ". Details are in the log";
            }
            if (command == null || !command.ContainsKey("id")) return;
            answer["re"] = command["id"];
            if (sending) { send.Stop(); SendState(); }   // first what it changed
            host.Post(Json.Write(answer));
        }

        /// What didn't work, for something that went wrong in a way nobody thought of.
        static string Failed(string command)
        {
            switch (command?.Split('.')[0])
            {
                case "eq": return "Could not change the EAPO profile";
                case "peq": return "Could not change the Local PEQ profile";
                case "snapshot": return "Could not save or recall the snapshot";
                case "rules": return "Could not save the rules";
                case "hotkeys": case "keys": return "Could not save the hotkeys";
                case "tray": return "Could not save the tray icon menu";
                case "backup": return "Could not back up or restore";
                case "app": return "Could not reset DAC Control";
                case "apo": return "Could not change Equalizer APO";
                case "update": return "Could not update";
                default: return "Could not change the setting";
            }
        }

        async Task<object> Do(Obj c)
        {
            string name = c.Str("name");
            switch (c.Str("do"))
            {
                case "ready": Send(); return null;

                // the DAC
                case "set": app.SetDac(c.Str("key"), c.Num("value")); return null;
                case "micMute": app.MuteMic(c.Flag("value")); return null;
                case "rate": if (!app.SetFormat((int)c.Num("rate"), (int)c.Num("bits"))) throw new IOException("Could not change the sample rate or bit depth"); return null;
                case "micVol": app.SetMicVolume(c.Num("value")); return null;
                case "resume": app.Paused = false; return null;
                case "scene": app.Dac.RecallScene(c.Int("scene")); return null;
                case "scene.save": app.Dac.SaveScene(c.Int("scene")); return null;
                case "dac.reset": app.Dac.FactoryReset(c.Flag("ownEq")); return null;

                // EQs
                case "eq.pick": app.PickEq(name); return null;
                case "eq.on": app.SetEqOn(c.Flag("value")); return null;
                case "eq.load": return app.LoadEq(name)?.ToJson();
                case "eq.save": return SaveEq(c);
                case "eq.new": app.SaveEq(name, new Eq { Auto = true }); return null;
                case "eq.copy": app.Eqs.Copy(c.Str("from"), name); app.EqsChanged(); return null;
                case "eq.rename": app.RenameEq(c.Str("from"), name); app.EqsChanged(); return null;
                case "eq.delete": app.DeleteEq(name); return null;
                case "eq.import": return Import(name);
                case "eq.export": return Export(name);
                case "eq.curves": return app.Curves(c.Items("at").OfType<double>().ToArray());
                case "eq.invalid": return app.InvalidFiles(name);

                // the DAC's own EQs
                case "peq.pick": app.PickPeq(c.Int("at")); return null;
                case "peq.save": app.SavePeq(c.Int("at"), c.Sub("eq")); return null;
                case "peq.rename": app.RenamePeq(c.Int("at"), name); return null;
                case "peq.restore": app.ResetPeq(c.Int("at")); return null;
                case "peq.export": return ExportPeq(c.Int("at"));
                case "peq.import": return ImportPeq(c.Int("at"));

                // snapshots
                case "snapshot.save": app.SaveSnapshot(name); return null;
                case "snapshot.recall": app.RecallSnapshot(name); return null;
                case "snapshot.rename": app.RenameSnapshot(c.Str("from"), name); return null;
                case "snapshot.delete": app.DeleteSnapshot(name); return null;

                // rules
                case "rules": app.SetRules(c.Items("rules").OfType<Obj>().Select(Rule.FromJson).Where(r => r != null).ToList()); return null;
                case "rules.check": return RuleLoops.Find(c.Items("rules").OfType<Obj>().Select(Rule.FromJson).Where(r => r != null).ToList(), c.Int("at"));
                case "fixed.told": app.Settings.ToldFixed = true; app.Settings.Save(); Send(); return null;
                case "program": return Path.GetFileName(host.OpenFiles(Programs, false).FirstOrDefault())?.ToLowerInvariant();

                // hotkeys
                case "hotkeys": app.SetHotkeys(c.Items("hotkeys").OfType<Obj>().Select(Hotkey.FromJson).Where(h => h != null).ToList()); return null;
                case "keys.record": app.Hotkeys.Recording = c.Flag("value"); return null;
                case "keys.check": return CheckKeys(c);

                case "spectrum": showsSpectrum = c.Flag("value"); Hear(); return null;

                // settings
                case "option": SetOption(c.Str("key"), c.Flag("value")); return null;
                case "tray": app.SetTrayMenu(c.Items("items").OfType<Obj>().Select(MenuEntry.FromJson).Where(e => e != null).ToList()); return null;
                case "notice": app.NotifyAbout(c.Str("key"), c.Flag("value")); return null;
                case "backup.save": return SaveBackup();
                case "backup.choose": return ChooseBackup();
                case "backup.restore": app.Restore(chosen); return null;
                case "app.reset": app.Reset(c.Flag("all")); return null;
                case "apo.fix": return await app.FixApo();
                case "apo.selector": app.Apo.OpenDeviceSelector(); return null;
                case "update.check": return await app.LookForUpdates();
                case "firmware.page": Links.Open(FirmwareUpdate.Page); return null;
                case "about.project": Links.Open(Links.Project); return null;
                case "about.log": return Log.Open() ? null : "The log is empty";
                case "licenses": using (var text = new StreamReader(Resources.Open("NOTICE"))) return text.ReadToEnd();
                case "update.install": return await app.InstallUpdate(true);
                default: throw new InvalidOperationException("Unknown command");
            }
        }

        /// Sends the state even if it is the same, for a page that shows something else.
        void Send()
        {
            sent = null;
            OnChanged();
        }

        /// at: the hotkey's place in the list, so that it isn't compared with itself.
        Obj CheckKeys(Obj c)
        {
            int at = c.Int("at");
            var keys = new Hotkey { Key = c.Int("key"), Modifiers = c.Int("mods") };
            return new Obj { ["names"] = Keys.Names(keys.Modifiers, keys.Key), ["problem"] = app.Hotkeys.Problem(keys, app.Settings.Hotkeys.Where((h, i) => i != at)) };
        }

        /// Returns the preamp, which the app works out if it is automatic.
        object SaveEq(Obj c)
        {
            string name = c.Str("name");
            var eq = Eq.FromJson(c.Sub("eq"));
            if (!app.Eqs.Exists(name)) return null;   // deleted meanwhile
            var stored = app.LoadEq(name);
            if (stored != null && stored.Locked) { stored.Swap = eq.Swap; eq = stored; }
            var solo = c.Sub("solo");
            app.SaveEq(name, eq, solo == null ? null : Tuple.Create(solo.Int("tab"), solo.Int("filter")));
            return eq.Preamp;
        }

        /// Null if nothing was chosen.
        object Import(string name)
        {
            var files = host.OpenFiles(EqFiles, true);
            if (files.Length == 0) return null;
            var notes = new List<string>();
            var refused = new List<App.Refused>();
            name = app.Import(name, files, notes, refused, out string channel);
            return new Obj
            {
                ["name"] = name, ["channel"] = channel, ["notes"] = notes,
                ["refused"] = refused.Select(r => new Obj { ["file"] = r.File, ["needs"] = r.Needs, ["rate"] = r.Rate }).ToList(),
            };
        }

        /// Where it was saved, or null.
        object Export(string name)
        {
            string file = host.SaveFile(name + ".txt", Presets);
            if (file == null) return null;
            app.Eqs.Export(name, file);
            return Path.GetFileName(file);
        }

        /// Where it was saved, or null.
        object ExportPeq(int at)
        {
            string name = EqStore.Clean(app.Dac.Peqs[at].Name);
            string file = host.SaveFile((name == "" ? "EQ" + (at + 1) : name) + ".txt", Presets);
            if (file == null) return null;
            app.ExportPeq(at, file);
            return Path.GetFileName(file);
        }

        /// What to tell the user, or null.
        object ImportPeq(int at)
        {
            string file = host.OpenFiles(FilterFiles, false).FirstOrDefault();
            string problem = file == null ? null : app.ImportPeq(at, file);
            return problem == null ? null : "Could not import " + Path.GetFileName(file) + ". " + problem;
        }

        /// Where it was saved, or null.
        object SaveBackup()
        {
            string file = host.SaveFile(Program.Name + " backup " + DateTime.Now.ToString("yyyy-MM-dd") + ".zip", Backups);
            if (file == null) return null;
            app.SaveBackup(file);
            return Path.GetFileName(file);
        }

        string chosen;   // the backup the user is asked about

        /// The day it was made, or null if none was chosen.
        object ChooseBackup()
        {
            string file = host.OpenFiles(Backups, false).FirstOrDefault();
            if (file == null) return null;
            string day = Backup.Read(file).Str("date");
            chosen = file;
            return day;
        }

        void SetOption(string key, bool on)
        {
            switch (key)
            {
                case "start": Startup.On = on; break;
                case "localPeq": app.UsePeq(on); break;
                case "updates": app.CheckUpdates = on; break;
                case "notify": app.Settings.Notify = on; app.Settings.Save(); break;
                case "repair": app.Settings.RepairApo = on; app.Settings.Save(); break;
            }
            Send();
        }

        public void Dispose()
        {
            app.Changed -= OnChanged;
            app.PeqRefused -= TellPeqRefused;
            app.Dac.LevelsRead -= SendLevels;
            app.Listener.Heard -= SendSpectrum;
            app.Listener.Model = null;
            app.Hotkeys.Recording = false;
            send.Dispose();
        }
    }
}

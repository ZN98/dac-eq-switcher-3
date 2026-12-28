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

        readonly UiPart[] parts;
        readonly IUiHost host;
        readonly DacControl dac;
        readonly AudioSession audio;
        readonly EqPlayback playback;
        readonly LocalProfiles local;
        readonly HotkeyRunner hotkeys;
        readonly Later send;
        bool sending, awake = true, showsSpectrum, disposed;
        string sent;                       // the state the page has

        public event Action Closed;

        public UiBridge(UiPart[] parts, IUiHost host, DacControl dac, AudioSession audio, EqPlayback playback, LocalProfiles local, HotkeyRunner hotkeys)
        {
            this.parts = parts;
            this.host = host;
            this.dac = dac;
            this.audio = audio;
            this.playback = playback;
            this.local = local;
            this.hotkeys = hotkeys;
            send = new Later(SendState);
            local.Refused += PeqRefused;
            dac.LevelsRead += SendLevels;
            audio.Listener.Heard += SendSpectrum;
        }

        /// Whether the page can be seen. Otherwise it gets nothing, and what it missed afterwards.
        public bool Awake
        {
            set
            {
                if (awake == value) return;
                awake = value;
                if (!value) playback.EndPreview();
                Hear();
                Update();
            }
        }

        /// Something may be different.
        public void Update()
        {
            if (disposed || sending || !awake) return;
            sending = true;
            send.Start(StateDelayMs);
        }

        void SendState()
        {
            sending = false;
            if (!awake || disposed) return;
            Hear();   // another DAC may have been connected
            var all = new Obj { ["t"] = "state" };
            foreach (var part in parts) part.Describe(all);
            string state = Json.Write(all);
            if (state == sent) return;
            sent = state;
            host.Post(state);
        }

        /// The spectrum is only made while the page shows it.
        void Hear() => audio.Listener.Model = awake && showsSpectrum ? audio.Model : null;

        void SendSpectrum(int[] heights) => host.Post("{\"t\":\"spectrum\",\"v\":[" + string.Join(",", heights) + "]}");

        void SendLevels(Levels levels)
        {
            if (awake) host.Post(Json.Write(new Obj { ["t"] = "levels", ["left"] = levels.Left, ["right"] = levels.Right, ["clips"] = new List<object> { levels.LeftClips, levels.RightClips } }));
        }

        void PeqRefused() => host.Post(Json.Write(new Obj { ["t"] = "problem", ["text"] = "Could not save the change to the DAC" }));

        /// A command from the page.
        public async void Receive(string json)
        {
            Obj command = null;
            var answer = new Obj();
            try
            {
                command = (Obj)Json.Parse(json);
                answer["is"] = await Execute(command);
            }
            catch (Exception ex)
            {
                Log.Write("Command " + command?.Str("do") + ": " + ex);
                answer["error"] = ex is IOException || ex is UnauthorizedAccessException ? ex.Message : Failed(command?.Str("do")) + ". Details are in the log";
            }
            if (disposed || command == null || !command.ContainsKey("id")) return;
            answer["re"] = command["id"];
            if (sending) { send.Stop(); SendState(); }   // first what it changed
            host.Post(Json.Write(answer));
        }

        async Task<object> Execute(Obj command)
        {
            string name = command.Str("do");
            if (name == "spectrum") { showsSpectrum = command.Flag("value"); Hear(); return null; }
            if (name == "ready") { Resend(); return null; }
            var run = parts.Select(p => p.Commands.TryGetValue(name ?? "", out var found) ? found : null).FirstOrDefault(f => f != null) ?? throw new InvalidOperationException("Unknown command");
            object result = run(command);
            if (result is Task<string> later) result = await later;
            if (name == "option" || name == "fixed.told") Resend();   // it may not have worked
            return result;
        }

        /// What didn't work, for something that went wrong in a way nobody thought of.
        static string Failed(string command)
        {
            switch (command?.Split('.')[0])
            {
                case "eq": return "Could not change the EAPO profile";
                case "snapshot": return "Could not save or recall the snapshot";
                case "peq": return "Could not change the Local PEQ profile";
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

        /// Sends the state even if it is the same, for a page that shows something else.
        void Resend()
        {
            sent = null;
            Update();
        }

        public void Dispose()
        {
            disposed = true;
            local.Refused -= PeqRefused;
            dac.LevelsRead -= SendLevels;
            audio.Listener.Heard -= SendSpectrum;
            audio.Listener.Model = null;
            hotkeys.Recording = false;
            send.Dispose();
            playback.EndPreview();
            Closed?.Invoke();
        }
    }
}

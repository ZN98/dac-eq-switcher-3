using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// What the app can notify about. The user picks which on Settings; at first none.
    static class Notices
    {
        public const string Rules = "rules", Hotkeys = "hotkeys", Apo = "apo", Update = "update";

        /// In the order they are shown.
        public static readonly KeyValuePair<string, string>[] All =
        {
            Named(Rules, "Rules"), Named(Hotkeys, "Hotkeys"), Named(Apo, "Equalizer APO problems"), Named(Update, "Updates"),
        };

        static KeyValuePair<string, string> Named(string kind, string name) => new KeyValuePair<string, string>(kind, name);

        /// Why the EQ doesn't work.
        public static string Describe(EqualizerApo.State state)
        {
            switch (state)
            {
                case EqualizerApo.State.NotInstalled: return "Not installed";
                case EqualizerApo.State.NeedsSetup: return "Setup required";
                case EqualizerApo.State.NotOnDac: return "Not installed on the DAC";
                case EqualizerApo.State.OtherEq: return "Another EAPO EQ is on. You can disable it in App settings";
                default: return "Could not change the EAPO profile";
            }
        }
    }

    /// Decides what the user hears about, and says it.
    sealed class Notifications
    {
        readonly Settings settings;
        readonly QuickMenu menu;
        readonly SettingControl actions;
        readonly EqPlayback playback;

        /// A title and a text.
        public event Action<string, string> Notice;

        public Notifications(Settings settings, QuickMenu menu, SettingControl actions, EqPlayback playback)
        {
            this.settings = settings;
            this.menu = menu;
            this.actions = actions;
            this.playback = playback;
        }

        public void TurnOn(bool on) => settings.StoreNotices(on, settings.NotifyAbout);

        /// Turns notifying about something on or off.
        public void About(string kind, bool on)
        {
            var about = settings.NotifyAbout.Where(k => k != kind).ToList();
            if (on) about.Add(kind);
            settings.StoreNotices(settings.Notify, about);
        }

        /// Whether the user wants to hear about this. forced: the rule or hotkey notifies whatever App settings say.
        bool Wants(string kind, bool forced = false) => forced || settings.Notify && settings.NotifyAbout.Contains(kind);

        public void RulesChanged(IReadOnlyList<Rule> before, IReadOnlyList<Rule> after)
        {
            if (!Tell("started", after.Except(before))) Tell("ended", before.Except(after).Where(settings.Rules.Contains));
        }

        /// True if there was something to tell.
        bool Tell(string what, IEnumerable<Rule> rules)
        {
            var names = rules.Where(r => Wants(Notices.Rules, r.Notify)).Select(r => r.Name).ToList();
            if (names.Count > 0) Notice?.Invoke("Rule " + what + ": " + string.Join(", ", names), Eq);
            return names.Count > 0;
        }

        string Eq => !playback.On ? menu.EqSwitch + ": off" : playback.Local ? "Local PEQ profile: EQ" + (playback.PeqAt + 1) : "EAPO profile: " + Settings.EqName(playback.Selected);

        public void HotkeyUsed(Hotkey h)
        {
            if (Wants(Notices.Hotkeys, h.Notify)) Notice?.Invoke("Hotkey: " + string.Join(" + ", Keys.Names(h.Modifiers, h.Key)), Describe(h));
        }

        public void ApoProblem(EqualizerApo.State state)
        {
            if (Wants(Notices.Apo)) Notice?.Invoke("Equalizer APO problem", Notices.Describe(state));
        }

        /// UpdateSession already asked whether the user wants to know.
        public void UpdateAvailable(string version) => Notice?.Invoke(Program.Name + " " + version, "An update is available in App settings");

        /// What a hotkey did, in words.
        string Describe(Hotkey hotkey)
        {
            if (hotkey.Do.All(a => !actions.Of(a.Type).Works())) return "Nothing was changed";
            var words = hotkey.Do.Select(a => actions.Of(a.Type).Now()).Where(w => w != null).ToList();
            return words.Count > 0 ? string.Join("\n", words) : "A setting was changed";
        }
    }
}

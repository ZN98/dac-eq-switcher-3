using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DacEqSwitcher
{
    /// Rules, hotkeys, the menu of the tray icon, and what is notified about.
    sealed class AutomationUi : UiPart
    {
        const string Programs = "Programs|*.exe";

        readonly RuleSession rules;
        readonly HotkeyRunner hotkeys;
        readonly QuickMenu menu;
        readonly Settings settings;

        public AutomationUi(RuleSession rules, HotkeyRunner hotkeys, HotkeyList list, QuickMenu menu, Notifications notifications, Settings settings, IUiHost host)
        {
            this.rules = rules;
            this.hotkeys = hotkeys;
            this.menu = menu;
            this.settings = settings;

            On("rules", c => rules.Replace(RulesOf(c)));
            Ask("rules.check", c => RuleLoops.Find(RulesOf(c), c.Int("at")));
            Ask("program", c => Path.GetFileName(host.OpenFiles(Programs, false).FirstOrDefault())?.ToLowerInvariant());

            On("hotkeys", c => list.Replace(c.Items("hotkeys").OfType<Obj>().Select(Hotkey.FromJson).Where(h => h != null).ToList()));
            On("keys.record", c => hotkeys.Recording = c.Flag("value"));
            Ask("keys.check", CheckKeys);

            On("tray", c => menu.Replace(c.Items("items").OfType<Obj>().Select(MenuEntry.FromJson).Where(e => e != null).ToList()));
            On("notice", c => notifications.About(c.Str("key"), c.Flag("value")));
        }

        static List<Rule> RulesOf(Obj c) => c.Items("rules").OfType<Obj>().Select(Rule.FromJson).Where(r => r != null).ToList();

        public override void Describe(Obj state)
        {
            var all = settings.Rules.ToList();
            state["rules"] = all.Select(r => r.ToJson()).ToList();
            state["live"] = rules.LiveNow.Select(r => all.IndexOf(r)).ToList();
            state["lost"] = all.Select(r => r.Do.Where(a => rules.Overridden(r, a.Type)).Select(a => a.Type).ToList()).ToList();
            state["hotkeys"] = settings.Hotkeys.Select(Describe).ToList();
            state["tray"] = settings.TrayMenu.Select(e => { var o = e.ToJson(); o["name"] = e.Title(menu.EqSwitch); return o; }).ToList();
            state["notices"] = Notices.All.Select(a => new Obj { ["key"] = a.Key, ["name"] = a.Value, ["on"] = settings.NotifyAbout.Contains(a.Key) }).ToList();
        }

        Obj Describe(Hotkey hotkey)
        {
            var o = hotkey.ToJson();
            o["names"] = Keys.Names(hotkey.Modifiers, hotkey.Key);
            o["refused"] = hotkeys.Refused(hotkey);
            return o;
        }

        /// at: the hotkey's place in the list, so that it isn't compared with itself.
        Obj CheckKeys(Obj c)
        {
            int at = c.Int("at");
            var keys = new Hotkey { Key = c.Int("key"), Modifiers = c.Int("mods") };
            return new Obj { ["names"] = Keys.Names(keys.Modifiers, keys.Key), ["problem"] = hotkeys.Problem(keys, settings.Hotkeys.Where((h, i) => i != at)) };
        }
    }
}

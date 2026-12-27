using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// An item the user put in the menu of the tray icon: its name, and what it does. If one of its actions is Choose, it opens a
    /// list, and the rest is done together with what is picked there.
    sealed class MenuEntry
    {
        public string Name;
        public List<QuickAction> Do = new List<QuickAction>();

        public Obj ToJson() => new Obj { ["name"] = Name, ["do"] = Do.Select(a => (object)a.ToJson()).ToList() };

        /// Its name. One the app gave by itself for turning the EQ on and off goes along with which EQ is used.
        public string Title(App app) =>
            Do.Count == 1 && Do[0].Type == "eqOn" && (Name == "EQ" || Name == "EAPO EQ" || Name == "Local PEQ") ? QuickMenu.EqSwitch(app) : Name;

        /// Null if it isn't one this version knows.
        public static MenuEntry FromJson(Obj o)
        {
            var actions = QuickAction.FromJson(o.Items("do"));
            string name = o.Str("name");
            if ((name == "Scene" || name == "Recall scene") && actions?.Count == 1 && actions[0].Type == "scene") name = "Recall local scene";   // what the app called it before
            return actions == null || string.IsNullOrWhiteSpace(name) ? null : new MenuEntry { Name = name, Do = actions };
        }

        const string SnapshotName = "Recall snapshot ";

        /// A snapshot got another name. An item that is called after it follows.
        public void RenameSnapshot(string from, string to)
        {
            foreach (var a in Do) a.RenameSnapshot(from, to);
            if (Name == SnapshotName + from) Name = SnapshotName + to;
        }

        /// An EQ got another name, or null: it was deleted. An item that is called after it follows.
        public void RenameEq(string from, string to)
        {
            foreach (var a in Do) a.RenameEq(from, to);
            // the names the app gives by itself; the second one is from before 3.0.3
            foreach (var start in new[] { "EAPO profile ", "EQ profile: " })
                if (to != null && (Name + ",").Contains(start + from + ",")) Name = (Name + ",").Replace(start + from + ",", start + to + ",").TrimEnd(',');
        }
    }

    /// The menu of the tray icon to change things without the window. The user makes it on Settings.
    static class QuickMenu
    {
        /// One line: something to click, or with Choices a list to pick from.
        public sealed class Item
        {
            public string Name;
            public bool On, Enabled;
            public Action Act;
            public List<Item> Choices;
        }

        /// What is in it until the user changes that.
        public static List<MenuEntry> AtFirst => new List<MenuEntry>
        {
            One("EAPO profile", "eq", How.Choose), One("EAPO EQ", "eqOn", How.Toggle), One("Recall local scene", "scene", How.Choose), One("Output", "outs", How.Choose),
        };

        static MenuEntry One(string name, string type, How how) => new MenuEntry { Name = name, Do = { new QuickAction { Type = type, How = how, Value = 1.0 } } };

        /// The items as they are now.
        public static List<Item> Now(App app) => app.Settings.TrayMenu.Select(e => Build(app, e)).ToList();

        static Item Build(App app, MenuEntry entry)
        {
            var list = entry.Do.FirstOrDefault(a => a.How == How.Choose);
            if (list == null)
                return new Item { Name = entry.Title(app), Enabled = entry.Do.Any(a => Works(app, a.Type)), On = entry.Do.All(a => IsOn(app, a)), Act = () => Run(app, entry.Do) };
            var item = new Item { Name = entry.Title(app), Enabled = Works(app, list.Type), Choices = new List<Item>() };
            if (!item.Enabled) return item;
            object now = app.Get(list.Type);
            foreach (var c in Choices(app, list.Type).Where(c => list.Among == null || list.Among.Contains(c.Key)))
            {
                var picked = entry.Do.Where(a => a != list).Concat(new[] { new QuickAction { Type = list.Type, How = How.Set, Value = c.Key } });
                item.Choices.Add(new Item { Name = c.Value, Enabled = true, On = c.Key.Equals(now), Act = () => Run(app, picked) });
            }
            return item;
        }

        static void Run(App app, IEnumerable<QuickAction> actions)
        {
            foreach (var a in actions.OrderBy(a => ChangeOrder.Of(a.Type, a.Value)).ToList()) a.Run(app);
        }

        static bool IsOn(App app, QuickAction a) =>
            Works(app, a.Type) && (a.How == How.Toggle && 1.0.Equals(app.Get(a.Type)) || a.How == How.Set && a.Value.Equals(app.Get(a.Type)));

        static readonly Dictionary<string, string> names = new Dictionary<string, string>
        {
            { "eq", "EAPO profile" }, { "peq", "Local PEQ profile" }, { "scene", "Local scene" }, { "snapshot", "Snapshot" }, { "input", "Input" }, { "outs", "Output" }, { "gain", "Headphone gain" },
            { "filter", "PCM filter" }, { "mute", "DAC mute" }, { "micMute", "Microphone mute" }, { "bright", "Screen brightness" }, { "power", "DAC power" },
            { "rate", "Sample rate" },
        };

        /// What turns the EQ on and off is called, by which of the two is used.
        public static string EqSwitch(App app) => app.UsesPeq ? "Local PEQ" : "EAPO EQ";

        /// How something is now, in words. Null if there are none for it.
        public static string Describe(App app, string type)
        {
            string name = type == "eqOn" ? EqSwitch(app) : names.TryGetValue(type, out string known) ? known : null;
            if (name == null || !Works(app, type)) return null;
            object now = app.Get(type);
            if (type == "eqOn" || type == "mute" || type == "micMute" || type == "power") return name + ": " + (1.0.Equals(now) ? "On" : type == "power" ? "Standby" : "Off");
            string value = Choices(app, type).FirstOrDefault(c => c.Key.Equals(now)).Value;
            return value == null ? null : name + ": " + value;
        }

        static IEnumerable<KeyValuePair<object, string>> Choices(App app, string type)
        {
            if (type == "eq") return app.Eqs.Names().Concat(new[] { Settings.NoEq }).Select(n => new KeyValuePair<object, string>(n, Settings.EqName(n)));
            if (type == "snapshot") return app.Settings.Snapshots.Select(s => new KeyValuePair<object, string>(s.Name, s.Name));
            if (type == "scene") return Enumerable.Range(1, app.Dac.Model.Scenes).Select(n => new KeyValuePair<object, string>((double)n, "C" + n));
            if (type == "rate") return app.Among(type).Select(r => new KeyValuePair<object, string>(r, ((double)r / 1000).ToString(System.Globalization.CultureInfo.InvariantCulture) + "kHz"));
            var all = app.Dac.Model.Choices(type);
            if (type == "outs" && app.Dac.State["fixed"] == 1) all = all.Where(c => ((int)c.Key & 2) == 0);   // fixed 0 dB leaves headphones out
            return all.Select(c => new KeyValuePair<object, string>(c.Key, c.Value));
        }

        public static bool Works(App app, string type)
        {
            if (type == "eq") return !app.UsesPeq;
            if (type == "eqOn" && !app.UsesPeq) return app.Eq != Settings.NoEq;
            if (type == "snapshot") return app.Dac.Known && app.Settings.Snapshots.Count > 0;
            if (!app.Dac.Known || (type == "peq" || type == "peqRoute") && !app.UsesPeq) return false;
            if (type == "micMute") { app.Get(type); return app.MicMuted != null; }   // Get looks first
            if (app.Get(type) == null) return false;
            return type != "gain" || app.Dac.Model.Kind != "dx1" || ((int)app.Dac.State["mask"] & 2) != 0;
        }
    }
}

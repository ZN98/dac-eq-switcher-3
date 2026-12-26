using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// What the menu of the tray icon can have to change things without the window. The user picks which on Settings.
    static class QuickMenu
    {
        /// One line: a switch, or with Choices a list to pick from.
        public sealed class Item
        {
            public string Name;
            public bool On, Enabled;
            public Action Act;
            public List<Item> Choices;
        }

        /// In the order they are shown.
        public static readonly KeyValuePair<string, string>[] All =
        {
            Named("eq", "EQ profile"), Named("eqOn", "EQ on"), Named("scene", "Scene"), Named("input", "Input"), Named("outs", "Output"),
            Named("gain", "Headphone gain"), Named("filter", "PCM filter"), Named("mute", "Mute"), Named("micMute", "Mute microphone"),
            Named("bright", "Brightness"), Named("power", "DAC power"),
        };

        public static readonly string[] AtFirst = { "eq", "eqOn", "scene", "outs" };

        static KeyValuePair<string, string> Named(string type, string name) => new KeyValuePair<string, string>(type, name);

        /// The ones the user picked, as they are now.
        public static List<Item> Now(App app) => All.Where(a => app.Settings.TrayMenu.Contains(a.Key)).Select(a => Build(app, a.Key, a.Value)).ToList();

        /// How something is now, in words. Null if the menu can't have it.
        public static string Describe(App app, string type)
        {
            string name = All.FirstOrDefault(a => a.Key == type).Value;
            if (name == null) return null;
            if (type == "eqOn") return app.Settings.EqOn ? "EQ on" : "EQ off";
            var item = Build(app, type, name);
            return item.Choices == null ? name + ": " + (item.On ? "on" : "off") : item.Choices.Where(c => c.On).Select(c => name + ": " + c.Name).FirstOrDefault();
        }

        static Item Build(App app, string type, string name)
        {
            var item = new Item { Name = name, Enabled = Works(app, type) };
            var now = item.Enabled ? app.Get(type) : null;
            if (type == "eqOn" || type == "mute" || type == "micMute" || type == "power")
            {
                item.On = 1.0.Equals(now);
                item.Act = () => app.Change(type, item.On ? 0.0 : 1.0);
            }
            else item.Choices = item.Enabled ? Choices(app, type).Select(c => new Item { Name = c.Value, Enabled = true, On = c.Key.Equals(now), Act = () => app.Change(type, c.Key) }).ToList() : new List<Item>();
            return item;
        }

        static IEnumerable<KeyValuePair<object, string>> Choices(App app, string type)
        {
            if (type == "eq") return app.Eqs.Names().Concat(new[] { Settings.NoEq }).Select(n => new KeyValuePair<object, string>(n, n));
            if (type == "scene") return Enumerable.Range(1, app.Dac.Model.Scenes).Select(n => new KeyValuePair<object, string>((double)n, "C" + n));
            var all = app.Dac.Model.Choices(type);
            if (type == "outs" && app.Dac.State["fixed"] == 1) all = all.Where(c => ((int)c.Key & 2) == 0);   // fixed 0 dB leaves headphones out
            return all.Select(c => new KeyValuePair<object, string>(c.Key, c.Value));
        }

        static bool Works(App app, string type)
        {
            if (type == "eq" || type == "eqOn") return true;
            if (!app.Dac.Known) return false;
            if (type == "micMute") { app.Get(type); return app.MicMuted != null; }
            return type != "gain" || app.Dac.Model.Kind != "dx1" || ((int)app.Dac.State["mask"] & 2) != 0;
        }
    }
}

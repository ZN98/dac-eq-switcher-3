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
        public string Title(string eqSwitch) =>
            Do.Count == 1 && Do[0].Type == "eqOn" && (Name == "EQ" || Name == "EAPO EQ" || Name == "Local PEQ") ? eqSwitch : Name;

        /// Null if it isn't one this version knows.
        public static MenuEntry FromJson(Obj o)
        {
            var actions = QuickAction.FromJson(o.Items("do"));
            string name = o.Str("name");
            if ((name == "Scene" || name == "Recall scene") && actions?.Count == 1 && actions[0].Type == "scene") name = "Recall local scene";   // what the app called it before
            return actions == null || string.IsNullOrWhiteSpace(name) ? null : new MenuEntry { Name = name, Do = actions };
        }

        public void RenameSnapshot(string from, string to)
        {
            foreach (var action in Do) action.RenameSnapshot(from, to);
            if (Name == "Recall snapshot " + from) Name = "Recall snapshot " + to;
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
    sealed class QuickMenu
    {
        readonly SettingControl actions;
        readonly Settings settings;

        public QuickMenu(SettingControl actions, Settings settings)
        {
            this.actions = actions;
            this.settings = settings;
        }

        public void Replace(IReadOnlyList<MenuEntry> entries) => settings.StoreTrayMenu(entries);

        public void RenameEq(string from, string to)
        {
            foreach (var entry in settings.TrayMenu) entry.RenameEq(from, to);
            Replace(settings.TrayMenu);
        }

        public void RenameSnapshot(string from, string to)
        {
            foreach (var entry in settings.TrayMenu) entry.RenameSnapshot(from, to);
            Replace(settings.TrayMenu);
        }

        /// Items that recall a deleted snapshot go with it.
        public void RemoveSnapshot(string name) => Replace(settings.TrayMenu.Where(e => !e.Do.Any(a => a.Recalls(name))).ToList());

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
        public List<Item> Now() => settings.TrayMenu.Select(Build).ToList();

        Item Build(MenuEntry entry)
        {
            var list = entry.Do.FirstOrDefault(a => a.How == How.Choose);
            if (list == null)
                return new Item { Name = entry.Title(EqSwitch), Enabled = entry.Do.Any(a => actions.Of(a.Type).Works()), On = entry.Do.All(a => IsOn(a)), Act = () => Run(entry.Do) };
            var item = new Item { Name = entry.Title(EqSwitch), Enabled = actions.Of(list.Type).Works(), Choices = new List<Item>() };
            if (!item.Enabled) return item;
            object now = actions.Get(list.Type);
            foreach (var c in actions.Of(list.Type).OptionsNow.Where(c => list.Among == null || list.Among.Contains(c.Key)))
            {
                var picked = entry.Do.Where(a => a != list).Concat(new[] { new QuickAction { Type = list.Type, How = How.Set, Value = c.Key } });
                item.Choices.Add(new Item { Name = c.Value, Enabled = true, On = c.Key.Equals(now), Act = () => Run(picked) });
            }
            return item;
        }

        void Run(IEnumerable<QuickAction> all)
        {
            foreach (var a in all.OrderBy(a => ChangeOrder.Of(a.Type, a.Value)).ToList()) a.Run(actions);
        }

        bool IsOn(QuickAction a) =>
            actions.Of(a.Type).Works() && (a.How == How.Toggle && 1.0.Equals(actions.Get(a.Type)) || a.How == How.Set && a.Value.Equals(actions.Get(a.Type)));

        /// What turns the EQ on and off is called, by which of the two is used.
        public string EqSwitch => actions.Of("eqOn").Info.Name;
    }
}

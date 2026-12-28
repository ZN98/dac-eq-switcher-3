using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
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

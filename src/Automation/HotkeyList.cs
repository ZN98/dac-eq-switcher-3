using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// The hotkeys the user made. HotkeyRunner runs them.
    sealed class HotkeyList
    {
        readonly HotkeyRunner runner;
        readonly Settings settings;

        public HotkeyList(HotkeyRunner runner, Settings settings)
        {
            this.runner = runner;
            this.settings = settings;
        }

        public void Replace(IReadOnlyList<Hotkey> list)
        {
            settings.StoreHotkeys(list);
            runner.Use(list);
        }

        public void RenameEq(string from, string to)
        {
            foreach (var action in settings.Hotkeys.SelectMany(h => h.Do)) action.RenameEq(from, to);
            settings.StoreHotkeys(settings.Hotkeys);
        }

        public void RenameSnapshot(string from, string to)
        {
            foreach (var action in settings.Hotkeys.SelectMany(h => h.Do)) action.RenameSnapshot(from, to);
            settings.StoreHotkeys(settings.Hotkeys);
        }

        /// Hotkeys that recall a deleted snapshot go with it.
        public void RemoveSnapshot(string name) => Replace(settings.Hotkeys.Where(h => !h.Do.Any(a => a.Recalls(name))).ToList());
    }
}

using System;
using System.Collections.Generic;
using System.IO;

namespace DacEqSwitcher
{
    /// One subject of the interface: what the page can ask for, and what it is shown about it.
    abstract class UiPart
    {
        /// By the name the page uses. What one returns goes back to the page; it may take its time (a Task).
        public Dictionary<string, Func<Obj, object>> Commands { get; } = new Dictionary<string, Func<Obj, object>>();

        /// Adds its share to the state of the page.
        public abstract void Describe(Obj state);

        /// A command without an answer.
        protected void On(string name, Action<Obj> run) => Commands.Add(name, c => { run(c); return null; });

        /// A command with one.
        protected void Ask(string name, Func<Obj, object> run) => Commands.Add(name, run);

        /// Lets the user choose where to save something. Returns the file's name, or null.
        protected static string SaveAs(IUiHost host, string name, string filter, Action<string> save)
        {
            string file = host.SaveFile(name, filter);
            if (file == null) return null;
            save(file);
            return Path.GetFileName(file);
        }
    }
}

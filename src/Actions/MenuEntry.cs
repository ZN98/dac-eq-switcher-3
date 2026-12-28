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

        /// What is in it until the user changes that.
        public static List<MenuEntry> AtFirst => new List<MenuEntry>
        {
            One("EAPO profile", "eq", How.Choose), One("EAPO EQ", "eqOn", How.Toggle), One("Recall local scene", "scene", How.Choose), One("Output", "outs", How.Choose),
        };

        static MenuEntry One(string name, string type, How how) => new MenuEntry { Name = name, Do = { new QuickAction { Type = type, How = how, Value = 1.0 } } };
    }
}

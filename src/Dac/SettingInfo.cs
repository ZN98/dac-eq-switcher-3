using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DacEqSwitcher
{
    enum SettingKind { Switch, List, Db, Percent, Balance }

    /// What a setting is called, what kind it is and what it can be. This is the only place for that: rules, hotkeys, the tray icon menu,
    /// notifications and the page all go by it.
    sealed class SettingInfo
    {
        const double MostBalance = 9.5;

        public readonly string Key, Name;
        public readonly SettingKind Kind;
        public readonly IReadOnlyList<KeyValuePair<object, string>> Options;   // of a list: a number or a text, and its name
        public string Action;        // its name as something to do, if that is another one
        public string Off = "Off";   // of a switch

        /// A list.
        public SettingInfo(string key, string name, IEnumerable<KeyValuePair<object, string>> options) : this(key, name, SettingKind.List, options) { }

        SettingInfo(string key, string name, SettingKind kind, IEnumerable<KeyValuePair<object, string>> options = null)
        {
            Key = key;
            Name = name;
            Kind = kind;
            Options = options?.ToList() ?? new List<KeyValuePair<object, string>>();
        }

        public static SettingInfo Of(string key, string name, SettingKind kind) => new SettingInfo(key, name, kind);
        public static SettingInfo Switch(string key, string name, string off = "Off") => new SettingInfo(key, name, SettingKind.Switch) { Off = off };

        /// One of these, by their number from 0.
        public static SettingInfo List(string key, string name, params string[] options) => List(key, name, options.Select((o, i) => Option((double)i, o)));
        public static SettingInfo List(string key, string name, IEnumerable<KeyValuePair<object, string>> options) => new SettingInfo(key, name, SettingKind.List, options);
        public static KeyValuePair<object, string> Option(object value, string name) => new KeyValuePair<object, string>(value, name);

        /// Whether it is compared (more than, less than) instead of being one of several.
        public bool IsLevel => Kind == SettingKind.Db || Kind == SettingKind.Percent;

        /// The nearest value it has.
        public double Nearest(double value) => Nearest(Kind, value);

        public static double Nearest(SettingKind kind, double value)
        {
            switch (kind)
            {
                case SettingKind.Percent: return Math.Max(0, Math.Min(100, Math.Round(value)));
                case SettingKind.Balance: return Math.Max(-MostBalance, Math.Min(MostBalance, Math.Round(value * 2) / 2));
                default: return DacControl.Step(value);
            }
        }

        /// A value in words, or null if it isn't one.
        public string Say(object value)
        {
            switch (Kind)
            {
                case SettingKind.Switch: return 1.0.Equals(value) ? "On" : Off;
                case SettingKind.Db: return Number(value) + "dB";
                case SettingKind.Percent: return Number(value) + "%";
                case SettingKind.Balance:
                    double db = (double)value;
                    return db == 0 ? "Center" : (db < 0 ? "L " : "R ") + Math.Abs(db).ToString("0.0", CultureInfo.InvariantCulture) + "dB";
                default: return Options.FirstOrDefault(o => o.Key.Equals(value)).Value;
            }
        }

        /// With a real minus sign, as on the page.
        static string Number(object value) => Convert.ToString(value, CultureInfo.InvariantCulture).Replace('-', '−');

        /// For the page. It makes the choices of a balance itself.
        public Obj ToJson()
        {
            var o = new Obj { ["name"] = Action ?? Name, ["kind"] = Kind.ToString().ToLowerInvariant() };
            if (Kind == SettingKind.List) o["options"] = Options.Select(c => (object)new List<object> { c.Key, c.Value }).ToList();
            if (Kind == SettingKind.Switch) o["off"] = Off;
            return o;
        }
    }
}

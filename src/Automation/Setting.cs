using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// Everything there is to a setting: what it is called (Info), how it is read and set, and when that makes sense.
    /// SettingControl has one for each. What isn't given is as for an ordinary setting of the DAC.
    sealed class Setting
    {
        public Func<SettingInfo> Describe;

        /// Null if there is no such setting now.
        public Func<object> Get;

        /// For rules, which look often: what is known already, without asking Windows.
        public Func<object> Known;

        /// The new value, and whether a rule sets it. By hand otherwise.
        public Action<object, bool> Set;

        /// Whether changing it does anything now.
        public Func<bool> Works;

        /// Whether it can be set to this now.
        public Func<object, bool> Allows = value => true;

        /// What next and previous go through.
        public Func<IEnumerable<object>> Steps;

        public SettingInfo Info => Describe();
        public IEnumerable<KeyValuePair<object, string>> OptionsNow => Info.Options.Where(o => Allows(o.Key));

        /// How it is now, in words with its name. Null if there is nothing to say.
        public string Now()
        {
            var info = Info;
            object now = info != null && Works() ? Get() : null;
            string value = now == null ? null : info.Say(now);
            return value == null ? null : info.Name + ": " + value;
        }
    }
}

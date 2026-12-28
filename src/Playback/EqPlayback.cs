using System;
using System.IO;

namespace DacEqSwitcher
{
    /// Single owner of the active EQ. A selected profile can survive disabling EQ or switching backend.
    sealed class EqPlayback
    {
        readonly DacControl dac;
        readonly Settings settings;
        readonly EqualizerApo apo;
        readonly EqStore store;
        bool started, dirty, enableOnConnect;
        string written;
        Eq solo;

        /// The EAPO profile in use. It is stored, so that it is also the one to start with next time.
        public string Selected => settings.DefaultEq;
        public bool SupportsLocal => dac.Model == null || dac.Model is Dx1;
        public bool Local => settings.LocalPeq && SupportsLocal;
        public bool On => Local ? dac.State["peq"] > 0 : settings.EqOn;
        public int PeqAt => (dac.State["peq"] > 0 ? (int)dac.State["peq"] : settings.LastPeq) - 1;
        public int PeqToUse => settings.LastPeq;
        public int Revision { get; private set; }

        public EqPlayback(DacControl dac, EqStore store, EqualizerApo apo, Settings settings)
        {
            this.dac = dac;
            this.store = store;
            this.apo = apo;
            this.settings = settings;
        }

        public System.Collections.Generic.IEnumerable<string> Names() => store.Names();

        public Eq Load(string name)
        {
            try { return store.Load(name); }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                Log.Write(name + ": " + ex.Message);
                return null;
            }
        }

        public void Select(string name)
        {
            if (solo != null) dirty = true;
            solo = null;
            settings.StoreEq(name != null && store.Exists(name) ? name : Settings.NoEq);
        }

        /// The Local PEQ profile to use, from 1, without turning it on.
        public void SelectLocal(int number) { if (number >= 1 && number <= PeqProfile.Count) settings.StorePeq(number); }

        /// For a snapshot, which applies everything at the end.
        public void Recall(string name, bool on)
        {
            settings.StoreEqOn(on);
            Select(name);
        }

        /// A profile got another name, or null: it was deleted.
        public void Renamed(string from, string to)
        {
            if (Selected == from) Select(to);
            Redraw();
        }

        public void SetOn(bool on)
        {
            if (Local) { dac.Set("peq", on ? settings.LastPeq : 0); return; }
            settings.StoreEqOn(on);
            started = true;
            Apply();
        }

        public bool Switch(bool local, bool on)
        {
            if (settings.LocalPeq == local) return false;
            settings.StoreLocalPeq(local);
            started = true;
            if (Local) { solo = null; Apply(); }
            enableOnConnect = Local && on && !dac.Known;
            if (SupportsLocal) dac.Set("peq", local && on ? settings.LastPeq : 0);
            Apply();
            return true;
        }

        public void Follow()
        {
            if (!dac.Known || !dac.State.Has("peq")) return;
            if (enableOnConnect)
            {
                enableOnConnect = false;
                if (Local) dac.Set("peq", settings.LastPeq);
            }
            int profile = (int)dac.State["peq"];
            if (profile == 0) return;
            if (!Local) dac.Set("peq", 0);
            else settings.StorePeq(profile);
        }

        public void Apply(bool force = false)
        {
            started |= dac.Known;
            if (!started) return;
            string name = !Local && On && Selected != Settings.NoEq ? Selected : null;
            if (!force && !dirty && written == name) return;
            var eq = name == null ? null : solo ?? Load(name);
            apo.Use(name, eq, eq != null && store.HasFiles(name) ? store.FilesOf(name) : null, dac.Model?.Name ?? settings.Model);
            written = name;
            dirty = false;
        }

        public void Redraw() => Revision++;

        public void Saved(string name, Eq preview)
        {
            Redraw();
            if (name == Selected) { solo = preview; dirty = true; }
            Apply();
        }

        public void EndPreview()
        {
            if (solo == null) return;
            solo = null;
            Apply(true);
        }

        public void Replaced()
        {
            if (!store.Exists(Selected)) settings.StoreEq(Settings.NoEq);
            solo = null;
            dirty = true;
            Redraw();
        }
    }
}

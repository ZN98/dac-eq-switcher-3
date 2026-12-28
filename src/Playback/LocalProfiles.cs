using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DacEqSwitcher
{
    /// A first-read archive is required before making an on-device change.
    sealed class LocalProfiles : IDisposable
    {
        readonly DacControl dac;
        readonly LocalPeqDevice device;
        readonly Settings settings;
        readonly string archive;
        int edits;
        Obj first;   // what is in the archive
        public event Action Refused;
        public event Action Changed;
        public bool Editable => dac.Known && dac.Model is Dx1 && device.Slots != null && File.Exists(archive);
        public int Version => edits + device.Revision;

        public LocalProfiles(DacControl dac, Settings settings, string folder)
        {
            this.dac = dac;
            this.settings = settings;
            archive = Path.Combine(folder, "Local PEQ at first.json");
            device = dac.Peq;
            device.Received += Received;
            device.Edited += Publish;
        }

        void Publish() => Changed?.Invoke();

        void Received(bool refused)
        {
            if (!File.Exists(archive))
            {
                var profiles = device.Slots.Select(slot =>
                {
                    var data = slot.Profile.ToJson();
                    data["stored"] = slot.Words.Select(w => (double)w).ToList();
                    return data;
                }).ToList();
                var copy = new Obj
                {
                    ["model"] = dac.Model.Name, ["firmware"] = settings.Firmware,
                    ["date"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"), ["profiles"] = profiles
                };
                try { SafeFile.Write(archive, Json.Write(copy)); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                { Log.Write("Local PEQ could not be stored: " + ex.Message); }
            }
            if (refused)
            {
                Log.Write("Local PEQ: the DAC has something else than what was sent");
                Refused?.Invoke();
            }
            Publish();
        }

        PeqProfile Require(int at)
        {
            if (!Editable || at < 0 || at >= PeqProfile.Count) throw new IOException("Could not change the Local PEQ profile");
            return device.Slots[at].Profile;
        }

        public void Save(int at, Obj data) => device.Edit(at, PeqProfile.Edit(Require(at).Name, data));
        public void Rename(int at, string name) { Require(at); device.Rename(at, name); }

        public void Reset(int at)
        {
            var current = Require(at);
            device.Edit(at, new PeqProfile { Name = current.Name });
            device.Rename(at, "EQ" + (at + 1));
            edits++;
            Publish();
        }

        /// Replaces a profile with one that was stored, its name too.
        void Replace(int at, Obj stored)
        {
            Require(at);
            device.Edit(at, PeqProfile.Edit(device.Slots[at].Profile.Name, stored));
            device.Rename(at, stored.Str("name", ""));
        }

        public List<Obj> ToBackup() => device.Slots?.Select(s => s.Profile.ToJson()).ToList();

        public void Restore(IList<Obj> profiles)
        {
            for (int at = 0; at < profiles.Count; at++) Replace(at, profiles[at]);
            edits++;
            Publish();
        }

        /// How the profiles were before this app could change them, or null.
        Obj First
        {
            get
            {
                if (first != null || !File.Exists(archive)) return first;
                try { first = Json.Parse(SafeFile.Read(archive)) as Obj ?? new Obj(); }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException)
                {
                    Log.Write("Local PEQ at first: " + ex.Message);
                    first = new Obj();
                }
                return first;
            }
        }

        /// The day that was, or null.
        public string FirstDay => First?.Items("profiles").Count == PeqProfile.Count ? First.Str("date")?.Split(' ')[0] : null;

        public void RestoreFirst(int at)
        {
            Require(at);
            if (FirstDay == null) throw new IOException("There is no copy of the Local PEQ profiles");
            Replace(at, (Obj)First.Items("profiles")[at]);
            edits++;
            Publish();
        }

        public void Export(int at, string file) => File.WriteAllText(file, EqText.Write(device.Slots[at].Profile.Export()));

        public string Import(int at, string file)
        {
            string error = PeqProfile.Import(Require(at).Name, EqStore.Read(file), out var next);
            if (error != null) return error;
            device.Edit(at, next);
            edits++;
            Publish();
            return null;
        }

        public void Dispose()
        {
            device.Received -= Received;
            device.Edited -= Publish;
        }
    }
}

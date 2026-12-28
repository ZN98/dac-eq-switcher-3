using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace DacEqSwitcher
{
    /// EAPO profile files: saving, renaming, deleting and importing them.
    sealed class EapoProfiles
    {
        readonly EqStore store;
        readonly EqPlayback playback;
        readonly AudioSession audio;
        readonly EqualizerApo apo;
        public event Action Changed;

        /// An impulse response that is at another sample rate than the DAC.
        public sealed class Refused { public string File, Needs; public int Rate; }
        public event Action Removed;

        /// Whoever refers to a profile by its name follows. The new name is null if it was deleted.
        public event Action<string, string> Renamed;

        public EapoProfiles(EqStore store, EqPlayback playback, AudioSession audio, EqualizerApo apo)
        {
            this.store = store;
            this.playback = playback;
            this.audio = audio;
            this.apo = apo;
        }

        double DrawnRate => audio.Rate > 0 ? audio.Rate : 48000;
        public void Save(string name, Eq eq, Tuple<int, int> listen = null)
        {
            if (eq.Auto && !eq.Locked) eq.Preamp = Response.SafePreamp(eq, store.FilesOf(name), DrawnRate);
            store.Save(name, eq);
            playback.Saved(name, listen == null ? null : eq.Solo(listen.Item1, listen.Item2));
            Changed?.Invoke();
        }

        public void Copy(string from, string name)
        {
            store.Copy(from, name);
            playback.Redraw();
            Changed?.Invoke();
        }

        public void Rename(string from, string to)
        {
            store.Rename(from, to);
            playback.Renamed(from, to);
            Renamed?.Invoke(from, to);
            playback.Apply();
            if (!from.Equals(to, StringComparison.OrdinalIgnoreCase)) apo.Forget(from);
            Changed?.Invoke();
        }

        public void Delete(string name)
        {
            store.Delete(name);
            playback.Renamed(name, null);
            Renamed?.Invoke(name, null);
            Removed?.Invoke();
            apo.Forget(name);
        }

        /// The EQ in use for the graph: both sides together (null if they can't be told apart), left and right.
        /// Null if there is none or it can't be worked out.
        public double[][] Curves(double[] frequencies)
        {
            var eq = playback.Selected == Settings.NoEq ? null : playback.Load(playback.Selected);
            var sides = eq == null ? null : Response.Of(eq, store.FilesOf(playback.Selected), DrawnRate, frequencies);
            if (sides == null) return null;
            var both = eq.Locked ? null : eq.Sided ? Response.Of(eq.Shared(), store.FilesOf(playback.Selected), DrawnRate, frequencies)?[0] : sides[0];
            return new[] { both, sides[0], sides[1] };
        }

        /// Equalizer APO works at the rate Windows sends to the DAC and ignores impulse responses at any other.
        /// The files of an EQ that this happens to.
        public List<string> InvalidFiles(string name)
        {
            var eq = audio.Rate == 0 || !store.HasFiles(name) ? null : playback.Load(name);
            if (eq == null) return new List<string>();
            return EqText.Lines(EqText.WriteActive(eq)).Where(l => EqText.Command(l) == "Convolution").Select(EqText.Argument).Distinct()
                .Select(file => new { file, path = Path.Combine(store.FilesOf(name), file) }).Where(f => File.Exists(f.path))
                .Where(f => !Fits(f.path)).Select(f => f.file).ToList();
        }

        bool Fits(string impulse) { int rate = AudioFile.RateOf(impulse); return audio.Rate == 0 || rate <= 0 || rate == audio.Rate; }

        /// Adds files to an EQ. An EQ that was only just made and still has its standard name takes the first file's.
        /// Returns the EQ's name and the channel to show (null if nothing was added); notes says what the user should know.
        public string Import(string name, IEnumerable<string> files, List<string> notes, List<Refused> refused, out string channel)
        {
            channel = null;
            foreach (var file in files)
            {
                string title = EqStore.Clean(Path.GetFileNameWithoutExtension(file));
                try
                {
                    var eq = store.Load(name);
                    if (eq.Locked) { notes.Add("This EAPO profile cannot be combined with others"); break; }
                    string wrong = EqStore.Impulses(file).FirstOrDefault(f => !Fits(f));
                    if (wrong != null)
                    {
                        refused.Add(new Refused { File = Path.GetFileName(file), Needs = wrong == file ? null : Path.GetFileName(wrong), Rate = AudioFile.RateOf(wrong) });
                        continue;
                    }
                    bool fresh = eq.Idle;
                    var added = store.Import(file, name, notes);
                    if (added.Empty) { notes.Add(Path.GetFileName(file) + " has nothing to import"); continue; }
                    if (fresh && name.StartsWith("New profile"))
                    {
                        string better = store.Unused(title);
                        Rename(name, better);
                        name = better;
                    }
                    if (added.Locked && !fresh)
                    {
                        string own = store.Unused(title);
                        store.Save(own, store.Import(file, own, new List<string>()));
                        notes.Add(title + " cannot be combined, so it was added as its own EAPO profile");
                        continue;
                    }
                    if (added.Locked) { eq = added; channel = "all"; } else channel = eq.Add(added, title);
                    Save(name, eq);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is FormatException || ex is ArgumentException)
                {
                    Log.Write("Import of " + file + ": " + ex.Message);
                    notes.Add("Could not read " + Path.GetFileName(file) + ": " + ex.Message);
                }
            }
            return name;
        }
    }
}

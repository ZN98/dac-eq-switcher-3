using System;
using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher
{
    /// Schedules Windows observations separately from the high-frequency knob and meter traffic.
    sealed class RuleSession : IDisposable
    {
        readonly DacControl dac;
        readonly AudioSession audio;
        readonly SettingControl actions;
        readonly Surroundings around;
        readonly Settings settings;
        readonly Later timer;
        RuleEngine Engine => actions.Engine;
        int? knownAt;
        int lastLook;
        bool restarting, scene, snapshot;
        public event Action<List<Rule>, List<Rule>> Transition;
        public event Action Requested;

        public RuleSession(DacControl dac, AudioSession audio, SettingControl actions, Surroundings around, Settings settings)
        {
            this.dac = dac;
            this.audio = audio;
            this.actions = actions;
            this.around = around;
            this.settings = settings;
            timer = new Later(Request);
            restarting = settings.Held.Count > 0;
            Engine.FromJson(settings.Held, settings.Rules);
            around.Changed += Request;
            Watch();
        }

        void Request() => Requested?.Invoke();
        public void Watch() => around.Watch(settings.Rules);
        public bool Watches(string key) => settings.Rules.Any(r => r.Uses(key) || key == "micVol" && r.Uses("micMute"));

        public void Replace(IEnumerable<Rule> next)
        {
            var before = settings.Rules;
            var byContent = before.GroupBy(r => Json.Write(r.ToJson())).ToDictionary(g => g.Key, g => new Queue<Rule>(g));
            settings.StoreRules(next.Select(r => byContent.TryGetValue(Json.Write(r.ToJson()), out var matches) && matches.Count > 0 ? matches.Dequeue() : r).ToList());
            var removed = before.Except(settings.Rules).ToList();
            var added = settings.Rules.Except(before).ToList();
            if (removed.Count == 1 && added.Count == 1) Engine.Replace(removed[0], added[0]);
            Watch();
            Request();
        }

        /// An EAPO profile got another name, or null: it was deleted, and the rules that use it are turned off.
        public void RenameEq(string from, string to)
        {
            foreach (var rule in settings.Rules.Where(r => r.UsesEq(from)))
            {
                rule.RenameEq(from, to ?? "");
                rule.On &= to != null;
            }
            Engine.RenameEq(from, to ?? EqStore.None);
            settings.StoreRules(settings.Rules);
        }

        /// The rules that are active. None are while the app is paused.
        public IReadOnlyList<Rule> LiveNow => dac.Paused ? new List<Rule>() : Engine.Live;
        public IReadOnlyList<Rule> Live => Engine.Live;
        public bool Overridden(Rule rule, string type) => Engine.Overridden(rule, type);

        public void Recall(bool full)
        {
            snapshot = full;
            scene = !full;
            actions.Recalled(full);
        }

        public bool Evaluate(bool fromDevice)
        {
            if (!dac.Known) { knownAt = null; timer.Stop(); return false; }
            if (restarting)
            {
                knownAt = knownAt ?? Environment.TickCount;
                if (Environment.TickCount - knownAt.Value < 1000) { timer.Start(1000); return false; }
                restarting = false;
            }
            if (dac.SceneComing) return false;
            bool mic = Watches("micVol");
            if (!fromDevice || Environment.TickCount - lastLook > 1000)
            {
                around.Look();
                if (mic) audio.ReadMic();
                lastLook = Environment.TickCount;
            }
            var before = Engine.Live;
            var started = snapshot ? Engine.Recalled(settings.Rules, Snapshot.Saves, true)
                : scene ? Engine.Recalled(settings.Rules, key => DacControl.SceneHas(key == "outs" ? "mask" : key), false)
                : Engine.Run(settings.Rules);
            snapshot = scene = false;
            actions.RestoreOutputs();
            var held = Engine.ToJson(settings.Rules);
            if ((held.Count > 0 || settings.Held.Count > 0) && Json.Write(held) != Json.Write(settings.Held))
            {
                settings.StoreHeld(held);
            }
            if (started.Count > 0) Log.Write("Rule: " + string.Join(", ", started));
            if (!before.SequenceEqual(Engine.Live)) Transition?.Invoke(before, Engine.Live);
            int next = around.NextLook();
            if (!audio.HasHardwareMic && mic) next = next > 0 ? Math.Min(next, 3000) : 3000;
            if (next > 0) timer.Start(next); else timer.Stop();
            return true;
        }

        public void Dispose()
        {
            around.Changed -= Request;
            timer.Dispose();
            around.Dispose();
        }
    }
}

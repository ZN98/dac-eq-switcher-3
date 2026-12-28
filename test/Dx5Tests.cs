using System.Collections.Generic;
using System.Linq;

namespace DacEqSwitcher.Tests
{
    /// The app with a DX5 II.
    static class Dx5Tests
    {
        public static void Run(Loop loop)
        {
            using (var t = new TestApp(loop, dx5: true))
            {
                var app = t.App;
                var dac = app.Dac;
                Check.Same("DX5 II -40 1 48000 False", app.Audio.Model + " " + dac.Volume + " " + dac.State["power"] + " " + dac.State["rate"] + " " + app.Playback.SupportsLocal, "what it says");
                Check.Same(1.0, dac.State["dim"], "a setting with numbers of its own");

                // changing
                app.Actions.Write("vol", -30);
                app.Actions.Change("outs", 3.0);
                app.Actions.Change("filter", 5.0);
                app.Actions.Change("dim", 3.0);
                app.Actions.Change("mute", 1.0);
                t.Settle();
                Check.Same("60 3 5 0 1", string.Join(" ", new[] { 9, 12, 18, 48, 10 }.Select(i => t.Dx5[i])), "what is changed is in the DAC");
                Check.That(t.Dx5.Commits > 0, "and stored");
                Check.Same("Output: Headphones (single-ended)|PCM filter: F-6|DAC mute: On", string.Join("|", new[] { "outs", "filter", "mute" }.Select(k => app.Actions.Of(k).Now())), "in words");
                app.Actions.Change("mute", 0.0);

                // what it said last is from before a change: it must not count
                var seen = new List<double>();
                dac.Changed += _ => { if (seen.LastOrDefault() != dac.State["gain"] || seen.Count == 0) seen.Add(dac.State["gain"]); };
                app.Actions.Change("gain", 1.0);
                loop.For(2500);
                Check.Same("1", string.Join(" ", seen), "a change does not go back for a moment");
                app.Actions.Change("gain", 0.0);
                t.Settle();

                // on the DAC itself, which it only tells when it is asked
                t.Dx5.TurnedTo(9, 70);
                Check.That(loop.Until(() => dac.Volume == -35), "its knob");
                app.Actions.Change("volStep", 1.0);
                t.Settle();
                Check.Same(-70.0, dac.Volume, "the volume goes by its step");
                app.Actions.Write("vol", -50);
                t.Settle();
                Check.Same("50 -50", t.Dx5[9] + " " + dac.Volume, "in both directions");
                app.Actions.Change("volStep", 0.0);
                t.Settle();
                app.Actions.Write("vol", -50);
                t.Settle();

                // rules, with the output as one number instead of a sum
                t.AddEq("Phones", 3);
                app.Rules.Replace(new List<Rule> { t.Rule("Phones", "out", 1.0, "eq", "Phones", "gain", 1, "vol", -60) });
                app.Actions.Change("outs", 1.0);
                t.Settle();
                Check.Same("Phones 1 -60", app.Playback.Selected + " " + t.Dx5[13] + " " + dac.Volume, "a rule for an output");
                app.Actions.Change("outs", 2.0);
                t.Settle();
                Check.Same("No EQ 0 -50", app.Playback.Selected + " " + t.Dx5[13] + " " + dac.Volume, "and back");
                app.Rules.Replace(new List<Rule>());

                // snapshots and scenes
                app.Snapshots.Save("Desk");
                app.Actions.Change("filter", 1.0);
                app.Actions.Change("input", 2.0);
                app.Actions.Write("vol", -70);
                t.Settle();
                app.Snapshots.Recall("Desk");
                t.Settle();
                Check.Same("5 0 -50 Desk", t.Dx5[18] + " " + t.Dx5[11] + " " + dac.Volume + " " + app.Actions.CurrentSnapshot, "a snapshot");
                dac.RecallScene(2);
                t.Settle();
                loop.Until(() => dac.State["out"] == 1);
                Check.Same("1 -50 2", t.Dx5[12] + " " + dac.Volume + " " + dac.Scene, "a local scene");
                dac.RecallScene(3);
                Check.Same(2, dac.Scene, "it has two");

                // what it doesn't have
                app.Actions.UseLocal(true);
                app.Actions.Change("peq", 2.0);
                app.Actions.Change("fixed", 1.0);
                t.Settle();
                Check.That(!app.Playback.Local && !app.Local.Editable && app.Local.ToBackup() == null, "no Local PEQ");
                app.Actions.Change("power", 0.0);
                t.Settle();
                Check.Same("0 DAC power: Standby", t.Dx5[0] + " " + app.Actions.Of("power").Now(), "standby");
                dac.FactoryReset(false);
                t.Settle();
                Check.Same(1, t.Dx5.Resets, "factory reset");
            }
        }
    }
}

using System;
using System.Linq;

namespace DacEqSwitcher
{
    /// Keeps optimistic edits visible until the DAC reports the entire bank back.
    sealed class LocalPeqDevice : IDisposable
    {
        readonly DacConnection connection;
        readonly DacState state, reported;
        readonly Action restoring;
        readonly Later verify;
        Dx1 model;
        PeqBank bank;
        int visit;
        bool sending, awaiting;
        public PeqSlot[] Slots { get; private set; }
        public int Revision { get; private set; }
        public event Action<bool> Received;
        public event Action Edited;

        public LocalPeqDevice(DacConnection connection, DacState state, DacState reported, Action restoring)
        {
            this.connection = connection;
            this.state = state;
            this.reported = reported;
            this.restoring = restoring;
            verify = new Later(() => { sending = false; Request(); });
        }

        public void Connect(Dx1 device)
        {
            verify.Stop();
            sending = awaiting = false;
            model = device;
            // Keep the last view while offline. New connections must read their own bank.
            if (device != null) Slots = null;
            bank = device == null ? null : new PeqBank();
        }

        public void Request()
        {
            if (bank != null) connection.Send("peqs", new[] { Frame.Read(PeqBank.ReadCommand) });
        }

        public bool Receive(Frame frame)
        {
            var current = bank?.Receive(frame);
            if (current == null) return false;
            reported["peqsRead"]++;
            if (sending) return true;
            bool same = Slots != null && Slots.Zip(current, (a, b) => a.Profile.SameAs(b.Profile)).All(equal => equal);
            bool refused = awaiting && !same;
            awaiting = false;
            if (!same) { Slots = current; Revision++; }
            Received?.Invoke(refused);
            return true;
        }

        public void Edit(int at, PeqProfile next)
        {
            var changes = Slots[at].Edit(next);
            if (changes.Count == 0) return;
            int playing = (int)state["peq"];
            bool select = playing != at + 1 && (playing != 0 || reported["peqAt"] != at);
            if (select) connection.Send("visit " + ++visit, new[] { Dx1.SelectPeq(at), null });
            foreach (var group in changes)
                connection.Send("peq " + at + " " + group.Key, group.Value.Select((v, i) => Frame.Write(group.Key + i, v)));
            if (select)
            {
                restoring();
                connection.Send("peq", model.Write("peq", state));
            }
            Verify();
        }

        public void Rename(int at, string name)
        {
            connection.Send("peqName " + at, Dx1.RenamePeq(at, Slots[at].Rename(name)));
            Verify();
        }

        void Verify()
        {
            sending = awaiting = true;
            verify.Start(1500);
            Edited?.Invoke();
        }

        public void Dispose() => verify.Dispose();
    }
}

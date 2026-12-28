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
        int selected = -1;   // the slot the DAC was last told to use, from 0; -1: none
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
            selected = -1;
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

        /// The DAC was told to use a slot.
        public void Selected(int at) => selected = at;

        /// Changes go to the slot the DAC uses when they arrive. So it is only left alone if that is certain to be the right one:
        /// other changes that switch the slot may still be on their way.
        bool Uses(int at)
        {
            int playing = (int)state["peq"];
            return (playing == 0 || playing == at + 1) && reported["peqAt"] == at && (selected == -1 || selected == at);
        }

        public void Edit(int at, PeqProfile next)
        {
            var changes = Slots[at].Edit(next);
            if (changes.Count == 0) return;
            bool select = !Uses(at);
            if (select)
            {
                connection.Send("visit " + ++visit, new[] { Dx1.SelectPeq(at), null });
                selected = at;
            }
            foreach (var group in changes)
                connection.Send("peq " + at + " " + group.Key, group.Value.Select((v, i) => Frame.Write(group.Key + i, v)));
            if (select)
            {
                // Under a name of its own: a later one must not replace it, or the changes in between would go to this slot.
                restoring();
                connection.Send("return " + visit, model.Write("peq", state));
                if (state["peq"] != 0) selected = (int)state["peq"] - 1;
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

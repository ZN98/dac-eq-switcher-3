using System;
using System.Threading;

namespace DacEqSwitcher
{
    /// Does something once on the main thread after a while. Starting it again moves the moment.
    sealed class Later : IDisposable
    {
        readonly SynchronizationContext main = SynchronizationContext.Current;
        readonly Action action;
        readonly Timer timer;
        int round;   // so that a moment that was already on its way when it was moved doesn't count

        public Later(Action action)
        {
            this.action = action;
            timer = new Timer(Due);
        }

        void Due(object state)
        {
            int mine = round;
            main.Post(_ => { if (mine == round) { round++; action(); } }, null);
        }

        public void Start(int ms)
        {
            round++;
            timer.Change(ms, Timeout.Infinite);
        }

        public void Stop()
        {
            round++;
            timer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        public void Dispose()
        {
            Stop();
            timer.Dispose();
        }
    }
}

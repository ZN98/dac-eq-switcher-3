using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace DacEqSwitcher
{
    sealed class NoAnswerException : Exception
    {
        public NoAnswerException() : base("It doesn't answer") { }
    }

    /// Finds the DAC, keeps one connection to it and passes messages both ways, on a thread of its own.
    /// That thread sleeps until the DAC says something, the app has something to send, or Windows reports
    /// that a device was plugged in. What the DAC says is handed over on the app's main thread.
    sealed class DacConnection : IDisposable
    {
        public delegate IDacLink Opener(out DacModel model);

        const int PaceMs = 4;            // between two messages to the DAC
        const int PauseMs = 120;         // where a model asks for a pause
        const int WatchMs = 1000;        // while the window is open
        const int LevelMs = 40;          // how loud it is is passed on this often at most
        const int NoAnswerMs = 5000;     // this long after a question without an answer: reconnect
        const int RetryMs = 3000;        // after an error
        const int LongestRetryMs = 60000;   // while there is none that can be used: less and less often, in case Windows didn't report it
        const int QuietAfterMs = 2000;   // the DAC may send empty reports all the time; once it has nothing to say,
        const int BusyReadMs = 10, QuietReadMs = 30;   // they are left in Windows' buffer, which is emptied this often

        public const int ReportsPerRead = 256;

        readonly Opener open;
        readonly SynchronizationContext main;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly List<KeyValuePair<string, byte[][]>> outbox = new List<KeyValuePair<string, byte[][]>>();
        readonly Thread thread;
        volatile bool stopping, paused, windowOpen;
        bool talking, sending;   // with the lock on the outbox

        /// All raised on the main thread.
        public event Action<DacModel> Connected;
        public event Action<DacProblem> Disconnected;
        public event Action<List<Frame>> Received;
        public event Action<Levels> LevelsRead;

        public DacConnection(Opener open, SynchronizationContext main)
        {
            this.open = open;
            this.main = main;
            thread = new Thread(Run, 256 * 1024) { IsBackground = true, Name = "DAC" };
        }

        public void Start() => thread.Start();

        /// Looks for the DAC again (Windows reported a change).
        public void Look() => wake.Set();

        public bool Paused
        {
            get => paused;
            set { paused = value; wake.Set(); }
        }

        /// Some models are asked for changes, more often while the window shows them.
        public bool WindowOpen { set { windowOpen = value; wake.Set(); } }

        /// Queues messages. A newer change of the same setting replaces one that hasn't been sent yet.
        public void Send(string key, IEnumerable<byte[]> messages)
        {
            var entry = new KeyValuePair<string, byte[][]>(key, messages.ToArray());
            lock (outbox)
            {
                outbox.RemoveAll(e => e.Key == key);
                outbox.Add(entry);   // at the end: it may depend on what was changed before it
            }
            wake.Set();
        }

        /// Everything that was to be sent is. Also if there is no DAC.
        public bool Idle { get { lock (outbox) return !talking || outbox.Count == 0 && !sending; } }

        void Run()
        {
            int tries = 0;
            string told = null;
            while (!stopping)
            {
                int retry = RetryMs;
                bool found = false;
                var problem = DacProblem.None;
                if (!paused)
                {
                    try
                    {
                        using (var link = open(out var model))
                            if (link != null)
                            {
                                found = true;
                                told = null;
                                Log.Write("Connected to the " + model.Name);
                                lock (outbox) { outbox.Clear(); talking = sending = true; }
                                main.Post(_ => Connected?.Invoke(model), null);
                                Talk(link, model);
                            }
                    }
                    catch (DacUnavailableException ex)
                    {
                        problem = ex.Problem;
                        if (told != ex.Message) Log.Write("DAC: " + ex.Message);
                        told = ex.Message;
                    }
                    catch (Exception ex)
                    {
                        if (ex is NoAnswerException) problem = DacProblem.NotAnswering;
                        if (told != ex.Message) Log.Write("DAC: " + ex.Message);
                        told = ex.Message;
                    }
                }
                lock (outbox) talking = sending = false;
                if (stopping) return;
                main.Post(_ => Disconnected?.Invoke(problem), null);
                if (paused) retry = Timeout.Infinite;
                else if (!found && problem != DacProblem.InUse) retry = Math.Min(++tries * RetryMs, LongestRetryMs);
                else tries = 0;
                if (wake.WaitOne(retry)) tries = 0;   // something changed, so it can be there soon
            }
        }

        void Talk(IDacLink link, DacModel model)
        {
            var buffer = new byte[link.ReportLength * ReportsPerRead];
            SendAll(link, model.Hello());
            int polled = Environment.TickCount, heard = polled - 1, watched = polled, levelsSent = polled;
            bool answered = false;
            Levels levels = null;
            while (!stopping && !paused)
            {
                while (NextToSend(out var messages)) SendAll(link, messages);
                int now = Environment.TickCount, every = model.PollMs(windowOpen);
                if (now - polled >= every)
                {
                    SendAll(link, model.Poll());
                    polled = now;
                }
                if (!windowOpen) watched = now - WatchMs;
                else if (now - watched >= WatchMs)
                {
                    SendAll(link, model.Watch());
                    watched = now;
                }
                bool waiting = heard - polled < 0;   // nothing heard since the last question
                if (waiting && now - polled > NoAnswerMs) throw answered ? (Exception)new TimeoutException("The DAC stopped answering") : new NoAnswerException();
                int until = Math.Max(1, every - (now - polled));
                if (windowOpen) until = Math.Min(until, WatchMs);
                int count = link.Read(buffer, wake, waiting ? Math.Min(until, NoAnswerMs - (now - polled) + 1) : until);

                List<Frame> frames = null;
                for (int at = 0; at + link.ReportLength <= count; at += link.ReportLength)
                    if (Frame.TryParse(buffer, at, link.ReportLength, out var frame)) (frames ?? (frames = new List<Frame>())).Add(frame);
                    else if (windowOpen) levels = model.ReadLevels(buffer, at, link.ReportLength)?.With(levels) ?? levels;
                if (levels != null && now - levelsSent >= LevelMs)
                {
                    var loudest = levels;
                    levels = null;
                    levelsSent = now;
                    main.Post(_ => LevelsRead?.Invoke(loudest), null);
                }
                if (frames != null)
                {
                    heard = Environment.TickCount;
                    if (!answered) link.Answered();
                    answered = true;
                    main.Post(_ => Received?.Invoke(frames), null);
                }
                else if (count > 0 && count < buffer.Length) wake.WaitOne(Environment.TickCount - heard > QuietAfterMs ? QuietReadMs : BusyReadMs);
            }
            // Flush any remaining edits before the link closes.
            while (NextToSend(out var pending)) SendAll(link, pending);
        }

        bool NextToSend(out byte[][] messages)
        {
            lock (outbox)
            {
                messages = outbox.Count > 0 ? outbox[0].Value : null;
                sending = messages != null;
                if (sending) outbox.RemoveAt(0);
                return sending;
            }
        }

        static void SendAll(IDacLink link, IEnumerable<byte[]> messages)
        {
            foreach (var m in messages)
            {
                if (m != null) link.Write(m);
                Thread.Sleep(m != null ? PaceMs : PauseMs);
            }
        }

        public void Dispose()
        {
            stopping = true;
            wake.Set();
            if (thread.IsAlive) thread.Join(2000);
        }
    }
}

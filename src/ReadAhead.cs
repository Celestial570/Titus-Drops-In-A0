using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace TitusDropsIn
{
    /// <summary>
    /// Loading reads some thousands of files out of the two games' archives, and unpacking them one after another was most of the wait.
    /// Each start notes which files it read, in order (names only, in the mod's own data folder); the next start has a few background
    /// threads unpack the same files ahead of the loader. A file not on the list is simply read when it is asked for.
    /// </summary>
    public static class ReadAhead
    {
        enum State { Waiting, Reading, Ready, Taken }
        sealed class Item { public string Key; public State At; public byte[] Data; public int Place; }

        const long Budget = 192L << 20;   // unpacked bytes held at once
        static readonly object gate = new object();
        static readonly Dictionary<string, Item> items = new Dictionary<string, Item>();
        static readonly List<string> noted = new List<string>();
        static readonly HashSet<string> seen = new HashSet<string>();
        static List<Item> order = new List<Item>();
        static int next, passed, mainThread;
        static long held;
        static volatile bool on;
        internal static bool Loading => on;
        internal static int LoaderThread => mainThread;
        static readonly Stopwatch waited = new Stopwatch();
        static int asked, ahead;

        static string ListPath => Path.Combine(Sm2Files.DataDir, "reads.txt");

        /// <summary>Starts unpacking what the last start read. Called on the loading (main) thread, once Space Marine 2's archives are indexed.</summary>
        public static void Start()
        {
            mainThread = Thread.CurrentThread.ManagedThreadId;
            string[] lines = null;
            try { if (File.Exists(ListPath)) lines = File.ReadAllLines(ListPath); }
            catch (Exception e) { Plugin.Log.LogInfo("read-ahead list: " + e.Message); }
            foreach (var l in lines ?? new string[0])
                if (l.Length > 2 && !items.ContainsKey(l)) { var it = new Item { Key = l, Place = order.Count }; items[l] = it; order.Add(it); }
            on = true;
            int threads = order.Count == 0 ? 0 : Math.Max(1, Math.Min(6, Environment.ProcessorCount / 2));
            for (int i = 0; i < threads; i++)
                new Thread(Work) { IsBackground = true, Name = "Titus read-ahead " + i, Priority = ThreadPriority.BelowNormal }.Start();
        }

        static byte[] Raw(string key) => key[0] == 's' ? Sm2Files.ReadNow(key.Substring(2)) : Dow2Files.ReadNow(key.Substring(2));

        static void Work()
        {
            try
            {
                while (on)
                {
                    Item it;
                    lock (gate)
                    {
                        while (on && held > Budget) Monitor.Wait(gate, 200);
                        if (!on || next >= order.Count) return;
                        it = order[next++];
                        if (it.At != State.Waiting) continue;   // (the loader got there first)
                        it.At = State.Reading;
                    }
                    byte[] data = null;
                    // a name from another version or a game since removed: the loader finds out for itself and says so
                    try { data = Raw(it.Key); } catch (Exception) { }
                    lock (gate)
                    {
                        it.Data = data; it.At = data != null && on && it.Place >= passed ? State.Ready : State.Taken;
                        if (it.At == State.Ready) held += data.Length; else it.Data = null;
                        Monitor.PulseAll(gate);
                    }
                }
            }
            finally { Sm2Files.CloseAll(); Dow2Files.CloseAll(); }
        }

        /// <summary>A whole file, from what was read ahead or straight from the archive. kind: 's' Space Marine 2, 'd' Dawn of War II.</summary>
        public static byte[] Read(char kind, string name)
        {
            if (!on || Thread.CurrentThread.ManagedThreadId != mainThread) return kind == 's' ? Sm2Files.ReadNow(name) : Dow2Files.ReadNow(name);
            string key = kind + ":" + name;
            waited.Start();
            try
            {
                asked++;
                lock (gate)
                    if (items.TryGetValue(key, out var it) && it.At != State.Taken)
                    {
                        // what the loader has long gone past is not wanted this time (another version, other settings): it must not hold up the rest
                        for (; passed < it.Place - 300; passed++)
                            if (order[passed].At == State.Ready) { held -= order[passed].Data.Length; order[passed].Data = null; order[passed].At = State.Taken; }
                        while (it.At == State.Reading) Monitor.Wait(gate);
                        if (it.At == State.Ready)
                        {
                            var d = it.Data;
                            it.Data = null; it.At = State.Taken; held -= d.Length; ahead++;
                            Monitor.PulseAll(gate);
                            Note(key);
                            return d;
                        }
                        it.At = State.Taken;
                    }
                var now = Raw(key);
                Note(key);
                return now;
            }
            finally { waited.Stop(); }
        }

        static void Note(string key) { if (seen.Add(key)) noted.Add(key); }

        /// <summary>Loading is over: what was not used is let go, and the list is kept for the next start.</summary>
        public static void Done()
        {
            if (!on) return;
            lock (gate)
            {
                on = false;
                foreach (var it in order) { it.Data = null; it.At = State.Taken; }
                items.Clear(); held = 0;
                Monitor.PulseAll(gate);
            }
            Plugin.Log.LogInfo($"load: {asked} files read, {ahead} of them ahead of time; {waited.Elapsed.TotalSeconds:0.0} s spent waiting for them");
            Plugin.Log.LogInfo("load: of which " + Lap.Read());
            try { File.WriteAllLines(ListPath, noted); }
            catch (Exception e) { Plugin.Log.LogInfo("read-ahead list: " + e.Message); }
            order = new List<Item>(); noted.Clear(); seen.Clear();
            Tpl.Forget();
        }
    }

    /// <summary>What the loading time goes on, for the log: using (Lap.Of("clips")) { ... } on the loading thread. Laps inside laps count in both.</summary>
    public static class Lap
    {
        static readonly Dictionary<string, (Stopwatch w, int n)> laps = new Dictionary<string, (Stopwatch, int)>();

        public struct Going : IDisposable { internal Stopwatch W; public void Dispose() => W?.Stop(); }
        public static Going Of(string what)
        {
            if (!ReadAhead.Loading || Thread.CurrentThread.ManagedThreadId != ReadAhead.LoaderThread) return default;
            var l = laps.TryGetValue(what, out var had) ? had : (new Stopwatch(), 0);
            laps[what] = (l.Item1, l.Item2 + 1);
            if (l.Item1.IsRunning) return default;
            l.Item1.Start();
            return new Going { W = l.Item1 };
        }
        public static string Read() { var l = new List<string>(); foreach (var kv in laps) l.Add($"{kv.Key} {kv.Value.w.Elapsed.TotalSeconds:0.0} s ({kv.Value.n})"); laps.Clear(); return string.Join(", ", l); }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// A sound, 16 bits a sample as the games keep them. Only its length is known until it is first heard: then it is read from the mod's
    /// sound folder in the background (a few milliseconds) and kept. All of them at once took half a gigabyte, most never heard in a run.
    /// </summary>
    public sealed class Pcm
    {
        public volatile short[] Data; public int Channels, Rate, Frames; public volatile bool Broken;
        public float Seconds => Frames / (float)Rate;
        internal string Path; int asked;
        /// <summary>Test mode: sounds read so far, and the memory they hold.</summary>
        public static int Read; public static long Bytes;
        public void Want()
        {
            if (Data != null || Broken || Interlocked.Exchange(ref asked, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var p = Sounds.ReadWav(File.ReadAllBytes(Path), true);
                    if (p?.Data == null || p.Data.Length < Channels * 2) { Broken = true; return; }
                    Frames = p.Data.Length / Channels; Data = p.Data;
                    Interlocked.Increment(ref Read); Interlocked.Add(ref Bytes, p.Data.Length * 2L);
                }
                catch (Exception e) { Broken = true; Plugin.Log.LogWarning("sound " + System.IO.Path.GetFileName(Path) + ": " + e.Message); }
            });
        }
    }

    public sealed class Voice
    {
        public volatile float Volume = 1f, Pitch = 1f, Pan = 0f;
        public string Bus = "sfx", Id = "";
        public volatile bool Stopped;
        internal Pcm Clip; internal double Pos; internal volatile float FadeOut = -1f;
        /// <summary>How much of the treble gets through (1: all of it): far shots arrive duller, as they do in the open.</summary>
        internal volatile float Air = 1f;
        internal float LowL, LowR, Fade = 1f;
        public Transform Follow; public Vector3 Position; public bool Spatial; public float MaxDistance = 60f; public float BaseVolume = 1f;
        public void Stop(float fade = 0.05f) { FadeOut = fade; }
        internal bool Going => !Stopped && FadeOut < 0f;
    }

    /// <summary>Software mixer on the Windows waveOut API, 44.1 kHz stereo (Risk of Rain 2 keeps Unity's own audio off).</summary>
    public static class Mixer
    {
        // 5 x 512 frames: 58 ms from the blow to the ear (4 x 1024 put 93 ms between them)
        const int Rate = 44100, BufFrames = 512, NBuf = 5;
        /// <summary>Voices at once, and of one sound: past these the quietest is faded out, never somebody speaking.</summary>
        const int MaxVoices = 56, MaxSame = 6;
        static readonly List<Voice> voices = new List<Voice>();
        static readonly List<Voice> playing = new List<Voice>();   // (the mixer thread's own copy)
        static readonly object gate = new object();
        static Thread thread; static volatile bool running;
        public static volatile float Master = 1f, Sfx = 1f, Music = 1f;
        public static long FramesOut; public static volatile string Error;
        /// <summary>Test mode: voices faded out for room, blocks the limiter held down, and how often the sound device was opened.</summary>
        public static int Stolen, Limited, Opened;
        public static bool Running => running;
        public static int Active { get { lock (gate) return voices.Count; } }
        static Vector3 ear, earRight = Vector3.right; static bool hasEar;

        [StructLayout(LayoutKind.Sequential)] struct WAVEFORMATEX { public ushort wFormatTag, nChannels; public uint nSamplesPerSec, nAvgBytesPerSec; public ushort nBlockAlign, wBitsPerSample, cbSize; }
        [StructLayout(LayoutKind.Sequential)] struct WAVEHDR { public IntPtr lpData; public uint dwBufferLength, dwBytesRecorded; public IntPtr dwUser; public uint dwFlags, dwLoops; public IntPtr lpNext, reserved; }
        [DllImport("winmm.dll")] static extern int waveOutOpen(out IntPtr h, uint dev, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, uint flags);
        [DllImport("winmm.dll")] static extern int waveOutPrepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveOutUnprepareHeader(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveOutWrite(IntPtr h, IntPtr hdr, uint size);
        [DllImport("winmm.dll")] static extern int waveOutReset(IntPtr h);
        [DllImport("winmm.dll")] static extern int waveOutClose(IntPtr h);
        const uint WHDR_DONE = 1, WAVE_MAPPER = 0xFFFFFFFF;

        public static void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = "TitusDropsIn mixer", Priority = System.Threading.ThreadPriority.AboveNormal };
            thread.Start();
        }
        public static void Shutdown() { running = false; thread?.Join(500); }

        /// <summary>Starts a voice; null when it would not be heard (too far, or as many of the same sound already louder).</summary>
        public static Voice Play(Pcm clip, float volume, string bus, float pitch, string id = "", bool spatial = false, Vector3 at = default, Transform follow = null, float maxDistance = 60f)
        {
            clip.Want();
            var v = new Voice { Clip = clip, Volume = volume, BaseVolume = volume, Bus = bus, Pitch = pitch, Id = id ?? "", Spatial = spatial, Position = at, Follow = follow, MaxDistance = maxDistance };
            // placed before it starts: its first moment is as loud as the rest of it, and from the right side
            if (spatial && hasEar) Place(v);
            bool speech = bus == "voice" || bus == "music";
            lock (gate)
            {
                if (!speech)
                {
                    int same = 0, all = 0; Voice softSame = null, softAll = null;
                    foreach (var o in voices)
                    {
                        if (!o.Going) continue;
                        all++;
                        if (o.Bus == "voice" || o.Bus == "music") continue;
                        if (softAll == null || o.Volume < softAll.Volume) softAll = o;
                        if (o.Id != v.Id || v.Id.Length == 0) continue;
                        same++;
                        if (softSame == null || o.Volume < softSame.Volume) softSame = o;
                    }
                    var give = same >= MaxSame ? softSame : all >= MaxVoices ? softAll : null;
                    if (give != null)
                    {
                        Stolen++;
                        if (give.Volume > v.Volume) { v.Stopped = true; return v; }
                        give.Stop(0.03f);
                    }
                }
                voices.Add(v);
            }
            return v;
        }

        static void Place(Voice v)
        {
            var d = v.Position - ear; float dist = d.magnitude;
            float att = Mathf.Clamp01(1f - Mathf.Max(0f, dist - 4f) / Mathf.Max(1f, v.MaxDistance - 4f));
            v.Volume = v.BaseVolume * att * att;
            v.Pan = dist > 0.5f ? Mathf.Clamp(Vector3.Dot(d / dist, earRight) * 0.7f, -0.7f, 0.7f) : 0f;
            // the open air takes the treble first: 18 kHz close by, about 3 kHz at the far end
            float far = Mathf.Clamp01((dist - 10f) / Mathf.Max(1f, v.MaxDistance - 10f));
            float cutoff = 18000f * Mathf.Pow(3000f / 18000f, far);
            v.Air = far <= 0f ? 1f : 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / Rate);
        }

        /// <summary>Main thread: distance, side and air for spatial voices, from the camera.</summary>
        public static void UpdateListener(Transform cam)
        {
            if (cam) { ear = cam.position; earRight = cam.right; hasEar = true; }
            lock (gate)
                foreach (var v in voices)
                {
                    if (!v.Spatial) continue;
                    if (v.Follow) v.Position = v.Follow.position;
                    if (hasEar) Place(v);
                }
        }

        static void Run()
        {
            // the device can go away (headphones unplugged, a driver restart): it is opened again until the game closes
            while (running)
            {
                try { Pump(); }
                catch (Exception e) { Error = e.ToString(); }
                if (running) Thread.Sleep(1000);
            }
        }

        static void Pump()
        {
            IntPtr h = IntPtr.Zero; var hdrs = new IntPtr[NBuf]; var datas = new IntPtr[NBuf];
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            try
            {
                var fmt = new WAVEFORMATEX { wFormatTag = 1, nChannels = 2, nSamplesPerSec = Rate, wBitsPerSample = 16, nBlockAlign = 4, nAvgBytesPerSec = Rate * 4 };
                int r = waveOutOpen(out h, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
                if (r != 0) { h = IntPtr.Zero; Error = "waveOutOpen failed " + r; Drain(); return; }
                Error = null; Opened++;
                var mix = new float[BufFrames * 2]; var pcm16 = new short[BufFrames * 2];
                for (int i = 0; i < NBuf; i++)
                {
                    datas[i] = Marshal.AllocHGlobal(BufFrames * 4); hdrs[i] = Marshal.AllocHGlobal(hdrSize);
                    Marshal.StructureToPtr(new WAVEHDR { lpData = datas[i], dwBufferLength = BufFrames * 4, dwFlags = WHDR_DONE }, hdrs[i], false);
                }
                var prepared = new bool[NBuf]; var since = Stopwatch.StartNew(); bool lost = false;
                while (running && !lost)
                {
                    bool wrote = false;
                    for (int i = 0; i < NBuf && !lost; i++)
                    {
                        var hd = (WAVEHDR)Marshal.PtrToStructure(hdrs[i], typeof(WAVEHDR));
                        if ((hd.dwFlags & WHDR_DONE) == 0) continue;
                        if (prepared[i]) { waveOutUnprepareHeader(h, hdrs[i], (uint)hdrSize); prepared[i] = false; }
                        Fill(mix); Limit(mix);
                        for (int k = 0; k < mix.Length; k++) pcm16[k] = (short)(mix[k] * 32767f);
                        Marshal.Copy(pcm16, 0, datas[i], pcm16.Length);
                        Marshal.StructureToPtr(new WAVEHDR { lpData = datas[i], dwBufferLength = BufFrames * 4 }, hdrs[i], false);
                        if (waveOutPrepareHeader(h, hdrs[i], (uint)hdrSize) != 0) { lost = true; break; }
                        prepared[i] = true;
                        if (waveOutWrite(h, hdrs[i], (uint)hdrSize) != 0) { lost = true; break; }
                        FramesOut += BufFrames; wrote = true;
                    }
                    if (wrote) since.Restart();
                    else if (since.ElapsedMilliseconds > 2000) lost = true;   // (nothing played for two seconds: the device is gone)
                    else Thread.Sleep(3);
                }
                if (lost) Error = "the sound device went away; opening it again";
                waveOutReset(h);
                for (int i = 0; i < NBuf; i++) if (prepared[i]) waveOutUnprepareHeader(h, hdrs[i], (uint)hdrSize);
            }
            finally
            {
                if (h != IntPtr.Zero) waveOutClose(h);
                for (int i = 0; i < NBuf; i++) { if (hdrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(hdrs[i]); if (datas[i] != IntPtr.Zero) Marshal.FreeHGlobal(datas[i]); }
            }
        }

        /// <summary>No device to play on: what was waiting is dropped, not kept to burst out all at once later.</summary>
        static void Drain() { lock (gate) { foreach (var v in voices) v.Stopped = true; voices.Clear(); } }

        static float gain = 1f;
        /// <summary>A limiter in place of a hard cut: a wall of bolter fire is held under full scale (down at once, back up over a
        /// quarter of a second) and only the last tenth is rounded off, so it stays loud without tearing.</summary>
        static void Limit(float[] mix)
        {
            float peak = 0f;
            for (int k = 0; k < mix.Length; k++) { float a = Math.Abs(mix[k]); if (a > peak) peak = a; }
            float want = peak > 0.92f ? 0.92f / peak : 1f;
            if (want < gain) Limited++;
            float from = gain, to = want < gain ? want : Math.Min(want, gain + BufFrames / (Rate * 0.25f));
            for (int f = 0; f < BufFrames; f++)
            {
                float g = from + (to - from) * Math.Min(1f, f / 64f);
                for (int c = 0; c < 2; c++)
                {
                    float s = mix[f * 2 + c] * g, a = Math.Abs(s);
                    if (a > 0.9f) s = Math.Sign(s) * (0.9f + 0.1f * (float)Math.Tanh((a - 0.9f) * 10f));
                    mix[f * 2 + c] = s;
                }
            }
            gain = to;
        }

        static void Fill(float[] mix)
        {
            Array.Clear(mix, 0, mix.Length);
            playing.Clear();
            lock (gate) playing.AddRange(voices);
            foreach (var v in playing)
            {
                if (v.Stopped) continue;
                var c = v.Clip; var data = c.Data;
                if (data == null) { if (c.Broken || !v.Going) v.Stopped = true; continue; }   // (still being read: it starts in a moment)
                int ch = c.Channels, frames = data.Length / ch;
                float bus = Master * (v.Bus == "music" ? Music : Sfx);
                double step = c.Rate / (double)Rate * Math.Max(0.05f, v.Pitch);
                float vol = v.Volume * bus / 32768f, pan = v.Pan, left = vol * Math.Min(1f, 1f - pan), right = vol * Math.Min(1f, 1f + pan), air = v.Air, fade = v.FadeOut;
                float down = fade >= 0f ? 1f / Math.Max(1f, fade * Rate) : 0f;
                for (int f = 0; f < BufFrames; f++)
                {
                    if (down > 0f) { v.Fade -= down; if (v.Fade <= 0f) { v.Stopped = true; break; } }
                    if (v.Pos >= frames - 1) { v.Stopped = true; break; }
                    int i = (int)v.Pos; float t = (float)(v.Pos - i);
                    float l, r;
                    if (ch == 1) l = r = data[i] + (data[i + 1] - data[i]) * t;
                    else { l = data[i * ch] + (data[(i + 1) * ch] - data[i * ch]) * t; r = data[i * ch + 1] + (data[(i + 1) * ch + 1] - data[i * ch + 1]) * t; }
                    if (air < 1f) { v.LowL += (l - v.LowL) * air; v.LowR += (r - v.LowR) * air; l = v.LowL; r = v.LowR; }
                    mix[f * 2] += l * left * v.Fade;
                    mix[f * 2 + 1] += r * right * v.Fade;
                    v.Pos += step;
                }
            }
            lock (gate) voices.RemoveAll(x => x.Stopped);
        }
    }

    /// <summary>
    /// The sounds sheet, read from the player's Space Marine 2: Wwise events resolved through its banks, and named
    /// voice lines from its media bundles. Each is converted once with vgmstream into the mod's own cache folder.
    /// </summary>
    public static class Sounds
    {
        sealed class Entry { public SoundsRow Row; public List<List<Pcm>> Layers = new List<List<Pcm>>(); }
        static readonly Dictionary<string, Entry> loaded = new Dictionary<string, Entry>();
        static readonly Dictionary<string, WwiseBank> banks = new Dictionary<string, WwiseBank>();
        static readonly Dictionary<string, Dictionary<string, (long off, long size)>> bundles = new Dictionary<string, Dictionary<string, (long, long)>>();
        static readonly System.Random rng = new System.Random();
        public static volatile bool Ready; public static int Clips, Failed, Played; public static string Error;
        public static readonly List<string> Missing = new List<string>();
        public static int Loaded => loaded.Count(kv => kv.Value.Layers.Count > 0);

        static Dictionary<string, (long, long)> Bundle(string name)
        {
            if (bundles.TryGetValue(name, out var d)) return d;
            d = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
            var h = Sm2Files.Read($"sounds/desktop/{name}.header");
            int n = BitConverter.ToInt32(h, 0), p = 4;
            for (int i = 0; i < n; i++)
            {
                int l = BitConverter.ToInt32(h, p); p += 4;
                string nm = Encoding.ASCII.GetString(h, p, l); p += l;
                d[nm] = (BitConverter.ToInt64(h, p), BitConverter.ToInt64(h, p + 8)); p += 16;
            }
            bundles[name] = d;
            return d;
        }

        static byte[] MediaBytes(string bundle, string file)
        {
            var d = Bundle(bundle);
            if (!d.TryGetValue(file, out var e)) return null;
            return Sm2Files.ReadRange($"sounds/desktop/{bundle}.zip", e.Item1, e.Item2);
        }

        /// <summary>Background thread at start-up: resolve, extract and convert every row (cached after the first run).</summary>
        public static void LoadAllAsync()
        {
            new Thread(() =>
            {
                try { LoadAll(); }
                catch (Exception e) { Error = e.ToString(); Plugin.Log.LogError("sounds: " + e); }
                finally { Ready = true; Sm2Files.CloseAll(); Dow2Files.CloseAll(); }
            }) { IsBackground = true, Name = "TitusDropsIn sounds" }.Start();
        }

        static void LoadAll()
        {
            string cache = Path.Combine(Sm2Files.DataDir, "sound-cache");
            Directory.CreateDirectory(cache);
            string home = Path.GetDirectoryName(typeof(Sounds).Assembly.Location), cli = Path.Combine(home, "vgmstream", "vgmstream-cli.exe");
            if (!File.Exists(cli)) cli = Path.Combine(home, "vgmstream-cli.exe");   // (a mod manager that puts every file in one folder)
            // first every row's files are found and those not converted yet are handed to vgmstream, several at a time; then each is read in turn
            var plans = new List<(Entry e, List<List<Clip>> layers)>();
            foreach (var row in Sheets.Sounds)
            {
                var e = new Entry { Row = row };
                try
                {
                    var layers = new List<List<Clip>>();
                    if (row.Kind == "event")
                    {
                        if (!banks.TryGetValue(row.Bank, out var bank)) banks[row.Bank] = bank = new WwiseBank(row.Bank);
                        foreach (var l in bank.Resolve(row.Name))
                        {
                            layers.Add(l.Take(12).Select(id =>
                            {
                                bool held = bank.Inline.TryGetValue(id, out var at);
                                return Prepare(cache, cli, held ? row.Bank : row.Media, id + ".wem", () =>
                                {
                                    if (!held) return MediaBytes(row.Media, id + ".wem");
                                    var part = new byte[at.len]; Buffer.BlockCopy(bank.Bytes, at.off, part, 0, at.len); return part;
                                });
                            }).ToList());
                            if (layers.Count >= (int)row.Layers) break;
                        }
                    }
                    else if (row.Kind == "dow2")
                    {
                        // Dawn of War II keeps each take in a file of its own; without that game its units are not there either
                        if (!Dow2Files.EnsureIndexed()) continue;
                        // (a turn from each group, so that a few of many lines are not all the same line)
                        var takes = new List<string>(); var groups = Dow2Files.Takes(row.Name);
                        for (int i = 0; takes.Count < 10 && groups.Any(g => i < g.Count); i++) foreach (var g in groups) if (i < g.Count && takes.Count < 10) takes.Add(g[i]);
                        layers.Add(takes.Select(k => Prepare(cache, cli, "dow2", k, () => Dow2Files.Read(k))).ToList());
                    }
                    else
                    {
                        var stems = row.Name.Split('|');   // (one row may gather takes under several names)
                        layers.Add(Bundle(row.Media).Keys.Where(k => stems.Any(n => k.StartsWith(n, StringComparison.OrdinalIgnoreCase)) && k.EndsWith(".wem")).OrderBy(k => k).Take(12)
                            .Select(k => Prepare(cache, cli, row.Media, k, () => MediaBytes(row.Media, k))).ToList());
                    }
                    plans.Add((e, layers));
                }
                catch (Exception ex) { lock (Missing) Missing.Add(row.Id + ": " + ex.Message); }
            }
            foreach (var (e, layers) in plans)
            {
                try
                {
                    foreach (var l in layers)
                    {
                        var pcms = new List<Pcm>();
                        foreach (var c in l)
                        {
                            if (c != null) c.Work?.Wait();
                            var pcm = c != null && File.Exists(c.Wav) ? Peek(c.Wav) : null;
                            if (pcm != null) { pcms.Add(pcm); Clips++; } else Failed++;
                        }
                        if (pcms.Count > 0) e.Layers.Add(pcms);
                    }
                    if (e.Layers.Count == 0) lock (Missing) Missing.Add(e.Row.Id);
                }
                catch (Exception ex) { lock (Missing) Missing.Add(e.Row.Id + ": " + ex.Message); }
                lock (loaded) loaded[e.Row.Id] = e;
            }
            converting.Clear();
        }

        sealed class Clip { public string Wav; public System.Threading.Tasks.Task Work; }
        static readonly Dictionary<string, Clip> converting = new Dictionary<string, Clip>();
        static readonly SemaphoreSlim converters = new SemaphoreSlim(Math.Max(2, Math.Min(6, Environment.ProcessorCount / 2)));

        /// <summary>A file's converted copy: there already from an earlier start, or being made.</summary>
        static Clip Prepare(string cache, string cli, string bundle, string file, Func<byte[]> read)
        {
            string stem = Path.Combine(cache, bundle.Replace('.', '_').Replace("/", "") + "_" + Path.GetFileNameWithoutExtension(file));
            if (converting.TryGetValue(stem, out var clip)) return clip;
            clip = converting[stem] = new Clip { Wav = stem + ".wav" };
            if (File.Exists(clip.Wav)) return clip;
            var bytes = read();
            if (bytes == null) return null;
            if (!File.Exists(cli)) throw new FileNotFoundException("vgmstream-cli missing next to the plugin");
            string source = stem + (bundle == "dow2" ? ".fsb" : ".wem"), half = stem + ".part.wav", wav = clip.Wav;
            File.WriteAllBytes(source, bytes);
            clip.Work = System.Threading.Tasks.Task.Run(() =>
            {
                converters.Wait();
                try
                {
                    var psi = new ProcessStartInfo(cli, $"-o \"{half}\" \"{source}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(cli) };
                    using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(15000); }
                    // (under its own name only when it is whole: a game closed halfway left a cut-off sound behind for good)
                    if (File.Exists(half)) File.Move(half, wav);
                }
                catch (Exception e) { Plugin.Log.LogWarning("sound " + Path.GetFileName(source) + " could not be converted: " + e.Message); }
                finally { converters.Release(); try { File.Delete(source); } catch { } }
            });
            return clip;
        }

        /// <summary>A converted sound's length and kind, from its first few bytes.</summary>
        static Pcm Peek(string wav)
        {
            var head = new byte[4096]; int got; long size;
            using (var f = File.OpenRead(wav)) { size = f.Length; got = f.Read(head, 0, head.Length); }
            if (got < 48) return null;
            var p = ReadWav(head, false);
            if (p == null) { p = ReadWav(File.ReadAllBytes(wav), false); if (p == null) return null; }
            p.Path = wav;
            return p.Frames > 1 ? p : null;
        }

        internal static Pcm ReadWav(byte[] b, bool samples)
        {
            int p = 12, ch = 2, rate = 48000, bits = 16, fmtTag = 1;
            while (p + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, p, 4); int n = BitConverter.ToInt32(b, p + 4);
                if (id == "fmt ") { fmtTag = BitConverter.ToUInt16(b, p + 8); ch = BitConverter.ToUInt16(b, p + 10); rate = BitConverter.ToInt32(b, p + 12); bits = BitConverter.ToUInt16(b, p + 22); }
                else if (id == "data")
                {
                    if (!samples) return new Pcm { Channels = ch, Rate = rate, Frames = n / (bits / 8) / Math.Max(1, ch) };
                    int count = Math.Min(n, b.Length - p - 8) / (bits / 8);
                    var d = new short[count];
                    if (bits == 16) Buffer.BlockCopy(b, p + 8, d, 0, count * 2);
                    else if (bits == 32 && fmtTag == 3) for (int i = 0; i < count; i++) d[i] = (short)(Math.Max(-1f, Math.Min(1f, BitConverter.ToSingle(b, p + 8 + i * 4))) * 32767f);
                    return new Pcm { Data = d, Channels = ch, Rate = rate, Frames = count / Math.Max(1, ch) };
                }
                p += 8 + n + (n & 1);
            }
            return null;
        }

        public static bool Has(string id) { lock (loaded) return loaded.TryGetValue(id, out var e) && e.Layers.Count > 0; }

        /// <param name="spatial">heard from where it is even if its sheet row is not spatial (a squad member's weapon)</param>
        /// <param name="voices">given a list, the voices started are added to it (to stop a round's flight when it lands)</param>
        public static float Play(string id, Vector3? at = null, Transform follow = null, float volumeScale = 1f, bool spatial = false, List<Voice> voices = null)
        {
            if (string.IsNullOrEmpty(id) || id == "none" || !Mixer.Running) return 0f;
            Entry e; lock (loaded) if (!loaded.TryGetValue(id, out e)) return 0f;
            float longest = 0f;
            int part = 0;
            foreach (var layer in e.Layers)
            {
                Pcm c; lock (rng) c = layer[rng.Next(layer.Count)];
                float pitch = 1f; lock (rng) pitch = 1f + ((float)rng.NextDouble() * 2f - 1f) * e.Row.PitchVar;
                bool placed = (e.Row.Spatial || spatial) && (at.HasValue || follow);
                var v = Mixer.Play(c, e.Row.Volume * volumeScale, e.Row.Bus, pitch, id + "/" + part++, placed, at ?? (follow ? follow.position : Vector3.zero), follow,
                    e.Row.Spatial ? e.Row.MaxDistance : Math.Max(e.Row.MaxDistance, 70f));
                voices?.Add(v);
                longest = Math.Max(longest, c.Seconds); Played++;
                if (e.Row.Kind != "event") break;
            }
            return longest;
        }
    }
}

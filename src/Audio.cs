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
    public sealed class Pcm { public float[] Data; public int Channels, Rate; public float Seconds => Data.Length / (float)Channels / Rate; }

    public sealed class Voice
    {
        public volatile float Volume = 1f, Pitch = 1f, Pan = 0f;
        public string Bus = "sfx";
        public volatile bool Stopped;
        internal Pcm Clip; internal double Pos; internal float FadeOut = -1f;
        public Transform Follow; public Vector3 Position; public bool Spatial; public float MaxDistance = 60f; public float BaseVolume = 1f;
        public void Stop(float fade = 0.05f) { FadeOut = fade; }
    }

    /// <summary>Software mixer on the Windows waveOut API, 44.1 kHz stereo (Risk of Rain 2 keeps Unity's own audio off).</summary>
    public static class Mixer
    {
        const int Rate = 44100, BufFrames = 1024, NBuf = 4;
        static readonly List<Voice> voices = new List<Voice>();
        static readonly object gate = new object();
        static Thread thread; static volatile bool running;
        public static float Master = 1f, Sfx = 1f, Music = 1f;
        public static long FramesOut; public static string Error;
        public static bool Running => running;
        public static int Active { get { lock (gate) return voices.Count; } }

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

        public static Voice Play(Pcm clip, float volume, string bus, float pitch)
        {
            var v = new Voice { Clip = clip, Volume = volume, BaseVolume = volume, Bus = bus, Pitch = pitch };
            lock (gate) { voices.Add(v); if (voices.Count > 48) voices[0].Stopped = true; }
            return v;
        }

        /// <summary>Main thread: distance attenuation and pan for spatial voices, from the camera.</summary>
        public static void UpdateListener(Transform cam)
        {
            Voice[] list; lock (gate) list = voices.ToArray();
            foreach (var v in list)
            {
                if (!v.Spatial) continue;
                if (v.Follow) v.Position = v.Follow.position;
                if (!cam) continue;
                var d = v.Position - cam.position; float dist = d.magnitude;
                float att = Mathf.Clamp01(1f - Mathf.Max(0f, dist - 4f) / Mathf.Max(1f, v.MaxDistance - 4f));
                v.Volume = v.FadeOut >= 0 ? Math.Min(v.Volume, v.BaseVolume * att * att) : v.BaseVolume * att * att;
                v.Pan = dist > 0.5f ? Mathf.Clamp(Vector3.Dot(d / dist, cam.right) * 0.7f, -0.7f, 0.7f) : 0f;
            }
        }

        static void Run()
        {
            IntPtr h = IntPtr.Zero; var hdrs = new IntPtr[NBuf]; var datas = new IntPtr[NBuf];
            int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
            try
            {
                var fmt = new WAVEFORMATEX { wFormatTag = 1, nChannels = 2, nSamplesPerSec = Rate, wBitsPerSample = 16, nBlockAlign = 4, nAvgBytesPerSec = Rate * 4 };
                int r = waveOutOpen(out h, WAVE_MAPPER, ref fmt, IntPtr.Zero, IntPtr.Zero, 0);
                if (r != 0) { Error = "waveOutOpen failed " + r; running = false; return; }
                var mix = new float[BufFrames * 2]; var pcm16 = new short[BufFrames * 2];
                for (int i = 0; i < NBuf; i++)
                {
                    datas[i] = Marshal.AllocHGlobal(BufFrames * 4); hdrs[i] = Marshal.AllocHGlobal(hdrSize);
                    Marshal.StructureToPtr(new WAVEHDR { lpData = datas[i], dwBufferLength = BufFrames * 4, dwFlags = WHDR_DONE }, hdrs[i], false);
                }
                var prepared = new bool[NBuf];
                while (running)
                {
                    bool wrote = false;
                    for (int i = 0; i < NBuf; i++)
                    {
                        var hd = (WAVEHDR)Marshal.PtrToStructure(hdrs[i], typeof(WAVEHDR));
                        if ((hd.dwFlags & WHDR_DONE) == 0) continue;
                        if (prepared[i]) { waveOutUnprepareHeader(h, hdrs[i], (uint)hdrSize); prepared[i] = false; }
                        Fill(mix);
                        for (int k = 0; k < mix.Length; k++) { float s = mix[k]; s = s > 1f ? 1f : s < -1f ? -1f : s; pcm16[k] = (short)(s * 32767f); }
                        Marshal.Copy(pcm16, 0, datas[i], pcm16.Length);
                        Marshal.StructureToPtr(new WAVEHDR { lpData = datas[i], dwBufferLength = BufFrames * 4 }, hdrs[i], false);
                        waveOutPrepareHeader(h, hdrs[i], (uint)hdrSize); prepared[i] = true;
                        waveOutWrite(h, hdrs[i], (uint)hdrSize);
                        FramesOut += BufFrames; wrote = true;
                    }
                    if (!wrote) Thread.Sleep(5);
                }
                waveOutReset(h);
                for (int i = 0; i < NBuf; i++) if (prepared[i]) waveOutUnprepareHeader(h, hdrs[i], (uint)hdrSize);
            }
            catch (Exception e) { Error = e.ToString(); }
            finally
            {
                if (h != IntPtr.Zero) waveOutClose(h);
                for (int i = 0; i < NBuf; i++) { if (hdrs[i] != IntPtr.Zero) Marshal.FreeHGlobal(hdrs[i]); if (datas[i] != IntPtr.Zero) Marshal.FreeHGlobal(datas[i]); }
                running = false;
            }
        }

        static void Fill(float[] mix)
        {
            Array.Clear(mix, 0, mix.Length);
            Voice[] list; lock (gate) list = voices.ToArray();
            foreach (var v in list)
            {
                if (v.Stopped) continue;
                var c = v.Clip; int ch = c.Channels; int frames = c.Data.Length / ch;
                float bus = Master * (v.Bus == "music" ? Music : v.Bus == "voice" ? Sfx : Sfx);
                double step = c.Rate / (double)Rate * Math.Max(0.05f, v.Pitch);
                for (int f = 0; f < BufFrames; f++)
                {
                    if (v.FadeOut >= 0f) { v.Volume -= 1f / Math.Max(1f, v.FadeOut * Rate); if (v.Volume <= 0f) { v.Stopped = true; break; } }
                    if (v.Pos >= frames - 1) { v.Stopped = true; break; }
                    int i = (int)v.Pos; float t = (float)(v.Pos - i);
                    float l, r;
                    if (ch == 1) l = r = c.Data[i] + (c.Data[i + 1] - c.Data[i]) * t;
                    else { l = c.Data[i * ch] + (c.Data[(i + 1) * ch] - c.Data[i * ch]) * t; r = c.Data[i * ch + 1] + (c.Data[(i + 1) * ch + 1] - c.Data[i * ch + 1]) * t; }
                    float vol = v.Volume * bus, pan = v.Pan;
                    mix[f * 2] += l * vol * Math.Min(1f, 1f - pan);
                    mix[f * 2 + 1] += r * vol * Math.Min(1f, 1f + pan);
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
            foreach (var row in Sheets.Sounds)
            {
                var e = new Entry { Row = row };
                try
                {
                    var layers = new List<List<(string bundle, string file, byte[] inline)>>();
                    if (row.Kind == "event")
                    {
                        if (!banks.TryGetValue(row.Bank, out var bank)) banks[row.Bank] = bank = new WwiseBank(row.Bank);
                        foreach (var l in bank.Resolve(row.Name))
                        {
                            var vs = new List<(string, string, byte[])>();
                            foreach (var id in l.Take(12))
                            {
                                if (bank.Inline.TryGetValue(id, out var inl)) { var bb = new byte[inl.len]; Buffer.BlockCopy(bank.Bytes, inl.off, bb, 0, inl.len); vs.Add((row.Bank, id + ".wem", bb)); }
                                else vs.Add((row.Media, id + ".wem", null));
                            }
                            layers.Add(vs);
                            if (layers.Count >= (int)row.Layers) break;
                        }
                    }
                    else if (row.Kind == "dow2")
                    {
                        // Dawn of War II keeps each take in a file of its own; without that game its units are not there either
                        if (!Dow2Files.EnsureIndexed()) continue;
                        var takes = Dow2Files.List(row.Name).Where(k => k.EndsWith(".fsb", StringComparison.OrdinalIgnoreCase)).Take(12).ToList();
                        layers.Add(takes.Select(k => ("dow2", k, (byte[])null)).ToList());
                    }
                    else
                    {
                        var names = Bundle(row.Media).Keys.Where(k => k.StartsWith(row.Name, StringComparison.OrdinalIgnoreCase) && k.EndsWith(".wem")).OrderBy(k => k).Take(12).ToList();
                        layers.Add(names.Select(n => (row.Media, n, (byte[])null)).ToList());
                    }
                    foreach (var l in layers)
                    {
                        var pcms = new List<Pcm>();
                        foreach (var (bundle, file, inline) in l)
                        {
                            var pcm = Convert(cache, cli, bundle, file, inline);
                            if (pcm != null) { pcms.Add(pcm); Clips++; } else Failed++;
                        }
                        if (pcms.Count > 0) e.Layers.Add(pcms);
                    }
                    if (e.Layers.Count == 0) lock (Missing) Missing.Add(row.Id);
                }
                catch (Exception ex) { lock (Missing) Missing.Add(row.Id + ": " + ex.Message); }
                lock (loaded) loaded[row.Id] = e;
            }
        }

        static Pcm Convert(string cache, string cli, string bundle, string file, byte[] inline)
        {
            string stem = Path.Combine(cache, bundle.Replace('.', '_') + "_" + Path.GetFileNameWithoutExtension(file));
            string wav = stem + ".wav";
            if (!File.Exists(wav))
            {
                bool dow2 = bundle == "dow2";
                var bytes = inline ?? (dow2 ? Dow2Files.Read(file) : MediaBytes(bundle, file));
                if (bytes == null) return null;
                string wem = stem + (dow2 ? ".fsb" : ".wem");
                File.WriteAllBytes(wem, bytes);
                if (!File.Exists(cli)) throw new FileNotFoundException("vgmstream-cli missing next to the plugin");
                var psi = new ProcessStartInfo(cli, $"-o \"{wav}\" \"{wem}\"") { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(cli) };
                using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(15000); }
                try { File.Delete(wem); } catch { }
                if (!File.Exists(wav)) return null;
            }
            return ReadWav(File.ReadAllBytes(wav));
        }

        static Pcm ReadWav(byte[] b)
        {
            int p = 12, ch = 2, rate = 48000, bits = 16, fmtTag = 1;
            while (p + 8 <= b.Length)
            {
                string id = Encoding.ASCII.GetString(b, p, 4); int n = BitConverter.ToInt32(b, p + 4);
                if (id == "fmt ") { fmtTag = BitConverter.ToUInt16(b, p + 8); ch = BitConverter.ToUInt16(b, p + 10); rate = BitConverter.ToInt32(b, p + 12); bits = BitConverter.ToUInt16(b, p + 22); }
                else if (id == "data")
                {
                    int count = Math.Min(n, b.Length - p - 8) / (bits / 8);
                    var d = new float[count];
                    for (int i = 0; i < count; i++)
                        d[i] = bits == 16 ? BitConverter.ToInt16(b, p + 8 + i * 2) / 32768f : bits == 32 && fmtTag == 3 ? BitConverter.ToSingle(b, p + 8 + i * 4) : 0f;
                    return new Pcm { Data = d, Channels = ch, Rate = rate };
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
            foreach (var layer in e.Layers)
            {
                Pcm c; lock (rng) c = layer[rng.Next(layer.Count)];
                float pitch = 1f; lock (rng) pitch = 1f + ((float)rng.NextDouble() * 2f - 1f) * e.Row.PitchVar;
                var v = Mixer.Play(c, e.Row.Volume * volumeScale, e.Row.Bus, pitch);
                v.Spatial = (e.Row.Spatial || spatial) && (at.HasValue || follow);
                v.Position = at ?? (follow ? follow.position : Vector3.zero); v.Follow = follow; v.MaxDistance = e.Row.Spatial ? e.Row.MaxDistance : Math.Max(e.Row.MaxDistance, 70f);
                voices?.Add(v);
                longest = Math.Max(longest, c.Seconds); Played++;
                if (e.Row.Kind != "event") break;
            }
            return longest;
        }
    }
}

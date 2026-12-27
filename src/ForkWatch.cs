using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using UnityEngine;

namespace TitusDropsIn
{
    /// <summary>
    /// Part of the self-check: when no frame has been drawn for a while (an endless loop somewhere), it writes down what the game's main thread
    /// is doing, a few times over, to frozen.txt beside the report. Nothing of this runs in play.
    /// </summary>
    sealed class ForkWatch : MonoBehaviour
    {
        [DllImport("kernel32")] static extern uint GetCurrentThreadId();
        [DllImport("kernel32")] static extern IntPtr OpenThread(uint access, bool inherit, uint id);
        [DllImport("kernel32")] static extern uint SuspendThread(IntPtr h);
        [DllImport("kernel32")] static extern uint ResumeThread(IntPtr h);
        [DllImport("kernel32")] static extern bool GetThreadContext(IntPtr h, IntPtr context);
        [DllImport("kernel32")] static extern IntPtr VirtualQuery(IntPtr at, byte[] info, IntPtr size);
        [DllImport("mono-2.0-bdwgc")] static extern IntPtr mono_pmip(IntPtr ip);

        const int Words = 24000, Rsp = 0x98, Rip = 0xF8;
        volatile int frame; IntPtr main; string file;

        void Awake()
        {
            file = Path.Combine(ForkCheck.Dir, "frozen.txt");
            main = OpenThread(0x0002 | 0x0008 | 0x0040, false, GetCurrentThreadId());
            new Thread(Look) { IsBackground = true, Name = "ForkWatch" }.Start();
            var h = new HarmonyLib.Harmony("titus.watch");
            h.Patch(HarmonyLib.AccessTools.Method(typeof(RoR2.Projectile.ProjectileController), "Start"), postfix: new HarmonyLib.HarmonyMethod(typeof(ForkWatch), nameof(Born)));
            h.Patch(HarmonyLib.AccessTools.Method(typeof(RoR2.BlastAttack), "Fire"), postfix: new HarmonyLib.HarmonyMethod(typeof(ForkWatch), nameof(Blast)));
            h.Patch(HarmonyLib.AccessTools.Method(typeof(RoR2.HealthComponent), "TakeDamage"), postfix: new HarmonyLib.HarmonyMethod(typeof(ForkWatch), nameof(Hurt)));
        }
        float fresh;
        void Update() { frame++; if (Time.unscaledTime > fresh) { fresh = Time.unscaledTime + 5f; seen.Clear(); } }

        // what was fired, burst and hit in the last few seconds, by name
        static readonly Dictionary<string, int> seen = new Dictionary<string, int>();
        static void Note(string what) { seen.TryGetValue(what, out int n); seen[what] = n + 1; }
        static void Born(RoR2.Projectile.ProjectileController __instance) => Note("projectile " + __instance.name + " of " + (__instance.owner ? __instance.owner.name : "nobody"));
        static void Blast(RoR2.BlastAttack __instance) => Note("blast of " + (__instance.inflictor ? __instance.inflictor.name : "nothing") + " by " + (__instance.attacker ? __instance.attacker.name : "nobody"));
        static void Hurt(RoR2.HealthComponent __instance, RoR2.DamageInfo damageInfo) => Note("hit on " + __instance.name + " by " + (damageInfo.inflictor ? damageInfo.inflictor.name : "nothing"));

        void Look()
        {
            var raw = Marshal.AllocHGlobal(1232 + 16); var ctx = new IntPtr((raw.ToInt64() + 15) & ~15L);
            var stack = new long[Words]; var info = new byte[48];
            int last = -1, still = 0;
            while (true)
            {
                Thread.Sleep(1000);
                if (frame != last) { last = frame; still = 0; continue; }
                still++;
                if (still != 20 && still != 24 && still != 28 && still != 60) continue;
                long rip = 0; int n = 0;
                SuspendThread(main);
                // (nothing is allocated while it is held: it may be holding the allocator)
                try
                {
                    Marshal.WriteInt32(ctx, 0x30, 0x100001 | 0x100002);
                    if (GetThreadContext(main, ctx))
                    {
                        rip = Marshal.ReadInt64(ctx, Rip); long sp = Marshal.ReadInt64(ctx, Rsp);
                        VirtualQuery(new IntPtr(sp), info, new IntPtr(48));
                        long end = BitConverter.ToInt64(info, 0) + BitConverter.ToInt64(info, 24);
                        n = (int)Math.Min(Words, (end - sp) / 8);
                        Marshal.Copy(new IntPtr(sp), stack, 0, n);
                    }
                }
                finally { ResumeThread(main); }
                var sb = new StringBuilder($"no frame for {still} s; at {rip:x} {Name(rip)}\n"); string before = null; int lines = 0;
                for (int i = 0; i < n && lines < 120; i++)
                {
                    if (stack[i] < 0x10000) continue;
                    string m = Name(stack[i]); if (m == null || m == before) continue;
                    before = m; lines++; sb.Append("  ").Append(m).Append('\n');
                }
                try
                {
                    foreach (var kv in seen.OrderByDescending(x => x.Value).Take(25)) sb.Append($"  {kv.Value} x {kv.Key}\n");
                }
                catch (InvalidOperationException) { sb.Append("  (the counts are changing: it is still working)\n"); }
                try { File.AppendAllText(file, sb.ToString()); } catch { }
            }
        }
        static string Name(long ip) { var p = mono_pmip(new IntPtr(ip)); return p == IntPtr.Zero ? null : Marshal.PtrToStringAnsi(p).Trim(); }
    }
}

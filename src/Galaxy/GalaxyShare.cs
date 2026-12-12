using System;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace StbcRevival.Galaxy
{
    /// <summary>
    /// The host's second sector (its galaxy file) shared with the crew: a crewmate whose own copy is missing or isn't the
    /// host's asks for it, and uses the host's for as long as it's in that crew (GalaxyRoom: what this PC publishes and
    /// builds from). So every player in a crew flies the host's Jagged Sword, whatever their own folder holds.
    ///
    /// Event 172: proto, kind (ask, file), and for a file its text, gzipped (about 13 KB for Jagged Sword). Only the
    /// host's answer counts, and only when it hashes to the host's published hash (the room's GH). Asked again every
    /// few seconds until it comes; asked afresh when the host (or its file) changes.
    /// </summary>
    internal static class GalaxyShare
    {
        internal const byte Code = 172;
        private const byte Proto = 1;
        private const byte Ask = 0, File = 1;
        private const float AskEvery = 4f;
        private const int MaxBytes = 2 * 1024 * 1024; // unpacked
        private const string P = "Galaxy share: ";

        private static bool hooked;
        private static float nextAsk;
        private static string askedFor;    // the host hash last asked for
        private static float askedSince = -1;

        /// <summary>The host's file, received: its hash and text (null when there's none for this crew).</summary>
        internal static string Hash { get; private set; }
        internal static string Text { get; private set; }

        /// <summary>A crewmate waiting for the host's file (asked, not yet in): the join check holds off meanwhile.</summary>
        internal static bool Waiting => askedSince >= 0 && Time.unscaledTime - askedSince < 15f;

        private static Type Photon => Patches.PhotonNetworkType;
        private const BindingFlags Static = BindingFlags.Public | BindingFlags.Static;
        private static bool InRoom => Photon?.GetMethod("get_inRoom", Static)?.Invoke(null, null) is bool b && b;
        private static bool IsHost => InRoom && Photon?.GetMethod("get_isMasterClient", Static)?.Invoke(null, null) is bool b && b;
        private static int MasterActor
        {
            get
            {
                var master = Photon?.GetMethod("get_masterClient", Static)?.Invoke(null, null);
                return master?.GetType().GetMethod("get_ID", BindingFlags.Public | BindingFlags.Instance)?.Invoke(master, null) is int id ? id : -1;
            }
        }

        private static void Send(object content, int[] to)
        {
            try { NDIOGIGMPBH.RaiseEvent(Code, content, true, new CGJCFMCOBMJ { TargetActors = to }); }
            catch (Exception e) { Plugin.Log.LogWarning(P + "sending: " + e.Message); }
        }

        /// <summary>Called by GalaxyRoom.Update (about once a second): a crewmate whose file isn't the host's asks for it.</summary>
        /// <param name="hostHash">The room's GH: the host's file hash ("" when it has none).</param>
        /// <param name="fileHash">This PC's own file's hash ("" for none).</param>
        /// <summary>
        /// Listening for requests and answers, from the first frame on every PC: the host answers from this. (It was hooked
        /// from Update, which runs on crewmates only, so a host that hadn't been a crewmate yet that session never heard a
        /// request: the crewmate kept its own file, and the host turned the sector off for the whole crew.)
        /// </summary>
        internal static void Hook()
        {
            if (hooked) return;
            hooked = true;
            NDIOGIGMPBH.OnEventCall += OnEvent;
        }

        internal static void Update(string hostHash, string fileHash)
        {
            Hook();
            if (!InRoom || IsHost || string.IsNullOrEmpty(hostHash) || hostHash == fileHash)
            {
                Forget();
                return;
            }
            if (Hash == hostHash) { askedSince = -1; return; } // have it
            if (Hash != null && Hash != hostHash) { Hash = null; Text = null; } // the host's file changed (or a new host)
            if (askedFor != hostHash) { askedFor = hostHash; askedSince = Time.unscaledTime; nextAsk = 0f; }
            if (Time.unscaledTime < nextAsk) return;
            nextAsk = Time.unscaledTime + AskEvery;
            int master = MasterActor;
            if (master < 0) return;
            Send(new object[] { Proto, Ask }, new[] { master });
            Plugin.Log.LogInfo(P + $"asking the host for its galaxy file ({Short(hostHash)}; ours: {(fileHash == "" ? "none" : Short(fileHash))})");
        }

        /// <summary>Out of a crew, hosting, or our own file is the host's: the shared one is dropped.</summary>
        internal static void Forget()
        {
            if (Hash != null) Plugin.Log.LogInfo(P + "back to our own galaxy file");
            Hash = null; Text = null; askedFor = null; askedSince = -1;
        }

        private static void OnEvent(byte code, object content, int sender)
        {
            if (code != Code) return;
            try
            {
                if (!(content is object[] m) || m.Length < 2 || !(m[0] is byte proto) || proto != Proto || !(m[1] is byte kind)) return;
                if (kind == Ask)
                {
                    if (!IsHost) return;
                    string hash = GalaxyRoom.Snapshot(out string json); // the host's own file, as it publishes it
                    if (hash == "" || json == null) return; // nothing to share: the crew flies the Trench
                    var zip = Gzip.Pack(Encoding.UTF8.GetBytes(json));
                    Send(new object[] { Proto, File, zip }, new[] { sender });
                    Plugin.Log.LogInfo(P + $"sent our galaxy file to a crewmate ({zip.Length / 1024} KB)");
                    return;
                }
                if (kind != File || IsHost || sender != MasterActor || m.Length < 3 || !(m[2] is byte[] packed)) return;
                string text = Encoding.UTF8.GetString(Gzip.Unpack(packed, MaxBytes));
                string got = GalaxyFile.Hash(text);
                if (got != askedFor) { Plugin.Log.LogWarning(P + $"the host's file came as {Short(got)}, not the {Short(askedFor)} it publishes; ignored"); return; }
                try { GalaxyFile.Parse(text); }
                catch (FormatException e) { Plugin.Log.LogWarning(P + "the host's galaxy file doesn't read: " + e.Message); return; }
                Hash = got; Text = text; askedSince = -1;
                Plugin.Log.LogInfo(P + $"using the host's galaxy file ({Short(got)}, {text.Length} characters) while in this crew");
            }
            catch (Exception e) { Plugin.Log.LogWarning(P + "receiving: " + e.Message); }
        }

        private static string Short(string hash) => string.IsNullOrEmpty(hash) ? "none" : hash.Substring(0, Math.Min(8, hash.Length));
    }
}

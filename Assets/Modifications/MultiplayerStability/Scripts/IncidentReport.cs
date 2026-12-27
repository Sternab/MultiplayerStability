using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;

namespace MultiplayerStability
{
    internal sealed class IncidentSnapshot
    {
        public string Stage, Area, Compatibility;
        public int Tick;
        public bool Transition, Truncated;
        public TraceWindow Events, Streams;
        public readonly List<string> PeerHashes = new List<string>();
        public readonly List<string> Player = new List<string>();
        public readonly List<string> Scenes = new List<string>();
        public readonly List<string> Entities = new List<string>();
        public readonly List<string> Components = new List<string>();
        public readonly List<string> Errors = new List<string>();
    }

    internal sealed class IncidentReport
    {
        public const int HistoryTicks = 600;
        public int Schema = 1;
        public string Engine, Version, Module, Room;
        public int Actor, Players;
        public IncidentSnapshot First, Serious;

        // Do not put a join code in the report or its filename.
        internal static string RoomTag(string id)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(id)), 0, 12).Replace("-", "");
        }
    }

    // Queue detached snapshots. The producer must not modify them after enqueue. Never call a Unity API, a game
    // logger, or the game's serialization settings from the background writer.
    internal static class IncidentWriter
    {
        private const int Keep = 12;
        private static readonly Queue<Action> Pending = new Queue<Action>();
        private static bool running;
        private static string error;

        internal static string TakeError() => Interlocked.Exchange(ref error, null);

        internal static string NewName(int tick)
        {
            return "mps-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff", CultureInfo.InvariantCulture)
                + "-" + tick + ".json";
        }

        internal static bool Enqueue(string directory, string name, IncidentReport report)
        {
            lock (Pending)
            {
                if (Pending.Count >= 3)
                    return false;
                Pending.Enqueue(() => Save(directory, name, report));
                if (!running)
                {
                    running = ThreadPool.QueueUserWorkItem(Drain);
                    if (!running)
                        Pending.Clear();
                }
                return running;
            }
        }

        private static void Drain(object unused)
        {
            while (true)
            {
                Action work;
                lock (Pending)
                {
                    if (Pending.Count == 0)
                    {
                        running = false;
                        return;
                    }
                    work = Pending.Dequeue();
                }
                try { work(); }
                catch (Exception ex) { Interlocked.Exchange(ref error, ex.GetType().Name); }
            }
        }

        internal static void Save(string directory, string name, IncidentReport report)
        {
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, name);
            string temp = file + ".tmp";
            try
            {
                using (var stream = new StreamWriter(temp, false, new UTF8Encoding(false)))
                using (var writer = new JsonTextWriter(stream))
                    JsonSerializer.Create().Serialize(writer, report);
                // Escalation adds a delta to the same incident. If a write fails,
                // the first-mismatch report is still readable.
                if (File.Exists(file))
                    File.Replace(temp, file, null);
                else
                    File.Move(temp, file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }

            var own = new List<string>();
            foreach (var path in Directory.GetFiles(directory, "mps-*.json"))
                if (System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path),
                    @"^mps-[0-9]{8}-[0-9]{6}-[0-9]{7}-[0-9]+\.json$"))
                    own.Add(path);
            own.Sort(StringComparer.Ordinal);
            for (int i = 0; i < own.Count - Keep; i++)
                File.Delete(own[i]);
        }
    }
}

using System;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace MultiplayerStability
{
    public static class DiagnosticTests
    {
        private static void Check(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        private static void CheckRepeatNotice()
        {
            var notice = new RepeatDesyncNotice();
            void Matches(int count)
            {
                for (int i = 0; i < count; i++)
                    Check(!notice.Observe(true, false, true, false), "matches alone raised a notice");
            }

            Check(!notice.Observe(true, true, true, true), "duplicate of the game's first warning");
            Matches(99);
            Check(!notice.Observe(true, false, false, false), "missing peer data");
            Matches(99);
            Check(!notice.Observe(true, true, true, true), "incomplete streak");
            Matches(41);
            Check(!notice.Observe(true, true, true, false), "new potential in the same incident");
            Matches(60);
            Check(!notice.Observe(true, true, true, true), "interrupted streak");

            Matches(100);
            Check(!notice.Observe(true, true, true, false), "warned on potential");
            Check(!notice.Observe(true, false, true, true), "no actual mismatch");
            Check(notice.Observe(true, true, true, true), "missing later serious warning");
            Check(!notice.Observe(true, true, true, true), "duplicate repeat warning");
            Matches(100);
            Check(!notice.Observe(false, false, true, false), "native reset");
            Check(!notice.Observe(true, true, true, true), "stale notice after native reset");
            Matches(100);
            notice.Reset();
            Check(!notice.Observe(true, true, true, true), "stale notice after transfer");
        }

        public static void Run(string directory)
        {
            CheckRepeatNotice();
            var h = new IncidentHistory(600);
            for (int i = 0; i < 820; i++) h.Record(i, "rng", "RuleSystem", i.ToString());
            var wrap = h.Capture(0, false);
            Check(wrap.From == 220 && wrap.Rows.Length == 600 && wrap.Rows.Last().Tick == 819, "oldest lost, newest retained");
            h.Reset();
            h.Record(7, "fact", "A");
            h.Record(7, "fact", "A");
            h.Record(7, "fact", "B");
            h.Record(7, "fact", "A");
            var first = h.Capture(0, false);
            Check(first.Rows.Length == 3 && first.Rows[0].Count == 2 && first.Rows[2].Key == "A", "A A B A");
            h.Record(7, "fact", "A");
            h.Record(8, "draw", "Weather");
            var second = h.Capture(0, true);
            Check(second.Rows.Length == 2 && first.Rows[2].Count == 1, "stage boundary");
            h.Reset();
            Check(h.Capture(0, false).Rows.Length == 0, "reset");
            var small = new IncidentHistory(2);
            small.Record(2, "fact", "A");
            small.Record(2, "fact", "B");
            small.Record(3, "draw", "C");
            Check(small.Capture(0, false).From == 3, "partial tick excluded");

            string name = IncidentWriter.NewName(7);
            string path = Path.Combine(directory, name);
            var report = new IncidentReport
            {
                Version = "1.3.1", Module = "test", Room = IncidentReport.RoomTag("test-room"),
                Engine = "test", Actor = 1, Players = 2,
                First = new IncidentSnapshot
                {
                    Stage = "potential", Tick = 7, Area = "test", Compatibility = "test",
                    Events = first, Streams = wrap, Transition = false, Truncated = false
                }
            };
            IncidentWriter.Save(directory, name, report);
            Check(!File.ReadAllText(path).Contains("test-room"), "room redaction");
            report.Serious = new IncidentSnapshot { Stage = "serious", Tick = 8, Events = second };
            IncidentWriter.Save(directory, name, report);
            var json = JObject.Parse(File.ReadAllText(path));
            Check((int)json["First"]["Events"]["Rows"][0]["Count"] == 2, "first retained");
            Check((int)json["Serious"]["Events"]["Rows"][1]["Tick"] == 8, "delta persisted");
            Check(!File.Exists(path + ".tmp"), "no partial file");
            var other = Path.Combine(directory, "mps-not-ours.json");
            File.WriteAllText(other, "control");
            for (int tick = 10; tick < 24; tick++)
                IncidentWriter.Save(directory, IncidentWriter.NewName(tick), report);
            Check(Directory.GetFiles(directory).Length == 13 && File.Exists(other), "retention");
            // Only test-created files in this unique temporary directory.
            foreach (string file in Directory.GetFiles(directory)) File.Delete(file);
            Directory.Delete(directory);
        }
    }
}

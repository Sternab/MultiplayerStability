import copy
import io
import sys
import tempfile
import unittest
from contextlib import redirect_stdout
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
from compare_reports import compare, load


def trace(name, n=1, tick=98):
    return dict(Tick=tick, Kind="fact", Key=name, Value="", Count=n)


def capture(actor):
    return dict(Schema=1, Actor=actor, Room="session", Module="build", Players=2,
                First=dict(Tick=100, Stage="potential", Player=[], Entities=[],
                           Streams=dict(From=10, Rows=[]), Events=dict(From=10, Rows=[])))


class Comparisons(unittest.TestCase):
    def setUp(self):
        self.a, self.b = capture(1), capture(2)

    def result(self):
        with redirect_stdout(io.StringIO()) as out:
            compare([self.a, self.b])
        return out.getvalue()

    def test_identity(self):
        for key, value in [("Actor", 1), ("Room", "other"), ("Module", "other")]:
            self.b = capture(2)
            self.b[key] = value
            with self.assertRaises(ValueError):
                self.result()
        self.b = capture(2)
        self.b["First"]["Tick"] += 1
        with self.assertRaises(ValueError):
            self.result()

    def test_partial_and_counts(self):
        self.a["First"]["Events"]["Rows"] = [trace("partial", tick=12), trace("buff", 16)]
        self.b["First"]["Events"] = dict(From=13, Rows=[trace("buff", 15)])
        result = self.result()
        self.assertIn("tick 98 (2 ticks before potential)", result)
        self.assertIn("16 / 15", result)
        self.assertNotIn("partial", result)

    def test_order(self):
        self.a["First"]["Events"]["Rows"] = [trace("a"), trace("b"), trace("a")]
        self.b["First"]["Events"]["Rows"] = [trace("a", 2), trace("b")]
        self.assertIn("order-only", self.result())

    def test_escalation(self):
        for report in (self.a, self.b):
            later = copy.deepcopy(report["First"])
            later.update(Stage="serious", Tick=142, Components=["unit/part/AP = 1"])
            report["Serious"] = later
        self.b["Serious"]["Components"] = ["unit/part/AP = 2"]
        self.assertIn("unit/part/AP: 1 / 2", self.result())
        del self.b["Serious"]
        self.assertIn("skipping escalation", self.result())

    def test_split_tick_tail_and_adjacent_runs(self):
        for report in (self.a, self.b):
            report["First"]["Events"]["Rows"] = [trace("A", tick=100)]
            later = capture(report["Actor"])["First"]
            later.update(Stage="serious", Tick=142, Components=[])
            report["Serious"] = later
        self.a["Serious"]["Events"]["Rows"] = [trace("A", tick=100)]
        self.assertIn("100 fact A : 2 / 1", self.result())
        self.b["First"]["Events"]["Rows"][0]["Count"] = 2
        self.assertNotIn("difference:", self.result())
        self.b["Serious"]["Events"]["Rows"] = [trace("late", tick=100)]
        self.assertIn("100 fact late : 0 / 1", self.result())
        self.a["Serious"]["Events"]["From"] = 101
        self.assertNotIn("100 fact", self.result())

    def test_incomplete_end_tick(self):
        self.a["First"]["Events"]["Rows"] = [trace("partial", tick=100)]
        self.assertNotIn("100 fact", self.result())

    def test_scene_sequence(self):
        for report in (self.a, self.b):
            report["First"].update(Scenes=["areaMain/recorded = 2/2"],
                                   Entities=["areaMain/A = a", "areaMain/B = b"])
        self.a["First"]["Entities"].reverse()
        self.assertIn("entity sequence difference at index 0", self.result())
        self.b["First"]["Scenes"] = ["areaMain/recorded = 2/3"]
        self.assertIn("areaMain/recorded: 2/2 / 2/3", self.result())

    def test_incomplete_legacy_never_borrows_later_section(self):
        for stage in ("SERIOUS", "POTENTIAL"):
            with tempfile.TemporaryDirectory() as tmp:
                path = Path(tmp) / "log.txt"
                path.write_text(f"""POTENTIAL DESYNC detected @tick 7 room=one players=2
[DesyncWatch] rng streams advanced near tick 7:
  t6: Weather:1
{stage} DESYNC detected @tick 49 room=one players=2
[DesyncWatch] GlobalUuid draw sites and fact attachments near tick 49:
  t6: fact second_only
""", encoding="utf-8")
                with self.assertRaisesRegex(ValueError, "no complete"):
                    load(path, 7)

    def test_legacy(self):
        log = """[DesyncWatch] ===== POTENTIAL DESYNC detected @tick 100 room=room players=2
[DesyncWatch] rng streams advanced near tick 100:
  t98: GlobalUuid:AA/BB/CC/DD
[DesyncWatch] GlobalUuid draw sites and fact attachments near tick 100:
  t98: draw caller
  t98: fact buff
[DesyncWatch] ===== SERIOUS DESYNC detected @tick 142 room=room players=2
[DesyncWatch] GlobalUuid draw sites and fact attachments near tick 142:
  t98: draw caller
"""
        with tempfile.TemporaryDirectory() as tmp:
            path = Path(tmp) / "GameLogFull.txt"
            path.write_text(log, encoding="utf-8")
            self.assertEqual(len(load(path)["First"]["Events"]["Rows"]), 2)
            path.write_text(log + log.replace("@tick 100", "@tick 200"), encoding="utf-8")
            with self.assertRaises(ValueError):
                load(path)
            self.assertEqual(load(path, 200)["First"]["Tick"], 200)


if __name__ == "__main__":
    unittest.main()

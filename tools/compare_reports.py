"""Compare local Multiplayer Stability incident reports, or pre-1.2 full logs."""
import argparse
import hashlib
import json
import re
from collections import Counter, defaultdict
from pathlib import Path

HEADER = re.compile(r"(POTENTIAL|SERIOUS) DESYNC detected @tick (\d+) room=(\S+) players=(\d+)")
TRACE = re.compile(r"^\s+t(\d+): (.*)")


def legacy(path, tick):
    """Stream large GameLogFull files. Read one potential dump, never its repeated escalation."""
    selected = None
    reading = False
    section = None
    with path.open(encoding="utf-8-sig", errors="replace") as log:
        for line in log:
            header = HEADER.search(line) if "DESYNC detected @" in line else None
            if "DESYNC detected @" in line:
                reading = False
                section = None
                if not header:
                    continue
                # Keep scanning headers for ambiguity, but never borrow a later section.
                stage, start, room, players = header.groups()
                if stage == "SERIOUS" or (tick is not None and tick != int(start)):
                    continue
                if selected:
                    raise ValueError("multiple incidents; use --tick with a unique potential tick")
                reading = True
                snapshot = {"Tick": int(start), "Stage": "potential"}
                selected = {"Schema": 0, "Players": int(players), "First": snapshot,
                            "Room": hashlib.sha256(room.encode()).hexdigest()[:24]}
                continue
            if not reading:
                continue
            if "[DesyncWatch]" in line:
                if "rng streams advanced near tick " in line:
                    section = "Streams"
                elif "GlobalUuid draw sites and fact attachments near tick " in line:
                    section = "Events"
                else:
                    section = None
                if section:
                    if section in snapshot:
                        section = None
                    else:
                        snapshot[section] = {"From": int(snapshot["Tick"]) - 600, "Rows": []}
                continue
            if not section:
                continue
            match = TRACE.match(line)
            if not match:
                section = None
                continue
            t, entry = match.groups()
            t = int(t)
            if not snapshot[section]["From"] <= t <= snapshot["Tick"]:
                raise ValueError("legacy trace row outside selected potential window")
            rows = snapshot[section]["Rows"]
            if section == "Streams":
                for item in entry.split(","):
                    stream, value = item.split(":", 1)
                    rows.append(dict(Tick=t, Kind="rng", Key=stream, Value=value, Count=1))
            else:
                kind, value = entry.split(" ", 1)
                if kind == "draw":
                    rows.append(dict(Tick=t, Kind=kind, Key="GlobalUuid", Value="", Count=1))
                elif kind == "fact":
                    rows.append(dict(Tick=t, Kind=kind, Key=value, Value="", Count=1))
    if not selected or not all(snapshot.get(k, {}).get("Rows") for k in ("Streams", "Events")):
        raise ValueError("no complete legacy potential trace found for this selection")
    events = snapshot["Events"]
    if len(events["Rows"]) >= 700:
        events["From"] = events["Rows"][0]["Tick"] + 1
    streams = snapshot["Streams"]
    if len({r["Tick"] for r in streams["Rows"]}) >= 400:
        snapshot["Cutoff"] = streams["Rows"][-1]["Tick"]
    return selected


def load(path, tick=None):
    if path.suffix.lower() == ".txt":
        return legacy(path, tick)
    with path.open(encoding="utf-8-sig") as file:
        report = json.load(file)
    if report["Schema"] != 1:
        raise ValueError("unsupported incident schema")
    if tick is not None and tick != report["First"]["Tick"]:
        raise ValueError("report does not match --tick")
    return report


def compare_windows(snapshots, section, initial=None):
    """The snapshot tick may be incomplete. Rejoin its prefix and tail on escalation."""
    start = max(s[section]["From"] for s in snapshots)
    if initial:
        start = max(start, initial[0]["Tick"], *(s[section]["From"] for s in initial))
    stop = min(min(s.get("Cutoff", s["Tick"]), s["Tick"] - 1) for s in snapshots)
    print(f"  {section}: comparable ticks {start}..{stop}" if start <= stop
          else f"  {section}: no comparable ticks")
    if start > stop:
        return
    peers, orders = [], []
    for index, snapshot in enumerate(snapshots):
        counts, order = Counter(), defaultdict(list)
        rows = snapshot[section]["Rows"]
        if initial:
            rows = initial[index][section]["Rows"] + rows
        for r in rows:
            t, kind, name, value, n = (r[k] for k in ("Tick", "Kind", "Key", "Value", "Count"))
            if not (isinstance(n, int) and n > 0 and isinstance(t, int) and
                    all(isinstance(x, str) for x in (kind, name, value))):
                raise ValueError("invalid trace record")
            if not start <= t <= stop:
                continue
            counts[t, kind, name, value] += n
            # Capture seals the active run. Coalesce adjacent pieces, never A/B/A.
            runs = order[t]
            identity = (kind, name, value)
            if runs and runs[-1][:3] == identity:
                n += runs.pop()[3]
            runs.append((*identity, n))
        peers.append(counts)
        orders.append(order)
    keys = sorted(set().union(*peers))
    unequal = [k for k in keys if len({p[k] for p in peers}) > 1]
    if unequal:
        t = unequal[0][0]
        print(f"  Earliest observed {section} count/value difference: tick {t} "
              f"({snapshots[0]['Tick'] - t} ticks before {snapshots[0]['Stage']})")
        for k in unequal[:12]:
            tick, kind, name, value = k
            print(f"    {tick} {kind} {name} {value[:160]}: " + " / ".join(str(p[k]) for p in peers))
        if len(unequal) > 12:
            print(f"    ... {len(unequal)-12} more distinct differences")
    else:
        print(f"  No count or value differences in {section}.")
    changed_ticks = {k[0] for k in unequal}
    for tick in sorted(set().union(*orders) - changed_ticks):
        values = [o[tick] for o in orders]
        if any(v != values[0] for v in values):
            print(f"  First order-only difference in {section}: tick {tick}")
            break


def compare_roots(snapshots, field):
    per_peer = []
    if field == "Entities":
        orders = [[row.rsplit(" = ", 1)[0] for row in s[field]] for s in snapshots]
        for index, names in enumerate(zip(*orders)):
            if len(set(names)) > 1:
                print(f"  First entity sequence difference at index {index}: " + " / ".join(names))
                break
        else:
            if len(set(map(len, orders))) > 1:
                print("  Entity sequence lengths differ: " + " / ".join(str(len(o)) for o in orders))
    for snapshot in snapshots:
        roots = defaultdict(list)
        for row in snapshot[field]:
            name, value = row.rsplit(" = ", 1)
            if value.startswith("<ERR "):
                print(f"    Unavailable hash: {name}")
            roots[name].append(value)
        per_peer.append(roots)
    differences = []
    for name in sorted(set().union(*per_peer)):
        values = [sorted(p[name]) for p in per_peer]
        if any(v != values[0] for v in values):
            differences.append((name, values))
    print(f"  {field}: {len(differences)} differing recorded keys")
    for name, values in differences[:10]:
        print("    " + name + ": " + " / ".join(",".join(v[:3]) or "not recorded" for v in values))


def compare(reports):
    if len(reports) < 2:
        raise ValueError("provide a separate report from each of at least two peers")
    first = reports[0]
    for key in ("Schema", "Room", "Players", "Engine", "Module", "Version"):
        if any(r.get(key) != first.get(key) for r in reports):
            raise ValueError(f"{key} differs; these reports cannot be paired safely")
    if not first.get("Room"):
        raise ValueError("missing room identifier")
    if len(reports) > first["Players"]:
        raise ValueError("more reports than recorded players")
    if first["Schema"]:
        actors = [r["Actor"] for r in reports]
        if len(set(actors)) != len(actors):
            raise ValueError("duplicate actor; choose one report per player")
        print("Actor order: " + " / ".join(map(str, actors)))
    else:
        print("Legacy capture: counts in file order. Verify peer identity and truncation manually.")
    if len(reports) < first["Players"]:
        print("Partial group: some players are missing.")
    print("Detection ticks can be incomplete. The initial detection tick is compared only with aligned escalation.")
    for phase in ("First", "Serious"):
        snapshots = [r.get(phase) for r in reports]
        if not all(snapshots):
            if any(snapshots):
                print("Serious snapshot absent on at least one peer; skipping escalation.")
            break
        if len({(s["Tick"], s["Stage"]) for s in snapshots}) != 1:
            if phase == "First":
                raise ValueError("different initial detection ticks or stages; no automatic alignment")
            print("Escalation ticks differ; skipping escalation.")
            break
        print(f"{snapshots[0]['Stage']} at tick {snapshots[0]['Tick']}")
        for field in ("Area", "Compatibility", "Transition", "PeerHashes"):
            if any(s.get(field) != snapshots[0].get(field) for s in snapshots):
                print(f"  {field} differs between peers.")
        if any(s.get("Truncated") or s.get("Errors") for s in snapshots):
            print("  Incomplete snapshot: missing keys are not proof of missing game state.")
        initial = [r["First"] for r in reports] if phase == "Serious" else None
        for section in ("Streams", "Events"):
            compare_windows(snapshots, section, initial)
        if first["Schema"]:
            if all("Scenes" in s for s in snapshots):
                compare_roots(snapshots, "Scenes")
            for field in ("Player", "Entities", "Components"):
                if field != "Components" or snapshots[0]["Stage"] == "serious":
                    compare_roots(snapshots, field)
    print("Observed differences only. Local ticks are not sender ticks; samples are not draw totals.")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reports", type=Path, nargs="+")
    parser.add_argument("--tick", type=int, help="select one potential mismatch from legacy logs")
    args = parser.parse_args()
    try:
        compare([load(path, args.tick) for path in args.reports])
    except (OSError, ValueError, KeyError, TypeError, AttributeError, IndexError) as exc:
        parser.error(str(exc))

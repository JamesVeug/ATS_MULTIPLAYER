"""R-01: compares two games' settlement fingerprints (the mod's `settlement {detail: true}` tool, as JSON files).

    python compare_settlements.py host.json guest.json [label-a label-b]

Prints the parts that differ (the camera is each player's own and only listed), the buildings and actors that differ by
id, and exits 0 when the settlements match, 1 when they differ, 2 when either game is in no settlement.
"""
import json
import sys

OWN = {"camera"}
A, B = "host", "guest"


def load(path):
    with open(path, encoding="utf-8") as f:
        text = f.read().strip()
    return json.loads(text) if text and text != "null" else None


def by_id(a, b, name):
    a = a or {}
    b = b or {}
    only_a = sorted(set(a) - set(b))
    only_b = sorted(set(b) - set(a))
    changed = sorted(k for k in set(a) & set(b) if a[k] != b[k])
    lines = []
    if only_a:
        lines.append(f"  {name} only on the {A}: {', '.join(only_a[:20])}{' …' if len(only_a) > 20 else ''}")
    if only_b:
        lines.append(f"  {name} only on the {B}: {', '.join(only_b[:20])}{' …' if len(only_b) > 20 else ''}")
    if changed:
        lines.append(f"  {name} that differ: {', '.join(changed[:20])}{' …' if len(changed) > 20 else ''}")
    return lines


def main():
    global A, B
    if len(sys.argv) >= 5:
        A, B = sys.argv[3], sys.argv[4]
    host, guest = load(sys.argv[1]), load(sys.argv[2])
    if host is None or guest is None:
        print(f"{A}: " + ("in no settlement" if host is None else host["settlement"]))
        print(f"{B}: " + ("in no settlement" if guest is None else guest["settlement"]))
        return 2

    print(f"{A}:  {host['settlement']}  hash {host['hash']}  time {host['time']}  lastId {host['lastId']}  paused {host['paused']}")
    print(f"{B}: {guest['settlement']}  hash {guest['hash']}  time {guest['time']}  lastId {guest['lastId']}  paused {guest['paused']}")
    if host["settlement"] != guest["settlement"]:
        print("Different settlements.")
        return 1

    differ = []
    for name, part in host["parts"].items():
        other = guest["parts"].get(name)
        if other is None or other["hash"] != part["hash"]:
            mark = " (each player's own)" if name in OWN else ""
            counts = f"count {part['count']} / {other['count'] if other else '-'}"
            print(f"  part {name} differs{mark}: {counts}")
            if name not in OWN:
                differ.append(name)

    lines = by_id(host.get("buildings"), guest.get("buildings"), "buildings") + by_id(host.get("actors"), guest.get("actors"), "actors")
    for line in lines:
        print(line)

    if differ:
        print(f"{len(differ)} of {len(host['parts']) - len(OWN)} parts differ: {', '.join(differ)}")
        return 1

    print(f"Equal: all {len(host['parts']) - len(OWN)} parts match.")
    return 0


if __name__ == "__main__":
    sys.exit(main())

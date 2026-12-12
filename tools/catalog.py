"""Split, validate and pack localization tables. No game binaries are read here."""
import argparse
import base64
import hashlib
import json
import re
from pathlib import Path


def fingerprint(text):
    data = text.replace("\\n", "\n").encode("utf-8")
    return base64.b64encode(hashlib.sha256(data).digest()).decode("ascii")


def tsv(lines):
    return "".join("\t".join(row) + "\n" for row in lines)


def write(path, data):
    path.write_text(data, encoding="utf-8", newline="\n")


def read(path, columns):
    lines = path.read_text(encoding="utf-8-sig").splitlines()
    if not lines or lines[0].split("\t") != columns:
        raise ValueError(f"{path.name}: expected {columns}")
    for i, line in enumerate(lines[1:], 2):
        fields = line.split("\t")
        if len(fields) != len(columns):
            raise ValueError(f"{path.name}:{i}: wrong column count")
        yield fields


def constraints(en, ru):
    spec = layout(ru)
    if en == " collected" and ru == "":
        spec["empty"] = True
    if "{" in en:
        spec["slots"] = sorted(re.findall(r"\{\d+\}", en))
    spec["width_hint"] = max(12, len(ru) + max(2, len(ru) // 5))
    return spec


def layout(text):
    return {
        "left": len(text) - len(text.lstrip(" ")),
        "right": len(text) - len(text.rstrip(" ")),
        "breaks": text.count("\\n"),
        "tags": re.findall(r"<[^<>]*>", text),
    }


def split(source, folder, hooks):
    """Take a snapshot of immutable source columns and reviewed layout constraints."""
    groups = {}
    rows = {}
    for table, guid, uid, key, en, ru in read(source / "tables.tsv", ["table","guid","id","key","en","ru"]):
        if not re.fullmatch("[A-Za-z0-9_]+", table) or not re.fullmatch("[a-f0-9]{32}", guid):
            raise ValueError("Invalid table metadata")
        group = groups.setdefault(table, {"guid": guid, "entries": {}})
        if group["guid"] != guid or not uid.isdecimal() or key in group["entries"]:
            raise ValueError(f"Invalid or duplicate entry: {table}/{key}")
        group["entries"][key] = {"id": uid, "en": fingerprint(en), **constraints(en, ru)}
        rows.setdefault(table, []).append((key, en, ru))
    for kind, en, ru in read(source / "extra.tsv", ["type", "en", "ru"]):
        if kind not in ("code", "merge", "scene"):
            raise ValueError(f"Unknown type {kind}")
        entries = groups.setdefault(kind, {"entries": {}})["entries"]
        key = kind + "-" + fingerprint(en).replace("/", "_").replace("+", "-")[:10]
        if key in entries:
            raise ValueError(f"Duplicate entry: {kind}/{key}")
        entries[key] = {"en": fingerprint(en), **constraints(en, ru)}
        rows.setdefault(kind, []).append((key, en, ru))
    tokens = set()
    if hooks:
        for _, method, _, _, text in read(hooks, ["class", "method", "offset", "call", "original"]):
            if text and not (text == "(" and method == "UpdateActiveCooldown"):
                tokens.add(fingerprint(text))
    folder.mkdir(exist_ok=True, parents=True)
    if any(folder.iterdir()):
        raise ValueError("Import requires an empty directory")
    for name, lines in rows.items():
        write(folder / (name + ".tsv"), tsv([("key","en","ru")] + lines))
    lock = {"groups": groups, "tokens": sorted(tokens)}
    write(folder / "catalog.json", json.dumps(lock, indent=2) + "\n")


def validate(en, ru, spec, where):
    if not en or fingerprint(en) != spec["en"]:
        raise ValueError(where + ": English source changed")
    if (not ru.strip() and not spec.get("empty")) or (spec.get("empty") and ru != ""):
        raise ValueError(where + ": empty translation")
    if any(ord(c) < 32 for c in ru) or "\\" in ru.replace("\\n", ""):
        raise ValueError(where + ": bad escape or control character")
    if spec.get("slots", []) != sorted(re.findall(r"\{\d+\}", ru)):
        raise ValueError(where + ": placeholder mismatch")
    if re.search(r"[{}<>]", re.sub(r"\{\d+\}|</?size(?:=\d+%)?>", "", ru)):
        raise ValueError(where + ": invalid markup")
    for field, value in layout(ru).items():
        if value != spec[field]:
            raise ValueError(f"{where}: changed {field}")
    if len(ru) > spec["width_hint"]:
        print(f"Check width in the game: {where}")


def collect(folder):
    catalog = json.loads((folder / "catalog.json").read_text(encoding="utf-8"))
    groups = catalog["groups"]
    names = {f.stem for f in folder.glob("*.tsv")}
    if names != set(groups) or not names:
        raise ValueError(f"Unexpected or missing sections: {names ^ set(groups)}")
    ids, sources, tables, extra = set(), set(), [], []
    for name, group in groups.items():
        rows = list(read(folder / (name + ".tsv"), ["key","en","ru"]))
        if [row[0] for row in rows] != list(group["entries"]):
            raise ValueError(name + ": missing, reordered or duplicate key")
        for i, (key, en, ru) in enumerate(rows, 2):
            spec = group["entries"][key]
            validate(en, ru, spec, f"{name}.tsv:{i} ({key})")
            sources.add(spec["en"])
            if "guid" in group:
                if spec["id"] in ids:
                    raise ValueError("Duplicate Unity ID " + spec["id"])
                ids.add(spec["id"])
                tables.append((name, group["guid"], spec["id"], key, spec["en"], ru))
            else:
                extra.append((name, spec["en"], ru))
    if not set(catalog["tokens"]).issubset(sources):
        raise ValueError("Missing runtime token")
    data = {
        "tables.tsv": tsv([("table","guid","id","key","hash","ru")] + tables),
        "extra.tsv": tsv([("type","hash","ru")] + extra),
        "tokens": "".join(x + "\n" for x in catalog["tokens"]),
    }
    print(f"{len(tables)} table entries, {len(extra)} additional entries, {len(sources)} distinct keys")
    return data


def diff(old, new):
    def index(path):
        obj = json.loads((path / "catalog.json").read_text(encoding="utf-8"))
        return {(name, key): (entry.get("id"), group.get("guid"), entry["en"])
                for name, group in obj["groups"].items() for key, entry in group["entries"].items()}
    before, after = index(old), index(new)
    for k in sorted(set(before) | set(after)):
        if before.get(k) != after.get(k):
            status = "added" if k not in before else "removed" if k not in after else "changed"
            print(status, *k)


def main():
    parser = argparse.ArgumentParser()
    sub = parser.add_subparsers(dest="action", required=True)
    for action in ("split", "pack", "check", "diff"):
        cmd = sub.add_parser(action)
        cmd.add_argument("input", type=Path)
        if action != "check":
            cmd.add_argument("output", type=Path)
        if action == "split":
            cmd.add_argument("--hooks", type=Path)
    args = parser.parse_args()
    if args.action == "split":
        split(args.input, args.output, args.hooks)
    elif args.action == "diff":
        diff(args.input, args.output)
    else:
        data = collect(args.input)
        if args.action == "pack":
            args.output.mkdir(exist_ok=True, parents=True)
            for filename, contents in data.items():
                write(args.output / filename, contents)


if __name__ == "__main__":
    main()

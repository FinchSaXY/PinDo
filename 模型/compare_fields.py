"""End-to-end comparison on frozen groups, using the application's C# parser."""
from datetime import date, timedelta
from pathlib import Path
import json, re, subprocess, sys
from train_fields import FIELDS, ROOT, corpus, encode, norm
from urllib.parse import urlsplit

BASE = ROOT / "build/checks-current/round2"
TODAY = date(2026, 1, 5)


def expected(row):
    # Independent normalisation. A partial date is interpreted in 2026, as in
    # the initial benchmark. Do not reward scheduling through a weekday conflict.
    token = row["date"].replace(" ", "")
    day = None
    if token:
        m = re.fullmatch(r"(?:(\d{4})年)?(?:(\d+)月|本月)?(\d+)[日号]", token)
        if m:
            day = date(int(m[1] or TODAY.year), int(m[2] or TODAY.month), int(m[3]))
        elif re.fullmatch("本周[一二三四五六日]", token):
            day = TODAY + timedelta(days="一二三四五六日".index(token[-1]))
    conflict = False
    if day:
        tail = row["text"].split(row["date"], 1)[1]
        dow = re.match(r" *\( *(?:本|下)?(?:星期|周)([一二三四五六日天])", tail)
        conflict = bool(dow and day.weekday() != "一二三四五六日".index(dow[1].replace("天","日")))
    clock = ""
    token = row["time"].replace(" ", "").replace("两","2")
    m = re.fullmatch(r"(凌晨|上[午]|下午|早上?|中午|晚上?)?(\d+)(?:[:时点](\d+))?[时点分]?", token)
    if day and m:
        h = int(m[2])
        if m[1] in ("下午","晚","晚上") and h < 12:
            h += 12
        if m[1] == "中午" and h < 6:
            h += 12
        clock = f"{h:02d}:{int(m[3] or '0'):02d}"
    return [row["title"],day.isoformat() if day else "",clock,row["place"]], conflict


def score(rows, exe, label):
    stdin = "".join(r["text"] + "\n" for r in rows)
    lines = subprocess.check_output([exe],input=stdin.encode()).decode("utf-8-sig").splitlines()
    assert len(lines) == len(rows)
    raw = [0]*4
    hits = [0]*4
    totals = [0]*4
    valid = [0]*4
    no_place = 0
    conflicts = 0
    all_raw = 0
    for line, row in zip(lines, rows):
        output = line.split("\t")
        gold, conflict = expected(row)
        conflicts += conflict
        no_place += not output[3] and not gold[3]
        all_raw += output[4:8] == [row[k] for k in FIELDS]
        for i, key in enumerate(FIELDS):
            raw[i] += bool(row[key]) and row[key] == output[4+i]
            totals[i] += bool(row[key])
            if gold[i] and not (i in (1,2) and conflict):
                valid[i] += 1
                hits[i] += gold[i] == output[i]
        if label == "dev" and (gold[0] != output[0] or gold[3] != output[3]):
            print("dev", row["org"], [(k, gold[j],output[j]) for j,k in ((0,"title"),(3,"place")) if output[j]!=gold[j]])
    print(label, len(rows), Path(exe).name, "raw", raw, "/", totals, "all",all_raw,
          "application", hits, "/",valid,"blank",no_place,"/",len(rows)-totals[3],"conflict", conflicts)


def site(url):
    host = urlsplit(url).hostname.split(".")
    return ".".join(host[-3:] if host[-2] in ("edu","gov","com","org","ac") else host[-2:])


def independent(rows):
    samples = []
    orgs = {r["org"] for r in rows}
    hosts = {site(r["url"]) for r in rows}
    texts = {r["text"] for r in rows}
    urls = set()
    for line in (ROOT/"模型/独立评测/notifications.jsonl").read_text(encoding="utf-8-sig").splitlines():
        r = json.loads(line)
        for key in (*FIELDS, "text"):
            r[key] = norm(r[key])
        encode(r)
        assert r["org"] not in orgs and site(r["url"]) not in hosts, r["org"]
        assert r["text"] not in texts and r["url"].split("#")[0] not in urls
        texts.add(r["text"])
        urls.add(r["url"].split("#")[0])
        samples.append(r)
    return samples


if __name__ == "__main__":
    rows = corpus()
    groups = {"dev":[r for r in rows if r["split"] == "dev"]}
    if "--test" in sys.argv:
        test = [r for r in rows if r["split"] == "test"]
        groups["previous"] = [r for r in test if r["collection"] not in ("office2","events2")]
        groups["new"] = [r for r in test if r not in groups["previous"]]
        groups["combined"] = test
    if "--independent" in sys.argv:
        groups["independent"] = independent(rows)
    for k, samples in groups.items():
        for exe in (BASE/"old.exe", BASE/"new.exe"):
            if exe.exists():
                score(samples,exe,k)

"""Train the small, character-level BIO extractor. No network or personal files.
Python 3.10+, python-crfsuite==0.9.11. Run in any directory.
"""
import argparse
import base64
import collections
import gzip
import hashlib
import json
import random
import re
import struct
import sys
import tempfile
import unicodedata
from pathlib import Path
from urllib.parse import urlparse

ROOT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "build/checks-current/field-training"))
import pycrfsuite

FIELDS = ("title", "date", "time", "place")
TAGS = ["O"] + [p + f for f in FIELDS for p in ("B", "I")]
SCALE = 2048
DIR = ROOT / "模型/fields"
OUT = ROOT / "源码/NoticeWeights.cs"
SEED = 260612


def norm(value):
    return re.sub(r"\s+", " ", unicodedata.normalize("NFKC", value)).strip()


def corpus():
    seen_url, seen_text, rows = set(), set(), []
    for file in sorted(DIR.glob("*.jsonl")):
        for line in file.read_text(encoding="utf-8-sig").splitlines():
            if not line.strip():
                continue
            raw = json.loads(line)
            item = {k: norm(v) if k in FIELDS or k == "text" else v for k, v in raw.items()}
            address = item["url"].split("#")[0]
            host = urlparse(address).hostname
            assert address.startswith(("https://", "http://")) and host and item["org"]
            assert item["kind"] in ("condensed", "excerpt") and item["title"]
            assert address not in seen_url and item["text"] not in seen_text, address
            assert not any(ord(c) > 65535 for c in item["text"])
            seen_url.add(address)
            seen_text.add(item["text"])
            item["domain"] = ".".join(host.split(".")[-(3 if host.endswith((".edu.cn", ".gov.cn", ".org.cn", ".com.cn")) else 2):])
            item["collection"] = file.stem
            encode(item)
            rows.append(item)
    # Connected components keep each institution and site on one side of the split.
    groups = []
    for item in rows:
        keys = {item["domain"], item["org"]}
        touched = [g for g in groups if keys & g]
        for g in touched:
            groups.remove(g)
            keys.update(g)
        groups.append(keys)
    for item in rows:
        group = next(g for g in groups if item["domain"] in g)
        key = min(k for k in group if "." in k)
        bucket = int(hashlib.sha256(key.encode()).hexdigest()[:8], 16) % 10
        if key in ("pku.edu.cn", "whu.edu.cn"):
            bucket = 0
        elif key in ("ecnu.edu.cn", "sjtu.edu.cn", "tsinghua.edu.cn", "fudan.edu.cn", "zju.edu.cn"):
            bucket = 6
        item["split"] = "test" if bucket < 2 else "dev" if bucket == 2 else "train"
    return rows


def encode(r):
    y = ["O"] * len(r["text"])
    for f in FIELDS:
        s = r[f]
        if s:
            assert r["text"].count(s) == 1, (r["url"], s, r["text"])
            i = r["text"].index(s)
            assert set(y[i:i+len(s)]) == {"O"}, r["url"]
            y[i:i+len(s)] = ["B"+f]+["I"+f]*(len(s)-1)
    return y


def shape(c):
    if c == "0":
        return "D"
    if c == "a":
        return "L"
    if c in "零〇一二三四五六七八九十两":
        return "N"
    if c in "年月日号时点分周上下早晚午半天":
        return c
    if "\u4e00" <= c <= "\u9fff":
        return "H"
    return c


def features(text):
    # Keys contain no space/colon: CRFsuite's dump must round-trip verbatim.
    a = "^^^" + re.sub("[A-Za-z]", "a", re.sub("[0-9]", "0", text)).replace(" ", "_").replace(":", "：") + "$$$"
    b = "".join(map(shape, a))
    seq = []
    for j in range(3, len(a)-3):
        f = ["bias"]
        for t, s in (("w", a), ("s", b)):
            for d in range(1, 4):
                for start in range(-2 if d < 3 else -3, 3 if d == 1 else 2 if d == 2 else 1):
                    f.append(t+str(d)+str(start+3)+s[j+start:j+start+d])
        seq.append(f)
    return seq


def variants(rows):
    """Augment only training rows. Swap entire slots: never label arbitrary input with rules."""
    rng = random.Random(SEED)
    pools = {k: sorted({r[k] for r in rows if r[k] and len(r[k]) <= 24}) for k in FIELDS}
    pools["date"] += "今天 明天 后天 本周五 下周三 下周一 周四 星期五 2027/3/19 2027-04-07 4月3日".split()*6
    pools["time"] += "上午十点 下午两点半 早上8点半 上午9点20分 下午3点15分 13:00 9:30 14:00 晚上七点 中午12点 16时30分".split()*4
    pools["place"] += ["东楼三层204室", "教学楼A座503", "第一会议室", "创新中心B205", "南校区大礼堂", "一号楼302教室", "行政楼2楼311室"]*2
    for r in rows:
        if rng.random() < .95:
            x = dict(r)
            for k in ("place", "time", "date"):
                if not r[k]:
                    continue
                replacement = rng.choice(pools[k])
                if replacement not in x["text"]:
                    x["text"] = x["text"].replace(r[k], replacement, 1)
                    x[k] = replacement
            try:
                encode(x)
            except AssertionError:
                continue
            yield x

    # Message-length perturbations for shorthand and non-event tasks.
    examples = [
        "各位同事,定于{date}{time}在{place}召开{title},请准时参加。",
        "定于{date}{time},在{place}进行{title}。", "{date}{time}到{place}参加{title}",
        "通知:我院拟于{date} {time}举办{title},地点为{place}。",
        "请于{date}{time}到{place}{title}", "{date}{time}在{place}举行{title}",
        "现定于{date} {time}开展我院{title}", "我们将于{date}{time}开展{title}。",
        "{date}{time}开展全校{title},请大家提前入场。", "各位好,我校将于{date} {time}开展{title}。",
        "兹定于{date} {time}开展本年度{title},地点:{place}", "请于{date}{time}前{title}。",
        "主题:{title} 时间:{date} {time} 地点:{place}", "{title}定于{date}{time}在{place}举行。",
        "{title} {date} {time} {place}", "{date} {time} {place} {title}",
        "大家好,{date}{time}在{place}开{title},请相互转告。", "{date}{time}{title}",
        "提醒一下,{date}{time}{title}。", "{date}前{title}", "{date}{title}", "{title}",
        "地点:{place} 时间:{date} {time} 主题:{title}", "会议名称:{title} 会议地点:{place} 会议时间:{date}{time}",
    ]
    extras = ["技术交流会", "教学工作研讨会", "工作例会", "培训交流活动", "志愿服务专题培训",
              "学术报告会", "学习分享会", "年终总结会", "学生干部培训“经验与实践”",
              "新生教育“开学第一课”", "业务学习会", "项目推进会", "专题培训班", "安全教育讲座"]
    for j in range(216):
        pattern = examples[j % len(examples)]
        x = {k: rng.choice(pools[k]) if "{"+k+"}" in pattern else "" for k in FIELDS}
        if any(w in pattern for w in ("开展", "召开", "举行", "参加", "进行", "举办", "开{title}")):
            x["title"] = (rng.choice(["", "", "", "2025年", "2027年度"]) + rng.choice(extras))
        x["text"] = pattern.format(**x)
        try:
            encode(x)
        except AssertionError:
            continue
        yield x

    # Inverted word order, venue-first errands, terse notices and trailing
    # instructions. These are *not* counted as additional public notices.
    more = [
        "请相关人员凭证到{place}{title},截止时间为{date}。",
        "请于{date}{time}前往{place}{title}。", "请到{place}{title},办理时间:{date} {time}。",
        "{date}{time}在{place}举行{title}。", "{date}{time}在{place}开展{title},请按时参加。",
        "现定于{date} {time}在{place}进行{title},讨论有关事项。", "单位计划于{date}{time}开展{title}。",
        "{title}从{date}开始,地点在{place}。", "{title}将于{date} {time}在{place}举办。",
        "{title}定于{date}{time}举行,请大家提前到场。", "请大家于{date}{time}到{place}参加{title}。",
        "{date}{time}到{place}参加{title},请准时到场。", "{date} {time}在{place}举行{title}",
        "本次{title}安排在{date}{time},会场设在{place}。",
        "通知各部门:{date}{time}在{place}进行{title}。欢迎参加。", "请各位于{date}{time}开展{title}",
    ]
    verbs = ["领取证书", "领取图书", "提交纸质申请表", "领取材料", "办理报到手续", "提交相关材料", "归还图书"]
    for j in range(144):
        pattern = more[j % len(more)]
        x = {k: rng.choice(pools[k]) if "{"+k+"}" in pattern else "" for k in FIELDS}
        x["title"] = rng.choice(verbs if j % len(more) < 3 else extras + pools["title"])
        x["text"] = pattern.format(**x)
        try:
            encode(x)
        except AssertionError:
            continue
        yield x

    # Short informal imperatives have very different endings from bulletin prose.
    short = ["{date}{time}在{place}{title}", "大家{date} {time}到{place}{title}。",
             "{date}在{place}{title}", "请{date}{time}在{place}{title},别迟到。",
             "{date}{time}在{place}举办{title}。", "{title}将于{date}{time}在{place}举行。",
             "{date}{time}在{place}举行{title}。", "{date}{time}在{place}开{title}",
             "{title}截止时间为{date} {time}。", "定于{date}{time}开展{title}",
             "请{date}{time}前{title}", "请于{date}{time}{title}"]
    places = ["北楼102教室","405","612室","东校区操场","食堂门口","图书馆","南门","中心广场","科技楼A206"]
    for j in range(120):
        k = j % len(short)
        pattern = short[k]
        x = {key: rng.choice(pools[key]) if "{"+key+"}" in pattern else "" for key in FIELDS}
        if x["place"] and j % 5 < 3:
            x["place"] = rng.choice(places)
        if k < 4:
            x["title"] = rng.choice(["集合", "碰面", "见面", "开会", "签到", "报到", "开小组会", "交表", "取证", "开例会"])
        elif k in (4, 5, 6, 7, 9):
            x["title"] = rng.choice(["校友沙龙","科学素养讲堂","迎新晚会","读书沙龙","研究计划答辩","教学成果展","技术培训","交流活动","课题组会","月度例会"])
        else:
            x["title"] = rng.choice(["报名", "资料提交", "缴费", "项目申报", "提交教学方案", "完成网上申报"])
        x["text"] = pattern.format(**x)
        try:
            encode(x)
        except AssertionError:
            continue
        yield x


def recombine(rows):
    """Change subjects independently of the source institution's phrasing.

    Only splice annotated spans in training examples. Keep action and event
    titles separate, so a filing deadline does not turn into a meeting.
    """
    rng = random.Random(SEED + 1)
    def action(s):
        return bool(re.search(r"交|报送|报到|报名|领取|申报|办理|提交|填写|注册|交回|缴费|汇总|审核|填报|完成|归还|选课", s))
    subjects = [[r["title"] for r in rows if action(r["title"]) == flag] for flag in (False, True)]
    locations = [r["place"] for r in rows if r["place"]]
    for row in rows:
        for j in range(2):
            r = dict(row)
            for key in ("title", "place"):
                if not r[key] or (key == "place" and not j):
                    continue
                pool = locations if key == "place" else subjects[action(r[key])]
                replacement = rng.choice(pool)
                r["text"] = r["text"].replace(r[key], replacement, 1)
                r[key] = replacement
            if r["text"] != row["text"]:
                try:
                    encode(r)
                except AssertionError:
                    continue
                yield r
    # Long subjects, split fields, and partial message selections.
    patterns = (
        "关于举办{title}的通知 时间:{date}{time} 地点:{place}",
        "各位老师,{title}时间:{date} {time},地点:{place}。",
        "定于{date}在{place}举行{title},请于{time}准时到场。",
        "{title}安排如下:一、时间 {date}{time} 二、地点 {place}",
        "学校拟于{date}举办{title}。开场时间为{time},地点{place}。",
        "{date}{time},{title}将在{place}召开。",
        "经研究,决定举行{title}。时间:{date} {time};地点:{place}。",
        "{title} {date}{time},会场:{place}",
        "{date}{time}前{title},纸质版送至{place}。",
        "请各单位于{date}{time}前{title}。",
        "{date} {time}起,请到{place}{title}。",
        "请于{date}{time}前{title},逾期不再受理。",
    )
    for j in range(168):
        n = j % len(patterns)
        row = rng.choice(rows)
        title = rng.choice(subjects[n >= 8])
        if n < 8 and j % 7 == 0:
            title += "(第" + str(rng.randrange(1, 10)) + "期)"
        r = dict(title=title, date=row["date"] or "下周二", time=row["time"] or "上午9点",
                 place=rng.choice(locations) if "{place}" in patterns[n] else "")
        r["text"] = patterns[n].format(**r)
        try:
            encode(r)
        except AssertionError:
            continue
        yield r


def train(trainset, path):
    trainer = pycrfsuite.Trainer(verbose=False)
    trainer.select("lbfgs", "crf1d")
    aug = list(variants(trainset)) + list(recombine(trainset))
    for r in trainset*3 + aug:
        trainer.append(features(r["text"]), encode(r))
    trainer.set_params({"c1": .075, "c2": .06, "max_iterations": 95,
                        "feature.possible_transitions": True, "feature.minfreq": 1.0})
    trainer.train(str(path))
    return len(aug)


def package(tagger):
    info = tagger.info()
    state = collections.defaultdict(lambda: [0]*len(TAGS))
    for (feature, tag), w in info.state_features.items():
        state[feature][TAGS.index(tag)] = round(w*SCALE)
    # Import the frozen, quantized B-date / I-date emissions for this release.
    for line in (ROOT / '模型/date-extra.tsv').read_text(encoding='utf-8').splitlines():
        key, begin, inside = line.split('\t')
        state[key][3:5] = [int(begin), int(inside)]
        if not any(state[key]):
            del state[key]
    trans = [round(info.transitions.get((a,b),0)*SCALE) for a in TAGS for b in TAGS]
    data = bytearray(struct.pack("<i81h", len(state), *trans))
    for k, v in sorted(state.items()):
        raw = k.encode("utf-8")
        data.extend(struct.pack("B",len(raw))+raw+struct.pack("<9h",*v))
    blob = base64.b64encode(gzip.compress(bytes(data),mtime=0)).decode()
    src = "// PinDo 0.5.6 date model. See 模型/README.md. Do not edit the weights.\nnamespace DeskCard\n{\n    internal static partial class NoticeFieldModel\n    {\n        private const string Encoded =\n"
    src += " +\n".join('            "'+blob[i:i+112]+'"' for i in range(0,len(blob),112))
    src += ";\n    }\n}\n"
    return src, len(state), len(data)


def decode(text, tags):
    fields = {k: [] for k in FIELDS}
    for j, y in enumerate(tags):
        if y == "O":
            continue
        k = y[1:]
        if y[0] == "B" or j == 0 or tags[j-1][1:] != k:
            fields[k].append(text[j])
        else:
            fields[k][-1] += text[j]
    return {k: "|".join(vals) for k, vals in fields.items()}


def evaluate(tagger, rows, debug=False):
    counts = collections.Counter()
    for r in rows:
        pred = decode(r["text"], tagger.tag(features(r["text"])))
        missing = []
        for k in FIELDS:
            counts[k+"total"] += bool(r[k])
            counts[k+"pred"] += bool(pred[k])
            if pred[k] == r[k]:
                counts[k+"hit"] += bool(r[k])
            else:
                missing.append((k, r[k], pred[k]))
        if not missing:
            counts["all"] += 1
        elif debug:
            print(r["org"], missing)
    return counts


def run():
    cli = argparse.ArgumentParser()
    cli.add_argument("--test", action="store_true", help="report locked evaluation split")
    cli.add_argument("--check", action="store_true", help="retrain and compare the embedded model")
    cli.add_argument("--export", type=Path, help="export validation examples for the Windows offline checker")
    args = cli.parse_args()
    rows = corpus()
    by = {s: [r for r in rows if r["split"]==s] for s in ("train","dev","test")}
    print({k:len(v) for k,v in by.items()}, collections.Counter(r["kind"] for r in rows))
    with tempfile.TemporaryDirectory() as folder:
        path = Path(folder) / "fields.crfsuite"
        added = train(by["train"], path)
        tagger = pycrfsuite.Tagger()
        tagger.open(str(path))
        source, size, bytecount = package(tagger)
        print("augmented", added, "features", size, "bytes", bytecount)
        if args.check:
            assert OUT.read_text(encoding="utf-8") == source, "embedded weights differ"
        else:
            OUT.write_text(source, encoding="utf-8")
        print("The following floating-point scores and TSV describe the base CRF before date adaptation.")
        for split in ("dev","test") if args.test else ("dev",):
            print(split, dict(evaluate(tagger, by[split], split=="dev")))
        if args.export:
            with args.export.open("w", encoding="utf-8") as f:
                for r in rows:
                    if r["split"]=="test" and not args.test:
                        continue
                    pred = decode(r["text"], tagger.tag(features(r["text"])))
                    print(r["split"], r["text"], *(r[k] for k in FIELDS), *(pred[k] for k in FIELDS), file=f, sep="\t")
        tagger.close()


if __name__ == "__main__":
    run()

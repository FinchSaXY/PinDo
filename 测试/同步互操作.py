import argparse
import base64
import copy
from hashlib import sha256
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
import json
import os
from pathlib import Path
import subprocess
import tempfile
from threading import Thread
from xml.etree import ElementTree
from xml.sax.saxutils import escape


TEST_DIR = Path(__file__).resolve().parent
PROJECT = TEST_DIR.parent
FOLDER = "/dav/DeskCardSync-v1/"
AUTHORIZATION = "Basic " + base64.b64encode(b"sync@example.invalid:fake-app-password").decode("ascii")
WINDOWS = "10000000-0000-0000-0000-000000000000"
ANDROID = "20000000-0000-0000-0000-000000000000"
SECOND_PC = "80000000-0000-0000-0000-000000000000"
PARENT = "30000000-0000-0000-0000-000000000000"
CHILD = "40000000-0000-0000-0000-000000000000"
MOBILE_TASK = "50000000-0000-0000-0000-000000000000"


class WebDav(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def log_message(self, *_args):
        pass

    def reply(self, status, content=b"", **headers):
        self.send_response(status)
        self.send_header("Content-Length", str(len(content)))
        self.send_header("Connection", "close")
        self.close_connection = True
        for name, value in headers.items():
            self.send_header(name, value)
        self.end_headers()
        if content:
            self.wfile.write(content)

    def authorized(self):
        if self.headers.get("Authorization") == AUTHORIZATION:
            return True
        self.reply(401)
        return False

    def body(self):
        return self.rfile.read(int(self.headers.get("Content-Length", "0")))

    def do_PROPFIND(self):
        request = self.body()
        if not self.authorized():
            return
        if self.path != FOLDER or self.headers.get("Depth") != "1":
            self.reply(400)
            return
        if not self.server.folder_exists:
            self.reply(404)
            return
        poll = getattr(self.server, "poll", None)
        if poll:
            poll.advance(request)
        entries = []
        for path, document in self.server.documents.items():
            props = poll.properties(path) if poll else f"<d:getetag>{escape(self.etag(document))}</d:getetag>"
            entries.append(f"<d:response><d:href>{escape(path)}</d:href><d:propstat>"
                           f"<d:prop>{props}</d:prop>"
                           "<d:status>HTTP/1.1 200 OK</d:status></d:propstat></d:response>")
        listing = '<d:multistatus xmlns:d="DAV:">' + "".join(entries) + "</d:multistatus>"
        self.reply(207, listing.encode("utf-8"))

    def do_MKCOL(self):
        if not self.authorized():
            return
        if self.path.rstrip("/") != FOLDER.rstrip("/"):
            self.reply(404)
            return
        if self.server.folder_exists:
            self.reply(405)
            return
        self.server.folder_exists = True
        self.reply(201)

    def do_GET(self):
        if not self.authorized():
            return
        document = self.server.documents.get(self.path)
        poll = getattr(self.server, "poll", None)
        if document is None:
            self.reply(404)
        elif poll:
            poll.downloads[-1].append(self.path)
            self.reply(200, document, **{"Last-Modified": poll.modified[self.path]})
        else:
            self.reply(200, document, ETag=self.etag(document))

    def do_PUT(self):
        document = self.body()
        if not self.authorized():
            return
        if (not self.server.folder_exists or self.headers.get("If-Match") is not None
                or self.path not in {FOLDER + device + ".json" for device in (WINDOWS, ANDROID, SECOND_PC)}):
            self.reply(400)
            return
        json.loads(document)
        self.server.documents[self.path] = document
        self.server.writes.append(self.path)
        self.reply(201, ETag=self.etag(document))

    @staticmethod
    def etag(document):
        return '"' + sha256(document).hexdigest() + '"'


class MetadataPoll:
    """Serve either no ETags or Nutstore-style bare ETags only with DAV:allprop."""
    changed = FOLDER + ANDROID + ".json"
    revisions = [(1, "first")] * 5 + [(2, "other"), (3, "longer"), (3, "longer")]

    def __init__(self, tagged):
        self.tagged = tagged
        self.allprop = []
        devices = (WINDOWS, ANDROID, SECOND_PC, "90000000-0000-0000-0000-000000000000")
        self.documents = {FOLDER + device + ".json": b'{"version":1,"records":{}}' for device in devices}
        self.modified = dict.fromkeys(self.documents, "Tue, 15 Dec 2026 10:00:00 GMT")
        self.downloads = []

    def advance(self, request):
        root = ElementTree.fromstring(request)
        self.allprop.append(root.tag == "{DAV:}propfind" and [p.tag for p in root] == ["{DAV:}allprop"])
        self.requested = {prop.tag for prop in root.findall("{DAV:}prop/*")}
        revision, title = self.revisions[len(self.downloads)]
        self.downloads.append([])
        # With ETags the first edit keeps both mtime and byte length unchanged.
        # Without them the first edit changes mtime, the second only byte length.
        if not self.tagged and revision >= 2:
            self.modified[self.changed] = "Tue, 15 Dec 2026 10:00:01 GMT"
        version = {"writer": ANDROID, "clock": {ANDROID: revision}, "value": {"BoardTitle": title}}
        self.documents[self.changed] = json.dumps({"version": 1, "records": {"colors": [version]}}).encode()
        if revision == 1:
            self.documents[FOLDER + WINDOWS + ".json"] = self.documents[self.changed]

    def properties(self, path):
        values = {"getlastmodified": self.modified[path], "getcontentlength": len(self.documents[path])}
        if self.tagged and self.allprop[-1]:
            values["getetag"] = sha256(self.documents[path]).hexdigest()
        return "".join(f"<d:{key}>{value}</d:{key}>" for key, value in values.items()
                       if self.allprop[-1] or "{DAV:}" + key in self.requested)


def test_polling(client, name, base, dav, restart, tagged):
    poll = MetadataPoll(tagged)
    dav.poll = poll
    dav.documents = poll.documents
    dav.folder_exists = True
    dav.writes = []
    # Pause beyond the fallback TTL after the first pull, then simulate rapid edits.
    mode = "restart" if restart else "resident"
    args = [*client, base, WINDOWS, str(len(poll.revisions)), mode, "7" if tagged else "0"]
    name += f" ({mode}, {'bare ETag, 7h' if tagged else 'no ETag'})"
    result = subprocess.run(args, stdout=subprocess.PIPE, check=True, timeout=30)
    assert poll.allprop == [True] * len(poll.revisions), f"{name} expected DAV:allprop every round"
    titles = [json.loads(line)["colors"]["BoardTitle"] for line in result.stdout.splitlines()]
    assert titles == [title for _, title in poll.revisions], f"{name} stale snapshots: {titles}"
    counts = [len(paths) for paths in poll.downloads]
    # After a peer edit the server's own file is behind the merged state. Without
    # a successful PUT a restarted client must recheck it, even if its size is unchanged.
    expected = [4, 0, 0, 0, 0, 1, 2, 1] if restart else [4, 0, 0, 0, 0, 1, 1, 0]
    assert counts == expected, f"{name} GETs per poll: {counts}"
    assert set(poll.downloads[0]) == set(poll.documents)
    assert poll.downloads[5] == [poll.changed]
    assert set(poll.downloads[6]) == ({poll.changed, FOLDER + WINDOWS + ".json"} if restart else {poll.changed})
    if restart:
        assert poll.downloads[7] == [FOLDER + WINDOWS + ".json"]
    assert not dav.writes
    print(f"PASS {name} GETs per poll: {counts}")


def test_exchange(windows, android, base, temporary_dir, dav):
    request_file = temporary_dir / "input.json"
    response_file = temporary_dir / "output.json"

    def exchange(client, device, local, checkpoint=None, resolve=None):
        request = {"local": local, "baseline": checkpoint and checkpoint["snapshot"],
                   "document": checkpoint and checkpoint["document"]}
        if resolve is not None:
            request["resolve"] = resolve
        request_file.write_text(json.dumps(request, ensure_ascii=False), encoding="utf-8")
        previous_writes = len(dav.writes)
        subprocess.run([*client, "exchange", base, device, str(request_file), str(response_file)], check=True, timeout=30)
        result = json.loads(response_file.read_text(encoding="utf-8"))
        expected = [FOLDER + device + ".json"] if result["needsPublish"] else []
        assert dav.writes[previous_writes:] == expected, "A client may publish only its own device file"
        return result

    empty = {"tasks": [], "colors": {}, "statuses": {}}
    child = {"Id": CHILD, "Title": "子任务", "FutureField": {"list": ["保留", None, 3]}, "Steps": []}
    parent = {"Id": PARENT, "Title": "项目", "Priority": 2, "Steps": [child],
              "Category": 1, "CategoryFeedback": -1,
              "CompletionNote": "2026-12-15 跟进",
              "Reviews": [{"Date": "2026-12-15", "Title": "项目", "Before": "待开始",
                           "After": "进行中", "Signature": "test-signature", "Added": False,
                           "State": 0, "Append": "2026-12-15 跟进"}]}
    initial = {"tasks": [parent], "colors": {"PersonalName": "资料"}, "statuses": {}}
    win_first = exchange(windows, WINDOWS, initial)
    android_first = exchange(android, ANDROID, empty)
    assert android_first["snapshot"] == initial and android_first["conflicts"] == 0

    mobile_local = copy.deepcopy(android_first["snapshot"])
    # Corrections travel with the task, retaining the complete millisecond value.
    custom = "b" * 32
    mobile_local["colors"]["Categories"] = [{"Id": custom, "Name": "编辑部", "Hex": "#FAEADB"}]
    mobile_local["tasks"][0].update(CategoryId=custom, CategoryFeedback=1810000000123)
    mobile_local["tasks"].append({"Id": MOBILE_TASK, "Title": "安卓新增", "Steps": [], "CategoryFeedback": -1})
    mobile_local["statuses"] = {"Statuses": [{"Id": "todo", "Name": "准备", "Kind": 0, "Hex": "#AABBCC"}]}
    android_added = exchange(android, ANDROID, mobile_local, android_first)
    win_merged = exchange(windows, WINDOWS, win_first["snapshot"], win_first)
    assert win_merged["snapshot"] == mobile_local and win_merged["conflicts"] == 0

    windows_local = copy.deepcopy(win_merged["snapshot"])
    windows_local["tasks"][0]["Steps"].clear()
    win_deleted = exchange(windows, WINDOWS, windows_local, win_merged)
    assert win_deleted["snapshot"]["tasks"][0]["Steps"] == []

    android_local = copy.deepcopy(android_added["snapshot"])
    android_local["tasks"][0]["Steps"][0]["Title"] = "手机端并发修改"
    android_conflict = exchange(android, ANDROID, android_local, android_added)
    assert android_conflict["conflicts"] == 1
    assert android_conflict["snapshot"] == android_local
    assert sorted(version["value"] is None for version in android_conflict["document"]["records"][f"task:{CHILD}"]) == [False, True]

    win_conflict = exchange(windows, WINDOWS, win_deleted["snapshot"], win_deleted)
    assert win_conflict["conflicts"] == 1 and win_conflict["snapshot"] == android_local
    resolution = {"key": f"task:{CHILD}", "writer": WINDOWS}
    resolved = exchange(windows, WINDOWS, win_conflict["snapshot"], win_conflict, resolution)
    assert resolved["conflicts"] == 0 and resolved["snapshot"] == windows_local
    android_resolved = exchange(android, ANDROID, android_conflict["snapshot"], android_conflict)
    assert android_resolved["conflicts"] == 0 and android_resolved["snapshot"] == windows_local
    final = exchange(windows, WINDOWS, resolved["snapshot"], resolved)
    assert not final["needsPublish"] and final["snapshot"] == android_resolved["snapshot"]

    # Independent additions in the same list do not disagree about the order
    # of any shared tasks. Both new titles must arrive without a conflict prompt.
    on_windows = copy.deepcopy(final["snapshot"])
    on_android = copy.deepcopy(android_resolved["snapshot"])
    on_windows["tasks"].append({"Id": "60000000-0000-0000-0000-000000000000", "Title": "电脑独立添加", "Steps": []})
    on_android["tasks"].append({"Id": "70000000-0000-0000-0000-000000000000", "Title": "手机独立添加", "Steps": []})
    posted = exchange(windows, WINDOWS, on_windows, final)
    merged = exchange(android, ANDROID, on_android, android_resolved)
    converged = exchange(windows, WINDOWS, posted["snapshot"], posted)
    assert merged["conflicts"] == converged["conflicts"] == 0
    assert merged["snapshot"] == converged["snapshot"]
    assert {"电脑独立添加", "手机独立添加"} <= {task["Title"] for task in merged["snapshot"]["tasks"]}

    # Upgrade an existing v1 folder, open it on a fresh PC and propagate
    # edits from the phone, including an explicit unpin and reset to 50%.
    migrated = copy.deepcopy(converged["snapshot"])
    migrated["colors"].update(BoardTitle="测试看板", BackgroundTransparency=77,
                              BoardColor="#FAE1E5", PinnedCategories=["work"])
    published = exchange(windows, WINDOWS, migrated, converged)
    received = exchange(windows, SECOND_PC, empty)
    phone = exchange(android, ANDROID, merged["snapshot"], merged)
    assert received["snapshot"] == phone["snapshot"] == migrated
    changed = copy.deepcopy(phone["snapshot"])
    changed["colors"].update(BoardTitle="新的看板", BoardColor="#DDEADB", BackgroundTransparency=50)
    del changed["colors"]["PinnedCategories"]
    mobile = exchange(android, ANDROID, changed, phone)
    pc1 = exchange(windows, WINDOWS, migrated, published)
    pc2 = exchange(windows, SECOND_PC, migrated, received)
    assert pc1["snapshot"] == pc2["snapshot"] == changed
    again = exchange(android, ANDROID, changed, mobile)
    assert all(s["conflicts"] == 0 for s in (published, received, phone, mobile, pc1, pc2, again))
    assert not again["needsPublish"] and again["snapshot"] == changed
    assert again["snapshot"]["tasks"][0]["CategoryFeedback"] == 1810000000123
    assert again["snapshot"]["tasks"][0]["CategoryId"] == custom
    print("PASS custom categories, manual correction time and automatic feedback flags")
    print("PASS two PCs and Android share title, category settings, pins, background and opacity")


def main():
    android_home = Path(os.environ.get("ProgramFiles(x86)", "C:/Program Files (x86)")) / "Android"
    sdk = Path(os.environ.get("ANDROID_HOME") or os.environ.get("ANDROID_SDK_ROOT") or android_home / "android-sdk")
    local_jdks = sorted((android_home / "openjdk").glob("jdk-17*"), reverse=True)
    gson_jars = sorted(sdk.glob("cmdline-tools/*/lib/external/com/google/code/gson/gson/*/gson-*.jar"), reverse=True)
    parser = argparse.ArgumentParser(description="运行 Windows 同步回归测试和安卓双向 WebDAV 互操作测试。")
    parser.add_argument("--framework", type=Path, default=Path(os.environ.get("WINDIR", "C:/Windows")) /
                        "Microsoft.NET/Framework64/v4.0.30319")
    parser.add_argument("--java", type=Path, default=os.environ.get("JAVA_HOME") or next(iter(local_jdks), None))
    parser.add_argument("--gson", type=Path, default=next(iter(gson_jars), None))
    args = parser.parse_args()
    if args.java is None or args.gson is None:
        parser.error("请指定 --java <JDK 17 安装目录> 和 --gson <Gson JAR 文件>。")

    with tempfile.TemporaryDirectory(prefix="deskcard-sync-test-") as temporary:
        temporary_dir = Path(temporary)
        exe = temporary_dir / "DeskSyncTests.exe"
        polling_exe = temporary_dir / "DeskSyncPolling.exe"
        for output in (exe, polling_exe):
            subprocess.run([str(args.framework / "csc.exe"), "/nologo", "/langversion:5", "/codepage:65001",
                            f"/out:{output}", f"/r:{args.framework / 'System.Web.Extensions.dll'}",
                            str(PROJECT / "源码/DeskSync.cs"), str(TEST_DIR / (output.stem + ".cs"))], check=True)
        subprocess.run([str(exe)], check=True)

        java_bin = args.java / "bin"
        android_sources = PROJECT / "安卓/src/com/deskcard/mobile"
        subprocess.run([str(java_bin / "javac.exe"), "--release", "8", "-encoding", "UTF-8",
                        "-classpath", str(args.gson), "-d", str(temporary_dir),
                        str(android_sources / "DriveSync.java"), str(android_sources / "TaskData.java"),
                        str(TEST_DIR / "DeskSyncInterop.java"), str(TEST_DIR / "DeskSyncPolling.java")], check=True)
        classpath = os.pathsep.join((str(temporary_dir), str(args.gson)))
        java = [str(java_bin / "java.exe"), "-cp", classpath]

        with ThreadingHTTPServer(("127.0.0.1", 0), WebDav) as dav:
            dav.folder_exists = False
            dav.documents = {}
            dav.writes = []
            server = Thread(target=dav.serve_forever, daemon=True)
            server.start()
            try:
                base = f"http://127.0.0.1:{dav.server_port}/dav/"
                test_exchange([str(exe)], [*java, "com.deskcard.mobile.DeskSyncInterop"], base, temporary_dir, dav)
                for tagged in (False, True):
                    for restart in (False, True):
                        test_polling([str(polling_exe)], "Windows", base, dav, restart, tagged)
                        test_polling([*java, "com.deskcard.mobile.DeskSyncPolling"], "Android", base, dav, restart, tagged)
            finally:
                dav.shutdown()
                server.join()
    print("PASS bidirectional C# / Java WebDAV sync, concurrent edit and deletion, and resolution")


if __name__ == "__main__":
    main()

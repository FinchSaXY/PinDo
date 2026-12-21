import subprocess
import sys
import tempfile
from pathlib import Path
from 同步互操作 import WebDav, ThreadingHTTPServer, Thread


class RetryDav(WebDav):
    def do_PUT(self):
        if self.server.offline:
            self.body()
            self.server.offline = False
            self.reply(503)
        else:
            super().do_PUT()


with tempfile.TemporaryDirectory(prefix="deskcard-wpf-test-") as folder:
    with ThreadingHTTPServer(("127.0.0.1", 0), RetryDav) as dav:
        dav.folder_exists = False
        dav.offline = True
        dav.documents = {}
        dav.writes = []
        server = Thread(target=dav.serve_forever, daemon=True)
        server.start()
        try:
            base = f"http://127.0.0.1:{dav.server_port}/dav/"
            subprocess.run([str(Path(sys.argv[1]).resolve()), folder, base, *sys.argv[2:]], check=True, timeout=45)
        finally:
            dav.shutdown()
            server.join()

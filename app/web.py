"""חיוג מאתרים: תוסף קטן ל-Chrome ול-Edge, ששולח את המספר לתוכנה. הכול בתוך המחשב, בלי האינטרנט."""
import logging
import os
import shutil
import socket
import threading
from http.server import BaseHTTPRequestHandler, HTTPServer

log = logging.getLogger("BTPhone")
PORT = 47815
ORIGIN = "chrome-extension://kcopbcdnmfjcgneookebhaejicglhcne"      # המזהה נקבע לפי key שב-manifest.json
SOURCE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "web")
FOLDER = "תוסף לדפדפן"


class Server(HTTPServer):
    """on_event("hello") כשהתוסף הותקן, on_event("dial", מספר) כשלחצו עליו."""
    allow_reuse_address = False         # שתוכנה אחרת לא תוכל להתיישב על אותה כתובת

    def __init__(self, on_event):
        self.on_event = on_event
        super().__init__(("127.0.0.1", PORT), Handler)

    def server_bind(self):
        self.socket.setsockopt(socket.SOL_SOCKET, socket.SO_EXCLUSIVEADDRUSE, 1)
        self.socket.bind(self.server_address)       # בלי החיפוש של שם המחשב, שיכול להתעכב
        self.server_name, self.server_port = self.server_address

    def handle_error(self, request, client_address):
        log.info("web: connection dropped")


class Handler(BaseHTTPRequestHandler):
    timeout = 3

    def do_POST(self):
        # הדפדפן עצמו כותב מי פנה, ואתר לא יכול לזייף את זה. לכן רק התוסף שלנו יכול לחייג
        ok = self.headers.get("Origin") == ORIGIN and self.headers.get("Host") == f"127.0.0.1:{PORT}"
        size = self.headers.get("Content-Length", "0")
        size = int(size) if size.isdecimal() else 1 << 30
        text = self.rfile.read(size).decode("utf-8", "replace") if size <= 1000 else ""      # גם כשמסרבים: אחרת החיבור נקטע לפני התשובה
        if not ok or size > 200 or self.path not in ("/hello", "/dial"):
            self.close_connection = True
            self.send_response(403)
            self.send_header("Content-Length", "0")
            self.end_headers()
            return
        self.server.on_event(self.path[1:], text)
        self.send_response(200)
        self.send_header("Content-Length", "0")
        self.end_headers()

    def log_message(self, *args):
        pass


def listen(on_event):
    """מתחיל להקשיב. מחזיר None אם אי אפשר."""
    try:
        s = Server(on_event)
    except OSError as exc:
        log.warning("web: %s", exc)
        return None
    threading.Thread(target=s.serve_forever, daemon=True).start()
    return s


def close(server):
    if server:
        server.shutdown()
        server.server_close()


def put_files(home):
    """מעתיק את התוסף לתיקייה שהדפדפן טוען ממנה, ומחזיר אותה."""
    d = os.path.join(home, FOLDER)
    os.makedirs(d, exist_ok=True)
    for f in os.listdir(SOURCE):
        shutil.copyfile(os.path.join(SOURCE, f), os.path.join(d, f))
    return d


def refresh(home):
    """אחרי עדכון של התוכנה: מחדש את הקבצים, רק אם התוסף כבר בשימוש."""
    if os.path.exists(os.path.join(home, FOLDER, "manifest.json")):
        try:
            put_files(home)
        except OSError as exc:
            log.warning("web files: %s", exc)


def remove(home):
    d = os.path.join(home, FOLDER)
    for f in os.listdir(SOURCE):
        try:
            os.remove(os.path.join(d, f))
        except OSError:
            pass
    try:
        os.rmdir(d)
    except OSError:
        pass

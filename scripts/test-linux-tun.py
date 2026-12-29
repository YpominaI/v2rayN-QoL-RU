"""Exercise the installed Linux cores in an empty network namespace."""
import http.server
import json
from pathlib import Path
import socket
import struct
import subprocess
import tempfile
import threading
import time
import urllib.request


class Fixture(http.server.BaseHTTPRequestHandler):
    def do_GET(self):
        self.send_response(204)
        self.end_headers()


def dns(server):
    while True:
        question, peer = server.recvfrom(512)
        answer = question[:2] + bytes.fromhex("81800001000100000000") + question[12:]
        server.sendto(answer + bytes.fromhex("c00c000100010000000a0004c0000211"), peer)


def ip(*args):
    subprocess.run(["ip", *args], check=True)


def check(url, host):
    with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(url, timeout=5) as response:
        assert response.status == 204
    with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as client:
        client.settimeout(5)
        for i in range(5):
            query = struct.pack("!6H", i, 256, 1, 0, 0, 0) + b"\x03qol\x04test\x00\x00\x01\x00\x01"
            client.connect((host, 53))
            client.send(query)
            reply = client.recv(512)
            assert reply[:2] == query[:2] and reply[12:-16] == query[12:]
            assert reply[-4:] == socket.inet_aton("192.0.2.17")
    print("HTTP 204 and five UDP DNS replies:", host)


def run():
    if socket.if_nameindex() != [(1, "lo")]:
        raise RuntimeError("Run only inside a fresh unshare --net namespace")
    ip("link", "set", "lo", "up")
    local = "127.0.0.1"
    httpd = http.server.HTTPServer((local, 19091), Fixture)
    threading.Thread(target=httpd.serve_forever, daemon=True).start()
    udp = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
    udp.bind((local, 19092))
    threading.Thread(target=dns, args=(udp,), daemon=True).start()
    xray = {
        "inbounds": [{"listen": local, "port": 10808, "protocol": "socks", "settings": {"udp": True}}],
        "outbounds": [{"tag": tag, "protocol": "freedom", "settings": {"redirect": f"{local}:{port}"}}
                      for tag, port in [("web", 19091), ("dns", 19092)]],
        "routing": {"rules": [{"type": "field", "network": "udp", "outboundTag": "dns"}]},
    }
    sing = {
        "inbounds": [{"type": "tun", "interface_name": "qoltest", "address": ["172.19.0.1/30"],
                      "stack": "gvisor", "auto_route": False}],
        "outbounds": [{"type": "socks", "server": local, "server_port": 10808, "version": "5"}],
    }
    programs = []
    with tempfile.TemporaryDirectory() as work:
        try:
            for name, config in [("xray/xray", xray), ("sing_box/sing-box", sing)]:
                path = Path(work) / (Path(name).name + ".json")
                path.write_text(json.dumps(config))
                programs.append(subprocess.Popen(["/opt/v2rayn-qol-ru/bin/" + name, "run", "-c", path], cwd=work))
            for _ in range(150):
                if any(p.poll() is not None for p in programs):
                    raise RuntimeError("Core stopped during startup")
                if "qoltest" in dict(socket.if_nameindex()).values():
                    try:
                        with socket.create_connection((local, 10808), timeout=1):
                            break
                    except OSError:
                        pass
                time.sleep(.1)
            else:
                raise TimeoutError("Missing TUN or SOCKS listener")
            ip("route", "add", "198.51.100.1/32", "dev", "qoltest")
            check("http://198.51.100.1/", "198.51.100.1")
        finally:
            for p in reversed(programs):
                p.terminate()
                p.wait(timeout=10)


if __name__ == "__main__":
    run()

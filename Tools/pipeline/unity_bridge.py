"""Unity MCP bridge 直连（绕过 MCP 客户端）。

Unity 编辑器里的 MCP 插件在 127.0.0.1:6400 起了一个 TCP bridge：
  连上 → 服务端先发一行 "WELCOME UNITY-MCP 1 FRAMING=1\n"
  之后双向都用「8 字节大端长度 + UTF-8 JSON」的帧。
命令信封 = {"type": <命令名>, "params": {...}}

用法：
  python unity_bridge.py '{"type":"manage_editor","params":{"action":"play"}}'
  python unity_bridge.py --ping
  python unity_bridge.py --file cmd.json
"""
import argparse
import json
import socket
import struct
import sys

HOST = "127.0.0.1"
PORT = 6400
TIMEOUT = 120


def _frame(text):
    b = text.encode("utf-8")
    return struct.pack(">Q", len(b)) + b


def _recv_exact(sock, n):
    data = b""
    while len(data) < n:
        chunk = sock.recv(n - len(data))
        if not chunk:
            raise EOFError("bridge closed")
        data += chunk
    return data


def _read_line(sock):
    buf = b""
    while not buf.endswith(b"\n"):
        c = sock.recv(1)
        if not c:
            raise EOFError("bridge closed during welcome")
        buf += c
    return buf.decode("utf-8", "replace").strip()


def send_command(cmd, host=HOST, port=PORT, timeout=TIMEOUT, verbose=True):
    """发一条命令，返回解析后的响应 dict（或原始字符串）。"""
    payload = cmd if isinstance(cmd, str) else json.dumps(cmd, ensure_ascii=False)
    sock = socket.create_connection((host, port), timeout=10)
    try:
        sock.settimeout(timeout)
        welcome = _read_line(sock)
        if verbose:
            print("[bridge] " + welcome, file=sys.stderr)
        sock.sendall(_frame(payload))
        n = struct.unpack(">Q", _recv_exact(sock, 8))[0]
        raw = _recv_exact(sock, n).decode("utf-8")
    finally:
        sock.close()
    try:
        return json.loads(raw)
    except ValueError:
        return raw


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("command", nargs="?", help="命令 JSON 字符串")
    ap.add_argument("--file", help="从文件读命令 JSON")
    ap.add_argument("--ping", action="store_true")
    ap.add_argument("--port", type=int, default=PORT)
    ap.add_argument("--timeout", type=float, default=TIMEOUT)
    a = ap.parse_args()

    if a.ping:
        print(send_command("ping", port=a.port))
        return

    if a.file:
        cmd = open(a.file, encoding="utf-8").read()
    elif a.command:
        cmd = a.command
    else:
        ap.error("需要 command 或 --file 或 --ping")

    print(json.dumps(send_command(cmd, port=a.port, timeout=a.timeout),
                     ensure_ascii=False, indent=1))


if __name__ == "__main__":
    main()

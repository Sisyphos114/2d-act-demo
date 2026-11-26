#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""Unity MCP 直连诊断通道（stdio）。

用途：当 WorkBuddy 当前会话没有注册 `mcp__unityMCP__*` 工具时，
      直接用 ~/.workbuddy/mcp.json 里同一个命令启动 mcp-for-unity，
      通过 MCP over stdio 调用 Unity 编辑器里的工具，不需要关闭编辑器，
      也不烧任何出片额度。

链路：本脚本 --stdio--> mcpforunityserver v10.2.0 --TCP 127.0.0.1:6400--> Unity Editor
      （Unity 侧包 com.coplaydev.unity-mcp v10.2.0，Window > MCP for Unity 里 Bridge 需 Running）

这不是长期方案：真正方便的做法是在 WorkBuddy 的「自定义连接器」里信任并启用
`unityMCP`，然后**新开一个会话**（MCP 工具在会话启动时注册，不会热更新）。
本脚本只用于临时调用 / 排障。

用法：
  python Tools/pipeline/unity_mcp.py --list
  python Tools/pipeline/unity_mcp.py --call execute_code --args ^
      "{\"action\":\"execute\",\"code\":\"return UnityEditor.EditorApplication.isPlaying;\",\"compiler\":\"codedom\"}"
  python Tools/pipeline/unity_mcp.py --menu "Tools/奶蛙/实机冒烟验收"
  python Tools/pipeline/unity_mcp.py --code "return UnityEngine.Application.unityVersion;"
"""
import argparse
import json
import queue
import subprocess
import sys
import threading
import time

UV = r"C:/Users/16225/.local/bin/uv.exe"
CMD = [UV, "tool", "run", "--from", "mcpforunityserver",
       "mcp-for-unity", "--transport", "stdio"]


class McpClient(object):
    def __init__(self, timeout=90):
        self.p = subprocess.Popen(
            CMD, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
            stderr=subprocess.PIPE, text=True, encoding="utf-8",
            errors="replace", bufsize=1)
        self.q = queue.Queue()
        self.errs = []
        self.timeout = timeout
        self._id = 0
        threading.Thread(target=self._read_out, daemon=True).start()
        threading.Thread(target=self._read_err, daemon=True).start()

    def _read_out(self):
        for line in self.p.stdout:
            self.q.put(("OUT", line.rstrip()))
        self.q.put(("EOF", ""))

    def _read_err(self):
        for line in self.p.stderr:
            self.errs.append(line.rstrip())

    def _send(self, obj):
        self.p.stdin.write(json.dumps(obj, ensure_ascii=False) + "\n")
        self.p.stdin.flush()

    def request(self, method, params, timeout=None):
        self._id += 1
        rid = self._id
        self._send({"jsonrpc": "2.0", "id": rid, "method": method, "params": params})
        end = time.time() + (timeout or self.timeout)
        while time.time() < end:
            try:
                kind, line = self.q.get(timeout=0.5)
            except queue.Empty:
                if self.p.poll() is not None:
                    raise RuntimeError("MCP server 已退出：" + " | ".join(self.errs[-5:]))
                continue
            if kind == "EOF":
                raise RuntimeError("MCP server 关闭了 stdout：" + " | ".join(self.errs[-5:]))
            if kind != "OUT" or not line.strip():
                continue
            try:
                msg = json.loads(line)
            except ValueError:
                continue
            if msg.get("id") == rid:
                if "error" in msg:
                    raise RuntimeError("MCP error: " + json.dumps(msg["error"], ensure_ascii=False))
                return msg.get("result", {})
        raise TimeoutError("等待 %s 响应超时" % method)

    def init(self):
        r = self.request("initialize", {
            "protocolVersion": "2024-11-05", "capabilities": {},
            "clientInfo": {"name": "workbuddy-direct", "version": "1.0"}})
        self._send({"jsonrpc": "2.0", "method": "notifications/initialized", "params": {}})
        return r

    def tools(self):
        return self.request("tools/list", {}).get("tools", [])

    def call(self, name, arguments, timeout=None):
        return self.request("tools/call", {"name": name, "arguments": arguments}, timeout)

    def close(self):
        try:
            self.p.terminate()
        except Exception:
            pass


def pretty(result):
    parts = []
    for item in result.get("content", []):
        if item.get("type") == "text":
            parts.append(item.get("text", ""))
        else:
            parts.append(json.dumps(item, ensure_ascii=False))
    return "\n".join(parts) if parts else json.dumps(result, ensure_ascii=False)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--list", action="store_true", help="列出 Unity MCP 可用工具")
    ap.add_argument("--schema", default="", help="打印某个工具的 inputSchema")
    ap.add_argument("--call", default="", help="调用的工具名")
    ap.add_argument("--args", default="{}", help="tools/call 的 arguments（JSON 字符串）")
    ap.add_argument("--code", default="", help="快捷：execute_code 的 C# 代码（返回字符串）")
    ap.add_argument("--menu", default="", help="快捷：execute_menu_item 的菜单路径")
    ap.add_argument("--timeout", type=int, default=90)
    a = ap.parse_args()

    c = McpClient(a.timeout)
    try:
        info = c.init()
        print("SERVER:", info.get("serverInfo"), "protocol=", info.get("protocolVersion"))
        if a.list or a.schema:
            tools = c.tools()
            print("TOOLS:", len(tools))
            for t in tools:
                if a.schema and t.get("name") != a.schema:
                    continue
                print(" -", t.get("name"), "|", (t.get("description") or "").split("\n")[0][:90])
                if a.schema:
                    print(json.dumps(t.get("inputSchema", {}), ensure_ascii=False, indent=2))
            return

        if a.code:
            args = {"action": "execute", "code": a.code, "compiler": "codedom"}
            print(pretty(c.call("execute_code", args, a.timeout)))
            return
        if a.menu:
            args = {"menu_path": a.menu}
            print(pretty(c.call("execute_menu_item", args, a.timeout)))
            return
        if a.call:
            print(pretty(c.call(a.call, json.loads(a.args), a.timeout)))
            return
        ap.print_help()
    finally:
        c.close()


if __name__ == "__main__":
    main()

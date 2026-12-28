# -*- coding: utf-8 -*-
"""
Agent A 批处理：按 jobs 逐条「豆包生成 → 抽帧 → 写 status」。

设计要点（这几条都是踩过坑换来的）：
  * 断点续跑：status.json 已 ready/integrated 的直接跳过，不重复烧额度
  * 额度中断：任一条返回 quota，立刻整体停机并写 _QUOTA_STOP.json，后面的不再尝试
  * 单条失败隔离：一条崩了不影响其他条，但会记进 status.json 的 attempts
  * 幂等：重复跑同一批不会产生重复产物

用法：
    python Tools/pipeline/batch.py --jobs Tools/pipeline/jobs.goblin.json
    python Tools/pipeline/batch.py --jobs ... --only Walk,Attack
    python Tools/pipeline/batch.py --jobs ... --dry-run
"""
import argparse
import json
import os
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import chroma

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
INBOX = os.path.join(ROOT, "Enemy", "_inbox")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox")
PY = sys.executable
AUDIT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "clip_audit.py")
GEN = os.path.join(INBOX, "_gen_ai.py")  # AI 创作入口 —— 只烧每日免费视频额度，不动 7 天总额度池
GEN_CHAT = os.path.join(INBOX, "_gen.py")  # 对话入口（更多技能 → 视频生成），参数与 _gen_ai 完全兼容
RECOVER = os.path.join(INBOX, "_slime_recover.py")  # 出片成功但直链没取到时，从会话页捞回视频（零额度）
EXTRACT = os.path.join(ROOT, "Tools", "pipeline", "extract.py")
DEFAULTS = json.load(open(os.path.join(ROOT, "Tools", "pipeline", "spec_defaults.json"),
                          encoding="utf-8"))
POLICY_PATH = os.path.join(ROOT, "Tools", "pipeline", "quota_policy.json")


def load_policy():
    try:
        return json.load(open(POLICY_PATH, encoding="utf-8"))
    except Exception:
        return {"dailyCap": 2, "stopOnPaidGate": True}


def append_quota_log(generated, blocked, ok, fail):
    """记录每晚真实消耗，用来校准 dailyCap（省得靠猜）。"""
    policy = load_policy()
    log_rel = policy.get("logFile", "Enemy/_outbox/_quota_log.json")
    path = os.path.join(ROOT, *log_rel.split("/"))
    data = {"days": []}
    if os.path.exists(path):
        try:
            data = json.load(open(path, encoding="utf-8"))
        except Exception:
            pass
    today = time.strftime("%Y-%m-%d")
    days = data.get("days", [])
    prev = next((d for d in days if d.get("date") == today), None)
    if prev:
        # 同一天可能跑多轮（夜间 + 白天补跑），必须累加，不能覆盖
        prev["generated"] = int(prev.get("generated", 0)) + generated
        prev["blockedByPaidGate"] = bool(prev.get("blockedByPaidGate")) or bool(blocked)
        prev["ok"] = list(prev.get("ok", [])) + list(ok)
        prev["fail"] = list(prev.get("fail", [])) + list(fail)
        prev["cap"] = policy.get("dailyCap")
        prev["at"] = now()
        entry = prev
        generated = prev["generated"]
        blocked = prev["blockedByPaidGate"]
    else:
        entry = {
            "date": today,
            "generated": generated,
            "blockedByPaidGate": blocked,
            "cap": policy.get("dailyCap"),
            "ok": ok,
            "fail": fail,
            "at": now(),
        }
        days.append(entry)
    data["days"] = sorted(days, key=lambda d: d["date"])[-30:]
    os.makedirs(os.path.dirname(path), exist_ok=True)
    json.dump(data, open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=1)

    print(f"\n[quota] 今日实际生成 {generated} 条 / 上限 {policy.get('dailyCap')} /"
          f" 付费闸门={'触发' if blocked else '未触发'}")
    if not blocked and generated >= policy.get("dailyCap", 0):
        print("[quota] ⚠️ 上限打满且额度闸门没触发 —— 说明还有余量，"
              f"可以把 {os.path.relpath(POLICY_PATH, ROOT)} 的 dailyCap 上调 2")


def now():
    return time.strftime("%Y-%m-%d %H:%M:%S")


def load_status(p):
    if os.path.exists(p):
        try:
            return json.load(open(p, encoding="utf-8"))
        except Exception:
            pass
    return {"state": "pending", "attempts": []}


def save_status(p, d):
    os.makedirs(os.path.dirname(p), exist_ok=True)
    d["updated"] = now()
    json.dump(d, open(p, "w", encoding="utf-8"), ensure_ascii=False, indent=1)


def run(cmd, timeout=900):
    """跑子进程，返回 (code, out)。超时不算崩溃，算失败。"""
    print("  $ " + " ".join(os.path.basename(c) if i == 0 else c
                            for i, c in enumerate(cmd)), flush=True)
    try:
        r = subprocess.run(cmd, capture_output=True, text=True,
                           encoding="utf-8", errors="replace", timeout=timeout)
        tail = "\n".join((r.stdout or "").strip().split("\n")[-12:])
        if tail:
            print(tail, flush=True)
        return r.returncode, (r.stdout or "") + (r.stderr or "")
    except subprocess.TimeoutExpired:
        print("  !! 子进程超时", flush=True)
        return 124, "timeout"


def ensure_browser(wait=45):
    """
    在**本进程内**拉起 Chrome。

    为什么不能单独调 ensure_chrome.py：
      沙箱/宿主会在一条命令结束时回收其进程树，单独拉起的 Chrome 活不过那条命令。
      所以必须在「同一条命令」里既拉起又使用 —— 把拉起放在 batch 进程里最稳。
    """
    try:
        import ensure_chrome as ec
    except Exception as e:
        print(f"[batch] 载入 ensure_chrome 失败（跳过自启）：{e}")
        return True

    if ec.port_up():
        print("[batch] Chrome 调试端口已就绪")
        return True

    chrome = ec.find_chrome()
    if not chrome:
        print("[batch] ❌ 找不到 chrome.exe，无法自启")
        return False

    cmd = ec.build_cmd(chrome, False)
    print("[batch] 拉起 Chrome：\n  " + " ".join(cmd), flush=True)
    try:
        subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                         creationflags=0x00000008 | 0x00000200, close_fds=True)
    except Exception as e:
        print(f"[batch] ❌ 拉起失败：{e}")
        return False

    for i in range(wait):
        time.sleep(1)
        if ec.port_up():
            print(f"[batch] Chrome 就绪（{i+1}s）")
            return True
    print(f"[batch] ❌ 等了 {wait}s 端口仍未就绪（profile 可能被占用）")
    return False


def lint_prompt(prompt_path, action):
    """
    生成前校验 prompt 有没有强制约束段（prompt_rules.json 是唯一真源）。

    尤其是受击类（Hurt / Stagger / Death）：必须写「绝对不能出现任何攻击特效」。
    豆包最爱在受击上自发加打击光效/血滴/碎片，加了绿幕就脏、切出来的帧全废，
    等于一条免费额度打水漂 —— 所以宁可判失败也不许发。
    """
    try:
        import lint_prompts as lp
    except Exception as e:
        print(f"  [warn] 载入 lint_prompts 失败，跳过校验：{e}")
        return True
    try:
        reqs = lp.required_for(action.lower(), lp.load_rules())
        if not reqs:
            return True
        txt = open(prompt_path, encoding="utf-8").read()
    except Exception as e:
        print(f"  ❌ prompt 读不到：{prompt_path} ({e})")
        return False
    miss = lp.missing(txt, reqs)
    if miss:
        print(f"  ❌ prompt 缺强制段 {miss}：{prompt_path}")
        print("     修法：python Tools/pipeline/lint_prompts.py --fix")
        return False
    print(f"  ✅ prompt 合规（{len(txt)} 字，含 {len(reqs)} 段强制约束）")
    return True


def prepare_prompt(path, kind, outdir):
    """
    把 prompt 里的幕色占位符 {screen}/{color} 渲染成实际幕色，写到 _rendered/<名>.<幕>.txt。

    为什么不在原文件上直接改：同一份 prompt 可能被不同幕色的角色复用（绿幕哥布林 / 蓝幕兽人），
    写死一种幕色就会让另一边投喂出"背景色自相矛盾"的 prompt，模型会自由发挥背景。
    """
    txt = open(path, encoding="utf-8").read()
    rendered = chroma.render_prompt(txt, kind)
    name = os.path.splitext(os.path.basename(path))[0]
    os.makedirs(outdir, exist_ok=True)
    out = os.path.join(outdir, f"{name}.{kind}.txt")
    with open(out, "w", encoding="utf-8") as f:
        f.write(rendered)

    # 反向体检：prompt 里写死的幕色跟本条 job 的幕色对不上，模型会收到互相矛盾的背景指令
    word = chroma.SPEC[kind]["colorWord"]
    other = chroma.SPEC["blue" if kind == "green" else "green"]
    if other["label"] in rendered or f"{other['colorWord']}空余" in rendered:
        print(f"  [warn] prompt 写死了{other['label']}，但本条走{chroma.SPEC[kind]['label']}：{path}")
        print(f"     修法：把“{other['label']}背景 / {other['colorWord']}空余”"
              f"改成“{{screen}}背景 / {{color}}空余”占位符（别动“绿皮”这类肤色描述）")
    print(f"  幕色 {chroma.SPEC[kind]['label']}：{word}背景 → {out}")
    return out


def job_chroma(j):
    """job 显式指定 > 角色定档（锁幕/主色推荐）> 默认绿幕。"""
    if j.get("chroma"):
        return chroma.resolve(j["chroma"]), "job 指定"
    k, why = chroma.chroma_for(j.get("char", ""))
    return k, why


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--jobs", required=True)
    ap.add_argument("--only", default="", help="只跑这些动作，逗号分隔")
    ap.add_argument("--max", type=int, default=None,
                    help="本轮最多新生成几条；默认取 quota_policy.json 的 dailyCap")
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--entry", default="ai", choices=["ai", "chat"],
                    help="ai = AI 创作入口(_gen_ai.py，默认)；chat = 对话入口(_gen.py)。"
                         "某些账号在 AI 创作下只回文本/根本不进队列，这时切 chat")
    ap.add_argument("--audit", action="store_true",
                    help="抽帧后跑 clip_audit.py，判 fail 就不标 ready（机甲这类硬表面角色必开）")
    ap.add_argument("--paid-credits", action="store_true",
                    help="显式解禁：用户已授权消耗豆包积分时，遇付费确认允许点继续（默认绝不点确认）")
    a = ap.parse_args()
    global GEN
    if a.entry == "chat":
        GEN = GEN_CHAT
        print("[batch] 入口 = 对话入口 _gen.py（AI 创作入口对本账号不进队列时的退路）")

    policy = load_policy()
    max_gen = a.max if a.max is not None else int(policy.get("dailyCap", 2))
    print(f"[batch] 本轮新生成上限 {max_gen}（来源："
          f"{'命令行 --max' if a.max is not None else 'quota_policy.json dailyCap'}）")

    if not a.dry_run and not ensure_browser():
        print("[batch] 浏览器不可用，本轮不生成，只做后续切片/装配")
        return 3

    jobs = json.load(open(a.jobs, encoding="utf-8"))
    only = [s.strip() for s in a.only.split(",") if s.strip()]
    if only:
        jobs = [j for j in jobs if j["action"] in only]

    quota_stop = os.path.join(OUTBOX, "_QUOTA_STOP.json")
    if os.path.exists(quota_stop):
        prev = json.load(open(quota_stop, encoding="utf-8"))
        # 兼容两种字段名：batch 自己写的是 at，手工/Agent 写的曾用 stopped_at
        at = str(prev.get("at") or prev.get("stopped_at") or "")[:10]
        today = time.strftime("%Y-%m-%d")
        reason = str(prev.get("reason", ""))
        plan_block = "套餐权限" in reason
        if at == today:
            if plan_block:
                print(f"!! 今天已因套餐权限停机（体验套餐不可用于创作）：\n   {quota_stop}\n"
                      f"   当天不再重试；绝不代点任何升级/订阅按钮")
            else:
                print(f"!! 今天已因额度耗尽停机于 {prev.get('at')}，"
                      f"额度 0 点才刷新，先别重试：\n   {quota_stop}")
            return 2
        if plan_block:
            # 2026-11-13 实测证伪：11-12 21:54 sisyphos 回「当前免费体验套餐不可用于创作使用」，
            # 当时判成「套餐权限＝永久闸门、跨天不解除」。实际 0 点刷新后 11-13 11:16 提交
            # 正常进队列并出片。→ 那句文案是「当日免费创作额度用尽」的表现，会随日历刷新。
            # 但只自动清一次：若今天仍回同一句，下面的 quota 分支会立刻把标记写回来。
            print(f"— 昨天的『套餐权限』标记跨天，11-13 实测 0 点刷新会解除："
                  f"自动清一次并试跑一条（若仍回同句会立即重新停机）")
            try:
                os.remove(quota_stop)
            except OSError:
                pass
            else:
                print(f"   已清 {quota_stop}")
        else:
            # 跨天了 = 额度已刷新，自动清掉停机标记，不要让人/Agent 手动删
            print(f"— 清掉过期的额度停机标记（{at} → 今天 {today}，额度已刷新）")
            try:
                os.remove(quota_stop)
            except OSError:
                pass

    ok, skip, fail = [], [], []
    generated, blocked = 0, False
    for j in jobs:
        char, act = j["char"], j["action"]
        spec_dir = os.path.join(OUTBOX, char, act)
        st_path = os.path.join(spec_dir, "status.json")
        st = load_status(st_path)

        if st.get("state") in ("ready", "integrated"):
            print(f"— 跳过 {char}/{act}（已 {st['state']}）")
            skip.append(f"{char}/{act}")
            continue

        print(f"\n=== {char}/{act} （第 {len(st['attempts'])+1} 次尝试）", flush=True)
        mp4 = os.path.join(INBOX, char, f"{act}.mp4")
        sec = j.get("sec", DEFAULTS["video"]["seconds"])
        cols = j.get("cols", DEFAULTS["extract"]["cols"])
        frames = j.get("frames", DEFAULTS["extract"]["targetFrames"])

        kind, why = job_chroma(j)
        role = j.get("char", "")
        rec, rec_why = chroma.chroma_for(role)
        if chroma.is_locked(role):
            # 锁幕是"一致性优先于质量"的有意取舍，不要再喊换幕——那会让人以为配错了。
            note = (f"🔒 已开拍角色锁 {chroma.SPEC[kind]['label']}，整套保持一致（用户 2026-10-19 定）；"
                    f"幕色造成的破洞靠 `rekey.py --role {role}` 补，不换幕")
        elif kind == rec:
            # 与角色定档一致：说明理由（绿皮→蓝幕 / 蓝衣→绿幕），别再把风险面当成警告打出来
            note = f"✅ 与角色定档一致（{rec_why}）"
        elif kind == chroma.GREEN:
            note = "⚠️ 绿幕不可用于绿皮/青绿系主体，若实测吃角色请换蓝幕（chroma.py --audit 可量化）"
        else:
            note = "⚠️ 蓝幕不可用于蓝衣/蓝皮/冰系主体，若实测吃角色请换绿幕（chroma.py --audit 可量化）"
        print(f"  幕布 = {chroma.SPEC[kind]['label']}（{why}）｜{note}")

        # prompt 按幕色渲染后再送去生成（占位符 {screen}/{color} → 绿幕/绿色 或 蓝幕/蓝色）
        rendered = prepare_prompt(j["prompt"], kind,
                                  os.path.join(INBOX, "prompts", "_rendered"))

        # 生成前卡一道：prompt 不合规直接判失败，绝不烧额度（dry-run 也查，便于提前发现）
        if not lint_prompt(rendered, act):
            if a.dry_run:
                print("  [dry] 该条会被判失败（prompt 不合规，不会消耗额度）")
                continue
            st["attempts"].append({"at": now(), "stage": "lint", "code": 0,
                                   "tail": [f"prompt 缺强制约束段：{rendered}"]})
            st["state"] = "failed"
            save_status(st_path, st)
            fail.append(f"{char}/{act}(prompt不合规)")
            continue

        if a.dry_run:
            print(f"  [dry] gen -> {mp4} ({sec}s)  extract -> {spec_dir}")
            continue

        st["state"] = "generating"
        save_status(st_path, st)

        # 已下载过视频就跳过生成（省额度）
        if os.path.exists(mp4) and os.path.getsize(mp4) > 50_000:
            print(f"  已有视频，跳过生成：{mp4}")
            code, out = 0, "cached"
        elif generated >= max_gen:
            print(f"  ⏸ 已达本轮生成上限 {max_gen}，不生成，交给明晚（未消耗额度）")
            st["state"] = "pending"
            save_status(st_path, st)
            skip.append(f"{char}/{act}(等额度)")
            continue
        else:
            # 2026-11-13：免费体验队列实测 7~22 分钟/条，40 轮（≈10 分钟）会在出片前
            # 误判超时；视频其实已进队列，白烧一条额度。对齐 _gen.py 的 120 轮 / 30 分钟，
            # 并把子进程超时一并放宽，否则 900s 会先把生成脚本 kill 掉。
            gen_cmd = [PY, GEN,
                       "--ref", j["ref"], "--prompt", rendered,
                       "--out", mp4, "--sec", str(sec), "--waits", "120",
                       "--tag", f"{char}_{act}"]
            if a.paid_credits:
                gen_cmd.append("--paid-credits")
                print("  [quota] 本轮已获用户积分授权：付费确认将按授权点继续", flush=True)
            code, out = run(gen_cmd, timeout=2400)
            generated += 1

        # 豆包出片后 <video> 是懒加载的，_gen_ai 常在「⑨ 取直链」返回 fail:no-url，
        # 但视频其实已经生成好了。重新加载会话页抓 CDN 直链即可，绝不重新生成
        # （重生成会白烧一条免费额度）。2026-11-06 史莱姆批次、2026-11-09 新角色首批实测有效。
        if "fail:no-url" in out and not (os.path.exists(mp4) and os.path.getsize(mp4) > 50_000):
            print("  ↻ 出片成功但直链未取到，从会话页捞回（不重烧额度）", flush=True)
            rc, ro = run([PY, RECOVER, "--out", mp4], timeout=300)
            if os.path.exists(mp4) and os.path.getsize(mp4) > 50_000:
                code, out = 0, "recovered from session page"
            else:
                out += "\n" + ro[-500:]

        if code != 0 or not (os.path.exists(mp4) and os.path.getsize(mp4) > 50_000):
            st["attempts"].append({"at": now(), "stage": "gen", "code": code,
                                   "tail": out.strip().split("\n")[-6:]})
            # 只认 _gen_ai 的明确返回码，别用宽泛的「额度」二字：
            # paid_gate 的日志里也带「额度」，宽匹配会把普通失败误判成额度耗尽并写停机标记。
            # 2026-11-13：_gen_ai 撞「当前免费体验套餐不可用于创作使用」时直接返回
            # `fail:plan`（不带 blocked: 前缀）。旧判定漏掉它 → 被当成普通失败，
            # 既不写停机标记也不整批停机，下一轮还会继续空跑烧时间。
            # 该文案已实测证伪为「当日免费创作额度用尽」，0 点刷新即解除，不是永久 ban。
            # 2026-11-29 补：对话入口 `_gen.py` 撞闸时只打印「闸门命中：quota」并返回
            # `RESULT: None`（不带 fail:quota），旧判定把它当普通失败 → 不写停机标记、
            # 也不整批停机，后面每条都要白等一次排队才被判掉。
            if ("blocked:paid-quota" in out or "blocked:plan-required" in out
                    or "fail:plan" in out or "fail:quota" in out
                    or "闸门命中：quota" in out or "闸门命中：plan" in out
                    or "免费额度已用完" in out or "额度已耗尽" in out):
                st["state"] = "blocked_quota"
            else:
                st["state"] = "failed"
            save_status(st_path, st)
            fail.append(f"{char}/{act}")
            if st["state"] == "blocked_quota" or "额度已耗尽" in out:
                blocked = True
                reason = ("当日免费创作额度用尽（体验套餐文案，0 点刷新即解除）"
                          if ("fail:plan" in out or "blocked:plan-required" in out
                              or "闸门命中：plan" in out)
                          else "额度耗尽")
                json.dump({"at": now(), "job": f"{char}/{act}", "reason": reason},
                          open(quota_stop, "w", encoding="utf-8"),
                          ensure_ascii=False, indent=1)
                print(f"\n!! 整批停机：{reason}")
                break
            continue

        st["state"] = "processing"
        st["chroma"] = kind          # 记进 status，事后能追这条素材是哪个幕拍的
        save_status(st_path, st)
        ex_cmd = [PY, EXTRACT, "--src", mp4, "--outdir", spec_dir,
                  "--cols", str(cols), "--target-frames", str(frames),
                  "--target-height", str(j.get("target_height", DEFAULTS["sprite"]["targetHeight"])),
                  "--chroma", kind]
        # 老批次（史莱姆等）有自己的脚底基线 / 体型基准，跳扑片还要保留画面内腾空。
        # 一律由 job 显式声明，默认不传 → 其它 job 行为完全不变（2026-11-14）。
        if j.get("feet_px") is not None:
            ex_cmd += ["--feet-px", str(j["feet_px"])]
        if j.get("ref_height") is not None:
            ex_cmd += ["--ref-height", str(j["ref_height"])]
        if j.get("preserve_airborne"):
            ex_cmd.append("--preserve-airborne")
        code, out = run(ex_cmd, timeout=600)
        if code != 0:
            st["attempts"].append({"at": now(), "stage": "extract", "code": code,
                                   "tail": out.strip().split("\n")[-6:]})
            st["state"] = "failed"
            save_status(st_path, st)
            fail.append(f"{char}/{act}")
            continue

        # 抽帧后帧数太少 = 片子没动作，或抓到页面上别的静态片
        # （2026-11-15 猫片事故：241 帧去重后只剩 1 帧，却直接标成 ready）
        try:
            nfr = int(json.load(open(os.path.join(spec_dir, "build.json"),
                                     encoding="utf-8")).get("frames") or 0)
        except Exception:
            nfr = 0
        if nfr < 3:
            st["attempts"].append({"at": now(), "stage": "extract", "code": 0,
                                   "tail": [f"帧数过少 {nfr}（去重后不足 3 帧）"]
                                           + out.strip().split("\n")[-4:]})
            st["state"] = "failed"
            save_status(st_path, st)
            fail.append(f"{char}/{act}")
            print(f"  !! {char}/{act} 抽帧后仅 {nfr} 帧，判废（不接进 Unity）")
            continue

        # 出片闸门：按「甲体完整性」机器判据验一遍。
        # 只在显式开 --audit 时生效，避免影响已经验收过的老批次。
        if a.audit:
            au_cmd = [PY, AUDIT, "--clip", spec_dir]
            if j.get("allow_hue"):
                au_cmd += ["--allow-hue", j["allow_hue"]]
            if j.get("allow_components"):
                au_cmd += ["--allow-components", str(j["allow_components"])]
            acode, aout = run(au_cmd, timeout=300)
            if acode != 0:
                st["attempts"].append({"at": now(), "stage": "audit", "code": acode,
                                       "tail": aout.strip().split("\n")[-8:]})
                st["state"] = "failed"
                save_status(st_path, st)
                fail.append(f"{char}/{act}")
                print(f"  !! {char}/{act} 未过甲体完整性审计，判废（不接进 Unity）")
                print("     " + " / ".join(aout.strip().split("\n")[-4:]))
                continue

        st["state"] = "ready"
        st.setdefault("attempts", []).append({"at": now(), "stage": "done", "code": 0})
        save_status(st_path, st)
        ok.append(f"{char}/{act}")

    if not a.dry_run:
        append_quota_log(generated, blocked, ok, fail)
    print(f"\n==== 汇总  ok={len(ok)} skip={len(skip)} fail={len(fail)} generated={generated}")
    for k, v in (("ok", ok), ("skip", skip), ("fail", fail)):
        if v:
            print(f"  {k}: {', '.join(v)}")
    return 0 if not fail else 1


if __name__ == "__main__":
    sys.exit(main())

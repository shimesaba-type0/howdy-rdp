"""ホスト一覧・セッション・接続ログの画面イメージ。"""

from svgkit import (C, DARK, GRAY, Svg, blend, button, checkbox, chip, combo, radio, textbox, tw, window, wrap)

M = 18  # 影の余白
GROUPS = {"本社": C["淡い青"], "支店": C["淡い緑"]}
TAGS = {"本番": C["赤"], "AD": C["淡い紫"], "開発": C["黄"]}

# (種類, ...) の並び。host: name, user chip, tags, address, port, memo, connected
ROWS = [
    ("group", "本社", 0, "3 台", None),
    ("host", "web01", None, ["本番", "AD"], "192.0.2.10", 3389, "社内ポータルの Web サーバー。 …", False),
    ("host", "dc01", "admin", ["本番", "AD"], "192.0.2.11", 3389, "ドメイン コントローラー", False),
    ("host", "dc01", "svc-backup", ["バックアップ"], "192.0.2.11", 3389, "バックアップのジョブ用", False),
    ("group", "検証ラボ", 1, "1 台", "本社"),
    ("host", "test-win11", None, ["開発"], "198.51.100.21", 3389, "検証用。スナップショットあり", False),
    ("group", "支店", 0, "3 台", None),
    ("host", "jump01", None, ["本番", "監視"], "jump.example", 13389, "踏み台", True),
    ("host", "branch-fs", None, ["本番", "AD", "監視", "バックアップ"], "198.51.100.12", 3389, "ファイル サーバー", False),
    ("host", "branch-pc", None, [], "198.51.100.30", 3389, "", False),
    ("group", "グループなし", 0, "1 台", None),
    ("host", "home-pc", None, [], "192.0.2.50", 3389, "自宅の PC", False),
]


def host_color(tags):
    for t in tags:
        if t in TAGS:
            return TAGS[t]
    return None


def person_icon(s: Svg, x, y, color="#555"):
    s.circle(x + 4, y + 3, 2.4, color)
    s.path(f"M{x},{y + 10} a4,4 0 0 1 8,0 Z", fill=color)


def tag_chips(s: Svg, x, y, tags, maxw, h=18, size=11):
    colored = [t for t in tags if t in TAGS][:2]
    rest = [t for t in tags if t not in colored]
    order = colored + rest
    cx = x
    shown = 0
    for i, t in enumerate(order):
        w = tw(t, size, True) + 16
        left = len(order) - i - 1
        more_w = tw(f"+{left}", size, True) + 16 + 4 if left else 0
        if cx + w + more_w > x + maxw:
            break
        if t in colored:
            chip(s, cx, y, t, TAGS[t], h, size=size)
        else:
            chip(s, cx, y, t, "#F4F3EF", h, fg="#333333", bold=False, stroke="#D6D4CE", size=size)
        cx += w + 4
        shown += 1
    if shown < len(order):
        chip(s, cx, y, f"+{len(order) - shown}", "#FFFFFF", h, fg="#555", bold=True, stroke="#BDBBB5", size=size, dashed=True)


def toolstrip(s: Svg, x, y, w):
    s.rect(x, y, w, 31, "#F7F7F7")
    s.line(x, y + 31, x + w, y + 31, "#E0E0E0")
    bx = x + 8
    for t in ["＋ 追加", "編集 (F2)", "|", "グループ…", "タグの色…", "バックアップ ▾", "ログ", "設定"]:
        if t == "|":
            s.line(bx + 3, y + 8, bx + 3, y + 23, "#C8C8C8")
            bx += 8
            continue
        s.text(bx + 7, y + 15.5, t, 12, DARK)
        bx += tw(t) + 16
    sw = 230
    textbox(s, x + w - sw - 10, y + 4, sw, "", "名前・接続先・タグ・ID で探す")


def host_list(s: Svg, x, y, w, selected="web01"):
    # 見出し
    s.rect(x, y, w, 24, "#F7F6F3")
    s.line(x, y + 24, x + w, y + 24, "#DDDBD5")
    cols = [("名前", 15, 200), ("タグ", 225, 160), ("接続先", 395, 170), ("メモ", 575, 0)]
    for name, cx, cw in cols:
        s.text(x + cx, y + 12, name, 12, "#555555")
        if cw:
            s.line(x + cx + cw + 5, y + 5, x + cx + cw + 5, y + 19, "#DDDBD5")
    y += 25
    for r in ROWS:
        if r[0] == "group":
            _, name, level, count, parent = r
            h = 30 if level == 0 else 26
            base = GROUPS.get(name) or GROUPS.get(parent or "") or None
            fill = "#ECEBE7" if base is None else (blend(base, "#FFFFFF", 0.5) if level else base)
            s.rect(x, y, w, h, fill)
            tx = x + (12 if level == 0 else 30)
            s.text(tx, y + h / 2, "▾", 11, "#333")
            s.text(tx + 16, y + h / 2, name, 12, DARK, bold=True)
            cx = tx + 16 + tw(name, 12, True) + 10
            s.text(cx, y + h / 2, count, 11, "#444")
            if parent:
                s.text(cx + tw(count, 11) + 8, y + h / 2, "(色は親から)", 11, "#555")
            y += h
            continue
        _, name, user, tags, addr, port, memo, connected = r
        h = 34
        sel = name == selected
        s.rect(x, y, w, h, "#DCE8F8" if sel else "#FFFFFF")
        if sel:
            s.rect(x + 0.5, y + 0.5, w - 1, h - 1, "none", "#2563A8")
        else:
            s.line(x, y + h - 0.5, x + w, y + h - 0.5, "#F0F0F0")
        hc = host_color(tags)
        if hc:
            s.rect(x, y, 5, h, hc)
        cy = y + h / 2
        s.text(x + 15, cy, name, 12, DARK, bold=True)
        if user:
            ux = x + 15 + tw(name, 12, True) + 8
            uw = tw(user, 11) + 26
            s.rect(ux + 0.5, cy - 8.5, uw, 17, "#EFEEEA", "#DAD8D2", rx=8.5)
            person_icon(s, ux + 7, cy - 5)
            s.text(ux + 19, cy, user, 11, "#333")
        tag_chips(s, x + 225, cy - 9, tags, 160)
        s.text(x + 395, cy, addr, 12, "#333333", mono=True)
        if port != 3389:
            px = x + 395 + tw(addr, 12, mono=True) + 6
            chip(s, px, cy - 8, f":{port}", "#FFF1CC", 16, fg="#6B4A00", stroke="#E8CF8A", size=11, padx=6)
        if memo:
            limit = w - 575 - (70 if connected else 12)
            if tw(memo) > limit:
                while tw(memo + "…") > limit:
                    memo = memo[:-1]
                memo += "…"
            s.text(x + 575, cy, memo, 12, "#555555")
        if connected:
            pw = tw("接続中", 11, True) + 16
            chip(s, x + w - pw - 10, cy - 9, "接続中", "#DDF3E4", 18, fg="#1B6B35", size=11)
        y += h
    return y


def detail_panel(s: Svg, x, y, w, h, host="web01", connected=False):
    s.rect(x, y, w, h, "#FCFCFB")
    s.line(x + 0.5, y, x + 0.5, y + h, "#E6E6E6")
    if host == "web01":
        group, gcol, tags, addr, port, user, title = "本社", GROUPS["本社"], ["本番", "AD"], "192.0.2.10", 3389, "EXAMPLE\\admin", "web01"
        memo = ["社内ポータルの Web サーバー。", "再起動は 22 時以降。"]
        last = "2026/12/14 09:12"
        sid = "3f2a9c41"
        apps = []
    else:
        group, gcol, tags, addr, port, user, title = "支店", GROUPS["支店"], ["本番", "監視"], "jump.example", 13389, "EXAMPLE\\ops", "jump01"
        memo = ["踏み台"]
        last = "2026/12/14 13:05"
        sid = "b7d0e215"
        apps = []
    hc = host_color(tags)
    s.rect(x + 1, y, w - 1, 30, gcol)
    s.text(x + 18, y + 15, group, 12, DARK, bold=True)
    s.rect(x + 1, y + 30, w - 1, 6, hc)
    cy = y + 36 + 14
    lx = x + 18
    s.text(lx, cy + 13, title, 21.6, DARK, bold=True)
    cy += 34
    cx = lx
    for t in tags:
        if t in TAGS:
            cx += chip(s, cx, cy, t, TAGS[t], 22, size=12) + 5
        else:
            cx += chip(s, cx, cy, t, "#F4F3EF", 22, fg="#333", bold=False, stroke="#D6D4CE", size=12) + 5
    cy += 32
    if connected:
        s.rect(lx, cy, w - 36, 34, "#DDF3E4", rx=6)
        s.circle(lx + 14, cy + 17, 4.5, "#2E8B57")
        s.text(lx + 26, cy + 17, "接続中です。", 12, "#1B4D2C", bold=True)
        s.text(lx + w - 36 - 10, cy + 17, "13:05 から・42 分", 12, "#1B4D2C", anchor="end")
        cy += 44
    # 接続先の箱
    bw = w - 36
    s.rect(lx + 0.5, cy + 0.5, bw - 1, 104, "#FFFFFF", "#D9D9D9", rx=6)
    s.rect(lx + 1, cy + 1, 5, 103, hc)
    rows = [("接続先", addr), ("ポート", str(port)), ("ユーザー", user)]
    ry = cy + 20
    for label, val in rows:
        s.text(lx + 16, ry, label, 12, "#555555")
        if label == "ポート":
            if port == 3389:
                s.text(lx + 76, ry, "3389", 13, DARK, mono=True)
                s.text(lx + 76 + tw("3389", 13, mono=True) + 8, ry, "標準", 11, GRAY)
            else:
                pw = chip(s, lx + 76, ry - 10, str(port), "#FFF1CC", 20, fg="#6B4A00", stroke="#E8CF8A", size=13, padx=7)
                s.text(lx + 76 + pw + 8, ry, "標準 (3389) から変更", 11, "#8A5A00")
        else:
            size = 17.4 if len(val) < 18 else 15
            s.text(lx + 76, ry, val, size, DARK, bold=True, mono=True)
        ry += 32
    cy += 116
    # 接続ボタン
    if connected:
        s.rect(lx, cy, bw, 50, "#E4E7EB", rx=8)
        s.text(lx + bw / 2, cy + 25, f"{title} は接続中", 13.8, "#4A5866", bold=True, anchor="middle")
    else:
        s.rect(lx, cy, bw, 50, "#2563A8", rx=8)
        s.text(lx + bw / 2, cy + 17, f"▶ {title} に接続", 13.8, "#FFFFFF", bold=True, anchor="middle")
        s.text(lx + bw / 2, cy + 36, f"{user} → {addr}" + ("" if port == 3389 else f":{port}"), 11, "#DCE8F8", mono=True, anchor="middle")
    cy += 62
    if apps:
        s.text(lx, cy + 8, "アプリだけ接続 (アプリが手元のデスクトップに別の窓で出ます)", 11, GRAY)
        cy += 20
        ax = lx
        for a in apps:
            t = f"▶ {a}"
            aw = tw(t) + 18
            if ax + aw > lx + bw:
                ax = lx
                cy += 29
            button(s, ax, cy, t, w=aw, minw=0)
            ax += aw + 6
        cy += 36
    for label, val, mono in [("保管先", "内蔵 (Windows Hello で保護)", False), ("最終接続", last, False), ("ホスト ID", sid, True)]:
        s.text(lx, cy + 10, label, 12, "#555555")
        s.text(lx + 84, cy + 10, val, 12, DARK, mono=mono)
        cy += 22
    cy += 6
    s.text(lx, cy + 8, "メモ", 12, "#555555")
    cy += 18
    mh = 16 * len(memo) + 14
    s.rect(lx + 0.5, cy + 0.5, bw - 1, mh, "#FFFFFF", "#E3E3E3", rx=4)
    for i, m in enumerate(memo):
        s.text(lx + 10, cy + 15 + i * 16, m, 12, DARK)
    # 下のボタン
    fy = y + h - 40
    s.line(x + 1, fy - 8, x + w, fy - 8, "#ECECEC")
    button(s, lx, fy, "編集 (F2)")
    s.text(lx + bw - 8, fy + 11.5, "削除…", 12, "#A3271F", anchor="end")


def status_strip(s: Svg, x, y, w):
    s.rect(x, y, w, 23, "#F3F3F3")
    s.line(x, y, x + w, y, "#DADADA")
    cx = x + 6
    for t, color in [("起動時のロック: Hello かマスターパスワード", DARK), ("本人確認: 5 分は省略", DARK), ("内蔵 6 件", DARK), ("接続中 1", "#1B4D2C")]:
        cw = tw(t) + 14
        s.rect(cx + 0.5, y + 3.5, cw, 16, "none", "#C9C9C9")
        s.text(cx + 7, y + 11.5, t, 12, color, bold=(color != DARK))
        cx += cw + 6


def main():
    s = Svg()
    W, H = 1100, 690
    x0, y0 = window(s, M, M, W, H, "howdy-rdp 1.1.0 - ホスト一覧", kind="main", body="#FFFFFF")
    border = s.els.pop()
    toolstrip(s, x0 + 1, y0, W - 2)
    top = y0 + 32
    bottom = M + H - 24
    list_w = W - 360 - 5
    host_list(s, x0 + 1, top, list_w - 1)
    s.rect(x0 + list_w, top, 5, bottom - top, "#E4E2DC")
    detail_panel(s, x0 + list_w + 5, top, 360 - 1, bottom - top)
    status_strip(s, x0 + 1, bottom, W - 2)
    s.add(border)
    return "main.svg", s.render(W + M * 2, H + M * 2, "howdy-rdp のホスト一覧の画面")


def detail_connected():
    s = Svg()
    w, h = 362, 560
    s.rect(M, M, w, h, "#FCFCFB", "#C8C8C8", rx=6, extra=' filter="url(#sh)"')
    detail_panel(s, M + 1, M + 1, w - 2, h - 2, host="jump01", connected=True)
    s.rect(M, M, w, h, "none", "#C8C8C8", rx=6)
    return "detail-connected.svg", s.render(w + M * 2, h + M * 2, "接続中のホストの詳細")


def remote_desktop(s: Svg, x, y, w, h):
    s.rect(x, y, w, h, "#1E3F66")
    s.path(f"M{x},{y + h} L{x + w * 0.55},{y + h * 0.35} L{x + w},{y + h * 0.75} L{x + w},{y + h} Z", fill="#24507F")
    for i, name in enumerate(["ごみ箱", "PC", "メモ.txt"]):
        ix, iy = x + 24, y + 70 + i * 74
        s.rect(ix + 8, iy, 32, 32, "#E8EEF5", rx=4)
        s.text(ix + 24, iy + 44, name, 11, "#FFFFFF", anchor="middle")
    s.text(x + w / 2, y + h / 2 + 30, "(接続先のデスクトップ)", 16, "#C9D6E6", anchor="middle")
    tb = y + h - 40
    s.rect(x, tb, w, 40, "#E9EDF2")
    for i in range(5):
        s.rect(x + w / 2 - 90 + i * 38, tb + 8, 24, 24, ["#3B82F6", "#F59E0B", "#10B981", "#6366F1", "#64748B"][i], rx=5)
    s.text(x + w - 16, tb + 14, "13:47", 11, DARK, anchor="end")
    s.text(x + w - 16, tb + 28, "2026/12/14", 11, DARK, anchor="end")


def session():
    s = Svg()
    W, H = 980, 600
    gcol, hcol = GROUPS["本社"], TAGS["本番"]
    x0, y0 = window(s, M, M, W, H, "[本社] web01 - howdy-rdp", kind="main", title_back=gcol, body="#000000", border=blend(gcol, "#000000", 0.35))
    border = s.els.pop()
    s.rect(x0 + 1, y0, W - 2, 4, hcol)
    area_y = y0 + 4
    remote_desktop(s, x0 + 1, area_y, W - 2, M + H - area_y - 1)
    # バー
    s.rect(x0 + 1, area_y, W - 2, 37, "#FFFFFF")
    s.rect(x0 + 1, area_y + 34, W - 2, 3, hcol)
    cx = x0 + 9
    cy = area_y + 17
    gw = tw("本社", 11) + 16
    s.rect(cx, cy - 10, gw, 20, gcol, rx=4)
    s.text(cx + gw / 2, cy, "本社", 11, DARK, anchor="middle")
    cx += gw + 6
    for t, col, sel in [("web01", hcol, True), ("test-win11", TAGS["開発"], False), ("home-pc", "#C8C8C8", False)]:
        tw_ = max(56, tw(t, 12, sel) + 24)
        s.rect(cx + 0.5, cy - 10.5, tw_ - 1, 21, col if sel else "#FFFFFF", col, rx=11)
        s.text(cx + tw_ / 2, cy, t, 12, DARK, bold=sel, anchor="middle")
        cx += tw_ + 6
    rx = x0 + W - 9
    for t in reversed(["別のウィンドウで開く", "メインのウィンドウに戻す"]):
        bw = tw(t) + 16
        rx -= bw
        s.rect(rx + 0.5, cy - 11.5, bw - 1, 23, "#FFFFFF", "#D0D0D0", rx=4)
        s.text(rx + bw / 2, cy, t, 12, "#1F1F1F", anchor="middle")
        rx -= 6
    # つまみ (バーの下)
    hy = area_y + 37
    parts = [("⋮⋮", "chip"), ("web01", "title"), ("キー ▾", "btn"), ("固定", "pin"), ("▴", "btn")]
    widths = [tw("⋮⋮", 12, True) + 14, tw("web01", 12, True) + 10, tw("キー ▾") + 16, tw("固定") + 16, tw("▴") + 16]
    hw = sum(widths) + 4 * 5 + 8
    hx = x0 + W * 0.5 - hw / 2
    s.path(f"M{hx},{hy} H{hx + hw} V{hy + 24} a8,8 0 0 1 -8,8 H{hx + 8} a8,8 0 0 1 -8,-8 Z", fill=hcol, extra=' filter="url(#sh)"')
    px = hx + 4
    btn = blend(hcol, "#FFFFFF", 0.6)
    for (t, kind), pw in zip(parts, widths):
        if kind == "chip":
            s.text(px + pw / 2, hy + 16, t, 12, "#1F1F1F", bold=True, anchor="middle")
        elif kind == "title":
            s.text(px + 2, hy + 16, t, 12, "#1F1F1F", bold=True)
        elif kind == "btn":
            s.rect(px, hy + 5, pw, 22, btn, rx=4)
            s.text(px + pw / 2, hy + 16, t, 12, "#1F1F1F", anchor="middle")
        else:
            s.rect(px + 0.5, hy + 5.5, pw - 1, 21, "#FFFFFF", "#888888", rx=4)
            s.text(px + pw / 2, hy + 16, t, 12, "#1F1F1F", anchor="middle")
        px += pw + 4
    s.add(border)
    return "session.svg", s.render(W + M * 2, H + M * 2, "接続中のウィンドウ (バーとつまみ)")


def app_only():
    s = Svg()
    W, H = 760, 430
    gcol, hcol = GROUPS["本社"], TAGS["本番"]
    x0, y0 = window(s, M, M, W, H, "[本社] web01 (アプリ) - howdy-rdp", kind="main", title_back=gcol, body="#202024", border=blend(gcol, "#000000", 0.35))
    border = s.els.pop()
    s.rect(x0 + 1, y0, W - 2, 4, hcol)
    px, py = x0 + 21, y0 + 4 + 18
    s.text(px, py + 10, "アプリだけ接続", 16.8, "#FFFFFF", bold=True)
    py += 34
    status = ("接続中です。アプリは手元のデスクトップに、別の窓で出ます。\n"
              "このタブを閉じると切断します。切断してもアプリは接続先で開いたまま残り、次に接続したときに戻ってきます。終わるときは「サインアウト」を押してください。")
    py += s.lines(px, py, status, 12, "#FFFFFF", maxw=W - 60) + 10
    py += s.lines(px, py, "この接続で開いたアプリ: イベント ビューアー、サービス", 12, "#B8BCC4") + 2
    py += s.lines(px, py, "手元に出ているアプリの窓: 2 個", 12, "#B8BCC4") + 14
    for t in ["アプリを開く ▾", "サインアウト…"]:
        bw = tw(t) + 24
        s.rect(px + 0.5, py + 0.5, bw - 1, 27, "#2E2E34", "#5A5A63", rx=4)
        s.text(px + bw / 2, py + 14, t, 12, "#FFFFFF", anchor="middle")
        px += bw + 8
    s.add(border)
    # 手元に出たアプリの窓
    ax, ay, aw, ah = M + 360, M + 230, 520, 300
    s.rect(ax, ay, aw, ah, "#FFFFFF", "#909090", rx=8, extra=' filter="url(#sh)"')
    s.path(f"M{ax},{ay + 32} V{ay + 8} a8,8 0 0 1 8,-8 H{ax + aw - 8} a8,8 0 0 1 8,8 V{ay + 32} Z", fill=gcol)
    s.text(ax + 14, ay + 16, "イベント ビューアー", 12, DARK)
    for i, gx in enumerate([aw - 138, aw - 92, aw - 46]):
        mx, my = ax + gx + 23, ay + 16
        if i == 0:
            s.line(mx - 5, my, mx + 5, my, "#333")
        elif i == 1:
            s.rect(mx - 5, my - 5, 10, 10, "none", "#333", rx=1.5)
        else:
            s.line(mx - 5, my - 5, mx + 5, my + 5, "#333")
            s.line(mx - 5, my + 5, mx + 5, my - 5, "#333")
    s.rect(ax + 1, ay + 33, 150, ah - 34, "#F5F5F5")
    for i, (t, ind) in enumerate([("イベント ビューアー", 0), ("カスタム ビュー", 1), ("Windows ログ", 1), ("Application", 2), ("System", 2)]):
        s.text(ax + 8 + ind * 12, ay + 50 + i * 20, t, 11, DARK)
    for i in range(8):
        ry = ay + 40 + i * 24
        s.line(ax + 160, ry + 22, ax + aw - 8, ry + 22, "#EEEEEE")
        lv = ["情報", "情報", "警告", "情報", "情報", "情報", "エラー", "情報"][i]
        s.text(ax + 168, ry + 11, lv, 11, DARK)
        s.text(ax + 230, ry + 11, f"2026/12/14 13:{40 - i:02d}:1{i}", 11, DARK, mono=True)
        s.text(ax + 390, ry + 11, ["Service Control Manager", "Winlogon", "DNS Client Events", "EventLog", "Kernel-General", "Time-Service", "DCOM", "User32"][i], 11, DARK)
    s.rect(ax, ay, aw, ah, "none", blend(gcol, "#000000", 0.35), rx=8)
    return "app-only.svg", s.render(M + 360 + aw + M, M + 230 + ah + M, "アプリだけ接続のタブと、手元に出たアプリの窓")


def log_viewer():
    s = Svg()
    W, H = 1150, 640
    x0, y0 = window(s, M, M, W, H, "howdy-rdp - 接続ログ", kind="main")
    border = s.els.pop()
    x, y = x0 + 12, y0 + 10
    s.text(x, y + 11.5, "フォルダー:", 12, DARK)
    s.text(x + 70, y + 11.5, "C:\\Users\\example\\AppData\\Roaming\\howdy-rdp\\logs", 12, DARK)
    bx = x + 70 + tw("C:\\Users\\example\\AppData\\Roaming\\howdy-rdp\\logs") + 14
    bx += button(s, bx, y, "フォルダーを選ぶ…") + 6
    button(s, bx, y, "読み直す")
    y += 34
    s.text(x, y + 11.5, "期間", 12, DARK)
    checkbox(s, x + 44, y + 2, "")
    textbox(s, x + 64, y, 120, "2026/12/01")
    s.text(x + 192, y + 11.5, "から", 12, DARK)
    checkbox(s, x + 226, y + 2, "")
    textbox(s, x + 246, y, 120, "2026/12/14")
    s.text(x + 374, y + 11.5, "まで (チェックした日だけ使う)", 12, GRAY)
    y += 30
    conds = [("接続先名", "を含む", "web01"), ("出来事", "を含まない", "パスワード"), ("どこか", "を含む", "")]
    for i, (field, match, val) in enumerate(conds):
        s.text(x, y + 11.5, f"条件 {i + 1}", 12, DARK)
        combo(s, x + 52, y, 130, field)
        combo(s, x + 188, y, 150, match)
        textbox(s, x + 344, y, 320, val, "検索する文字 (空なら使わない)")
        y += 28
    radio(s, x, y + 2, "すべて満たす (AND)", True)
    radio(s, x + 150, y + 2, "どれかを満たす (OR)", False)
    button(s, x + 310, y, "条件を消す")
    s.text(x0 + W - 24, y + 11.5, "128 件中 5 件", 12, DARK, anchor="end")
    y += 32
    # 一覧
    lw = W - 24
    lh = 230
    s.rect(x + 0.5, y + 0.5, lw - 1, lh, "#FFFFFF", "#8A8A8A")
    cols = [("日時", 150), ("出来事", 130), ("接続先名", 170), ("アドレス", 160), ("ユーザー", 130), ("接続先ホスト ID", 110), ("接続時間", 80), ("失敗の種類", 130)]
    cx = x + 1
    for name, cw in cols:
        s.text(cx + 6, y + 12, name, 12, DARK)
        s.line(cx + cw, y + 4, cx + cw, y + 21, "#E5E5E5")
        cx += cw
    s.text(cx + 6, y + 12, "メッセージ", 12, DARK)
    s.line(x + 1, y + 25, x + lw - 1, y + 25, "#E5E5E5")
    rows = [
        ("2026/12/14 09:12:03", "接続開始", "web01", "192.0.2.10", "EXAMPLE\\admin", "3f2a9c41", "", "", ""),
        ("2026/12/14 09:12:05", "接続先に到達", "web01", "192.0.2.10", "EXAMPLE\\admin", "3f2a9c41", "", "", ""),
        ("2026/12/14 09:12:07", "ログオン", "web01", "192.0.2.10", "EXAMPLE\\admin", "3f2a9c41", "", "", ""),
        ("2026/12/14 10:31:22", "切断", "web01", "192.0.2.10", "EXAMPLE\\admin", "3f2a9c41", "79 分", "", "ユーザーが切断"),
        ("2026/12/14 13:05:10", "失敗", "web01", "(伏せています)", "(伏せています)", "3f2a9c41", "", "認証", "ログオンに失敗しました"),
    ]
    for i, r in enumerate(rows):
        ry = y + 27 + i * 20
        if i == 2:
            s.rect(x + 2, ry, lw - 4, 20, "#CCE4F7")
        cx = x + 1
        for (name, cw), v in zip(cols + [("メッセージ", lw - 9 - sum(c[1] for c in cols))], r):
            mono = name in ("日時", "アドレス", "接続先ホスト ID")
            while v and tw(v, 12, mono=mono) > cw - 10:
                v = v[:-2] + "…"
            if name == "接続時間":
                s.text(cx + cw - 6, ry + 10, v, 12, DARK, anchor="end")
            else:
                s.text(cx + 6, ry + 10, v, 12, GRAY if v == "(伏せています)" else DARK, mono=mono)
            cx += cw
    y += lh + 10
    s.text(x, y + 11.5, "2026/12/14 09:12:07 の行", 12, DARK, bold=True)
    bx = x + tw("2026/12/14 09:12:07 の行", 12, True) + 24
    bx += button(s, bx, y, "この行をコピー") + 6
    button(s, bx, y, "この行の生ログをコピー")
    y += 30
    dh = M + H - 46 - y
    s.rect(x + 0.5, y + 0.5, lw - 1, dh, "#FFFFFF", "#8A8A8A")
    s.text(x + 7, y + 12, "項目", 12, DARK)
    s.text(x + 167, y + 12, "値", 12, DARK)
    s.line(x + 160, y + 4, x + 160, y + 21, "#E5E5E5")
    s.line(x + 1, y + 25, x + lw - 1, y + 25, "#E5E5E5")
    for i, (k, v) in enumerate([("日時", "2026/12/14 09:12:07"), ("出来事", "ログオン"), ("接続先名", "web01"), ("アドレス", "192.0.2.10:3389")]):
        ry = y + 27 + i * 20
        if ry + 18 > y + dh:
            break
        s.text(x + 7, ry + 10, k, 12, DARK)
        s.text(x + 167, ry + 10, v, 12, DARK, mono=(k != "出来事" and k != "接続先名"))
    by = M + H - 36
    bx = x
    bx += button(s, bx, by, "表示中の行をコピー (生ログ)") + 6
    button(s, bx, by, "表示中の行をテキストで保存して開く…")
    button(s, x0 + W - 12 - 88, by, "閉じる", w=88)
    s.add(border)
    return "log-viewer.svg", s.render(W + M * 2, H + M * 2, "接続ログの画面")


ALL = [main, detail_connected, session, log_viewer]

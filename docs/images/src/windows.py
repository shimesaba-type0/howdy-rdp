"""ホスト一覧・セッション・接続ログの画面イメージ。"""

import math

from svgkit import (C, DARK, GRAY, Svg, badge, blend, button, checkbox, chip, combo, esc, radio, textbox, tw, window, wrap)

M = 18  # 影の余白
GROUPS = {"本社": C["淡い青"], "支店": C["淡い緑"]}
TAGS = {"本番": C["赤"], "AD": C["淡い紫"], "開発": C["黄"]}

# (種類, ...) の並び。host: name, user chip, tags, address, port, memo, connected
ROWS = [
    ("group", "本社", 0, "4 台", None),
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


# すりガラスの帯。うしろの壁紙がぼけて透けた色
GLASS = [(0, "#DCE9F6"), (0.35, "#E9E4F3"), (0.65, "#F5E6E6"), (1, "#E3F0EA")]


def glass(s: Svg, x, w):
    stops = "".join(f'<stop offset="{at}" stop-color="{color}"/>' for at, color in GLASS)
    s.add(f'<linearGradient id="glass" gradientUnits="userSpaceOnUse" x1="{x}" y1="0" x2="{x + w}" y2="0">{stops}</linearGradient>')
    return "url(#glass)"


def toolstrip(s: Svg, x, y, w, fill="#F7F7F7"):
    s.rect(x, y, w, 31, fill)
    s.line(x, y + 31, x + w, y + 31, "#E0E0E0")
    bx = x + 8
    for t in ["＋ 追加", "編集 (F2)", "セッションのウィンドウ", "コマンド", "|", "グループ…", "タグの色…", "バックアップ ▾", "ログ", "設定"]:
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


def detail_panel(s: Svg, x, y, w, h, host="web01", connected=False, apps=()):
    s.rect(x, y, w, h, "#FCFCFB")
    s.line(x + 0.5, y, x + 0.5, y + h, "#E6E6E6")
    if host == "web01":
        group, gcol, tags, addr, port, user, title = "本社", GROUPS["本社"], ["本番", "AD"], "192.0.2.10", 3389, "EXAMPLE\\admin", "web01"
        memo = ["社内ポータルの Web サーバー。", "再起動は 22 時以降。"]
        last = "2026/12/14 09:12"
        sid = "3f2a9c41"
    else:
        group, gcol, tags, addr, port, user, title = "支店", GROUPS["支店"], ["本番", "監視"], "jump.example", 13389, "EXAMPLE\\ops", "jump01"
        memo = ["踏み台"]
        last = "2026/12/14 13:05"
        sid = "b7d0e215"
    hc = host_color(tags)
    s.rect(x + 1, y, w - 1, 30, gcol)
    s.text(x + 18, y + 15, group, 12, DARK, bold=True)
    s.rect(x + 1, y + 30, w - 1, 6, hc or gcol)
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
        cap = "アプリだけ接続 (アプリが手元のデスクトップに別の窓で出ます)"
        while tw(cap) > bw:  # アプリでも、幅に入らなければ「…」で切れる
            cap = cap.rstrip("…")[:-1] + "…"
        s.text(lx, cy + 9, cap, 12, "#555555")
        cy += 22
        bx = lx
        for t in [f"▶ {a}" for a in apps] + ["アプリを選ばずに接続"]:
            aw = tw(t) + 18
            if bx > lx and bx + aw > lx + bw:
                bx = lx
                cy += 31
            button(s, bx, cy, t, h=25)
            bx += aw + 6
        cy += 25 + 16
    rdp = "グループ「本社」の設定 (2560 × 1440)" if host == "web01" else "全体の既定値 (1920 × 1080)"
    for label, val, mono in [("保管先", "内蔵 (Windows Hello で保護)", False), ("接続の設定", rdp, False), ("最終接続", last, False), ("ホスト ID", sid, True)]:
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


def status_strip(s: Svg, x, y, w, fill="#F3F3F3"):
    s.rect(x, y, w, 23, fill)
    s.line(x, y, x + w, y, "#DADADA")
    cx = x + 6
    for t, color in [("起動時のロック: Hello かマスターパスワード", DARK), ("本人確認: 5 分は省略", DARK), ("内蔵 6 件", DARK), ("接続中 1", "#1B4D2C")]:
        cw = tw(t) + 14
        s.rect(cx + 0.5, y + 3.5, cw, 16, "none", "#C9C9C9")
        s.text(cx + 7, y + 11.5, t, 12, color, bold=(color != DARK))
        cx += cw + 6


def main(marked=False):
    s = Svg()
    W, H = 1100, 690
    x0, y0 = window(s, M, M, W, H, "howdy-rdp 1.1.0 - ホスト一覧", kind="main", body="#FFFFFF", title_fill=glass(s, M, W))
    border = s.els.pop()
    toolstrip(s, x0 + 1, y0, W - 2, "url(#glass)")
    top = y0 + 32
    bottom = M + H - 24
    list_w = W - 360 - 5
    host_list(s, x0 + 1, top, list_w - 1)
    s.rect(x0 + list_w, top, 5, bottom - top, "#E4E2DC")
    detail_panel(s, x0 + list_w + 5, top, 360 - 1, bottom - top)
    status_strip(s, x0 + 1, bottom, W - 2, "url(#glass)")
    s.add(border)
    if marked:
        dx = x0 + list_w + 5
        for n, x, y in [(1, x0 - 2, y0 + 16), (2, x0 + W - 252, y0 + 16), (3, x0 + 196, top + 41), (4, x0 + 134, top + 72),
                        (5, dx + 304, top + 134), (6, dx + 42, top + 257), (7, x0 + 560, bottom + 11)]:
            badge(s, x, y, n)
        return "main-parts.svg", s.render(W + M * 2, H + M * 2, "howdy-rdp のホスト一覧の画面 (番号つき)")
    return "main.svg", s.render(W + M * 2, H + M * 2, "howdy-rdp のホスト一覧の画面")


def main_parts():
    return main(marked=True)


def detail_connected():
    s = Svg()
    w, h = 362, 560
    s.rect(M, M, w, h, "#FCFCFB", "#C8C8C8", rx=6, extra=' filter="url(#sh)"')
    detail_panel(s, M + 1, M + 1, w - 2, h - 2, host="jump01", connected=True)
    s.rect(M, M, w, h, "none", "#C8C8C8", rx=6)
    return "detail-connected.svg", s.render(w + M * 2, h + M * 2, "接続中のホストの詳細")


def detail_apps():
    """アプリを登録したホストの詳細。接続ボタンの下に、アプリのボタンが並ぶ。"""
    s = Svg()
    w, h = 362, 640
    s.rect(M, M, w, h, "#FCFCFB", "#C8C8C8", rx=6, extra=' filter="url(#sh)"')
    detail_panel(s, M + 1, M + 1, w - 2, h - 2, apps=("イベント ビューアー", "サービス"))
    s.rect(M, M, w, h, "none", "#C8C8C8", rx=6)
    return "detail-apps.svg", s.render(w + M * 2, h + M * 2, "アプリだけ接続のアプリを登録したホストの詳細")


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


TREE_LINE = "#A3A3A3"

# 接続中のウィンドウの左のツリー。("group", 名前, 色のもと, [子]) / ("host", 名前, タグ, 接続中, 今のタブ, ユーザー)
SESSION_TREE = [
    ("group", "本社", "本社", [
        ("host", "dc01", "本番", False, False, "admin"),
        ("host", "dc01", "本番", False, False, "svc-backup"),
        ("host", "web01", "本番", True, True, "EXAMPLE\\admin"),
        ("group", "検証ラボ", "本社", [
            ("host", "test-win11", "開発", True, False, "tester"),
        ]),
    ]),
    ("group", "支店", "支店", [
        ("host", "branch-fs", "本番", False, False, "EXAMPLE\\branch-fileserver-admin-01"),
        ("host", "branch-pc", None, False, False, None),
        ("host", "jump01", "本番", False, False, "EXAMPLE\\ops"),
    ]),
    ("group", "グループなし", None, [
        ("host", "home-pc", None, True, False, "user01"),
    ]),
]


def _tree_rows(nodes, depth=0, cont=()):
    """(節, 深さ, 最後の子か, 上の段の線を通すか) を上から順に。"""
    for i, n in enumerate(nodes):
        last = i == len(nodes) - 1
        yield n, depth, last, cont
        if n[0] == "group":
            yield from _tree_rows(n[3], depth + 1, cont + (not last,) if depth else cont)


def _idle(nodes):
    """接続中・今のタブの印を外したツリー (接続せずに開いたウィンドウ)。"""
    out = []
    for n in nodes:
        if n[0] == "group":
            out.append((n[0], n[1], n[2], _idle(n[3])))
        else:
            out.append((n[0], n[1], n[2], False, False, n[5]))
    return out


def _hosts(nodes):
    for n in nodes:
        if n[0] == "group":
            yield from _hosts(n[3])
        else:
            yield n


def star(s: Svg, cx, cy, r=5.5, on=True):
    """お気に入りの星 (StarIcon.cs と同じ形)。"""
    pts = []
    for i in range(10):
        a = -math.pi / 2 + i * math.pi / 5
        q = r if i % 2 == 0 else r * 0.45
        pts.append(f"{cx + q * math.cos(a):.1f},{cy + q * math.sin(a):.1f}")
    s.path("M" + " L".join(pts) + " Z", fill="#E0A100" if on else "#FFFFFF", stroke="#B98500" if on else "#666666")


def middle_fit(text, maxw, size, bold=False):
    """欄に入らない名前は、真ん中を … にして前と後ろを残す (アプリの MiddleEllipsis と同じ配分)。"""
    if tw(text, size, bold) <= maxw:
        return text
    for keep in range(len(text) - 1, 1, -1):
        tail = max(1, keep * 2 // 5)
        cut = text[:keep - tail] + "…" + text[-tail:]
        if tw(cut, size, bold) <= maxw:
            return cut
    return text[0] + "…" + text[-1]


def tree_pane(s: Svg, x, y, w, h, gap=6, tree=None, favorites=()):
    """接続中のウィンドウの左のツリー。グループ 2 段とホストを線でつなぐ。グループの帯は右端の gap 手前まで。"""
    tree = SESSION_TREE if tree is None else tree
    open_tabs = sum(1 for n in _hosts(tree) if n[3])
    if favorites:
        starred = sorted((n for n in _hosts(tree) if n[1] in favorites), key=lambda n: n[1])
        tree = [("group", "お気に入り", None, starred)] + tree
    in_favorites = False
    s.rect(x, y, w, h, "#FBFBFA")
    s.rect(x, y, w, 30, "#F3F2EF")
    s.line(x, y + 30, x + w, y + 30, "#DDDBD5")
    bx = x + w - 30
    s.rect(bx + 0.5, y + 4.5, 23, 21, "#FFFFFF", "#D0D0D0", rx=4)
    s.text(bx + 12, y + 15, "«", 13, "#333", anchor="middle")
    label = f"セッション一覧 {open_tabs}"
    lw = tw(label) + 16
    s.rect(x + 6.5, y + 4.5, lw - 1, 21, "#FFFFFF", "#D0D0D0", rx=4)
    s.text(x + 6 + lw / 2, y + 15, label, 12, "#333", anchor="middle")

    def vx(d):
        return x + 16.5 + d * 18

    ry = y + 36
    for n, depth, last, cont in _tree_rows(tree):
        # ホストは 2 行 (上にホスト名、下にユーザー名)。線・四角・点・星は 1 行目にそろえる
        rh = 36 if n[0] == "host" else 24
        if ry + rh > y + h - 24:
            break  # 下は見えない (アプリではスクロール)
        mid = ry + 12 if n[0] == "host" else ry + rh / 2
        for a, on in enumerate(cont):
            if on:
                s.line(vx(a), ry, vx(a), ry + rh, TREE_LINE, sw=1.2)
        if depth:
            px = vx(depth - 1)
            if last:
                s.path(f"M{px},{ry} V{mid - 5} Q{px},{mid} {px + 5},{mid} H{px + 11}", stroke=TREE_LINE, sw=1.2)
            else:
                s.line(px, ry, px, ry + rh, TREE_LINE, sw=1.2)
                s.line(px, mid, px + 11, mid, TREE_LINE, sw=1.2)
            cx = px + 15
        else:
            cx = x + 8
        if n[0] == "group":
            _, name, src, kids = n
            base = GROUPS.get(src or "")
            fill = "#ECECEA" if base is None else (blend(base, "#FFFFFF", 0.45) if depth else base)
            in_favorites = name == "お気に入り"
            if in_favorites:
                fill = "#FBEBC0"
            s.rect(cx + 0.5, mid - 10.5, (x + w - gap) - cx - 1, 21, fill, blend(fill, "#000000", 0.15), rx=5)
            if in_favorites:
                star(s, x + w - gap - 12, mid, 6)
            s.text(cx + 9, mid, "▾", 10, "#444", anchor="middle")
            s.text(cx + 19, mid, name, 12, DARK, bold=True)
            if kids:
                s.line(vx(depth), mid + 10.5, vx(depth), ry + rh, TREE_LINE, sw=1.2)
        else:
            _, name, tag, connected, current, user = n
            if current:
                s.rect(cx - 3, ry + 2, (x + w - gap) - (cx - 3), rh - 4, "#DCE8F8", "#2563A8", rx=3)
            col = TAGS.get(tag or "")
            if col:
                s.rect(cx + 2, mid - 5, 10, 10, col, rx=2)
            else:
                s.rect(cx + 2.5, mid - 4.5, 9, 9, "#FFFFFF", "#BDBDBD", rx=2)
            right = x + w - gap
            starred = name in favorites and not in_favorites
            s.text(cx + 18, mid, middle_fit(name, right - 18 - (14 if starred else 0) - (cx + 18), 12, True), 12, DARK, bold=current)
            if user:
                s.text(cx + 18, ry + 26, middle_fit(user, right - 24 - (cx + 18), 10.5), 10.5, "#6B7280")
            if name in favorites and not in_favorites:
                star(s, x + w - gap - 22.5, mid)
            if connected:
                s.circle(x + w - gap - 8, mid, 4, "#2E8B57")
        ry += rh
    s.line(x, y + h - 24, x + w, y + h - 24, "#E6E6E6")
    s.text(x + 8, y + h - 12, "ダブルクリックで接続　● 接続中", 11, "#6B7280")
    s.line(x + w - 0.5, y, x + w - 0.5, y + h, "#DDDBD5")


def _session(folded=False, marked=False):
    s = Svg()
    W, H = 1180, 600
    gcol, hcol = GROUPS["本社"], TAGS["本番"]
    x0, y0 = window(s, M, M, W, H, "[本社] web01 - howdy-rdp", kind="main", title_back=gcol, body="#000000", border=blend(gcol, "#000000", 0.35))
    border = s.els.pop()
    s.rect(x0 + 1, y0, W - 2, 4, hcol)
    area_y = y0 + 4
    if folded:
        pw = 28
        folded_strip(s, x0 + 1, area_y, pw, M + H - area_y - 1)
    else:
        pw = 240
        tree_pane(s, x0 + 1, area_y, pw, M + H - area_y - 1)
    ax, aw = x0 + 1 + pw, W - 2 - pw
    remote_desktop(s, ax, area_y, aw, M + H - area_y - 1)
    # バー (リモートの画面の上に重ねる)
    s.rect(ax, area_y, aw, 37, "#FFFFFF")
    s.rect(ax, area_y + 34, aw, 3, hcol)
    cx = ax + 8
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
    for t in ["別のウィンドウで開く"]:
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
    hx = ax + aw * 0.5 - hw / 2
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
    if marked:
        for n, x, y in [(1, x0 + 200, y0 - 16), (2, ax + 600, y0 + 2), (3, x0 + 150, area_y + 16), (4, hx - 16, hy + 16), (5, ax + 290, cy)]:
            badge(s, x, y, n)
        return "session-parts.svg", s.render(W + M * 2, H + M * 2, "接続中のウィンドウ (番号つき)")
    if folded:
        return "session-folded.svg", s.render(W + M * 2, H + M * 2, "接続中のウィンドウ (ツリーをたたんだ形)")
    return "session.svg", s.render(W + M * 2, H + M * 2, "接続中のウィンドウ (左にツリー、バーとつまみ)")


def session():
    return _session()


def session_parts():
    return _session(marked=True)


def session_folded():
    return _session(folded=True)


def session_empty():
    """接続せずに開いたセッションのウィンドウ。左にツリー、右は案内だけ。"""
    s = Svg()
    W, H = 1180, 600
    x0, y0 = window(s, M, M, W, H, "howdy-rdp - セッション", kind="main")
    border = s.els.pop()
    s.rect(x0 + 1, y0, W - 2, 4, "#C8C8C8")
    area_y = y0 + 4
    pw = 240
    ah = M + H - area_y - 1
    tree_pane(s, x0 + 1, area_y, pw, ah, tree=_idle(SESSION_TREE))
    ax, aw = x0 + 1 + pw, W - 2 - pw
    s.path(f"M{ax},{area_y} H{ax + aw} V{area_y + ah - 8} a8,8 0 0 1 -8,8 H{ax} Z", fill="#F4F5F7")
    s.text(ax + aw / 2, area_y + ah / 2, "左のツリーから接続先を選んでください (ダブルクリックで接続)", 12, "#5F6368", anchor="middle")
    s.add(border)
    return "session-empty.svg", s.render(W + M * 2, H + M * 2, "接続せずに開いたセッションのウィンドウ (左にツリー、右は案内)")


def context_menu(s: Svg, x, y, items, w=236):
    """右クリックのメニュー。items: None (区切り) / (文字, 太字, 選べるか, 右の文字, 星)。高さを返す。"""
    h = sum(9 if i is None else 26 for i in items) + 8
    s.rect(x, y, w, h, "#FDFDFD", "#BFBFBF", rx=7, extra=' filter="url(#sh)"')
    cy = y + 4
    for it in items:
        if it is None:
            s.line(x + 8, cy + 4.5, x + w - 8, cy + 4.5, "#E0E0E0")
            cy += 9
            continue
        text, bold, enabled, right, mark = it
        fg = DARK if enabled else "#A3A3A3"
        if mark is not None:
            star(s, x + 18, cy + 13, 6, mark)
        s.text(x + 34, cy + 13, text, 12, fg, bold=bold)
        if right:
            s.text(x + w - 12, cy + 13, right, 11, GRAY, anchor="end")
        cy += 26
    return h


def host_menu():
    """ツリーのお気に入りと、ホストの右クリックのメニュー。左は接続中、右は接続していないとき。"""
    s = Svg()
    W, H = 760, 600
    tree_h = H - 20
    s.rect(M, M, W, H, "#F4F5F7", "#D5D8DC", rx=8)
    tx, ty = M + 10, M + 10
    tree_pane(s, tx, ty, 240, tree_h, favorites=("web01", "home-pc"))
    s.rect(tx + 0.5, ty + 0.5, 239, tree_h - 1, "none", "#C8C8C8")
    mx = tx + 268
    s.text(mx, ty + 18, "デスクトップで接続中のホスト", 13, DARK, bold=True)
    h = context_menu(s, mx, ty + 34, [
        ("このタブに切り替え", True, True, None, None), ("管理用セッションで接続", False, False, None, None), ("アプリだけ接続", False, True, "▸", None),
        ("切断", False, True, None, None), ("サインアウト…", False, False, None, None), None,
        ("お気に入りから外す", False, True, None, True), None,
        ("セッション一覧 (3)…", False, True, None, None)], 214)
    s.text(mx + 236, ty + 18, "接続していないホスト", 13, DARK, bold=True)
    context_menu(s, mx + 236, ty + 34, [
        ("接続", True, True, None, None), ("管理用セッションで接続", False, True, None, None), ("アプリだけ接続", False, True, "▸", None),
        ("切断", False, False, None, None), ("サインアウト…", False, False, None, None), None,
        ("お気に入りに入れる", False, True, None, False), None,
        ("セッション一覧 (3)…", False, True, None, None)], 214)
    ny = ty + 34 + h + 24
    for t in ["・選べない項目は灰色で残ります。", "・「サインアウト…」は、アプリだけ接続のときに選べます。", "・お気に入りは、ツリーのいちばん上にもまとまります。"]:
        s.text(mx, ny, t, 12, "#444444")
        ny += 22
    return "host-menu.svg", s.render(W + M * 2, H + M * 2, "ホストの右クリックのメニューと、ツリーのお気に入り")


def _spans(s: Svg, x, y, parts):
    """色や太さの違う文字を、すき間なくつなげて出す。parts: (文字, 大きさ, 色, 太字)。"""
    size = max(p[1] for p in parts)
    spans = "".join(
        f'<tspan font-size="{fs}" fill="{fill}" font-weight="{"bold" if bold else "normal"}">{esc(t)}</tspan>'
        for t, fs, fill, bold in parts if t)
    s.add(f'<text class="t" x="{x:g}" y="{y + size * 0.35:g}" xml:space="preserve">{spans}</text>')


def _bar(s: Svg, x, y, typed, ghost, rows, foot, hit="", w=640):
    """コマンド入力欄。rows: (名前, ユーザー, 右の説明, タグ, 選んでいる, チェック)。高さを返す。"""
    rh = 36
    h = 48 + len(rows) * rh + 10 + 28 + 2
    s.rect(x, y, w, h, "#FFFFFF", "#9AA7B8", rx=8, extra=' filter="url(#sh)"')
    s.path(f"M{x + 18},{y + 18} l6,6 l-6,6", stroke="#2563A8", sw=2)
    _spans(s, x + 40, y + 24, [(typed, 18, DARK, False), ("|", 18, "#111111", False), (ghost, 18, "#A9AFB7", False)])
    s.line(x + 1, y + 48, x + w - 1, y + 48, "#E3E6EA")
    cy = y + 53
    for name, user, note, tag, sel, check in rows:
        mid = cy + rh / 2
        if sel:
            s.rect(x + 6, cy + 1, w - 12, rh - 2, "#E6EEF9", rx=5)
            s.rect(x + 6, cy + 9, 3, 18, "#2563A8")
        cx = x + 20
        if check is not None:
            s.rect(cx, mid - 7, 14, 14, "#005FB8" if check else "#FFFFFF", None if check else "#8A8A8A", rx=3)
            if check:
                s.path(f"M{cx + 3},{mid} l3,3 l5,-6", stroke="#FFFFFF", sw=1.6)
            cx += 24
        col = TAGS.get(tag or "")
        s.rect(cx, mid - 5, 10, 10, col or "#FFFFFF", None if col else "#BDBDBD", rx=2)
        cx += 18
        at = name.find(hit) if hit else -1
        parts = [(name, False)] if at < 0 else [(name[:at], False), (hit, True), (name[at + len(hit):], False)]
        _spans(s, cx, mid, [(t, 14, DARK, bold) for t, bold in parts] + ([("  " + user, 12, "#5B626C", False)] if user else []))
        s.text(x + w - 18, mid, note, 12, "#5B626C", anchor="end")
        cy += rh
    s.path(f"M{x + 1},{y + h - 28} H{x + w - 1} V{y + h - 8} a7,7 0 0 1 -7,7 H{x + 8} a7,7 0 0 1 -7,-7 Z", fill="#F5F6F8")
    s.text(x + 17, y + h - 14, foot, 12, "#5B626C")
    return h


def command_bar():
    """コマンド入力欄。ホストを絞っているところ、まとめて選んだところ、セッション一覧。"""
    s = Svg()
    W = 700
    x, y = M + 30, M + 20
    back = len(s.els)
    for title, args in [
        ("ホストを絞る", ("connect br", "anch-fs", [
            ("branch-fs", None, "支店", "本番", True, None), ("branch-pc", None, "支店", None, False, None)],
            "Enter で Windows Hello を通して接続", "br")),
        ("まとめて選ぶ", ("connect branch-*", "", [
            ("branch-fs", None, "支店", "本番", True, True), ("branch-pc", None, "支店", None, False, True)],
            "Enter で 2 台に順番に接続 (Windows Hello は 2 回)　↑↓ と Del で外す")),
        ("セッション一覧", ("list session", "", [
            ("web01", "admin", "09:12 から・メイン", "本番", True, None), ("test-win11", "test", "09:40 から・メイン", "開発", False, None),
            ("home-pc", "me", "10:02 から・別のウィンドウ", None, False, None)],
            "Enter で切り替え　右クリックで切断など　Esc 閉じる")),
    ]:
        s.text(x, y + 8, title, 13, DARK, bold=True)
        y += 24 + _bar(s, x, y + 24, *args) + 24
    page = Svg()
    page.rect(M, M, W, y - M, "#F4F5F7", "#D5D8DC", rx=8)
    s.els[back:back] = page.els
    return "command-bar.svg", s.render(W + M * 2, y + M, "コマンド入力欄 (ホストを絞る・まとめて選ぶ・セッション一覧)")


def folded_strip(s: Svg, x, y, w, h):
    """ツリーをたたんだときの細い帯。» で開く。接続中のホストの色を並べ、今のタブは青で囲む。"""
    s.rect(x, y, w, h, "#F3F2EF")
    s.line(x + w - 0.5, y, x + w - 0.5, y + h, "#DDDBD5")
    s.rect(x + 2.5, y + 4.5, w - 6, 20, "#FFFFFF", "#D0D0D0", rx=4)
    s.text(x + 2 + (w - 5) / 2, y + 15, "»", 13, "#333", anchor="middle")
    cy = y + 4 + 21 + 14
    for n in _hosts(SESSION_TREE):
        _, name, tag, connected, current, user = n
        if not connected:
            continue
        cx = x + (w - 19) / 2
        if current:
            s.rect(cx + 0.5, cy + 0.5, 18, 18, "#DCE8F8", "#2563A8", rx=4)
        s.rect(cx + 4.5, cy + 4.5, 10, 10, TAGS.get(tag or "", "#BDBDBD"), rx=2)
        cy += 22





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
        ("2026/12/14 10:31:22", "切断", "web01", "192.0.2.10", "EXAMPLE\\admin", "3f2a9c41", "01:19:15", "", "タブやウィンドウを閉じて切断しました。"),
        ("2026/12/14 13:05:10", "失敗", "web01", "192.0.2.10", "EXAMPLE\\admin", "3f2a9c41", "", "パスワードかユーザー名が違う", ""),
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
    for i, (k, v) in enumerate([("日時", "2026/12/14 09:12:07 (+09:00)"), ("出来事", "ログオン (connected)"), ("接続先名", "web01"), ("アドレス", "192.0.2.10")]):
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


ALL = [main, main_parts, detail_connected, detail_apps, session, session_parts, session_folded, session_empty, host_menu, command_bar, log_viewer]

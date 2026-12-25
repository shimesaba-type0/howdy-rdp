"""紹介と使い方のページの絵 (しくみの図・接続の流れ・アプリだけ接続のデスクトップ)。"""

from svgkit import DARK, GRAY, Svg, badge, blend, button, tw, window
from windows import GROUPS, M, TAGS, detail_panel, remote_desktop, tree_pane

BLUE = "#2563A8"


def arrow(s: Svg, x1, y, x2, color="#7A8696"):
    s.line(x1, y, x2 - 8, y, color, sw=2.5)
    s.path(f"M{x2 - 10},{y - 6} L{x2},{y} L{x2 - 10},{y + 6} Z", fill=color)


def face_icon(s: Svg, cx, cy, color=BLUE):
    for sx in (-1, 1):
        for sy in (-1, 1):
            s.path(f"M{cx + sx * 15},{cy + sy * 8} V{cy + sy * 15} H{cx + sx * 8}", stroke=color, sw=2.2)
    s.circle(cx - 5, cy - 4, 1.9, color)
    s.circle(cx + 5, cy - 4, 1.9, color)
    s.path(f"M{cx - 6},{cy + 4} q6,6 12,0", stroke=color, sw=2.2)


def finger_icon(s: Svg, cx, cy, color=BLUE):
    for r in (4, 9, 14):
        s.path(f"M{cx - r},{cy + 13} V{cy} a{r},{r} 0 0 1 {2 * r},0 V{cy + 13 - r / 3:g}", stroke=color, sw=2.2)


def pin_icon(s: Svg, cx, cy, color=BLUE):
    s.rect(cx - 18, cy - 11, 36, 22, "#FFFFFF", color, rx=5, sw=2.2)
    for i in range(4):
        s.circle(cx - 10.5 + i * 7, cy, 2.1, color)


def hello_card(s: Svg, x, y, w, h):
    """Windows Hello の確認。本物の画面ではなく、顔・指紋・PIN の印だけの絵。"""
    s.rect(x, y, w, h, "#EAF2FC", "#8BB0E4", rx=12, sw=1.5)
    s.text(x + w / 2, y + 24, "Windows Hello", 15, DARK, bold=True, anchor="middle")
    cy = y + h / 2 + 12
    for i, icon in enumerate([face_icon, finger_icon, pin_icon]):
        icon(s, x + w / 2 + (i - 1) * w * 0.29, cy)


def lock_icon(s: Svg, cx, cy, color="#1B6B35"):
    s.path(f"M{cx - 8},{cy - 2} v-6 a8,8 0 0 1 16,0 v6", stroke=color, sw=3)
    s.rect(cx - 13, cy - 3, 26, 19, color, rx=4)
    s.circle(cx, cy + 6, 2.6, "#FFFFFF")


def _box(s: Svg, x, y, w, h, title, sub, fill="#FFFFFF", stroke="#C9CED6", icon=None):
    s.rect(x, y, w, h, fill, stroke, rx=12, sw=1.5)
    ty = y + h / 2 - (11 if sub else 0)
    if icon:
        icon(s, x + w / 2, y + 28)
        ty = y + 62
    s.text(x + w / 2, ty, title, 15, DARK, bold=True, anchor="middle")
    if sub:
        s.text(x + w / 2, ty + 23, sub, 12.5, "#4A5563", anchor="middle")


def _hello_flow(name, title, words):
    s = Svg()
    W, H = 900, 330
    s.rect(M, M, W, H, "#F7F9FB", "#D5D8DC", rx=12)
    bw, bh, gap = 236, 100, 52
    x1 = M + (W - bw * 3 - gap * 2) / 2
    x2, x3 = x1 + bw + gap, x1 + (bw + gap) * 2
    for i, (head, left, right) in enumerate(words):
        y = M + 18 + i * 152
        s.text(x1, y + 10, head, 15, BLUE, bold=True)
        y += 28
        _box(s, x1, y, bw, bh, *left)
        arrow(s, x1 + bw + 8, y + bh / 2, x2 - 6)
        hello_card(s, x2, y, bw, bh)
        arrow(s, x2 + bw + 8, y + bh / 2, x3 - 6)
        if i == 0:
            _box(s, x3, y, bw, bh, *right, fill="#EDF8F0", stroke="#9FD3AF", icon=lock_icon)
        else:
            _box(s, x3, y, bw, bh, *right)
    return name, s.render(W + M * 2, H + M * 2, title)


def hello_flow():
    return _hello_flow("hello-flow.svg", "パスワードを保存するときも、接続するときも Windows Hello を通る", [
        ("保存するとき", ("パスワードを入れる", "ホストの追加で「保存」を押す"), ("暗号化して保存", "この PC でしか開けない")),
        ("接続するとき", ("ホストを選んで接続", "パスワードは打たない"), ("つながる", "保存したパスワードでサインイン")),
    ])


def hello_flow_en():
    return _hello_flow("hello-flow.en.svg", "Windows Hello guards the password both when saving and when connecting", [
        ("When you save", ("Type the password", "and save the host"), ("Encrypted and stored", "Only this PC can open it")),
        ("When you connect", ("Pick a host", "No password to type"), ("Connected", "Signed in with the stored password")),
    ])


def _scaled(s: Svg, x, y, k, draw):
    inner = Svg()
    draw(inner)
    s.add(f'<g transform="translate({x:g},{y:g}) scale({k:g})">')
    s.els.extend(inner.els)
    s.add("</g>")


def connect_steps():
    """接続の 3 段: 接続ボタン → Windows Hello → つながった画面。"""
    s = Svg()
    W, H = 1100, 330
    s.rect(M, M, W, H, "#F7F9FB", "#D5D8DC", rx=12)
    top = M + 30

    def detail(p: Svg):
        # 詳細の上のほう (接続ボタンまで) だけを見せる
        p.add('<clipPath id="cut"><rect x="0" y="0" width="360" height="290"/></clipPath><g clip-path="url(#cut)">')
        detail_panel(p, 0, 0, 360, 700)
        p.add("</g>")
        p.rect(0, 0, 360, 290, "none", "#C8C8C8")

    k = 0.92
    _scaled(s, M + 30, top, k, detail)
    x = M + 30 + 360 * k
    arrow(s, x + 12, M + H / 2, x + 52)
    hx, hw = x + 62, 210
    hello_card(s, hx, M + H / 2 - 62, hw, 124)
    arrow(s, hx + hw + 10, M + H / 2, hx + hw + 50)

    def session(p: Svg):
        g, line = GROUPS["本社"], TAGS["本番"]
        x0, y0 = window(p, 0, 0, 620, 400, "[本社] web01 - howdy-rdp", kind="main", title_back=g, body="#000000", border=blend(g, "#000000", 0.35))
        border = p.els.pop()
        p.rect(x0 + 1, y0, 618, 4, line)
        tree_pane(p, x0 + 1, y0 + 4, 240, 400 - 32 - 5, tree=APP_TREE)
        remote_desktop(p, x0 + 241, y0 + 4, 378, 400 - 32 - 5)
        p.rect(x0 + 241 + 129, y0 + 4, 120, 7, line, rx=3)
        p.add(border)

    sx = hx + hw + 62
    sk = (M + W - 30 - sx) / 620
    _scaled(s, sx, M + H / 2 - 400 * sk / 2, sk, session)
    badge(s, M + 30 + 36 * k, top + 234 * k, 1, 13)
    badge(s, hx, M + H / 2 - 62, 2, 13)
    badge(s, sx - 6, M + H / 2 - 400 * sk / 2 - 4, 3, 13)
    return "connect-steps.svg", s.render(W + M * 2, H + M * 2, "接続の流れ。接続ボタンを押し、Windows Hello で確認すると、つながる")


APP_TREE = [
    ("group", "本社", "本社", [
        ("host", "dc01", "本番", False, False, "admin"),
        ("host", "web01", "本番", True, True, "EXAMPLE\\admin"),
        ("group", "検証ラボ", "本社", [("host", "test-win11", "開発", False, False, "tester")]),
    ]),
    ("group", "支店", "支店", [("host", "jump01", "本番", False, False, "EXAMPLE\\ops")]),
]


def app_only():
    """アプリだけ接続。手元のデスクトップに、接続先のアプリの窓が普通の窓で出る。"""
    s = Svg()
    W, H = 1180, 640
    s.rect(M, M, W, H, "#4B5E73", rx=8)
    s.path(f"M{M},{M + H} V{M + 330} C{M + 300},{M + 180} {M + 620},{M + 520} {M + W},{M + 240} V{M + H} Z", fill="#566B82")
    s.text(M + W - 24, M + 24, "手元のデスクトップ", 15, "#FFFFFF", bold=True, anchor="end")
    tb = M + H - 44
    s.rect(M, tb, W, 44, "#E9EDF2")
    for i, color in enumerate(["#3B82F6", "#64748B", BLUE, "#E0A100"]):
        s.rect(M + W / 2 - 76 + i * 40, tb + 10, 24, 24, color, rx=5)
        if i >= 2:
            s.rect(M + W / 2 - 70 + i * 40, tb + 37, 12, 3, BLUE, rx=1.5)

    # howdy-rdp のセッションのウィンドウ (アプリのタブ)
    g, line = GROUPS["本社"], TAGS["本番"]
    wx, wy, ww, wh = M + 30, M + 40, 802, 378
    x0, y0 = window(s, wx, wy, ww, wh, "[本社] web01 (アプリ) - howdy-rdp", kind="main", title_back=g, body="#202024", border=blend(g, "#000000", 0.35))
    border = s.els.pop()
    s.rect(x0 + 1, y0, ww - 2, 4, line)
    ay = y0 + 4
    tree_pane(s, x0 + 1, ay, 240, wy + wh - ay - 1, tree=APP_TREE)
    px = x0 + 241 + 20
    s.rect(x0 + 241 + 280 - 60, ay, 120, 7, line, rx=3)
    s.text(px, ay + 32, "アプリだけ接続", 16.8, "#FFFFFF", bold=True)
    y = ay + 52
    y += s.lines(px, y, "接続中です。アプリは手元のデスクトップに、別の窓で出ます。\n「切断」かタブを閉じると切断します。切断してもアプリは接続先で開いたまま残り、次に接続したときに戻ってきます。アプリも全部閉じて終わるときは、「アプリを開く」のメニューの「サインアウト」を使います。", 12, "#FFFFFF", maxw=510) + 10
    y += s.lines(px, y, "この接続で開いたアプリ: イベント ビューアー", 12, "#B8BCC4") + 4
    y += s.lines(px, y, "手元に出ているアプリの窓: 1 個", 12, "#B8BCC4") + 10
    y += s.lines(px, y, "イベント ビューアー を開きました。手元のデスクトップに窓が出ます。", 12, "#FFFFFF") + 16
    bw = button(s, px, y, "アプリを開く ▾")
    button(s, px + bw + 8, y, "切断")
    s.add(border)

    # 接続先のアプリの窓 (グループの色の枠が付く)
    ex, ey, ew, eh = M + 560, M + 300, 580, 276
    x0, y0 = window(s, ex, ey, ew, eh, "イベント ビューアー", kind="plain", body="#FFFFFF")
    border = s.els.pop()
    s.rect(x0 + ew - 46 * 2 + 18, y0 - 21, 10, 10, "none", "#404040", rx=1.5)
    s.line(x0 + ew - 46 * 3 + 18, y0 - 16, x0 + ew - 46 * 3 + 28, y0 - 16, "#404040")
    s.rect(x0 + 1, y0, ew - 2, 24, "#F7F7F7")
    mx = x0 + 12
    for t in ["ファイル(F)", "操作(A)", "表示(V)", "ヘルプ(H)"]:
        s.text(mx, y0 + 12, t, 12, DARK)
        mx += tw(t) + 16
    ty = y0 + 25
    s.line(x0 + 1, ty, x0 + ew - 1, ty, "#DDDDDD")
    for i, (t, ind) in enumerate([("イベント ビューアー (ローカル)", 0), ("カスタム ビュー", 1), ("Windows ログ", 1), ("Application", 2), ("セキュリティ", 2), ("システム", 2)]):
        if t == "システム":
            s.rect(x0 + 4, ty + 8 + i * 22, 186, 20, "#CCE4F7")
        s.text(x0 + 12 + ind * 14, ty + 18 + i * 22, t, 12, DARK)
    s.line(x0 + 194, ty, x0 + 194, ey + eh - 1, "#DDDDDD")
    cols = [("レベル", 100), ("日付と時刻", 160), ("イベント ID", 90)]
    rows = [("情報", "2026/12/14 09:10:12", "7036"), ("警告", "2026/12/14 08:57:41", "1014"), ("情報", "2026/12/14 08:30:05", "7036"), ("エラー", "2026/12/14 07:12:30", "7031"), ("情報", "2026/12/14 06:00:00", "6013")]
    for r, row in enumerate([[c[0] for c in cols], *rows]):
        cx = x0 + 206
        for (_, cw), v in zip(cols, row):
            s.text(cx, ty + 16 + r * 24, v, 12, GRAY if r == 0 else DARK)
            cx += cw
        s.line(x0 + 195, ty + 28 + r * 24, x0 + ew - 1, ty + 28 + r * 24, "#EEEEEE")
    s.add(border)
    s.rect(ex + 1.5, ey + 1.5, ew - 3, eh - 3, "none", g, rx=7, sw=3)
    badge(s, ex - 6, ey - 4, 1, 13)
    badge(s, wx + 300, wy + 16, 2, 13)
    return "app-only.svg", s.render(W + M * 2, H + M * 2, "アプリだけ接続。接続先のアプリの窓が、手元のデスクトップに普通の窓で出る")


ALL = [hello_flow, hello_flow_en, connect_steps, app_only]

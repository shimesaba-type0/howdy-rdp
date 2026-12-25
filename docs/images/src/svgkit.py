"""howdy-rdp の画面イメージ (SVG) を描くための小さな道具。

本物の画面を撮ったものではなく、コード (src/HowdyRdp.App) の文言・色・並びを元に手で描いた図です。
文字は SVG の text のまま残しています (差分が読める・検索できる)。
フォントは見る環境のものを使うので、Windows 以外では少し違って見えます。
"""

from __future__ import annotations

import html

FONT = "'Segoe UI','Yu Gothic UI','Meiryo UI',Meiryo,'Hiragino Sans','Noto Sans JP',sans-serif"
MONO = "Consolas,'Cascadia Mono',Menlo,'Noto Sans Mono',monospace"

FS = 12  # 9pt (96dpi)
GRAY = "#6D6D6D"  # SystemColors.GrayText に近い色
DARK = "#202124"
DIALOG = "#F0F0F0"  # SystemColors.Control
ACCENT = "#005FB8"

# パレット (Core の HostColors と同じ値)
C = {
    "淡い赤": "#F7C7C5", "淡いオレンジ": "#F7D9C5", "淡い山吹": "#F7E6C5", "淡い黄": "#F7F2C5",
    "淡い黄緑": "#E2F7C5", "淡い緑": "#C5F7D1", "淡い青緑": "#C5F7ED", "淡い水色": "#C5EDF7",
    "淡い青": "#C5DAF7", "淡い藍": "#C5C9F7", "淡い紫": "#DCC5F7", "淡いピンク": "#F7C5E2",
    "赤": "#E48E8B", "オレンジ": "#E4AF8B", "山吹": "#E4C68B", "黄": "#E4DB8B", "黄緑": "#BFE48B",
    "緑": "#8BE4A1", "青緑": "#8BE4D2", "水色": "#8BD2E4", "青": "#8BB0E4", "藍": "#8B93E4",
    "紫": "#B58BE4", "ピンク": "#E48BBF",
}


def esc(s: str) -> str:
    return html.escape(s, quote=True)


def blend(a: str, b: str, t: float) -> str:
    """a に b を t の割合で混ぜる。"""
    pa = [int(a[i:i + 2], 16) for i in (1, 3, 5)]
    pb = [int(b[i:i + 2], 16) for i in (1, 3, 5)]
    return "#" + "".join(f"{round(x + (y - x) * t):02X}" for x, y in zip(pa, pb))


def char_w(ch: str, mono: bool) -> float:
    o = ord(ch)
    if o >= 0x2E80 or 0xFF00 <= o <= 0xFFEF:
        return 1.0
    if mono:
        return 0.55
    if ch == " ":
        return 0.28
    if ch in "il.,:;'|!":
        return 0.25
    if ch in "frtj()[]-/\\":
        return 0.36
    if ch.isupper() or ch in "mwMW@%&":
        return 0.66
    if ch.isdigit():
        return 0.55
    return 0.52


def tw(s: str, size: float = FS, bold: bool = False, mono: bool = False) -> float:
    w = sum(char_w(c, mono) for c in s) * size
    return w * (1.05 if bold and not mono else 1.0)


def wrap(text: str, maxw: float, size: float = FS) -> list[str]:
    out: list[str] = []
    for para in text.split("\n"):
        line, w = "", 0.0
        for ch in para:
            cw = char_w(ch, False) * size
            if w + cw > maxw and line:
                # 行頭に来てはいけない記号はぶら下げる
                if ch in "、。)」』，．":
                    line += ch
                    out.append(line)
                    line, w = "", 0.0
                    continue
                # 英数字の単語の途中では切らない
                carry = ""
                if ch.isascii() and ch.isalnum():
                    i = len(line)
                    while i > 0 and line[i - 1].isascii() and line[i - 1] not in " ":
                        i -= 1
                    if 0 < i < len(line):
                        line, carry = line[:i], line[i:]
                while line and line[-1] in "「『(（":
                    carry, line = line[-1] + carry, line[:-1]
                out.append(line.rstrip())
                line, w = carry, tw(carry, size)
                if ch == " ":
                    continue
            line += ch
            w += cw
        out.append(line)
    return out


class Svg:
    def __init__(self) -> None:
        self.els: list[str] = []

    def add(self, s: str) -> None:
        self.els.append(s)

    def rect(self, x, y, w, h, fill="none", stroke=None, rx=0, sw=1, extra=""):
        st = f' stroke="{stroke}" stroke-width="{sw}"' if stroke else ""
        r = f' rx="{rx}"' if rx else ""
        self.add(f'<rect x="{x:g}" y="{y:g}" width="{w:g}" height="{h:g}"{r} fill="{fill}"{st}{extra}/>')

    def line(self, x1, y1, x2, y2, stroke="#000", sw=1, extra=""):
        self.add(f'<line x1="{x1:g}" y1="{y1:g}" x2="{x2:g}" y2="{y2:g}" stroke="{stroke}" stroke-width="{sw}"{extra}/>')

    def circle(self, cx, cy, r, fill="none", stroke=None, sw=1):
        st = f' stroke="{stroke}" stroke-width="{sw}"' if stroke else ""
        self.add(f'<circle cx="{cx:g}" cy="{cy:g}" r="{r:g}" fill="{fill}"{st}/>')

    def path(self, d, fill="none", stroke=None, sw=1, extra=""):
        st = f' stroke="{stroke}" stroke-width="{sw}"' if stroke else ""
        self.add(f'<path d="{d}" fill="{fill}"{st}{extra}/>')

    def text(self, x, y, s, size=FS, fill=DARK, bold=False, mono=False, anchor=None, italic=False):
        """y は文字の縦の中心。"""
        cls = "m" if mono else "t"
        b = ' font-weight="bold"' if bold else ""
        a = f' text-anchor="{anchor}"' if anchor else ""
        i = ' font-style="italic"' if italic else ""
        base = y + size * 0.35
        self.add(f'<text class="{cls}" x="{x:g}" y="{base:g}" font-size="{size:g}" fill="{fill}"{b}{a}{i}>{esc(s)}</text>')

    def lines(self, x, y, text, size=FS, fill=DARK, bold=False, mono=False, lh=None, maxw=None):
        """上端 y から複数行。高さを返す。"""
        lh = lh or round(size * 1.38)
        ls = wrap(text, maxw, size) if maxw else text.split("\n")
        for i, s in enumerate(ls):
            self.text(x, y + lh * i + lh / 2, s, size, fill, bold, mono)
        return lh * len(ls)

    def render(self, w, h, title: str) -> str:
        head = (
            f'<svg xmlns="http://www.w3.org/2000/svg" width="{w:g}" height="{h:g}" viewBox="0 0 {w:g} {h:g}" role="img">\n'
            f"<title>{esc(title)}</title>\n"
            "<defs><filter id=\"sh\" x=\"-10%\" y=\"-10%\" width=\"120%\" height=\"125%\">"
            "<feDropShadow dx=\"0\" dy=\"4\" stdDeviation=\"6\" flood-color=\"#000\" flood-opacity=\"0.18\"/></filter></defs>\n"
            f"<style>.t{{font-family:{FONT}}}.m{{font-family:{MONO}}}</style>\n"
        )
        return head + "\n".join(self.els) + "\n</svg>\n"


# ---- 部品 ----

def app_icon(s: Svg, x, y, size=16):
    k = size / 32
    s.rect(x + 2 * k, y + 3 * k, 19 * k, 15 * k, "#60A5FA", rx=2.5 * k)
    s.rect(x + 4 * k, y + 7 * k, 15 * k, 9 * k, "#DBEAFE", rx=0.6 * k)
    s.rect(x + 10 * k, y + 10 * k, 20 * k, 20 * k, "#1D4ED8", rx=2.5 * k)
    s.rect(x + 12 * k, y + 14 * k, 16 * k, 14 * k, "#FFFFFF", rx=0.6 * k)
    cx, cy = x + 20 * k, y + 21 * k
    for r in (1.6, 3.4, 5.2):
        s.circle(cx, cy, r * k, stroke="#1D4ED8", sw=max(0.8, 1.1 * k))


def window(s: Svg, x, y, w, h, title, kind="dialog", title_back="#FFFFFF", body=DIALOG, border="#A0A0A0", title_fill=None):
    """Windows 11 風の枠。kind: dialog (✕ だけ) / main (— ▢ ✕) / tool (枠のみ)。中の左上を返す。"""
    th = 32
    s.rect(x, y, w, h, body, border, rx=8, extra=' filter="url(#sh)"')
    # タイトル バー (上だけ角丸)
    s.path(f"M{x},{y + th} V{y + 8} a8,8 0 0 1 8,-8 H{x + w - 8} a8,8 0 0 1 8,8 V{y + th} Z", fill=title_fill or title_back)
    s.line(x, y + th, x + w, y + th, blend(title_back, "#000000", 0.12))
    tx = x + 12
    if kind != "plain":
        app_icon(s, tx, y + 8, 16)
        tx += 26
    fg = DARK
    s.text(tx, y + th / 2, title, FS, fg)
    bx = x + w
    gl = blend(title_back, "#000000", 0.75)
    # ✕
    bx -= 46
    cx, cy = bx + 23, y + th / 2
    s.line(cx - 5, cy - 5, cx + 5, cy + 5, gl)
    s.line(cx - 5, cy + 5, cx + 5, cy - 5, gl)
    if kind == "main":
        bx -= 46
        s.rect(bx + 18, y + th / 2 - 5, 10, 10, "none", gl, rx=1.5)
        bx -= 46
        s.line(bx + 18, y + th / 2, bx + 28, y + th / 2, gl)
    # 外枠を上に重ねる
    s.rect(x, y, w, h, "none", border, rx=8)
    return x, y + th


def button(s: Svg, x, y, text, w=None, h=23, default=False, enabled=True, bold=False, minw=75):
    w = w or max(minw, tw(text, FS, bold) + 18)
    s.rect(x + 0.5, y + 0.5, w - 1, h - 1, "#FDFDFD" if enabled else "#F5F5F5", "#0067C0" if default else "#C9C9C9", rx=4, sw=1.5 if default else 1)
    s.line(x + 4, y + h - 0.5, x + w - 4, y + h - 0.5, "#A8A8A8" if enabled else "#DDDDDD")
    s.text(x + w / 2, y + h / 2, text, FS, DARK if enabled else "#A0A0A0", bold, anchor="middle")
    return w


def textbox(s: Svg, x, y, w, text="", placeholder="", mono=False, h=23, password=False, enabled=True, readonly=False):
    s.rect(x + 0.5, y + 0.5, w - 1, h - 1, "#F7F7F7" if (readonly or not enabled) else "#FFFFFF", "#8A8A8A" if enabled else "#CCCCCC", rx=2)
    if password and text:
        for i in range(len(text)):
            s.circle(x + 8 + i * 7, y + h / 2, 2.4, "#333333")
    elif text:
        s.text(x + 5, y + h / 2, text, FS, DARK if enabled else "#999999", mono=mono)
    elif placeholder:
        s.text(x + 5, y + h / 2, placeholder, FS, "#8E8E8E")


def combo(s: Svg, x, y, w, text, h=23, enabled=True):
    s.rect(x + 0.5, y + 0.5, w - 1, h - 1, "#FFFFFF" if enabled else "#F5F5F5", "#8A8A8A" if enabled else "#CCCCCC", rx=2)
    s.text(x + 5, y + h / 2, text, FS, DARK if enabled else "#999999")
    ax, ay = x + w - 13, y + h / 2
    s.path(f"M{ax - 4},{ay - 2} L{ax},{ay + 2} L{ax + 4},{ay - 2}", stroke="#444444", sw=1.2)


def numeric(s: Svg, x, y, w, text, h=23, enabled=True):
    textbox(s, x, y, w, text, enabled=enabled)
    ax = x + w - 10
    s.path(f"M{ax - 3},{y + 9} L{ax},{y + 6} L{ax + 3},{y + 9}", stroke="#444", sw=1)
    s.path(f"M{ax - 3},{y + 14} L{ax},{y + 17} L{ax + 3},{y + 14}", stroke="#444", sw=1)


def checkbox(s: Svg, x, y, text, checked=False, enabled=True, h=19):
    """y は行の上端。幅を返す。"""
    cy = y + h / 2
    fg = DARK if enabled else "#A0A0A0"
    if checked:
        s.rect(x, cy - 7, 14, 14, ACCENT if enabled else "#B5B5B5", rx=3)
        s.path(f"M{x + 3.2},{cy} L{x + 6},{cy + 3} L{x + 11},{cy - 3.5}", stroke="#FFFFFF", sw=1.6)
    else:
        s.rect(x + 0.5, cy - 6.5, 13, 13, "#FFFFFF", "#6E6E6E" if enabled else "#BBBBBB", rx=3)
    s.text(x + 20, cy, text, FS, fg)
    return 20 + tw(text)


def radio(s: Svg, x, y, text, checked=False, enabled=True, h=19):
    cy = y + h / 2
    fg = DARK if enabled else "#A0A0A0"
    if checked:
        s.circle(x + 7, cy, 6.5, ACCENT if enabled else "#B5B5B5")
        s.circle(x + 7, cy, 3, "#FFFFFF")
    else:
        s.circle(x + 7, cy, 6.5, "#FFFFFF", "#6E6E6E" if enabled else "#BBBBBB")
    s.text(x + 20, cy, text, FS, fg)
    return 20 + tw(text)


def chip(s: Svg, x, y, text, fill, h=18, fg=DARK, bold=True, stroke=None, size=11, dashed=False, padx=8):
    w = tw(text, size, bold) + padx * 2
    extra = ' stroke-dasharray="3 2"' if dashed else ""
    s.rect(x + 0.5, y + 0.5, w - 1, h - 1, fill, stroke, rx=h / 2, extra=extra)
    s.text(x + w / 2, y + h / 2, text, size, fg, bold, anchor="middle")
    return w


def swatch(s: Svg, x, y, color, size=16):
    s.rect(x + 0.5, y + 0.5, size - 1, size - 1, color, "#8A8A8A", rx=2)


def badge(s: Svg, cx, cy, n, r=11):
    """説明の番号。画面にはないものなので、画面で使わない色にする。"""
    s.circle(cx, cy, r + 2, "#FFFFFF")
    s.circle(cx, cy, r, "#C2410C")
    s.text(cx, cy, str(n), 13, "#FFFFFF", bold=True, anchor="middle")


class Flow:
    """上から下へ部品を並べる (WinForms の FlowLayoutPanel の代わり)。"""

    def __init__(self, s: Svg, x, y):
        self.s, self.x, self.y, self.right = s, x, y, x

    def note_right(self, r):
        self.right = max(self.right, r)

    def gap(self, h):
        self.y += h

    def label(self, text, maxw=None, fill=DARK, bold=False, size=FS):
        self.y += 3
        h = self.s.lines(self.x, self.y, text, size, fill, bold, maxw=maxw)
        ws = wrap(text, maxw, size) if maxw else text.split("\n")
        self.note_right(self.x + max(tw(t, size, bold) for t in ws))
        self.y += h + 3

    def caption(self, text):
        self.y += 8
        self.s.text(self.x, self.y + 8, text, FS, GRAY)
        self.note_right(self.x + tw(text))
        self.y += 16 + 2

    def note(self, text, maxw=360):
        self.y += 4
        h = self.s.lines(self.x, self.y, text, FS, GRAY, maxw=maxw)
        self.note_right(self.x + min(maxw, max(tw(t) for t in wrap(text, maxw))))
        self.y += h + 4

    def row(self, h=23, pad=3):
        """横に並べる 1 行。(x, y) を返し、y を進める。"""
        y = self.y + pad
        self.y += h + pad * 2
        return self.x, y


def dialog(name: str, title: str, draw, min_w=0, pad=(16, 12, 16, 4), buttons=("保存", "キャンセル"), body=DIALOG, ok_badge=None):
    """draw(flow) で中身を描き、大きさに合わせて枠を付ける。"""
    s = Svg()
    m = 18  # 影の余白
    idx = len(s.els)
    f = Flow(s, m + pad[0], m + 32 + pad[1])
    draw(f)
    content_right = max(f.right, m + min_w)
    y = f.y + pad[3]
    w = content_right + pad[2] - m
    # ボタン (右から)
    btn_h = 0
    if buttons:
        y += 8
        widths = []
        for i, b in enumerate(reversed(buttons)):
            widths.append(max(88 if i == len(buttons) - 1 else 75, tw(b) + 18))
        total = sum(widths) + 6 * (len(widths) - 1)
        w = max(w, total + 16)
        bx = m + w - 8
        btn_els = Svg()
        for b, bw in zip(reversed(buttons), widths):
            bx -= bw
            button(btn_els, bx, y, b, bw, default=(b == buttons[0] and len(buttons) > 1))
            if ok_badge and b == buttons[0]:
                badge(btn_els, bx - 18, y + 11.5, ok_badge)
            bx -= 6
        btn_h = 23 + 8
    h = (y + btn_h) - m
    frame = Svg()
    window(frame, m, m, w, h, title)
    # 枠の外枠線は最後に描きたいので分ける
    border = frame.els.pop()
    s.els[idx:idx] = frame.els
    if buttons:
        s.els.extend(btn_els.els)
    s.els.append(border)
    return name, s.render(w + m * 2, h + m * 2, title)

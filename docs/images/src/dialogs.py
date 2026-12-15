"""ダイアログの画面イメージ。"""

from svgkit import (C, DARK, GRAY, Flow, blend, button, checkbox, combo, dialog, numeric, radio, swatch, textbox, tw)

HOST_GUID = "3f2a9c41-7b1e-4d5a-9c2f-8e6b1d0a4c77"


def host_edit():
    def draw(f: Flow):
        s = f.s
        f.caption("表示名")
        x, y = f.row()
        textbox(s, x, y, 340, "web01")
        # ホスト名とポート
        f.y += 8
        cap = "ホスト名か IP アドレス (「:ポート」をつけるとポートの欄に移します)"
        px = f.x + tw(cap) + 12
        s.text(f.x, f.y + 8, cap, 12, GRAY)
        s.text(px, f.y + 8, "ポート", 12, GRAY)
        f.note_right(px + 80)
        f.y += 18
        x, y = f.row()
        textbox(s, x, y, 250, "192.0.2.10")
        numeric(s, px, y, 80, "3389")
        f.caption("ユーザー名")
        x, y = f.row()
        textbox(s, x, y, 340, "EXAMPLE\\admin")
        f.caption("タグ (本番・開発・AD・監視 など、いくつでも。色はホスト一覧の「タグの色…」で決めます)")
        x, y = f.row()
        textbox(s, x, y, 360, "本番, AD")
        f.note("色が付くのは 1 ホスト 2 個まで (色つきが先頭に並びます)。ホストの線の色は、ホストの色を決めていなければ、色つきタグの 1 個目の色です。", 380)
        f.caption("グループとホストの色")
        x, y = f.row()
        combo(s, x, y, 240, "本社")
        swatch(s, x + 248, y + 3, C["赤"], 17)
        s.text(x + 272, y + 11.5, "タグ「本番」の色: 赤", 12, DARK)
        button(s, x + 272 + tw("タグ「本番」の色: 赤") + 10, y, "色…")
        f.note_right(x + 272 + tw("タグ「本番」の色: 赤") + 10 + 75)
        f.caption("パスワードの保管先")
        x, y = f.row()
        combo(s, x, y, 200, "内蔵")
        f.caption("パスワード")
        x, y = f.row()
        textbox(s, x, y, 340, "", "保存済み (変えるときだけ入力)")
        checkbox(s, x + 350, y + 2, "表示")
        f.note("入力して「保存」を押すと Windows Hello で確認し、暗号化して保存し直します。空欄なら今のパスワードのままです。", 380)
        f.caption("接続の設定 (画面・ローカル リソース・エクスペリエンス)")
        x, y = f.row(19, 1)
        radio(s, x, y, "既定の設定を使う (設定で変えられます)", True)
        x, y = f.row(23, 1)
        w = radio(s, x, y + 2, "このホストだけの設定を使う", False)
        button(s, x + w + 10, y, "接続の設定…", enabled=False)
        f.note("1920 × 1080、32 ビット", 380)
        f.caption("メモ")
        x, y = f.row(72)
        textbox(s, x, y, 360, h=72)
        s.text(x + 5, y + 12, "社内ポータルの Web サーバー。", 12, DARK)
        s.text(x + 5, y + 28, "再起動は 22 時以降。", 12, DARK)
        f.caption("ホスト ID (接続ログの hostId と同じ。ロック中のログのファイル名には先頭 8 文字が入ります)")
        x, y = f.row()
        textbox(s, x, y, 290, HOST_GUID, mono=True, readonly=True)
        s.text(x + 298, y + 11.5, "短い ID: 3f2a9c41", 12, GRAY)
        button(s, x + 298 + tw("短い ID: 3f2a9c41") + 8, y, "コピー")

    return dialog("host-edit.svg", "ホストの編集", draw)


def password_prompt():
    def draw(f: Flow):
        f.label("test-win11 のパスワードはまだ保存されていません。")
        f.caption("ユーザー: tester")
        f.caption("パスワード")
        x, y = f.row()
        textbox(f.s, x, y, 320, "xxxxxxxxxx", password=True)
        f.note_right(x + 320)
        x, y = f.row(19)
        checkbox(f.s, x, y, "内蔵に保存する (Windows Hello で確認して暗号化)", True)

    return dialog("password-prompt.svg", "パスワードの入力", draw, buttons=("接続", "キャンセル"))


def unlock():
    def draw(f: Flow):
        s = f.s
        f.label("ホスト一覧はロックされています。マスターパスワードを入れるか、「Windows Hello」を押してください。", 420)
        f.caption("マスターパスワード")
        x, y = f.row()
        textbox(s, x, y, 320)
        w = button(s, x + 328, y, "開く", default=True)
        button(s, x + 328 + w + 6, y, "Windows Hello")
        f.note_right(x + 328 + w + 6 + 110)
        x, y = f.row(19, 1)
        checkbox(s, x, y, "表示する")
        x, y = f.row(19, 1)
        checkbox(s, x, y, "Windows Hello を優先する (この画面で Hello を自動で出す)")
        f.gap(6)
        s.text(f.x, f.y + 8, "どちらでも開けないとき", 12, "#0066CC")
        s.line(f.x, f.y + 15, f.x + tw("どちらでも開けないとき"), f.y + 15, "#0066CC")
        f.gap(20)

    return dialog("unlock.svg", "howdy-rdp - ホスト一覧を開く", draw, buttons=("終了",))


def startup_lock():
    def draw(f: Flow):
        s = f.s
        f.note("ロックすると、ホスト一覧 (ホスト名・IP アドレス・ユーザー名・グループ・色・メモ) をまるごと暗号化し、起動のたびに Windows Hello かマスターパスワードで開きます。両方にしておくと、ふだんは Hello で開き、Hello が使えないときはマスターパスワードで開けます。PC を乗っ取られても、ツールを起動しただけでは接続先の一覧を見られません。接続ごとのパスワードは今までどおり、接続のたびに Hello で確認します。", 460)
        f.caption("起動時のロック")
        for text, on, indent in [
            ("ロックしない (ホスト一覧は暗号化しない)", False, 0),
            ("Windows Hello でも、マスターパスワードでも開ける (おすすめ)", True, 0),
            ("Windows Hello を優先する (起動時に Hello を自動で出す。キャンセルするとマスターパスワード)", False, 20),
            ("Windows Hello だけで開く", False, 0),
            ("マスターパスワードだけで開く", False, 0),
        ]:
            x, y = f.row(19, 1)
            if indent:
                f.note_right(x + indent + checkbox(s, x + indent, y, text, on))
            else:
                f.note_right(x + radio(s, x, y, text, on))
        f.caption("マスターパスワード")
        x, y = f.row()
        textbox(s, x, y, 300)
        s.rect(x + 1, y + 1, 298, 21, "#FFFFFF")
        for i in range(38):
            s.circle(x + 8 + i * 7.5, y + 11.5, 2.4, "#333333")
        w = button(s, x + 308, y, "自動で作る")
        f.note_right(x + 308 + w + 6 + button(s, x + 308 + w + 6, y, "コピー"))
        f.note("41 文字", 300)
        x, y = f.row(19, 1)
        checkbox(s, x, y, "マスターパスワードを表示する")
        f.caption("マスターパスワード (確認)")
        x, y = f.row()
        textbox(s, x, y, 300)
        s.rect(x + 1, y + 1, 298, 21, "#FFFFFF")
        for i in range(38):
            s.circle(x + 8 + i * 7.5, y + 11.5, 2.4, "#333333")
        f.note("マスターパスワードの決まりは、バックアップのパスフレーズと同じです (32 - 128 文字、半角の英字・数字と - _)。自分で決めて入れてください。思いつかないときは「自動で作る」も使えます。コピーは Windows のクリップボード履歴に残らず、1 分で消えます。", 460)
        f.caption("忘れたとき")
        f.label("選んだ開け方がすべて使えなくなると (マスターパスワードを忘れた、Windows の再インストールや Hello・PIN のリセットで Hello の鍵が消えた)、ロックしたホスト一覧はだれにも開けません。戻せるのは、エクスポートしたバックアップからだけです。ロックしたら、バックアップを取っておいてください。", 460, fill="#B22222")
        f.note("Windows Hello のロックは、パスワードの保管庫とは別の鍵を使います (設定の「鍵を作り直す」をしても、ホスト一覧は開けます)。ロック中の接続ログには、接続先 (ホスト名・アドレス・ユーザー名) を書かず、ホスト ID だけを残します。ロックする前に書いたログはそのまま残ります。", 460)

    return dialog("startup-lock.svg", "起動時のロック", draw, buttons=("OK", "キャンセル"))


def export():
    def draw(f: Flow):
        s = f.s
        f.caption("バックアップの種類")
        for t, on in [("すべて (ホスト一覧・パスワード・設定。これがあれば元に戻せる)", True),
                      ("ホスト一覧だけ (グループ・ホスト・パスワード)", False),
                      ("設定だけ (Hello の省略・接続の既定・ログ・ロックの画面)", False)]:
            x, y = f.row(19, 1)
            f.note_right(x + radio(s, x, y, t, on))
        f.label("入るもの: ホスト 8 件、グループ 3 件 (色・メモ・ホストごとの接続の設定も) と設定", 440)
        f.caption("ファイルの暗号化")
        for t, on in [("暗号化しない (中身を読める JSON)", False),
                      ("パスフレーズで暗号化する (別の PC でも開ける)", True),
                      ("Windows Hello で暗号化する (この PC でしか開けない)", False)]:
            x, y = f.row(19, 1)
            f.note_right(x + radio(s, x, y, t, on))
        f.caption("パスワード")
        x, y = f.row(19, 1)
        checkbox(s, x, y, "内蔵に保存したパスワードも入れる", True)
        f.note("パスワードを Hello で復号し、パスフレーズで暗号化したファイルの中に入れます。別の PC でもパスワードごと戻せ、戻すときにその PC の Hello で暗号化し直します。このファイルとパスフレーズがあれば、だれでも全部のパスワードを取り出せます。ファイルとパスフレーズは別々に、大切に保管してください。", 440)
        f.caption("パスフレーズ (32 - 128 文字。半角の英字・数字と - _)")
        x, y = f.row()
        textbox(s, x, y, 300)
        s.rect(x + 1, y + 1, 298, 21, "#FFFFFF")
        for i in range(38):
            s.circle(x + 8 + i * 7.5, y + 11.5, 2.4, "#333333")
        w = button(s, x + 308, y, "自動で作る")
        f.note_right(x + 308 + w + 6 + button(s, x + 308 + w + 6, y, "コピー"))
        f.note("41 文字", 300)
        x, y = f.row(19, 1)
        checkbox(s, x, y, "パスフレーズを表示する")
        f.caption("パスフレーズ (確認)")
        x, y = f.row()
        textbox(s, x, y, 300)
        s.rect(x + 1, y + 1, 298, 21, "#FFFFFF")
        for i in range(38):
            s.circle(x + 8 + i * 7.5, y + 11.5, 2.4, "#333333")
        f.note("パスフレーズは自分で決めて入れてください。思いつかないときは「自動で作る」で、英字と数字を 6 文字ずつ 6 組、アンダーバーでつないだもの (41 文字) を作れます。作ったあとに書き換えてもかまいません。パスフレーズを忘れると開けません。コピーしてパスワード マネージャーに控えておいてください (コピーは Windows のクリップボード履歴に残らず、1 分で消えます)。ホスト名やユーザー名を人に見られたくないときは、暗号化してください。", 440)

    return dialog("export.svg", "バックアップ (エクスポート)", draw, buttons=("エクスポート…", "キャンセル"))


def import_():
    def draw(f: Flow):
        s = f.s
        f.label("2026/12/14 21:30:05 のバックアップ (すべて)\n戻るもの: ホスト 8 件、グループ 3 件、パスワード 6 件、設定", 440)
        f.caption("ホスト一覧")
        x, y = f.row(19, 1)
        checkbox(s, x, y, "ホスト一覧 (グループ・ホスト) を戻す", True)
        f.label("すでにあるホストと重なったもの: 2 件")
        for t, on in [("上書きする (ファイルの内容にする)", True),
                      ("今のホストを残す (ファイルのほうは取り込まない)", False),
                      ("両方残す (別のホストとして足す)", False)]:
            x, y = f.row(19, 1)
            radio(s, x, y, t, on)
        f.note("同じホスト (同じ Id か、ホスト名・ポート・ユーザー名が同じ) を重なりとみなします。グループは同じ名前があればそれを使います。", 440)
        f.caption("パスワード")
        x, y = f.row(19, 1)
        checkbox(s, x, y, "内蔵のパスワードも戻す", True)
        f.note("パスフレーズのファイルなので、この PC でもパスワードごと戻せます。この PC の Windows Hello で暗号化し直して内蔵に保存します (Hello の確認は 1 回、内蔵をはじめて使うときは鍵を作る分も)。", 440)
        f.caption("設定")
        x, y = f.row(19, 1)
        checkbox(s, x, y, "設定を戻す", True)
        f.note("Hello の確認の省略、接続の既定の設定、接続ログ、ロックの画面の設定を、ファイルの内容にします。ホスト一覧のウィンドウの位置と大きさは今のままです。", 440)

    return dialog("import.svg", "バックアップから戻す (インポート)", draw, buttons=("戻す", "キャンセル"))


def settings():
    def draw(f: Flow):
        s = f.s
        # タブ
        x0, y0 = f.x, f.y
        tabs = ["全般", "接続", "ログ"]
        tx = x0
        for i, t in enumerate(tabs):
            w = tw(t) + 20
            if i == 0:
                s.rect(tx, y0, w, 24, "#FFFFFF", "#C9C9C9")
                s.rect(tx + 1, y0 + 22, w - 2, 3, "#FFFFFF")
                s.text(tx + w / 2, y0 + 12, t, 12, DARK, anchor="middle")
            else:
                s.rect(tx, y0 + 2, w, 22, "#F0F0F0", "#D5D5D5")
                s.text(tx + w / 2, y0 + 13, t, 12, DARK, anchor="middle")
            tx += w
        page_top = y0 + 24
        idx = len(s.els)
        f.y = page_top + 4
        f.x = x0 + 10
        f.caption("起動時のロック")
        x, y = f.row()
        w = button(s, x, y, "起動時のロック…")
        s.text(x + w + 10, y + 11.5, "今: Hello かマスターパスワードで開く (ホスト一覧は暗号化済み)", 12, DARK)
        f.note_right(x + w + 10 + tw("今: Hello かマスターパスワードで開く (ホスト一覧は暗号化済み)"))
        f.note("オンにすると、ホスト一覧 (ホスト名・IP アドレス・ユーザー名など) を暗号化し、起動のたびに Windows Hello かマスターパスワードで開きます。", 440)
        f.caption("本人確認 (Windows Hello)")
        x, y = f.row(19, 1)
        radio(s, x, y, "接続のたびに確認する", False)
        x, y = f.row(23, 1)
        w = radio(s, x, y + 2, "一度確認したら", True)
        numeric(s, x + w + 8, y, 60, "5")
        s.text(x + w + 76, y + 11.5, "分は省略する", 12, DARK)
        f.note("省略するのは、接続のためにパスワードを取り出すときだけです。パスワードの保存や変更、エクスポートは毎回 Hello で確認します。省略中でも、ツールを閉じるか PC をロックしたら、次は必ず Hello を出します。", 440)
        f.caption("内蔵の保管先")
        f.label("保存済み 6 件")
        x, y = f.row()
        button(s, x, y, "鍵を作り直す…")
        f.note("Windows の再インストールや Hello・PIN のリセットで鍵が消えたときに使います。内蔵に保存したパスワードはすべて消え、入れ直しになります。", 440)
        f.note("内蔵の保存はこの PC 専用です。元のパスワードは KeePassXC などのパスワード マネージャーにも保管してください。", 440)
        f.gap(6)
        page = type(s)()
        page.rect(x0, page_top, max(f.right, x0 + 470) - x0 + 10, f.y - page_top, "#FFFFFF", "#C9C9C9")
        s.els[idx:idx] = page.els
        f.x = x0

    return dialog("settings.svg", "設定", draw)


def remote_apps():
    def draw(f: Flow):
        s = f.s
        f.note("アプリだけ接続では、接続先のアプリが、手元のデスクトップに普通の窓で出ます (リモートのデスクトップは出ません)。ここに登録したアプリは、ホスト一覧の右の詳細と、右クリックの「アプリだけ接続」から開けます。", 440)
        f.caption("開くアプリ (上から順に並びます。30 個まで)")
        x, y = f.row(160)
        s.rect(x + 0.5, y + 0.5, 439, 159, "#FFFFFF", "#8A8A8A")
        items = [("イベント ビューアー", "mmc.exe eventvwr.msc"), ("サービス", "mmc.exe services.msc"), ("コマンド プロンプト", "cmd.exe")]
        for i, (t, cmd) in enumerate(items):
            iy = y + 2 + i * 17
            if i == 0:
                s.rect(x + 2, iy, 436, 17, "#CCE4F7")
            s.text(x + 5, iy + 8.5, t, 12, DARK)
            s.text(x + 150, iy + 8.5, cmd, 12, DARK)
        x, y = f.row()
        bx = x
        for t in ["追加…", "編集…", "削除"]:
            bx += button(s, bx, y, t) + 6
        bx += 14
        for t in ["上へ", "下へ"]:
            bx += button(s, bx, y, t) + 6
        f.caption("接続先の PC に一度だけ入れる設定")
        f.note("接続先の PC にこの設定が入っていないと、Windows がアプリだけ接続を断ります。", 440)
        x, y = f.row()
        button(s, x, y, "接続先に入れる設定…")

    return dialog("remote-apps.svg", "アプリだけ接続 - web01", draw, buttons=("OK", "キャンセル"))


def groups():
    def draw(f: Flow):
        s = f.s
        x, y = f.row(212)
        lw = 400
        s.rect(x + 0.5, y + 0.5, lw - 1, 211, "#FFFFFF", "#8A8A8A")
        cols = [("名前", 240), ("色", 90), ("ホスト", 60)]
        cx = x + 1
        for name, w in cols:
            s.rect(cx, y + 1, w, 24, "#FFFFFF")
            s.line(cx + w, y + 4, cx + w, y + 22, "#E5E5E5")
            s.text(cx + 6, y + 13, name, 12, DARK)
            cx += w
        s.line(x + 1, y + 25, x + lw - 1, y + 25, "#E5E5E5")
        rows = [("本社", ("淡い青", C["淡い青"]), "3"), ("　└ 検証ラボ", ("親の色", None), "1"), ("支店", ("淡い緑", C["淡い緑"]), "3")]
        for i, (n, (cn, col), cnt) in enumerate(rows):
            ry = y + 27 + i * 20
            if i == 0:
                s.rect(x + 2, ry, lw - 4, 20, "#CCE4F7")
            s.text(x + 7, ry + 10, n, 12, DARK)
            if col:
                swatch(s, x + 247, ry + 3, col, 14)
                s.text(x + 266, ry + 10, cn, 12, DARK)
            else:
                s.text(x + 247, ry + 10, cn, 12, GRAY)
            s.text(x + 337, ry + 10, cnt, 12, DARK)
        bx, by = x + lw + 10, y
        for t in ["追加…", "この下に追加…", "名前の変更… (F2)", "色…", "親を変える…", "削除", "上へ", "下へ"]:
            button(s, bx, by, t, w=130)
            by += 27
        f.note_right(bx + 130)
        f.note("グループは 2 段まで入れ子にできます (例: 九州 の下に 本社・福岡支店)。子に色がなければ親の色を使います。\nグループを削除しても、中のホストは消えません (子のグループなら親へ、いちばん上なら「グループなし」へ移ります)。子のグループは、いちばん上の段に移ります。\nホストをグループに入れるのは、ホストの編集か、一覧の右クリックの「グループへ移す」からです。", 560)

    return dialog("groups.svg", "グループ", draw, buttons=("閉じる",))


def tag_colors():
    def draw(f: Flow):
        s = f.s
        x, y = f.row(150)
        lw = 364
        s.rect(x + 0.5, y + 0.5, lw - 1, 149, "#FFFFFF", "#8A8A8A")
        cx = x + 1
        for name, w in [("タグ", 200), ("色", 100), ("ホスト", 60)]:
            s.line(cx + w, y + 4, cx + w, y + 22, "#E5E5E5")
            s.text(cx + 6, y + 13, name, 12, DARK)
            cx += w
        s.line(x + 1, y + 25, x + lw - 1, y + 25, "#E5E5E5")
        rows = [("本番", "赤", C["赤"], "4"), ("AD", "淡い紫", C["淡い紫"], "3"), ("開発", "黄", C["黄"], "1"), ("監視", None, None, "2"), ("バックアップ", None, None, "2")]
        for i, (n, cn, col, cnt) in enumerate(rows):
            ry = y + 27 + i * 20
            if i == 0:
                s.rect(x + 2, ry, lw - 4, 20, "#CCE4F7")
            s.text(x + 7, ry + 10, n, 12, DARK)
            if col:
                swatch(s, x + 207, ry + 3, col, 14)
                s.text(x + 226, ry + 10, cn, 12, DARK)
            else:
                s.text(x + 207, ry + 10, "なし", 12, GRAY)
            s.text(x + 307, ry + 10, cnt, 12, DARK)
        bx = x + lw + 10
        button(s, bx, y, "色…", w=110)
        button(s, bx, y + 27, "色なしにする", w=110)
        f.note_right(bx + 110)
        f.note("ホストに付けたタグが並びます。タグを付けるのは、ホストの編集からです。\n色が付くのは 1 ホスト 2 個まで (色つきが先頭に並び、3 個目からは灰色で出ます)。ホストの色を決めていないホストは、色つきタグの 1 個目の色が、一覧の左の線とセッションの窓の線の色になります。", 484)

    return dialog("tag-colors.svg", "タグの色", draw, buttons=("閉じる",))


ALL = [host_edit, password_prompt, unlock, startup_lock, export, import_, settings, groups, tag_colors]

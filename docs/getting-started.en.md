# Picture guide

[日本語](getting-started.md) ・ [やさしい にほんご](guide.easy-ja.md)

This page goes step by step, from getting howdy-rdp to connecting and disconnecting. The numbers in the pictures (①②…) are only for this explanation. The pictures are drawings of the version 1.1.0 screens, so fonts and widths differ a little from the real app. The hosts and user names are examples.

**The app's screens are in Japanese only.** Each button is written in Japanese, as it appears on screen, followed by an English translation.

For an overview, see [what howdy-rdp can do](features.en.md). For every screen and setting, see the [user guide](guide.en.md).

1. [Get ready and start](#1-get-ready-and-start)
2. [The main window](#2-the-main-window)
3. [Add a host](#3-add-a-host)
4. [Connect](#4-connect)
5. [Use the session window](#5-use-the-session-window)
6. [Disconnect](#6-disconnect)
7. [Once you are used to it](#7-once-you-are-used-to-it)

## 1. Get ready and start

> [!IMPORTANT]
> You need Windows 11 (x64) with Windows Hello (face, fingerprint or PIN) turned on. Set it up in Windows under Settings → Accounts → Sign-in options.
>
> On a PC where Windows Hello is not available (such as a Windows Server without Hello set up), passwords cannot be stored, and you type the password each time you connect. A password stored earlier cannot be taken out either. When howdy-rdp asks for the password, untick 「内蔵に保存する」 (Save in built-in storage). Since 1.2.0, passwords kept in [KeePassXC](guide.en.md#using-keepassxc) work even without Hello.

1. Open the latest release under [Releases](https://github.com/shimesaba-type0/howdy-rdp/releases) and download the zip under **Assets** (`howdy-rdp-<version>-win-x64.zip`).
2. Right-click the zip, choose "Extract All" and extract it to any folder. No installation is needed.
3. Open `howdy-rdp.exe`. The first time, Windows shows "Windows protected your PC". Press "More info" and then "Run anyway".

To check that the file is the one published on GitHub, see [Download and start](guide.en.md#download-and-start).

## 2. The main window

![The host list window, numbered from 1 to 7](images/main-parts.svg)

| No. | Part | What it does |
| --- | --- | --- |
| ① | Toolbar | 「＋ 追加」 (Add) adds a host. Edit, groups, backup, log and settings are here too |
| ② | Search | Filters by name, target or tag |
| ③ | Group band | Click to collapse it. It has the group color |
| ④ | Host row | Click to select, double-click to connect. The line on the left is the host color |
| ⑤ | Target | Check the PC and the user here before you connect |
| ⑥ | Connect button | Connects to the selected host |
| ⑦ | Status bar | Shows the lock, the Windows Hello setting and the number of connections |

Right after the first start there are no hosts yet. Add one in the next step.

## 3. Add a host

Press 「＋ 追加」 (Add) to open 「ホストの追加」 (Add host). Fill in the fields in the order of the numbers. Leave the others empty or as they are.

![The Add host dialog, numbered from 1 to 5](images/host-add.svg)

| No. | What to enter |
| --- | --- |
| ① 表示名 (Display name) | The name in the list. Any name you like |
| ② ホスト名か IP アドレス (Host name or IP address) | The PC to connect to. The port usually stays 3389 |
| ③ ユーザー名 (User name) | `DOMAIN\user` or `user` |
| ④ パスワード (Password) | The password for that PC. If you leave it empty, you are asked when you connect |
| ⑤ 保存 (Save) | Windows Hello asks for you, then the password is encrypted and stored |

The first time you store a password, a message first explains that a key for this PC will be created. Press 「OK」 and Windows Hello asks twice. If you press 「キャンセル」 (Cancel), the host is added but its password is not stored.

> [!IMPORTANT]
> Only this PC can take out a stored password. Always keep the original passwords in another password manager as well.

## 4. Connect

![The steps to connect: 1 press the connect button, 2 confirm with Windows Hello, 3 the remote screen opens](images/connect-steps.svg)

1. Select a host and press 「▶ name に接続」 (Connect) (①). Double-clicking its row works too.
2. Windows Hello asks for you. Answer with your face, fingerprint or PIN (②).
3. The remote screen opens in a new window (③).

For a host with no stored password, this dialog appears first. Keep 「内蔵に保存する」 (Save in built-in storage) ticked and press 「接続」 (Connect): Windows Hello asks for you, the password is stored, and you don't have to type it next time.

![The Enter password dialog](images/password-prompt.svg)

The first time you connect to a PC, the "Remote Desktop Connection" warning may appear. It comes from Windows, and howdy-rdp never answers it for you. Check it, and press "Yes" if you know the PC. If you cannot find it, look at the taskbar ([more](guide.en.md#first-connection-the-certificate-warning)).

## 5. Use the session window

![A session window, numbered from 1 to 5](images/session-parts.svg)

| No. | Part | What it does |
| --- | --- | --- |
| ① | Title bar | Has the group color. Move and maximize the window here as usual |
| ② | Thin line | The host color, so you can tell production from the rest |
| ③ | Connection tree | Double-click another host to connect to it too. A green dot means connected. `«` at the top right folds the tree |
| ④ | Handle | 「キー ▾」 (Keys) sends Ctrl + Alt + Del and others. `▾` at the right end opens the bar (it shows `▴` while the bar is open). After 3 seconds the handle becomes a thin line; hover to bring it back |
| ⑤ | Tabs on the bar | Click one to switch between connected hosts |

## 6. Disconnect

Use any of these. Each one asks before it disconnects.

- Right-click the host in the tree or the host list and choose 「切断」 (Disconnect)
- Right-click its tab on the bar and choose 「タブを閉じる」 (Close tab)
- Close the window with × (this disconnects everything in that window)

![The right-click menu of a host. 「切断」 can be chosen for a connected host](images/host-menu.svg)

Apps stay open on the remote PC after you disconnect. To end everything, sign out from the Start menu of the remote PC (for an [app-only connection](#open-just-an-app), right-click the host and choose 「サインアウト…」, Sign out).

## 7. Once you are used to it

### Make a backup

After you add your hosts, make a backup with 「バックアップ」 (Backup) → 「エクスポート…」 (Export). With 「すべて」 (Everything) and 「パスフレーズで暗号化する」 (Encrypt with a passphrase), you can restore it on another PC, passwords included. To restore, use 「インポート…」 (Import).

![The export dialog with 「すべて」 and 「パスフレーズで暗号化する」 chosen](images/export.svg)

Without the passphrase, nobody can open the file. Keep the passphrase in a different place from the file.

### Add groups and colors

Create groups and pick their colors in 「グループ…」 (Groups). Give tags such as production a color in 「タグの色…」 (Tag colors). To put a host in a group, use the host editor, or right-click it in the list and choose 「グループへ移す」 (Move to group).

![The groups dialog: a color and connection settings for each group](images/groups.svg)

![The tag colors dialog](images/tag-colors.svg)

### Lock the list at startup

「設定」 (Settings) → 「全般」 (General) → 「起動時のロック…」 (Startup lock) encrypts the host list. The recommended choice is 「Windows Hello でも、マスターパスワードでも開ける」 (open with either Windows Hello or a master password). Make a backup right after you lock it. If you lose every way to open it, only a backup can bring the list back.

![The startup lock settings](images/startup-lock.svg)

### Connect from the keyboard

Press **Ctrl + Alt + G** to open the command box, type `connect web01` and press Enter. `Tab` completes a name and `Esc` closes the box.

![The command box](images/command-bar.svg)

### Open just an app

You can bring just an app on the remote PC, such as Event Viewer, to your own desktop. In the host editor, open 「アプリの一覧…」 (App list) and prepare two things.

![The app list, numbered 1 and 2](images/apps-list.svg)

1. Press 「接続先に入れる設定…」 (Setting for the remote PC) (①) → 「入れる .reg を保存…」 (Save the .reg to apply) and save the file. Take it to the remote PC and double-click it to import it (Windows asks for administrator approval; once is enough). [More](guide.en.md#put-one-setting-on-the-remote-pc-once)
2. Add the apps you want with 「追加…」 (Add) (②). You can pick apps that come with Windows from a list.
3. Press 「OK」, then 「保存」 (Save) in the host editor.

Buttons for the apps now appear under the connect button in the host's details. Press one and the app opens as a window on your own desktop.

![Details of a host with apps: buttons for Event Viewer and Services under the connect button](images/detail-apps.svg)

Before you use this, please also read [Rare problems when you reconnect](guide.en.md#rare-problems-when-you-reconnect).

## If something goes wrong

[Troubleshooting](guide.en.md#troubleshooting) in the user guide lists common problems and fixes. 「ログ」 (Log) also shows why a connection failed.

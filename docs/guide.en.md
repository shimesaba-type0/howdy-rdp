# howdy-rdp user guide

[日本語](guide.md) ・ [やさしい にほんご](guide.easy-ja.md)

New here? Start with [what howdy-rdp can do](features.en.md) and the [picture guide](getting-started.en.md). This page covers every screen and setting.

howdy-rdp stores your RDP passwords protected by Windows Hello, and takes them out with Windows Hello again when you connect. That one part is a little new; otherwise it is a plain RDP client for Windows 11.

> It just stores passwords safely, takes them out safely, and connects over RDP.

**The app's screens are in Japanese only.** This guide writes each button and field in Japanese, as it appears on screen, followed by an English translation, for example 「接続」 (Connect). Match the Japanese text with what you see.

This guide follows the screens of version 1.1.0. The pictures are drawings of the Japanese screens: fonts and widths differ a little from the real app, and the hosts and user names in them are examples. The detailed pages are in Japanese: [startup lock](startup-lock.md), [backup](backup.md), [connection log](connection-log.md), [session window](session-window.md).

## Contents

- [What it can do](#what-it-can-do)
- [What it cannot do yet](#what-it-cannot-do-yet)
- [What you need](#what-you-need)
- [The host list window](#the-host-list-window)
- [First steps](#first-steps)
- [Adding a host](#adding-a-host)
- [Connecting](#connecting)
- [App-only connections](#app-only-connections)
- [The session window](#the-session-window)
- [The command box](#the-command-box)
- [Using KeePassXC](#using-keepassxc)
- [Startup lock](#startup-lock)
- [Backup and import](#backup-and-import)
- [Connection log and log viewer](#connection-log-and-log-viewer)
- [Settings](#settings)
- [Where data is stored, and how it is encrypted](#where-data-is-stored-and-how-it-is-encrypted)
- [Cautions](#cautions)
- [Troubleshooting](#troubleshooting)

## What it can do

- **Windows Hello on every connection:** a stored password comes out only after Hello (face, fingerprint or PIN). You can also skip Hello for N minutes.
- **Password storage:** passwords are encrypted with this PC's Hello key. They are never put in Windows Credential Manager.
- **Passwords from KeePassXC (since 1.2.0):** instead of storing passwords, howdy-rdp can take them from KeePassXC entries when you connect. Choose for everything, per group or per host.
- **Host list:** the list on the left, the selected host's details on the right. Add, edit, delete and search hosts; tags (such as production or AD), groups (up to 2 levels), colors and notes. The top and bottom bands are frosted glass, which you can turn off.
- **Favorites and the right-click menu:** put a star on the hosts you use often. Right-click a host to disconnect, or to sign out of an app-only connection.
- **Group connection settings:** set the screen size, sound and so on for a group, and the groups and hosts inside it inherit them.
- **Tabs:** sessions open as tabs in a window separate from the host list. You can move a tab to its own window and back.
- **Connection tree:** groups and hosts are listed on the left of the session window, and you can connect from there. You can also open the window first, without connecting.
- **Startup lock:** encrypts the whole host list. You open it at startup with Hello or a master password.
- **Backup:** three kinds (everything, hosts only, settings only), optionally encrypted with a passphrase or Hello.
- **Connection log:** records when and where you connected and disconnected. The log viewer lets you search it.
- **App-only connections:** opens just an app on the remote PC as a normal window on your desktop (needs one setting on the remote PC, once).
- **Command box:** press a shortcut and type, for example, `connect jump01` to connect, disconnect and more. It can list the open sessions too.

## What it cannot do yet

- Working with password managers other than KeePassXC (not planned)
- Split view and screen sharing
- Network routes (VPN, SSH tunnels) are out of scope. Set them up outside the tool, for example with WireGuard.

Plans are listed under "今後の更新案" (Future plans) at the bottom of the [README](../README.md#今後の更新案) (in Japanese).

## What you need

> [!IMPORTANT]
> - Windows 11 (x64)
> - **Windows Hello turned on:** at least one of face, fingerprint or PIN (Settings → Accounts → Sign-in options). On a PC where Windows Hello is not available (such as a Windows Server without Hello set up), passwords cannot be stored, and you type the password each time you connect. A password stored earlier cannot be taken out either. When howdy-rdp asks for the password, untick 「内蔵に保存する」 (Save in built-in storage). Since 1.2.0, passwords kept in [KeePassXC](#using-keepassxc) work even without Hello.

### Download and start

1. On GitHub, open [Releases](https://github.com/shimesaba-type0/howdy-rdp/releases), open the latest release (from v1.0.0), and download the zip under **Assets** (`howdy-rdp-<version>-win-x64.zip`, for example `howdy-rdp-1.0.0-win-x64.zip`). It contains `howdy-rdp.exe`, `LICENSE` and `README.md`.
   - Development builds (before a release) are under **Actions** → **build** → a run → **Artifacts** (`howdy-rdp-<next version>-dev.<number>-win-x64`, for example `howdy-rdp-1.2.0-dev.90-win-x64`). They need a GitHub sign-in and expire after a while.
2. **(Optional) Check the file:** you can check that the downloaded zip is the same file that is published on GitHub. Open PowerShell in the download folder and use either way. Change the file name in the commands (`howdy-rdp-1.0.0-win-x64.zip`) to the one you downloaded.
   - **By eye:** copy the 64 characters that this line prints, open the release page on GitHub, and paste them into the browser's search (Ctrl+F). If it finds the value under "SHA256 (howdy-rdp-1.0.0-win-x64.zip)", it is the same file (browser search ignores upper and lower case).

     ```powershell
     (Get-FileHash .\howdy-rdp-1.0.0-win-x64.zip -Algorithm SHA256).Hash
     ```

   - **In one go:** these three lines read `SHA256SUMS.txt` from GitHub and compare. Nothing is saved to a file, so this also works on a PC that blocks writing to the folder. If the last line prints `True`, it is the same file; `False` means a different file. For an older version or a pre-release, change `latest/download` to that version's tag, for example `download/v1.0.0`.

     ```powershell
     $c = (Invoke-WebRequest -UseBasicParsing https://github.com/shimesaba-type0/howdy-rdp/releases/latest/download/SHA256SUMS.txt).Content
     if ($c -is [byte[]]) { $c = [Text.Encoding]::ASCII.GetString($c) }
     $c -match (Get-FileHash .\howdy-rdp-1.0.0-win-x64.zip -Algorithm SHA256).Hash
     ```

   - Comparing only with a `SHA256SUMS.txt` you downloaded does not catch a case where both files were replaced. Compare with the value on the GitHub page, or fetched straight from GitHub.
3. Right-click the zip → "Extract All" (「すべて展開」) and extract it to any folder (for example `Documents\howdy-rdp`). No installation is needed.
   - Settings and the host list are in `%APPDATA%\howdy-rdp\`. Moving or deleting the extracted folder does not lose your data.
   - To update, extract the new zip and replace `howdy-rdp.exe` (close howdy-rdp first).
4. Run `howdy-rdp.exe` in the extracted folder (a single file that includes the .NET runtime).
   - The exe is not signed, so the first time SmartScreen shows "Windows protected your PC" (「Windows によって PC が保護されました」). If you checked the file as above, press "More info" (「詳細情報」) and then "Run anyway" (「実行」). It does not appear again.
5. The version appears in the window title: `howdy-rdp <version> - ホスト一覧` (host list).

## The host list window

![The host list window: hosts grouped on the left, the selected host's details and connect button on the right, a status bar at the bottom](images/main.svg)

The host list is on the left, and the selected host's details are on the right.

Toolbar buttons:

| Button | What it does |
| --- | --- |
| 「＋ 追加」 (Add) | Adds a host. If a group is selected, the new host goes into it |
| 「編集 (F2)」 (Edit) | Edits the selected host. Also 「編集…」 on the right-click menu |
| 「セッションのウィンドウ」 (Session window) | Opens a session window without connecting. Connect from its tree on the left ([The session window](#the-session-window)) |
| 「コマンド」 (Command) | Opens the [command box](#the-command-box) (Ctrl + Alt + G opens it from any app) |
| 「グループ…」 (Groups) | Add, rename, recolor, re-parent, delete and reorder groups |
| 「タグの色…」 (Tag colors) | Gives tags a color (see [Tags and groups](#tags-and-groups)) |
| 「バックアップ」 (Backup) → 「エクスポート…」 (Export) / 「インポート…」 (Import) | Make or restore a backup |
| 「ログ」 (Log) | Opens the log viewer |
| 「設定」 (Settings) | Opens settings |
| Search box (top right) | Filters by name, target (host name:port) or tag. The first 4 or more characters of a host ID also work |

### The list

- Each group has a header band in the group's color, with the number of hosts (「N 台」) on the right. Click a band to collapse or expand it (or use Enter, Space, ← and →). Child group bands are indented. Hosts without a group are under 「グループなし」 (No group).
- Each row shows, from the left: the host color line, the name, tags, the target and the first line of the notes.
  - **User tag:** only when you have several hosts with the same target (host name and port) but different users, the user name appears right after the name.
  - **Tags:** colored tags come first. Tags that do not fit become 「+N」; hover over it to see them all.
  - **Port:** a port other than 3389 appears after the target as a yellow 「:port」.
  - **Connected:** a connected host shows a green 「接続中」 (Connected) on the right.
  - **Favorites:** a favorite host has a star after its name. The order does not change.
- **Changing widths:** drag the borders in the header above the list (「名前」 Name, 「タグ」 Tags, 「接続先」 Target, 「メモ」 Notes) to change column widths. Double-click a border to reset that column. The border between the list and the details can be dragged too. Both widths are remembered for next time.
- Double-click or Enter connects. The Delete key deletes (after you confirm).
- Right-click: connect, disconnect, favorites and more (see [Right-clicking a host](#right-clicking-a-host)). In the list, 「編集…」 (Edit), 「グループへ移す」 (Move to group) and 「削除…」 (Delete) follow below.

### Right-clicking a host

![The right-click menu of a host, and favorites in the tree. Disconnect and sign out are gray when the host is not connected](images/host-menu.svg)

The menu is the same in the host list and in the tree on the left of the session window.

| Item | What it does |
| --- | --- |
| 「接続」 (Connect) | Connects. It becomes 「このタブに切り替え」 (Switch to this tab) while connected, and 「デスクトップで接続」 (Connect to the desktop) while connected app-only |
| 「管理用セッションで接続」 (Connect to the admin session, from 1.2.0) | Connects to a shared Remote Desktop server in order to administer it (same as `mstsc /admin`). You do not need it for everyday use. See [Admin sessions](#admin-sessions) |
| 「アプリだけ接続」 (App-only) | Shown only for hosts with registered apps |
| 「切断」 (Disconnect) | Available while connected. Asks first, then disconnects and closes the tab. Apps stay open on the remote PC. If both the desktop and an app-only connection are open, you choose which one |
| 「サインアウト…」 (Sign out) | Available for app-only connections. Asks first, then signs out on the remote PC, closing every open app there. It is not available for desktop connections; sign out from the remote Start menu instead |
| 「お気に入りに入れる」 / 「お気に入りから外す」 (Add to / remove from favorites) | Adds or removes the star. In the tree, favorites are also gathered at the top |
| 「セッション一覧…」 (Session list) | Shows the open sessions (same as `list session` in the [command box](#the-command-box)) |

Items you cannot use stay in the menu, in gray.

### The details

![Details of a connected host: a green band says it is connected, with the start time and duration, and the connect button is grey](images/detail-connected.svg)

- The band at the top is the group (「parent / child」 for a child group); the line under it is the host color. The name and all tags follow.
- **Target box:** the target, port and user, shown large right above the connect button. A port other than 3389 is marked 「標準 (3389) から変更」 (changed from the standard 3389). Check the target here before you connect.
- **Connect button:** 「▶ name に接続」 (Connect to name), with 「user → target」 under it.
- **While connected:** a green band says 「接続中です。」 (Connected) with the connect time and how long it has been. The connect button turns grey and does nothing. For an app-only connection it says 「アプリだけで接続中です。」 (Connected, apps only).
- **App buttons:** for hosts with apps registered for app-only connections, 「▶ name」 buttons appear under the connect button. See [App-only connections](#app-only-connections).
- Below that: password storage, connection settings (where they come from, and the screen size), last connected, host ID, and the full notes.
- At the bottom, 「編集 (F2)」 edits and 「削除…」 deletes (choose 「やめる」 (Cancel) or 「name を削除」 (Delete name) right there).

The status bar shows the startup lock, the Hello setting (「接続のたびに」 every connection, or 「N 分は省略」 skip for N minutes), how many passwords are stored, and how many sessions are connected.

### Tags and groups

- **Tags:** in the host's 「タグ」 (Tags) field, type tags separated by 「,」 or 「、」, such as `本番, AD, 監視` (production, AD, monitoring). There is no limit on how many (each tag up to 24 characters).
- **Tag colors:** 「タグの色…」 (Tag colors) sets a color per tag. A tag with the same name has the same color on every host. **Only 2 tags per host get a color**; the third and later show in grey.
- **Host color:** if a host has no color of its own, the first colored tag's color is used, and then the group color. This color is used for the line on the left of the list, in the details, and in the session window.
- **Groups:** made with 「グループ…」 (Groups). **Up to 2 levels** (「この下に追加…」 adds a child group, 「親を変える…」 changes the parent). A child group without a color uses its parent's color. Collapsing a parent also hides its children.
- Deleting a group moves its hosts to the parent group (or to 「グループなし」 if there is no parent), and its child groups move up a level. No hosts are deleted.
- **Group connection settings:** select a group in 「グループ…」 (Groups) and press 「接続の設定…」 (Connection settings) to give the group its own connection settings (screen size, sound, clipboard and so on). Groups and hosts inside it that use their parent's settings get these. See [Inheriting connection settings](#inheriting-connection-settings).

The groups dialog (「グループ…」) and the tag colors dialog (「タグの色…」):

![The groups dialog: a two-level tree with a connection settings column, and buttons for color, connection settings, add child, change parent and reorder](images/groups.svg)

![The tag colors dialog: a color for each tag](images/tag-colors.svg)

## First steps

1. **Hello setting:** in 「設定」 (Settings) → 「全般」 (General) → 「本人確認 (Windows Hello)」, choose 「接続のたびに確認する」 (ask on every connection, the default) or 「一度確認したら N 分は省略する」 (skip for N minutes after one check).
2. **Startup lock (recommended):** 「設定」 → 「全般」 → 「起動時のロック…」 (Startup lock) encrypts the host list. See [Startup lock](#startup-lock).
3. **Add hosts** with 「追加」 (Add).
4. **Back up** once you have added hosts.

## Adding a host

![The host edit dialog: display name, target and port, user name, tags, group and host color, password, connection settings, app-only connection, notes and host ID](images/host-edit.svg)

「追加」 opens 「ホストの追加」 (Add host). The picture shows 「ホストの編集」 (Edit host) for a host that is already registered; when adding, the title is 「ホストの追加」 and the password field is empty.

| Field | What to enter |
| --- | --- |
| 「表示名」 (Display name) | The name shown in the list, such as `web01`. If empty, the host name is shown |
| 「ホスト名か IP アドレス」 (Host name or IP address) | IPv4 or IPv6 also works. If you type `server:3390`, the port moves to the port field |
| 「ポート」 (Port) | 3389 by default |
| 「ユーザー名」 (User name) | `DOMAIN\user` or `user` |
| 「タグ」 (Tags) | Tags separated by commas, such as `本番, AD`. Colors are set with 「タグの色…」 |
| 「グループとホストの色」 (Group and host color) | The group, and the host's color (「色…」). Without a host color, the first colored tag's color is used, and then the group color |
| 「パスワードの保管先」 (Password storage, since 1.2.0) | 「親の設定を使う」 (use the parent's setting), 「内蔵 (Windows Hello)」 (built-in) or 「KeePassXC」. With KeePassXC, the password field is replaced by the URL to put in the KeePassXC entry. See [Using KeePassXC](#using-keepassxc) |
| 「パスワード」 (Password) | Enter it and press 「保存」 (Save): Hello confirms, then it is encrypted. Leave it empty to be asked when you connect |
| 「アプリだけ接続」 (App-only) | 「アプリの一覧…」 (App list) registers the apps to open. See [App-only connections](#app-only-connections) |
| 「接続の設定」 (Connection settings) | 「親の設定を使う」 (use the parent's settings) or 「このホストだけの設定を使う」 (settings for this host only), edited with 「接続の設定…」: screen size, sound, clipboard, drives and so on. Next to 「親の設定を使う」 you see where the settings come from now (a group, or the defaults) |
| 「メモ」 (Notes) | Purpose, owner, cautions. Multiple lines |
| 「ホスト ID」 (Host ID) | A fixed ID, the same as `hostId` in the connection log. 「コピー」 (Copy) copies it |

**The first time you save a password**, a message explains the key first. Press 「OK」 and Hello asks twice: once to create this PC's key, and once to save. If you press 「キャンセル」 (Cancel), the password is not stored.

### Inheriting connection settings

Connection settings (screen size, sound, clipboard, drives, connection speed and so on) can be set in three places: the defaults (「設定」 → 「接続」), a group, and a host. Each group and host either uses its parent's settings (「親の設定を使う」) or has its own. Unless you change it, it uses its parent's settings.

The settings actually used are found by going **host → child group → parent group → defaults** and taking the first one that has its own settings.

```
Group HQ                 … own settings (2560 × 1440)
├ Group Lab              … parent's settings → HQ's settings
│ ├ test-win11           … parent's settings → HQ's settings
│ └ test-old             … this host only (1280 × 800)
└ Group Warehouse        … own settings (1920 × 1200)
  └ wh-pc01              … parent's settings → Warehouse's settings
Group Branch             … parent's settings → the defaults
```

- The whole set of settings is inherited (not item by item, such as only the screen size).
- User names and passwords are never inherited. They always belong to each host.
- When you move a host or group to another group, the ones that use their parent's settings use the new parent's.
- You can see where the settings come from in the host details (「接続の設定」), in the host edit dialog, and in the 「接続の設定」 column of 「グループ…」 (Groups).

## Connecting

Select a host and press 「▶ name に接続」 (Connect) in the details on the right, or double-click the row, or press Enter.

```mermaid
flowchart LR
    A[Select a host and connect] --> B{Password<br>stored?}
    B -- yes --> C[Windows Hello]
    C --> D[Decrypt the password]
    B -- no --> E[Type the password<br>optionally save it]
    D --> F[Hand it directly to<br>the RDP control]
    E --> F
    F --> G{First time with<br>this server?}
    G -- yes --> H[You answer the<br>Remote Desktop Connection warning]
    G -- no --> I[Connected]
    H --> I
    F -. record .-> L[(Connection log)]
```

- If no password is stored, 「パスワードの入力」 (Enter password) appears. Keep 「内蔵に保存する (Windows Hello で確認して暗号化)」 (save in built-in storage, confirmed with Hello and encrypted) ticked and press 「接続」 to save it as well.

  ![The Enter password dialog: the user name, a password field and the save-in-built-in-storage box](images/password-prompt.svg)

- With "skip for N minutes", Hello is not asked again within that time. Locking the PC ends the skip.
- The password goes straight to the RDP control (Windows' own RDP component). It is never written to a file.
- Opening a host that is already connected (double-click, Enter, or 「接続」 on the right-click menu) does not connect again; it switches to that host's tab. If the host's tab is still open but disconnected, it reconnects in that tab.

### Admin sessions

An admin session connects you to a shared Remote Desktop server (an RD Session Host) as its administrator, not as one of its users. It is the same as `mstsc /admin` in Windows. Available from version 1.2.0.

- **How to connect:** right-click the host and choose 「管理用セッションで接続」 (Connect to the admin session), or type `connect web01 /admin` in the [command box](#the-command-box). Windows Hello is checked as usual.
- **What changes on a shared server:** no Remote Desktop client access license (CAL) is used. You are not redirected to another server, so you reach the one you named. The time zone and Plug and Play devices are not passed on.
- **Who can use it:** on a shared server, only its administrators. It does not give administrator rights to a user who does not have them.
- **Other remote PCs:** on a Windows Server without the RD Session Host role, it makes no difference. Windows 11 and other client versions do not have this role, so you do not need it there.
- **How to tell:** the tab name ends with 「(管理用)」 (admin), and the [connection log](#connection-log-and-log-viewer) says 「管理用セッション」 (admin session) in the message.
- **Reconnecting:** 「再接続」 (Reconnect) on the tab keeps the admin session. Double-clicking the host or choosing 「接続」 (Connect) makes an ordinary connection.
- You cannot choose it while the host has an ordinary connection; disconnect first. It is not available for app-only connections.

### First connection: the certificate warning

For a new server, or one whose certificate cannot be verified, the 「リモート デスクトップ接続」 (Remote Desktop Connection) warning appears, as in mstsc. This dialog comes from Windows, so its language follows your Windows.

<!-- Screenshot slot: images/server-warning.png (the Remote Desktop Connection warning) -->

- Check it and press "Yes" (「はい」) to connect. You do not need to tick the box.
- Tick "Don't ask me again for connections to this computer" and press "Yes" to stop being asked. Windows remembers this per host name you typed (an IP address and a computer name count as different servers).
- howdy-rdp never answers this warning for you.
- If the warning hides behind another window, the server gives up after about 20 seconds (reason code 2308). From 0.1.34 the warning is brought to the front and flashes on the taskbar. If you cannot find it, pick "Remote Desktop Connection" on the taskbar.

### If it does not connect

- **Logon failed (wrong password or user name):** 「ホストの設定を編集」 (Edit host settings) appears. Fix and save, then press 「再接続」 (Reconnect).
- **Disconnected:** choose 「再接続」 (Reconnect) or 「閉じる」 (Close).
- The reason is also in the [connection log](#connection-log-and-log-viewer).

## App-only connections

Opens just an app on the remote PC (Event Viewer, Command Prompt and so on) as a normal window on your own desktop. The remote desktop itself (Start menu, taskbar) does not appear. This uses Windows RemoteApp.

![An app-only connection: 1 is the remote PC's Event Viewer on your own desktop, 2 is the howdy-rdp window](images/app-only.svg)

In the picture, ① is the remote app's window and ② is the howdy-rdp window (the numbers are not on the real screen).

### Put one setting on the remote PC, once

Windows only lets registered apps open this way. Instead of registering each app, howdy-rdp turns this registration (the allow list) off with one setting. Anyone who can connect to the whole desktop can already run any app, so this changes nothing about protection.

1. Open the host editor → 「アプリの一覧…」 (App list) → 「接続先に入れる設定…」 (Setting for the remote PC).
2. Press 「入れる .reg を保存…」 (Save the .reg to apply) and save `howdy-rdp-app-only-on.reg`.
3. Take it to the remote PC (Windows 11 Pro or similar) and double-click it to import it (Windows asks for administrator approval).

Instead of the .reg, you can run this command in a terminal opened as administrator on the remote PC:

```
reg add "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Terminal Server\TSAppAllowList" /v fDisabledAllowList /t REG_DWORD /d 1 /f
```

To undo it, import `howdy-rdp-app-only-off.reg` (saved with 「戻す .reg を保存…」, Save the .reg to undo) or run the command below. Windows goes back to its default (use the allow list).

```
reg delete "HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Terminal Server\TSAppAllowList" /v fDisabledAllowList /f
```

### Register the apps to open

In the host editor, open 「アプリの一覧…」 (App list) → 「追加…」 (Add). 「Windows に入っているアプリから選ぶ」 (Pick from apps that come with Windows) offers Command Prompt, PowerShell, Event Viewer, Services, Computer Management, Task Manager and Character Map. For other apps, enter the path on the remote PC (starting with `C:\`) and the arguments. Up to 30 apps per host.

File Explorer (`explorer.exe`) is not recommended: it brings up the whole desktop with the taskbar.

![The app list: 1 is the setting for the remote PC, 2 adds an app](images/apps-list.svg)

In the picture, ① is the setting for the remote PC and ② adds an app.

### Open an app

- When you select a host, buttons for its apps (「▶ name」) appear under the connect button. Pressing one checks Windows Hello, connects, and opens that app. The right-click menu has 「アプリだけ接続」 (App-only) too.
- 「アプリを選ばずに接続」 (Connect without an app) connects without opening a new app. Use it after closing the tab to bring back the windows of apps still open on the remote PC.
- The session window gets a tab named 「name (アプリ)」 (name, app). Its inside is black, so howdy-rdp shows the opened apps and the buttons 「アプリを開く ▾」 (Open app) and 「切断」 (Disconnect) there.
- With only one app-only connection, howdy-rdp lays a thin frame in the group color (or the host color) over the edges of the app windows, and shows the number of windows in the tab. With two or more, it can't tell which host a window belongs to, so it shows neither.
- While connected, an app button opens the app right away, without taking out the password again.
- It is a separate tab from a desktop connection to the same host. Windows 11 allows one connection per user, so howdy-rdp asks before opening both at once (the earlier one may be disconnected).

### When you are done

- **「切断」 (Disconnect) or close the tab:** the apps stay open on the remote PC. The next app-only connection (「アプリを選ばずに接続」 too) brings their windows back. This is the usual way to finish.
- **「サインアウト…」 (Sign out) in the 「アプリを開く ▾」 menu:** signs the user out on the remote PC. It closes every app that user has open there, not only the ones opened over this connection. Unsaved work may be lost. howdy-rdp asks first: to keep the apps, press 「キャンセル」 (Cancel) there and then press 「切断」 (Disconnect).
- Closing an app window is not recorded in the connection log (the RDP control does not report it).

### Rare problems when you reconnect

If you disconnect while an app is still open on the remote PC and then make an app-only connection again, one of these can happen, though rarely. In both cases the app stays open on the remote PC.

- **howdy-rdp freezes:** it does not recover by itself. End howdy-rdp in Task Manager and start it again. Any other connections open in howdy-rdp are closed too. This happens inside the Windows RDP component, and no sure fix has been found yet.
- **The app window does not come back:** howdy-rdp is connected, but no window appears. Press 「切断」 (Disconnect) and try connecting again. The cause is not known yet.

### If an app does not open

The tab shows the reason. If it says the remote PC did not accept the app-only connection, check that the setting is on the remote PC. Opened and failed apps are also in the [connection log](#connection-log-and-log-viewer) (`app_started` / `app_failed`).

## The session window

![A session window: the connection tree on the left, the title bar in the group color, a host-color line under it, and the handle's ▾ showing the tab bar](images/session.svg)

The top of the window is kept thin so the remote screen gets more room. Details (Japanese): [session-window.md](session-window.md).

- **Title bar:** the group color (a child group without a color uses its parent's). Move, maximize and close as usual here.
- **Thin line:** the host color (or the first colored tag's color).
- **Handle (`⋮⋮ name キー▾ 固定 ▾`):** floats over the remote screen. Drag `⋮⋮` to move it left or right. After 3 seconds it folds into a thin line; hover to bring it back.
  - 「キー ▾」 (Keys): sends Ctrl + Alt + Del, Ctrl + Shift + Esc or Alt + Tab to the remote PC.
  - `▾`: opens the bar with the tabs. Click a tab to switch. Right-click for 「別のウィンドウで開く」 (open in a separate window), 「メインのウィンドウに戻す」 (back to the main window) and 「タブを閉じる」 (close tab).
  - 「固定」 (Pin): keeps the bar open.
- **Connection tree (left):** groups (2 levels) and hosts, joined by lines. Each group is a band in the group color with its hosts under it. The host of the current tab is outlined in blue, and connected hosts have a green dot on the right.
  - Each host takes two lines: the host name, and under it the user name (with its domain) in a lighter gray. A name too long for the tree has its middle replaced by `…`, keeping the start and the end. Hover over a host to see the whole name and user name.
  - **Double-click** a host (or press Enter) to connect. If it is already connected, its tab is shown.
  - Right-click to disconnect, add to favorites and more ([Right-clicking a host](#right-clicking-a-host)).
  - Favorite hosts are also gathered under 「お気に入り」 (Favorites) at the top. They stay in their own group too, with a star.
  - 「セッション一覧」 (Session list) at the top, with the number of open tabs, shows the open sessions. Choose one to switch to its tab.
  - Click a group band to collapse it (click again to expand).
  - `«` at the top right folds the tree into a thin strip, and `»` opens it again. The strip shows the colors of the connected hosts; click one to switch to its tab. Drag the right edge of the tree to change its width (double-click it to go back to the default). Whether it is open and its width are the same in every window, and are kept for the next start.
  - The tree sits beside the remote screen, so opening, folding or resizing it also changes the remote screen's resolution (the same as resizing the window).
- **Opening without connecting:** 「セッションのウィンドウ」 (Session window) in the host list opens an empty window with no connection. The tree is on the left and 「左のツリーから接続先を選んでください」 (choose a host from the tree on the left) on the right, so connect from the tree. A window opened this way stays open, empty, when you close all its tabs (close it with ×). If a session window is already open, that one comes to the front.

![A session window opened without connecting: the connection tree on the left and the hint to choose a host on the right](images/session-empty.svg)

![The tree folded: a thin strip on the left with » and the colors of the connected hosts](images/session-folded.svg)

## The command box

![The command box: typing connect br lists the matching hosts. Below: choosing several hosts, and the session list](images/command-bar.svg)

Press **Ctrl + Alt + G** to open a box near the top of the screen, from any app. Candidates narrow as you type. `Tab` completes, `Enter` runs, `Esc` closes. The 「コマンド」 (Command) button in the host list opens it too.

The word order is `command host[,host…] [user]`. `connect` also takes `/admin` at the end.

| Command | What it does |
| --- | --- |
| `connect` | Connects through Windows Hello. If the host is already connected, switches to its tab |
| `disconnect` | Disconnects and closes the tab. It does not ask, because the targets are already on screen. Apps stay open on the remote PC |
| `logout` | Signs out on the remote PC, closing every open app there. It always asks; confirm with `Ctrl + Enter` or the button. Only for app-only connections |
| `popout` | Moves a tab to a separate window |
| `popin` | Moves a tab in a separate window back to the main window |
| `list session` | Shows the open sessions. Choose one to switch to its tab |

- **You can start with the host name.** Typing `jump` lists connecting, disconnecting and so on for the matching hosts.
- **Any part of the name matches,** and so does the target (host name or IP address).
- **Several hosts:** separate them with commas (`connect web01,dc01`) or use `*` (any characters) and `?` (one character), as in `connect branch-*`. The targets are listed before anything runs; remove one with `↑` `↓` and `Delete`, or by clicking it. Hosts are connected one at a time, and cancelling Windows Hello stops the rest.
- **User:** usually not needed. When two or more hosts have the same name, choose with `connect dc01 admin`.
- **Admin session:** `connect web01 /admin` connects to the [admin session](#admin-sessions) (same as `mstsc /admin`). Type `/` and press `Tab` to complete it. It works with several hosts too.
- **Names with spaces** need quotes, as in `"Test PC"` (`Tab` adds them for you).
- Right-click a host row to connect, disconnect, add to favorites and so on, as when [right-clicking a host](#right-clicking-a-host).

### Changing the shortcut

Change it in 「設定」 (Settings) → 「コマンド」 (Command). `Ctrl + Alt + G` and `Win + Shift + I` have buttons; for any other key, click the box and press it. Both are in the same place on Japanese and US keyboards.

- **Letters and digits:** combine with two or more of Ctrl, Alt and Shift, including Ctrl or Alt.
- **Space and F1 to F24 (except F12):** Ctrl or Alt alone is enough.
- **The Windows key:** combine it with a letter and at least one of Ctrl, Alt and Shift. Keys that Windows uses, such as `Win + Shift + S` (screen capture), cannot be chosen.
- If another app holds the key, you are told when you save.
- **To turn it off:** clear 「ショートカットでコマンド入力欄を出す」 (Open the command box with a shortcut).

While you are using the remote screen, the connection setting for Windows key combinations (「Windows のキーの組み合わせ」) decides where the shortcut goes.

| Setting | Where the shortcut goes |
| --- | --- |
| 「このコンピューター」 (this computer) | This PC: the command box opens |
| 「全画面表示の使用時のみ」 (only in full screen, the initial setting) | This PC: the command box opens. howdy-rdp shows the remote screen in a window, so this always applies |
| 「リモート コンピューター」 (remote computer) | It may go to the remote PC, and the box may not open. This is most likely for keys with the Windows key |

With 「リモート コンピューター」, click another window first and then press the shortcut, or open the box with 「セッション一覧」 (Session list) above the tree.

## Using KeePassXC

Since 1.2.0, howdy-rdp can take the user name and password from an entry in [KeePassXC](https://keepassxc.org/) instead of storing the password itself. This also works on a PC without Windows Hello. If you change nothing, passwords stay in the built-in storage (Windows Hello) as before.

| | 「内蔵」 (built-in, Windows Hello) | KeePassXC |
| --- | --- | --- |
| Where passwords are | On this PC only | In your KeePassXC database, which other PCs can use too |
| Asked on each connection | Windows Hello | KeePassXC's own prompt (no Windows Hello) |
| Protected by | The Hello key in the TPM | KeePassXC's lock and prompt |

### Getting ready

1. In KeePassXC, open Tools → Settings → Browser Integration and tick "Enable browser integration". You do not need a browser extension.
2. Set the entry's URL to `rdp://hostname` (or `rdp://192.0.2.10` if you registered the host by IP address). The host edit dialog in howdy-rdp shows the same value with a 「コピー」 (Copy) button. Fill in the user name and password too.
3. In howdy-rdp, open 「設定」 (Settings) → 「接続」 (Connection) and choose 「KeePassXC」 under 「パスワードの保管先」 (Password storage).

![The Connection tab of the settings dialog, where you choose built-in storage or KeePassXC](images/settings-connection.svg)

You can also choose per group (「グループ…」 → 「接続の設定…」) or per host (host edit dialog). Anything not set uses its parent's setting, in the same order as [the connection settings](#inheriting-connection-settings).

If the startup lock is off when you choose KeePassXC, howdy-rdp suggests turning it on, once. You can leave it off (see [The association key](#the-association-key)).

### When you connect

![The small window shown while waiting for KeePassXC, with a Stop button](images/keepassxc-wait.svg)

1. If KeePassXC is locked, its unlock window appears. The connection continues once you unlock it.
2. **The first time**, KeePassXC shows "New key association request". Type a name (such as `howdy-rdp`) and press "Save and allow access". You will not see this again.
3. KeePassXC asks whether to hand over the entry. When you allow it, howdy-rdp connects with that user name and password. If you tick "Remember" as you allow it, KeePassXC does not ask again for that entry.

While it waits, howdy-rdp shows a small window. Press 「やめる」 (Stop) to give up.

### Which entry is used

- **If the host has a user name**, the entry with the same user name is used (upper and lower case do not matter; if only one side has a domain, as in `EXAMPLE\taro` and `taro`, they count as the same). Another user's entry is never used. If howdy-rdp cannot tell whether it is the same person, as in `CORP\taro` and `taro@example.com`, it asks first.
- **If the user name is empty**, howdy-rdp connects with the entry's user name.
- If more than one entry is still left, you choose from a list. Tick 「このホストでは、次からもこのエントリを使う」 (use this entry for this host from now on) to skip the question next time. If that entry can no longer be found, you are asked again. 「選んだエントリを忘れる」 (forget the chosen entry) in the host edit dialog undoes this.
- An entry with a parent domain in its URL, such as `rdp://example.com`, also matches `web01.example.com` (this is KeePassXC's rule). A URL with a port matches only hosts on that port.
- The entry's user name is not written to the connection log.
- Expired entries are used only if KeePassXC's settings allow it.

### What happens to passwords in the built-in storage

- Switching everything, or a group, to KeePassXC keeps the stored passwords. Switch back and they work again.
- Setting a single host to KeePassXC in the host edit dialog removes that host's stored password (the dialog says so).

### The association key

The key made in the first association is stored in `hosts.json`, encrypted for your Windows user. A program that has this key can ask KeePassXC in the same way as howdy-rdp.

- Encryption for the Windows user does not protect against other programs running as the same user. With the startup lock on, this key is encrypted together with the host list.
- The key alone cannot unlock KeePassXC, and KeePassXC still shows its prompt (except for entries you allowed with "Remember").
- To end the association, remove it in KeePassXC under Database → Database Settings → Browser Integration.
- The key is not in backups. On another PC, associate again.

## Startup lock

Encrypts the whole host list (host names, IP addresses, user names, notes and so on) and opens it at startup. Off by default. Details (Japanese): [startup-lock.md](startup-lock.md).

Choose it in 「設定」 → 「全般」 → 「起動時のロック…」.

![The startup lock settings: choose how to open it and set the master password](images/startup-lock.svg)

| Option | At startup |
| --- | --- |
| 「ロックしない」 (No lock) | The list opens as is |
| 「Windows Hello でも、マスターパスワードでも開ける」 (Hello or master password, recommended) | A master password field and a 「Windows Hello」 button |
| 「Windows Hello だけで開く」 (Hello only) | Hello asks |
| 「マスターパスワードだけで開く」 (Master password only) | You type the master password |

At startup it opens with this screen:

![The unlock screen: a master password field and a 「Windows Hello」 button](images/unlock.svg)

- The master password is 32 to 128 characters, using only `A-Z a-z 0-9 - _`.
- With both methods, you can tick 「Windows Hello を優先する」 (prefer Hello) so Hello asks right away.
- Opening the startup lock does not unlock connection passwords. Hello is asked again for each connection.
- **Back up right after you turn the lock on.** If you lose every way to open it, nobody can open the locked host list. Only a backup can bring it back.

## Backup and import

「バックアップ」 → 「エクスポート…」 makes a backup; 「インポート…」 restores one. Details (Japanese): [backup.md](backup.md).

![The export dialog: kind, file encryption and whether to include passwords. The picture shows passphrase encryption](images/export.svg)

**Kinds**

| Kind | Contents |
| --- | --- |
| 「すべて」 (Everything, default) | Host list, passwords (if chosen) and settings. Enough to restore everything |
| 「ホスト一覧だけ」 (Hosts only) | Groups, hosts, tag colors, passwords (if chosen) |
| 「設定だけ」 (Settings only) | Hello skip, connection defaults, look, log, lock screen preference, command box shortcut. No secrets |

**File encryption**

| Method | Where it opens |
| --- | --- |
| 「暗号化しない」 (Not encrypted) | Anywhere. Readable, including host and user names |
| 「パスフレーズ」 (Passphrase) | Anywhere, with the passphrase |
| 「Windows Hello」 | This PC only |

- You can tick 「内蔵に保存したパスワード (N 件) も入れる」 (include the N stored passwords). Only a passphrase file carries passwords to another PC.
- **Exporting passwords with a passphrase asks for Hello once.** Stored passwords are encrypted with the Hello key, so they must be decrypted with Hello before being re-encrypted with the passphrase.
- File names look like `backup_howdy-rdp_<kind>_<date-time>_<protection>.json`, for example `backup_howdy-rdp_all_2026-12-07-14-05-03_passphrase.json`.
- Before importing, a dialog shows what will be restored. For a host that already exists, choose 「上書きする」 (overwrite), 「今のホストを残す」 (keep the current one) or 「両方残す」 (keep both).
- The startup lock is not restored. Turn it on again in settings on the new PC.

![The import confirmation: what will be restored, and what to do with hosts that already exist](images/import.svg)

## Connection log and log viewer

howdy-rdp records when and where you connected and disconnected. Passwords are never written. Details (Japanese): [connection-log.md](connection-log.md).

- Location: `%APPDATA%\howdy-rdp\logs\connections-YYYY-MM.jsonl` (one file per month). In 「設定」 → 「ログ」 you can change the folder and file name, or turn logging off.
- While the startup lock is on, the file does not contain the target (display name, host name, port, user name), only the host ID.

「ログ」 (Log) in the host list opens the log viewer.

![The log viewer: date range and three conditions at the top, rows in the middle, the selected row's details at the bottom](images/log-viewer.svg)

- Combine up to three conditions (field; contains / does not contain / equals / regular expression; all (AND) or any (OR)) and a date range.
- Select a row to see its details below. 「この行をコピー」 (copy this row) and 「この行の生ログをコピー」 (copy this row's raw log) are available.
- 「表示中の行をコピー」 (copy shown rows) and 「テキストで保存して開く」 (save as text and open) export the original JSON lines, for example to give to an AI.
- **Target name on hidden (locked) rows:** from 0.1.37 the viewer looks up the current display name from the host list and lets you filter by it. Address and user stay hidden. The name is not written to the file, so raw exports do not include it.

## Settings

![The General tab of the settings dialog: startup lock, Hello and built-in storage](images/settings.svg)

| Tab | Items |
| --- | --- |
| 「全般」 (General) | Startup lock; Hello (every connection / skip N minutes); built-in storage (number of stored passwords, 「鍵を作り直す…」 recreate key) |
| 「接続」 (Connection) | Default connection settings (screen size, audio, clipboard, connection speed and so on). Groups and hosts can have their own ([Inheriting connection settings](#inheriting-connection-settings)) |
| 「見た目」 (Look) | [Frosted glass on the host list](#look-frosted-glass): top and bottom bands, or off |
| 「コマンド」 (Command) | The shortcut that opens the [command box](#the-command-box) |
| 「ログ」 (Log) | Whether to log, the folder, the file name pattern |

### Look (frosted glass)

The bands at the top and bottom of the host list are frosted glass: the wallpaper and windows behind them show through, blurred. In 「設定」 (Settings) → 「見た目」 (Look), choose 「使わない」 (off) if you do not want it.

- The list and the details never show through, so text and colors stay clear.
- While you use another window, the glass turns into one solid color. The same happens when transparency effects are off in Windows, or in battery saver.
- With a Windows high-contrast theme, there is no glass.
- On Windows 11 versions before 22H2, it always looks like 「使わない」 (off).

### Recreating the key

「鍵を作り直す…」 (Recreate key) is for when the Hello key is gone after reinstalling Windows or resetting Hello or the PIN. All stored passwords are deleted and must be entered again.

## Where data is stored, and how it is encrypted

Everything is in `%APPDATA%\howdy-rdp\`.

| File | Contents |
| --- | --- |
| `hosts.json` | Host list, groups, tags, colors, notes, connection settings, app lists, favorites (no passwords), and the encrypted [association key](#the-association-key) if you use KeePassXC. Fully encrypted when the startup lock is on |
| `settings.json` | Settings. Plain text. No targets |
| `vault.json` | Stored passwords, encrypted per host |
| `hosts-locked-<date-time>.json` | The locked host list, kept when you start with an empty list because you could not open the lock |
| `logs\` | Connection logs (plain text) |

```mermaid
flowchart TB
    subgraph TPM["This PC's TPM (cannot leave the PC)"]
        K1[Hello key<br>howdy-rdp-vault-v1]
        K2[Hello key<br>howdy-rdp-hosts-v1]
    end
    MP[Master password]
    PP[Passphrase]
    K1 -- Hello on each connection --> V[vault.json<br>passwords]
    K2 -- Hello at startup --> H[hosts.json<br>host list]
    MP -- typed at startup --> H
    PP --> B[Backup file]
    K1 -. if Windows Hello is chosen .-> B
    S[settings.json<br>plain, no secrets]
    L[logs<br>plain, no passwords]
```

## Cautions

- **Always keep the original passwords in another password manager as well.** The built-in storage is "this PC's copy" that protects each connection with Hello.
- **Hello keys belong to one PC and one user.** They live in the TPM and cannot leave the PC. After a broken or replaced PC, a Windows reinstall, a Hello or PIN reset, or 「鍵を作り直す」, neither stored passwords nor Hello-encrypted backups can be opened.
- **Keep a passphrase backup file and its passphrase in separate places.** Together they let anyone take out every password. Without the passphrase, nobody can open the file.
- **If you lose every way to open the startup lock, the host list cannot be recovered.** Back up after turning it on.
- **Check the certificate warning before you answer it.** Press "No" for a server you do not know.
- **Unencrypted backups and logs are readable.** Backups contain host and user names; logs written without the startup lock contain targets (never passwords).
- **`settings.json` and logs are plain text.** They hold no secrets, but they do hold paths such as the log folder.
- The data folder is `%APPDATA%\howdy-rdp\`. Deleting it removes the host list and the stored passwords.

## Troubleshooting

| Problem | What to check |
| --- | --- |
| A grey screen for a while, then 「接続できませんでした」 (could not connect) | Is the certificate warning hidden (look for "Remote Desktop Connection" on the taskbar)? Is the host name or IP address right? The reason code in the log viewer |
| Wrong password | 「ホストの設定を編集」 (Edit host settings) on the screen, then 「再接続」 (Reconnect) |
| howdy-rdp froze, or the app window did not come back, after an app-only reconnection | [Rare problems when you reconnect](#rare-problems-when-you-reconnect) |
| The Hello key is gone; stored passwords cannot be read | 「設定」 → 「鍵を作り直す…」, then enter the passwords again, or import a passphrase backup |
| 「KeePassXC につながりません」 (cannot reach KeePassXC) | Is KeePassXC open? Is "Enable browser integration" on? Is only one of the two running as administrator? |
| 「KeePassXC に、このホストのエントリが見つかりません」 (no entry for this host) | Is the entry's URL the value shown in the host edit dialog? Has the entry expired? Did you deny it with "Remember" ticked (you can clear that under Browser Integration when editing the entry in KeePassXC)? |
| Forgot the master password | On the lock screen, 「マスターパスワードを忘れたとき」 (forgot the master password) starts with an empty list; then 「インポート…」 a backup |
| Which host is this log row? | Filter by 「接続先名」 (target name) in the log viewer. The host ID is in the host edit dialog |

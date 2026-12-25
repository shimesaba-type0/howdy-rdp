# What howdy-rdp can do

[日本語](features.md)

howdy-rdp stores your RDP passwords protected by Windows Hello, and takes them out with Windows Hello again when you connect. That one part is a little new; otherwise it is a plain RDP client for Windows 11.

This page shows what it can do, in pictures. To start using it, see the [picture guide](getting-started.en.md). For every detail, see the [user guide](guide.en.md). The pictures are drawings of the version 1.1.0 screens, so fonts and widths differ a little from the real app. The hosts and user names are examples. **The app's screens are in Japanese only.**

| When | What helps |
| --- | --- |
| You don't want to type the password every time, but not just anyone should be able to connect | [Passwords guarded by Windows Hello](#passwords-guarded-by-windows-hello) |
| You have many hosts and might mix up production and test | [Colors and groups](#colors-and-groups) |
| You connect to several PCs and move between them | [Tabs and a tree](#tabs-and-a-tree) |
| You only need Event Viewer | [Just the app, on your own desktop](#just-the-app-on-your-own-desktop) |
| You don't want to reach for the mouse | [Connecting from the keyboard](#connecting-from-the-keyboard) |
| You don't want others to see your host list either | [Locking the host list](#locking-the-host-list) |
| You are moving to a new PC | [Backup and restore](#backup-and-restore) |
| You want to check when and where you connected | [Connection log](#connection-log) |

## Passwords guarded by Windows Hello

![Windows Hello is needed both when you save a password and when you connect. A stored password is encrypted, and only this PC can open it](images/hello-flow.en.svg)

Passwords are encrypted with this PC's Windows Hello key. Taking one out needs your face, fingerprint or PIN too. You are asked on every connection, or you can choose, for example, to skip it for 5 minutes after each check.

Passwords are never put in Windows Credential Manager, so double-clicking an `.rdp` file cannot use them.

Since 1.2.0, howdy-rdp can also connect with passwords kept in KeePassXC, even on a PC without Windows Hello ([Using KeePassXC](guide.en.md#using-keepassxc)).

[More: Connecting](guide.en.md#connecting) ・ [Where data is stored, and how it is encrypted](guide.en.md#where-data-is-stored-and-how-it-is-encrypted)

## Colors and groups

![The host list: each group has a colored band, tag colors such as production and development mark the left edge of each host, and the selected host's details and connect button are on the right](images/main.svg)

- **Group color:** group hosts by place or purpose, such as head office and branch, and pick a color for the band. Groups can be two levels deep.
- **Host color:** give tags a color, such as red for production and yellow for development. It appears as a line on the left of each host.
- **A last look before connecting:** the target, port and user are shown large in the details on the right.

The same colors appear on the window after you connect. Settings such as screen size and sound can be set on a group, and its hosts inherit them.

[More: Tags and groups](guide.en.md#tags-and-groups) ・ [Inheriting connection settings](guide.en.md#inheriting-connection-settings)

## Tabs and a tree

![A session window: the connection tree on the left, the tab bar and the handle at the top. The title bar has the group color and the line under it the host color](images/session.svg)

Sessions open as tabs in one window. Double-click a host in the tree on the left to connect to it too. If it is already connected, its tab is shown. You can also move a tab to its own window.

The tree folds into a thin strip. The bar appears only when you open it, and the handle becomes a thin line when you leave it alone, so the remote screen gets the room.

![The tree folded: a thin strip on the left with the colors of the connected hosts](images/session-folded.svg)

Put a star on the hosts you use often, and they are gathered under 「お気に入り」 (Favorites) at the top of the tree. You can also disconnect from the right-click menu.

![Favorites in the tree, and the right-click menu of a host](images/host-menu.svg)

[More: The session window](guide.en.md#the-session-window) ・ [Right-clicking a host](guide.en.md#right-clicking-a-host)

## Just the app, on your own desktop

![The remote PC's Event Viewer as a normal window on your own desktop, with the howdy-rdp window behind it](images/app-only.svg)

You can open just an app on the remote PC as a normal window, without its desktop. In the picture, ① is the remote PC's Event Viewer and ② is the howdy-rdp window. With only one app-only connection, the app window gets a thin frame in the group color (or the host color).

If you disconnect, the app stays open on the remote PC and comes back the next time you connect. The remote PC needs one setting, once. When you reconnect, howdy-rdp may, though rarely, freeze or fail to bring the window back, so please read [these notes](guide.en.md#rare-problems-when-you-reconnect) first.

[More: App-only connections](guide.en.md#app-only-connections)

## Connecting from the keyboard

![The command box: typing connect br lists the matching hosts. Below: choosing several hosts, and the session list](images/command-bar.svg)

Press **Ctrl + Alt + G** in any app and the command box appears. Type, for example, `connect web01` and press Enter to connect through Windows Hello. Part of a name is enough to list the matches, and `connect branch-*` picks several at once.

[More: The command box](guide.en.md#the-command-box)

## Locking the host list

![The screen when howdy-rdp starts: enter the master password or use Windows Hello](images/unlock.svg)

The whole list, with its host names, IP addresses, user names and notes, can be encrypted. You then open it with Windows Hello or a master password each time howdy-rdp starts. This is off at first.

[More: Startup lock](guide.en.md#startup-lock)

## Backup and restore

![The export dialog: choose the kind, the encryption, and whether to include passwords](images/export.svg)

Save the host list and settings to a file, and restore them later. With passphrase encryption, you can include the passwords and move them to another PC.

[More: Backup and import](guide.en.md#backup-and-import)

## Connection log

![The log viewer: filter by dates and conditions, with the selected row's details below](images/log-viewer.svg)

howdy-rdp records when and where you connected and when you disconnected, and why a connection failed. Passwords are never written.

[More: Connection log and log viewer](guide.en.md#connection-log-and-log-viewer)

## Where to go next

- [Picture guide](getting-started.en.md): from download to connecting and disconnecting
- [User guide](guide.en.md): every screen and setting, and [what it cannot do yet](guide.en.md#what-it-cannot-do-yet)

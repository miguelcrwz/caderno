<div align="center">

<pre>
 ┌────────────────────────────────────────────────────┐
 │  user@dev:~/projects$ ./caderno                    │
 │                                                    │
 │              ┃                                     │
 │              ┃   ━━━━━━━━━━━━━━━━━━━━━━━━━━        │
 │              ┃   ━━━━━━━━━━━━━━━━━━━━              │
 │              ┃   ━━━━━━━━━━━━━━                    │
 │              ┃                                     │
 │                                                    │
 │  > class notes that stay on top · wpf + .net 10    │
 └────────────────────────────────────────────────────┘
</pre>

![type](https://img.shields.io/badge/type-desktop%20app-2ea043?style=for-the-badge&labelColor=0d1117)
![version](https://img.shields.io/badge/version-1.0.0-58a6ff?style=for-the-badge&labelColor=0d1117)
![license](https://img.shields.io/badge/license-mit-8b949e?style=for-the-badge&labelColor=0d1117)
![stack](https://img.shields.io/badge/stack-.net%2010%20%2B%20wpf-d29922?style=for-the-badge&labelColor=0d1117)

</div>

---

## `$ cat about.txt`

```
caderno ("notebook") is a windows desktop app for taking notes in class.
it stays above every other window, so clicking on the slides, the video
call or the browser never hides it, and it saves by itself while you type.

every class is a plain markdown file inside one folder per subject, so
the notes open anywhere (obsidian, vs code, notepad) and sync with
onedrive like any other file.

built with c# and wpf, no nuget packages, in the same visual language as
meuorcamento. the code is in english; the app itself speaks portuguese
(pt-BR).
```

## `$ open docs/screens/`

| a class | subjects and classes (ctrl+l) |
|---|---|
| ![a class](docs/screens/page.png) | ![subjects and classes](docs/screens/drawer.png) |

<sub>both screens are rendered from fake classes.</sub>

## `$ ls features/`

```
[x] stays above every other window, even after you click on something else
[x] saves by itself 0.4 s after you stop typing, and whenever it loses focus or closes
[x] one .md file per class, one folder per subject, the file renamed with the title
[x] same day reopens the last class; a new day starts a blank page
[x] ctrl+t stamps the time; enter continues "- " and "1. " lists
[x] optional see-through mode while you work in another window (85 / 70 / 55 %)
[x] ctrl+alt+n brings it back from any window, with the cursor in the text
[x] delete takes two clicks and sends the file to the recycle bin
[x] one window per profile: opening it again brings the first one forward
[ ] plain text only: no bold, heading or image preview
[ ] subjects are created in the app, but renamed or deleted in explorer
[ ] no search, and no way to move a class to another subject
[ ] windows only, dark theme only, no automated tests yet
```

## `$ cat shortcuts.txt`

```
ctrl+n          new class (a blank page; it becomes a file once you type)
ctrl+t          stamp the time: [14:32]
ctrl+l          subjects and classes
ctrl+p          pin / unpin on top of the other windows
ctrl+s          save now (it already saves by itself)
ctrl + wheel    font size (also ctrl +, ctrl - and ctrl 0)
ctrl+alt+n      bring the notebook back from any window
enter           in the title: jump to the text
esc             close the list
```

## `$ cat stack.lock`

```
runtime     .net 10 (net10.0-windows), c#
framework   wpf, code-behind (no mvvm framework)
storage     plain .md files (utf-8) + settings.json via System.Text.Json
native      p/invoke into user32, dwmapi and shell32: on top, see-through,
            global hotkey, dark frame, recycle bin
fonts       jetbrains mono nl (embedded, ofl) + bahnschrift and segoe ui (windows)
packages    none
tests       none yet
tooling     dotnet cli / visual studio
```

## `$ cat architecture.mmd`

```mermaid
graph TB
    User[user]

    subgraph Window["window"]
        MainWindow[MainWindow<br/>page, drawer, shortcuts, autosave]
        Native[NativeWindow<br/>dark frame, see-through, ctrl+alt+n]
    end

    subgraph Data["data"]
        Store[NoteStore<br/>subjects, load, save, rename, recycle bin]
        Settings[Settings<br/>window, font size, last class]
    end

    subgraph Disk["disk"]
        Notes[("Documents/Caderno/subject/*.md")]
        Json[("AppData/Caderno/settings.json")]
    end

    User --> MainWindow
    MainWindow --> Native
    MainWindow --> Store
    MainWindow --> Settings
    Store --> Notes
    Settings --> Json

    style Window fill:#512BD4,color:#fff
    style Data fill:#239120,color:#fff
    style Disk fill:#003B57,color:#fff
```

## `$ ./install.sh`

```bash
# clone
git clone https://github.com/miguelcrwz/caderno.git
cd caderno

# needs windows and the .net 10 sdk; there are no packages to restore
dotnet build
```

## `$ ./run`

```powershell
# development
dotnet run

# a single .exe (~1 mb, needs the .net 10 desktop runtime)
dotnet publish Caderno.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
.\publish\Caderno.exe

# try it on a throwaway folder, without touching your notes
.\publish\Caderno.exe --profile C:\temp\caderno-teste
```

## `$ cat where-are-my-notes.txt`

```
notes       Documents\Caderno\<subject>\yyyy-MM-dd <title>.md
            (on many machines Documents lives in onedrive, so they sync)

settings    %APPDATA%\Caderno\settings.json
            window, font size, transparency, last class, and NotesRoot:
            set it to keep the notes in another folder

rescue      %LOCALAPPDATA%\Caderno\rescue\
            a copy of the class when the notes folder can't be written

one-off     --profile <folder> keeps notes and settings in that folder
```

## `$ describe note.md`

```
2026-12-02 Modelo OSI.md      the date comes from the file name, then the title

# Modelo OSI                  line 1: the title (left out when there is none)

[19:02] 7 camadas...          the rest is the text, exactly as typed

hidden folders (.obsidian, .trash) are not subjects, so the Caderno
folder can also be opened as an obsidian vault.
```

## `$ cat on-top.flow`

```
the window starts with Topmost = true (WS_EX_TOPMOST)
  │
  ├─ you click the slides or the video ──> it stays above them, and saves
  │    └─ see-through on? ──> SetLayeredWindowAttributes, alpha 85 / 70 / 55 %
  ├─ you click back on it ──> solid again
  └─ ctrl+alt+n anywhere ──> RegisterHotKey brings it forward

gotcha: wpf clears WS_EX_LAYERED in WM_STYLECHANGING on any window it did
not create transparent. NativeWindow.KeepLayered puts the bit back from
the window hook while the window should be see-through.
```

## `$ cat autosave.flow`

```
keystroke ──> 0.4 s without typing ──> save
focus lost, close, windows shutting down ──> save now

save
  ├─ a blank new page? ──> nothing is written
  ├─ the title changed? ──> rename to "yyyy-MM-dd <title>.md" ("(2)" if taken)
  ├─ write ".<name>.tmp", then move it over the note: never half a file
  └─ failed? ──> a copy goes to the rescue folder, the status turns red,
                 and the next keystroke tries again
```

## `$ tree`

```
caderno/
├── Themes/                # Dark.xaml (colors), Styles.xaml (type scale and styles)
├── Fonts/                 # jetbrains mono nl + its OFL.txt
├── docs/screens/          # the screenshots above
├── App.xaml(.cs)          # startup: profile, one window per profile, last-chance save
├── MainWindow.xaml(.cs)   # the page, the drawer, shortcuts, autosave
├── NoteStore.cs           # subjects, notes, file names, recycle bin
├── Settings.cs            # settings.json
├── NativeWindow.cs        # dark frame, see-through, global hotkey (win32)
├── Rows.cs                # what each list row shows
├── app.ico
├── LICENSE
└── README.md
```

## `$ git log --oneline roadmap`

```
a1b2c3d  feat: search across every class
e4f5g6h  feat: rename and delete subjects inside the app
i7j8k9l  feat: move a class to another subject
m0n1o2p  feat: markdown preview (bold, headings, code)
q3r4s5t  chore: console test runner, like meuorcamento's
```

## `$ cat LICENSE | head -1`

```
MIT © 2026 Miguel Cruz
```

the embedded jetbrains mono nl font is under the sil open font license 1.1, see [`Fonts/OFL.txt`](Fonts/OFL.txt).

## `$ whoami`

```
miguel cruz
├── github    https://github.com/miguelcrwz
├── linkedin  https://linkedin.com/in/miguelcrwz
└── email     miguwlcrwz@gmail.com
```

<div align="center">

<pre>
$ exit
[process exited with code 0]
</pre>

</div>
